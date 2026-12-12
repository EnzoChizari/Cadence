using System.IO;
using System.Security.Cryptography;
using System.Diagnostics;
using Windows.Media;
using Windows.Media.Control;
using Windows.Storage.Streams;
using WindowsLosslessSwitcher.Abstractions;
using WindowsLosslessSwitcher.Models;

namespace WindowsLosslessSwitcher.Services;

public sealed class AppleMusicTrackSource : ITrackSource, IMediaTransportController
{
    // AUMID prefix shared by all Apple Music for Windows package identities.
    private const string AppleMusicAumidPrefix = "AppleInc.AppleMusicWin";

    // On Windows 10, GSMTC attributes Apple Music's session to the bare executable name
    // instead of the package AUMID it reports on Windows 11 (verified live on 19045).
    private const string AppleMusicExecutableSessionId = "AppleMusic.exe";

    internal static bool IsAppleMusicSessionId(string? sourceAppUserModelId) =>
        !string.IsNullOrEmpty(sourceAppUserModelId) &&
        (sourceAppUserModelId.Contains(AppleMusicAumidPrefix, StringComparison.OrdinalIgnoreCase) ||
         sourceAppUserModelId.Equals(AppleMusicExecutableSessionId, StringComparison.OrdinalIgnoreCase));

    // Apple Music briefly emits "Connecting…" metadata while it resolves the track after a skip
    // or app resume. Debouncing for 2 seconds prevents a spurious format switch when the real
    // track metadata arrives within that window.
    private static readonly TimeSpan PlaceholderDebounce = TimeSpan.FromSeconds(2);

    // The GSMTC session can disappear for a moment during Apple Music restarts or system
    // sleep/wake cycles. Waiting 3 seconds before fully detaching avoids losing the session
    // during a transient blip.
    private static readonly TimeSpan SessionLossDebounce = TimeSpan.FromSeconds(3);

    // While no Apple Music session is attached, re-enumerate sessions on a slow cadence instead
    // of relying solely on SessionsChanged. Event delivery is not guaranteed on every OS build
    // (Windows 10 in particular is unverified). Log changes only while idle.
    private static readonly TimeSpan UnattachedRepollInterval = TimeSpan.FromSeconds(30);

    private readonly DiagnosticsLogger _logger;
    private readonly TimeSpan _placeholderDebounce;
    private readonly TimeSpan _sessionLossDebounce;
    private readonly bool _readArtwork;
    private readonly CancellationTokenSource _repollCts = new();
    private readonly object _sessionLifecycleSync = new();
    private readonly object _sessionStateSync = new();
    private readonly object _placeholderSync = new();
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private string? _lastSessionCensus;
    private bool _started;
    private volatile GlobalSystemMediaTransportControlsSession? _attachedSession;
    private bool _disposed;
    private string? _lastTrackKey;
    private CancellationTokenSource? _placeholderPublishCts;
    private CancellationTokenSource? _sessionLossCts;
    private TrackSnapshot? _lastRealTrack;
    private MediaSessionSnapshot _sessionSnapshot = MediaSessionSnapshot.CreateUnavailable();
    private MediaArtworkSnapshot _artworkSnapshot = MediaArtworkSnapshot.CreateUnavailable();
    private MediaArtworkSnapshot? _lastAppliedRealArtwork;
    private long _snapshotGeneration;

    public AppleMusicTrackSource(DiagnosticsLogger logger, bool readArtwork = true)
        : this(logger, PlaceholderDebounce, SessionLossDebounce, readArtwork)
    {
    }

    internal AppleMusicTrackSource(
        DiagnosticsLogger logger,
        TimeSpan placeholderDebounce,
        TimeSpan sessionLossDebounce,
        bool readArtwork = true)
    {
        _logger = logger;
        _placeholderDebounce = placeholderDebounce;
        _sessionLossDebounce = sessionLossDebounce;
        _readArtwork = readArtwork;
    }

    public event EventHandler<TrackSnapshot>? TrackChanged;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        CancellationToken repollToken;
        lock (_sessionLifecycleSync)
        {
            if (_disposed || _started) return;
            _started = true;
            repollToken = _repollCts.Token;
        }
        await ConnectManagerAsync(repollToken);
        _ = RepollWhileUnattachedAsync(repollToken);
    }

    private async Task ConnectManagerAsync(CancellationToken cancellationToken)
    {
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(cancellationToken);
            lock (_sessionLifecycleSync)
            {
                if (_disposed || _manager is not null || manager is null) return;
                manager.SessionsChanged += OnSessionsChanged;
                try { manager.CurrentSessionChanged += OnCurrentSessionChanged; }
                catch
                {
                    TryUnsubscribe(() => manager.SessionsChanged -= OnSessionsChanged);
                    throw;
                }
                _manager = manager;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            _logger.Warn("Apple Music session manager unavailable. Retrying in 30 seconds. " + ex.Message);
            return;
        }

        await RefreshAttachedSessionAsync();
        _logger.Info("Apple Music track source started.");
    }

    private async Task RepollWhileUnattachedAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(UnattachedRepollInterval, cancellationToken);
                if (_attachedSession is not null)
                {
                    continue;
                }

                if (_manager is null) await ConnectManagerAsync(cancellationToken);
                else await RefreshAttachedSessionAsync();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.Warn($"GSMTC re-poll loop stopped unexpectedly: {ex.Message}");
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (_sessionLifecycleSync)
        {
            if (_disposed) return ValueTask.CompletedTask;
            _disposed = true;
            _repollCts.Cancel();
            _repollCts.Dispose();
            CancelSessionLossDebounce();
            CancelPlaceholderPublish();
            DetachSession();
            if (_manager is { } manager)
            {
                _manager = null;
                TryUnsubscribe(() => manager.SessionsChanged -= OnSessionsChanged);
                TryUnsubscribe(() => manager.CurrentSessionChanged -= OnCurrentSessionChanged);
            }
        }
        return ValueTask.CompletedTask;
    }

    public MediaTransportState GetPlaybackState()
    {
        var session = GetPreferredCommandSession();
        if (session is null)
        {
            return MediaTransportState.CreateUnavailable();
        }

        try
        {
            var playbackInfo = session.GetPlaybackInfo();
            var timeline = session.GetTimelineProperties();
            var controls = playbackInfo.Controls;

            return new MediaTransportState(
                MapPlaybackStatus(playbackInfo.PlaybackStatus),
                controls?.IsPauseEnabled ?? false,
                controls?.IsPlayEnabled ?? false,
                timeline.Position,
                DateTimeOffset.UtcNow);
        }
        catch
        {
            return MediaTransportState.CreateUnavailable();
        }
    }

    public MediaSessionSnapshot GetSessionSnapshot()
    {
        lock (_sessionStateSync)
        {
            return _sessionSnapshot;
        }
    }

    /// <summary>Read the currently attached media properties again without issuing any
    /// playback command. Explicit retry can repair a missed media-properties notification.</summary>
    public async Task<bool> RefreshMetadataAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await RefreshAttachedSessionAsync();
        var session = _attachedSession;
        if (session is null) return false;
        return await RefreshSessionFromPropertiesAsync(session, "explicit-refresh", true, cancellationToken);
    }

    public MediaArtworkSnapshot GetArtworkSnapshot()
    {
        lock (_sessionStateSync)
        {
            return _artworkSnapshot;
        }
    }

    public async Task<bool> TryPauseAsync(CancellationToken cancellationToken)
    {
        var session = GetPreferredCommandSession();
        if (session is null)
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var playbackInfo = session.GetPlaybackInfo();
            if (playbackInfo.Controls?.IsPauseEnabled != true)
            {
                return false;
            }

            return await session.TryPauseAsync();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warn($"Failed to pause Apple Music playback: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> TryPlayAsync(CancellationToken cancellationToken)
    {
        var session = GetPreferredCommandSession();
        if (session is null)
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var playbackInfo = session.GetPlaybackInfo();
            if (playbackInfo.Controls?.IsPlayEnabled != true)
            {
                return false;
            }

            return await session.TryPlayAsync();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warn($"Failed to resume Apple Music playback: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> TryTogglePlayPauseAsync(CancellationToken cancellationToken)
    {
        var session = GetPreferredCommandSession();
        if (session is null)
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var playbackInfo = session.GetPlaybackInfo();
            if (playbackInfo.Controls?.IsPlayPauseToggleEnabled != true)
            {
                return false;
            }

            return await session.TryTogglePlayPauseAsync();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warn($"Failed to toggle Apple Music playback: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> TryChangePlaybackPositionAsync(TimeSpan position, CancellationToken cancellationToken)
    {
        var session = GetPreferredCommandSession();
        if (session is null)
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var playbackInfo = session.GetPlaybackInfo();
            if (playbackInfo.Controls?.IsPlaybackPositionEnabled != true)
            {
                return false;
            }

            return await session.TryChangePlaybackPositionAsync(position.Ticks);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warn($"Failed to change Apple Music playback position: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> TrySkipNextAsync(CancellationToken cancellationToken)
    {
        var session = GetPreferredCommandSession();
        if (session is null)
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var playbackInfo = session.GetPlaybackInfo();
            if (playbackInfo.Controls?.IsNextEnabled != true)
            {
                return false;
            }

            return await session.TrySkipNextAsync();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warn($"Failed to skip Apple Music to the next track: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> TrySkipPreviousAsync(CancellationToken cancellationToken)
    {
        var session = GetPreferredCommandSession();
        if (session is null)
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var playbackInfo = session.GetPlaybackInfo();
            if (playbackInfo.Controls?.IsPreviousEnabled != true)
            {
                return false;
            }

            // Apple Music's skip-previous RESTARTS the current track when playback is far enough
            // in (verified live: restart at 0:20 and 2:41); callers guard the position so this
            // never jumps to the previous track.
            return await session.TrySkipPreviousAsync();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warn($"Failed to restart the current Apple Music track: {ex.Message}");
            return false;
        }
    }

    private async void OnCurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args)
    {
        await RefreshAttachedSessionAsync();
    }

    private async void OnSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args)
    {
        await RefreshAttachedSessionAsync();
    }

    private async Task RefreshAttachedSessionAsync()
    {
        try
        {
            GlobalSystemMediaTransportControlsSession? candidate;
            // Windows can notify both callbacks while the loss timer or disposal is
            // detaching the same session. Serialize the subscription changes.
            lock (_sessionLifecycleSync)
            {
                if (_manager is not { } manager) return;

                var sessions = manager.GetSessions().ToList();
                var census = string.Join(", ", sessions.Select(session => session.SourceAppUserModelId));
                if (census != _lastSessionCensus)
                {
                    _lastSessionCensus = census;
                    _logger.Info($"GSMTC sessions visible: {sessions.Count}. {census}");
                }

                candidate = SelectPreferredSession(sessions, manager.GetCurrentSession(), _attachedSession);
                if (candidate is not null) CancelSessionLossDebounce();
                if (ReferenceEquals(candidate, _attachedSession)) return;
                if (candidate is null)
                {
                    BeginSessionLossDebounce();
                    return;
                }

                DetachSession();
                _logger.Info($"Attaching Apple Music session {candidate.SourceAppUserModelId}. lastTrack={_lastTrackKey ?? "none"}.");
                candidate.MediaPropertiesChanged += OnMediaPropertiesChanged;
                try { candidate.PlaybackInfoChanged += OnPlaybackInfoChanged; }
                catch
                {
                    TryUnsubscribe(() => candidate.MediaPropertiesChanged -= OnMediaPropertiesChanged);
                    throw;
                }

                _attachedSession = candidate;
            }

            await RefreshSessionFromPropertiesAsync(candidate, "session-attached", publishTrackSnapshot: true);
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to refresh Apple Music session subscriptions.", ex);
        }
    }

    // Called with the lifecycle lock held.
    private void DetachSession()
    {
        var session = _attachedSession;
        _attachedSession = null;
        if (session is not null)
        {
            _logger.Info($"Detaching Apple Music session. lastTrack={_lastTrackKey ?? "none"}.");
            TryUnsubscribe(() => session.MediaPropertiesChanged -= OnMediaPropertiesChanged);
            TryUnsubscribe(() => session.PlaybackInfoChanged -= OnPlaybackInfoChanged);
        }

        UpdateSessionState(MediaSessionSnapshot.CreateUnavailable(), MediaArtworkSnapshot.CreateUnavailable());
    }

    private void TryUnsubscribe(Action unsubscribe)
    {
        try { unsubscribe(); }
        catch (Exception ex) { _logger.Warn($"Failed to remove an Apple Music session subscription: {ex.Message}"); }
    }

    private async void OnMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args)
    {
        await RefreshFromNotificationAsync(sender, "media-properties");
    }

    private async void OnPlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args)
    {
        await RefreshFromNotificationAsync(sender, "playback-playing", playbackChange: true);
    }

    private async Task RefreshFromNotificationAsync(
        GlobalSystemMediaTransportControlsSession session, string reason, bool playbackChange = false)
    {
        if (!ReferenceEquals(session, _attachedSession)) return;
        try
        {
            if (playbackChange && session.GetPlaybackInfo()?.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
            {
                UpdateSessionFromPlaybackInfo(session);
                return;
            }

            await RefreshSessionFromPropertiesAsync(session, reason, publishTrackSnapshot: true);
        }
        catch (Exception ex)
        {
            _logger.Error($"Failed to handle Apple Music notification ({reason}).", ex);
        }
    }

    private async Task<bool> RefreshSessionFromPropertiesAsync(
        GlobalSystemMediaTransportControlsSession session,
        string reason,
        bool publishTrackSnapshot,
        CancellationToken cancellationToken = default)
    {
        var callbackStopwatch = Stopwatch.StartNew();
        GlobalSystemMediaTransportControlsSessionMediaProperties properties;
        try
        {
            properties = await session.TryGetMediaPropertiesAsync().AsTask(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warn($"Failed to read Apple Music media properties ({reason}): {ex.Message}");
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (properties is null || !ReferenceEquals(session, _attachedSession)) return false;

        var snapshot = BuildTrackSnapshot(session, properties, reason);
        snapshot = NormalizeSnapshot(snapshot);

        GlobalSystemMediaTransportControlsSessionPlaybackInfo playbackInfo;
        try
        {
            playbackInfo = session.GetPlaybackInfo();
        }
        catch
        {
            UpdateSessionFromPlaybackInfo(session);
            return false;
        }

        if (playbackInfo is null) return false;
        var sessionSnapshot = BuildSessionSnapshot(session, snapshot, playbackInfo, MediaArtworkSnapshot.CreateUnavailable());
        _ = ProcessResolvedSnapshotAsync(
            snapshot,
            sessionSnapshot,
            _ => ReadArtworkSnapshotAsync(properties, CancellationToken.None),
            publishTrackSnapshot,
            reason,
            callbackStopwatch.ElapsedMilliseconds,
            CancellationToken.None,
            cancellation => ReadArtworkFreshAsync(session, cancellation));
        return true;
    }

    // GSMTC's thumbnail often lags a track change: the media-properties callback for the NEW
    // track can still stream the PREVIOUS track's image. Detected by byte-identical artwork
    // (same SHA revision) arriving for a different track key; one delayed re-read (against a
    // freshly fetched properties object — the original's thumbnail reference stays stale) gets
    // the real image. Same-album tracks legitimately share bytes, so the retry result is applied
    // either way; they just gain a short delay.
    internal static TimeSpan StaleArtworkRetryDelay { get; set; } = TimeSpan.FromMilliseconds(1200);

    internal async Task ProcessResolvedSnapshotAsync(
        TrackSnapshot snapshot,
        MediaSessionSnapshot sessionSnapshot,
        Func<CancellationToken, Task<MediaArtworkSnapshot>> artworkLoader,
        bool publishTrackSnapshot,
        string reason,
        long callbackLatencyMs,
        CancellationToken cancellationToken,
        Func<CancellationToken, Task<MediaArtworkSnapshot>>? artworkRetryLoader = null)
    {
        // Publish a coherent session before notifying track consumers. Otherwise a
        // fast resolver sees the previous track and waits for a later census.
        UpdateSessionState(sessionSnapshot, MediaArtworkSnapshot.CreateUnavailable());
        if (publishTrackSnapshot)
        {
            _logger.Info(
                $"Publishing Apple Music track snapshot after {callbackLatencyMs} ms ({reason}).",
                new DiagnosticsLogger.LogCorrelation(TrackKey: snapshot.UniqueKey));
            HandleSnapshot(snapshot, isNormalized: true);
        }

        // The tray consumes track metadata only. Avoid thumbnail reads, image
        // hashing and delayed artwork retries when no consumer displays artwork.
        if (!_readArtwork) return;

        try
        {
            var artworkSnapshot = await artworkLoader(cancellationToken);
            if (artworkRetryLoader is not null && IsSuspectedStaleArtwork(snapshot, artworkSnapshot))
            {
                _logger.Verbose(
                    $"Artwork for {snapshot.UniqueKey} is byte-identical to the previous track's; re-reading after a delay.");
                await Task.Delay(StaleArtworkRetryDelay, cancellationToken);
                artworkSnapshot = await artworkRetryLoader(cancellationToken);
            }

            ApplyArtworkSnapshotIfCurrent(snapshot, sessionSnapshot, artworkSnapshot, reason);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.Warn($"Failed to refresh Apple Music artwork ({reason}): {ex.Message}");
        }
    }

    private bool IsSuspectedStaleArtwork(TrackSnapshot snapshot, MediaArtworkSnapshot artworkSnapshot)
    {
        lock (_sessionStateSync)
        {
            return artworkSnapshot.HasArtwork &&
                   _lastAppliedRealArtwork is { } last &&
                   string.Equals(artworkSnapshot.Revision, last.Revision, StringComparison.Ordinal) &&
                   !string.Equals(snapshot.UniqueKey, last.TrackUniqueKey, StringComparison.Ordinal);
        }
    }

    private async Task<MediaArtworkSnapshot> ReadArtworkFreshAsync(
        GlobalSystemMediaTransportControlsSession session,
        CancellationToken cancellationToken)
    {
        try
        {
            var properties = await session.TryGetMediaPropertiesAsync().AsTask(cancellationToken);
            return properties is null
                ? MediaArtworkSnapshot.CreateUnavailable()
                : await ReadArtworkSnapshotAsync(properties, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warn($"Failed to re-read Apple Music artwork: {ex.Message}");
            return MediaArtworkSnapshot.CreateUnavailable();
        }
    }

    internal void HandleSnapshot(TrackSnapshot snapshot)
    {
        snapshot = NormalizeSnapshot(snapshot);
        HandleSnapshot(snapshot, isNormalized: true);
    }

    internal static bool IsPlaceholderTrack(TrackSnapshot snapshot)
    {
        return IsPlaceholderValue(snapshot.Title) || IsPlaceholderValue(snapshot.Artist);
    }

    private void HandleSnapshot(TrackSnapshot snapshot, bool isNormalized)
    {
        if (!isNormalized)
        {
            snapshot = NormalizeSnapshot(snapshot);
        }

        var snapshotGeneration = Interlocked.Increment(ref _snapshotGeneration);
        var correlation = CreateSnapshotCorrelation(snapshotGeneration, snapshot);

        if (string.IsNullOrWhiteSpace(snapshot.Title) && string.IsNullOrWhiteSpace(snapshot.Artist))
        {
            _logger.Info("Ignoring empty Apple Music snapshot.", correlation);
            return;
        }

        if (IsPlaceholderTrack(snapshot))
        {
            if (_lastRealTrack is not null)
            {
                _logger.Info($"Suppressing placeholder Apple Music snapshot while preserving last real track: {snapshot.Title} ({snapshot.DetectionReason}).", correlation);
                return;
            }

            SchedulePlaceholderPublish(snapshot, snapshotGeneration);
            return;
        }

        CancelPlaceholderPublish();
        _lastRealTrack = snapshot;
        PublishSnapshot(snapshot, snapshot.DetectionReason);
    }

    private void UpdateSessionFromPlaybackInfo(GlobalSystemMediaTransportControlsSession session)
    {
        if (!ReferenceEquals(session, _attachedSession)) return;
        try
        {
            var playbackInfo = session.GetPlaybackInfo();
            var currentSnapshot = GetSessionSnapshot();
            if (string.IsNullOrWhiteSpace(currentSnapshot.SourceAppUserModelId))
            {
                return;
            }

            var updatedSnapshot = currentSnapshot with
            {
                PlaybackStatus = MapPlaybackStatus(playbackInfo.PlaybackStatus),
                CanPause = playbackInfo.Controls?.IsPauseEnabled ?? false,
                CanPlay = playbackInfo.Controls?.IsPlayEnabled ?? false,
                CanGoNext = playbackInfo.Controls?.IsNextEnabled ?? false,
                CanGoPrevious = playbackInfo.Controls?.IsPreviousEnabled ?? false,
                CanShuffle = playbackInfo.Controls?.IsShuffleEnabled ?? false,
                CanRepeat = playbackInfo.Controls?.IsRepeatEnabled ?? false,
                IsShuffleActive = playbackInfo.IsShuffleActive,
                RepeatMode = MapRepeatMode(playbackInfo.AutoRepeatMode ?? MediaPlaybackAutoRepeatMode.None),
                ObservedAtUtc = DateTimeOffset.UtcNow,
            };

            UpdateSessionState(updatedSnapshot, GetArtworkSnapshot());
        }
        catch
        {
        }
    }

    private static TrackSnapshot BuildTrackSnapshot(
        GlobalSystemMediaTransportControlsSession session,
        GlobalSystemMediaTransportControlsSessionMediaProperties properties,
        string reason) =>
        new(
            session.SourceAppUserModelId,
            null,
            properties.Title,
            properties.Artist,
            properties.AlbumTitle,
            reason,
            DateTimeOffset.UtcNow);

    private TrackSnapshot NormalizeSnapshot(TrackSnapshot snapshot)
    {
        var rawSnapshot = snapshot;
        snapshot = AppleMusicTrackMetadataNormalizer.NormalizeSnapshot(snapshot);
        if (rawSnapshot.Title != snapshot.Title ||
            rawSnapshot.Artist != snapshot.Artist ||
            rawSnapshot.Album != snapshot.Album)
        {
            _logger.Info(
                $"Normalized Apple Music metadata: raw=({rawSnapshot.Title} | {rawSnapshot.Artist} | {rawSnapshot.Album}), " +
                $"normalized=({snapshot.Title} | {snapshot.Artist} | {snapshot.Album}).");
        }

        if (ShouldLogIncompleteMetadata(rawSnapshot, snapshot))
        {
            _logger.Info(
                $"Observed irregular Apple Music metadata: raw=({rawSnapshot.Title} | {rawSnapshot.Artist} | {rawSnapshot.Album}), " +
                $"normalized=({snapshot.Title} | {snapshot.Artist} | {snapshot.Album}).",
                new DiagnosticsLogger.LogCorrelation(TrackKey: snapshot.UniqueKey));
        }

        return snapshot;
    }

    private static bool IsPlaceholderValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var normalized = value.Trim();
        return normalized.Equals("Connecting…", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("Connecting...", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("Connecting", StringComparison.OrdinalIgnoreCase);
    }

    private void SchedulePlaceholderPublish(TrackSnapshot snapshot, long generation)
    {
        CancellationTokenSource cts;
        lock (_placeholderSync)
        {
            _placeholderPublishCts?.Cancel();
            cts = new CancellationTokenSource();
            _placeholderPublishCts = cts;
        }
        _logger.Info($"Deferring placeholder Apple Music snapshot: {snapshot.Title} ({snapshot.DetectionReason}).", CreateSnapshotCorrelation(generation, snapshot));
        _ = PublishPlaceholderAfterDelayAsync(snapshot, generation, cts);
    }

    private async Task PublishPlaceholderAfterDelayAsync(TrackSnapshot snapshot, long generation, CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(_placeholderDebounce, cts.Token);
            if (generation != Volatile.Read(ref _snapshotGeneration))
            {
                _logger.Info($"Discarding stale placeholder Apple Music snapshot: {snapshot.Title} ({snapshot.DetectionReason}).", CreateSnapshotCorrelation(generation, snapshot));
                return;
            }

            PublishSnapshot(snapshot, snapshot.DetectionReason);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            lock (_placeholderSync)
            {
                if (ReferenceEquals(_placeholderPublishCts, cts)) _placeholderPublishCts = null;
                cts.Dispose();
            }
        }
    }

    private void BeginSessionLossDebounce()
    {
        if (_sessionLossCts is not null)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        _sessionLossCts = cts;
        _logger.Info("Apple Music session disappeared; waiting briefly before detaching.");
        _ = HandleSessionLossAsync(cts);
    }

    private async Task HandleSessionLossAsync(CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(_sessionLossDebounce, cts.Token);
            lock (_sessionLifecycleSync)
            {
                if (cts.IsCancellationRequested || _manager is not { } manager) return;
                if (!manager.GetSessions().Any(session => IsAppleMusicSessionId(session.SourceAppUserModelId)))
                {
                    DetachSession();
                    _logger.Warn("Apple Music session was not found after debounce.");
                    return;
                }
            }

            await RefreshAttachedSessionAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to check for the Apple Music session after debounce.", ex);
        }
        finally
        {
            lock (_sessionLifecycleSync)
            {
                if (ReferenceEquals(_sessionLossCts, cts)) _sessionLossCts = null;
                cts.Dispose();
            }
        }
    }

    private void CancelSessionLossDebounce()
    {
        _sessionLossCts?.Cancel();
    }

    private void CancelPlaceholderPublish()
    {
        lock (_placeholderSync) _placeholderPublishCts?.Cancel();
    }

    private void PublishSnapshot(TrackSnapshot snapshot, string reason)
    {
        if (snapshot.UniqueKey == _lastTrackKey)
        {
            _logger.Info($"Suppressing duplicate Apple Music snapshot publish ({reason}).", CreateSnapshotCorrelation(Volatile.Read(ref _snapshotGeneration), snapshot));
            return;
        }

        _lastTrackKey = snapshot.UniqueKey;
        _logger.Info($"Track changed: {snapshot.Title} - {snapshot.Artist} ({reason}).", CreateSnapshotCorrelation(Volatile.Read(ref _snapshotGeneration), snapshot));
        TrackChanged?.Invoke(this, snapshot);
    }

    private static MediaSessionSnapshot BuildSessionSnapshot(
        GlobalSystemMediaTransportControlsSession session,
        TrackSnapshot snapshot,
        GlobalSystemMediaTransportControlsSessionPlaybackInfo playbackInfo,
        MediaArtworkSnapshot artworkSnapshot) =>
        new(
            session.SourceAppUserModelId,
            snapshot.Title,
            snapshot.Artist,
            snapshot.Album,
            MapPlaybackStatus(playbackInfo.PlaybackStatus),
            playbackInfo.Controls?.IsPauseEnabled ?? false,
            playbackInfo.Controls?.IsPlayEnabled ?? false,
            playbackInfo.Controls?.IsNextEnabled ?? false,
            playbackInfo.Controls?.IsPreviousEnabled ?? false,
            playbackInfo.Controls?.IsShuffleEnabled ?? false,
            playbackInfo.Controls?.IsRepeatEnabled ?? false,
            playbackInfo.IsShuffleActive,
            MapRepeatMode(playbackInfo.AutoRepeatMode ?? MediaPlaybackAutoRepeatMode.None),
            artworkSnapshot.Revision,
            DateTimeOffset.UtcNow);

    private static MediaTransportPlaybackStatus MapPlaybackStatus(GlobalSystemMediaTransportControlsSessionPlaybackStatus status) =>
        status switch
        {
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed => MediaTransportPlaybackStatus.Closed,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped => MediaTransportPlaybackStatus.Stopped,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Changing => MediaTransportPlaybackStatus.Changing,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused => MediaTransportPlaybackStatus.Paused,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing => MediaTransportPlaybackStatus.Playing,
            _ => MediaTransportPlaybackStatus.Unknown,
        };

    private static MediaTransportRepeatMode MapRepeatMode(MediaPlaybackAutoRepeatMode repeatMode) =>
        repeatMode switch
        {
            MediaPlaybackAutoRepeatMode.None => MediaTransportRepeatMode.Off,
            MediaPlaybackAutoRepeatMode.Track => MediaTransportRepeatMode.One,
            MediaPlaybackAutoRepeatMode.List => MediaTransportRepeatMode.All,
            _ => MediaTransportRepeatMode.Unknown,
        };

    private async Task<MediaArtworkSnapshot> ReadArtworkSnapshotAsync(
        GlobalSystemMediaTransportControlsSessionMediaProperties properties,
        CancellationToken cancellationToken)
    {
        if (properties.Thumbnail is null)
        {
            return MediaArtworkSnapshot.CreateUnavailable();
        }

        try
        {
            using var randomAccessStream = await properties.Thumbnail.OpenReadAsync();
            if (randomAccessStream.Size == 0 || randomAccessStream.Size > int.MaxValue)
            {
                return MediaArtworkSnapshot.CreateUnavailable();
            }

            using var reader = new DataReader(randomAccessStream.GetInputStreamAt(0));
            await reader.LoadAsync((uint)randomAccessStream.Size).AsTask(cancellationToken);
            var bytes = new byte[randomAccessStream.Size];
            reader.ReadBytes(bytes);
            if (bytes.Length == 0)
            {
                return MediaArtworkSnapshot.CreateUnavailable();
            }

            var revision = Convert.ToHexString(SHA256.HashData(bytes));
            return new MediaArtworkSnapshot(bytes, randomAccessStream.ContentType, revision, DateTimeOffset.UtcNow);
        }
        catch (Exception ex)
        {
            _logger.Warn($"Failed to read Apple Music artwork: {ex.Message}");
            return MediaArtworkSnapshot.CreateUnavailable();
        }
    }

    private void UpdateSessionState(MediaSessionSnapshot sessionSnapshot, MediaArtworkSnapshot artworkSnapshot)
    {
        lock (_sessionStateSync)
        {
            _sessionSnapshot = sessionSnapshot;
            _artworkSnapshot = artworkSnapshot;
        }
    }

    private void ApplyArtworkSnapshotIfCurrent(
        TrackSnapshot snapshot,
        MediaSessionSnapshot sessionSnapshot,
        MediaArtworkSnapshot artworkSnapshot,
        string reason)
    {
        // Tag the artwork with the track it was read for, so consumers can refuse to render it
        // against a different track.
        artworkSnapshot = artworkSnapshot with { TrackUniqueKey = snapshot.UniqueKey };

        lock (_sessionStateSync)
        {
            if (!IsSameTrack(_sessionSnapshot, snapshot))
            {
                _logger.Info(
                    $"Skipping stale Apple Music artwork refresh ({reason}) for {snapshot.UniqueKey}.",
                    new DiagnosticsLogger.LogCorrelation(TrackKey: snapshot.UniqueKey));
                return;
            }

            // Artwork can finish after a pause or a newer playback-info callback.
            // Update only artwork; do not resurrect the earlier playback state
            // or refresh its observation timestamp with an image completion.
            _sessionSnapshot = _sessionSnapshot with
            {
                ArtworkRevision = artworkSnapshot.Revision,
            };
            _artworkSnapshot = artworkSnapshot;
            if (artworkSnapshot.HasArtwork)
            {
                _lastAppliedRealArtwork = artworkSnapshot;
            }
        }
    }

    private static bool IsSameTrack(MediaSessionSnapshot sessionSnapshot, TrackSnapshot snapshot)
    {
        return string.Equals(sessionSnapshot.SourceAppUserModelId, snapshot.SourceAppUserModelId, StringComparison.Ordinal) &&
               string.Equals(sessionSnapshot.Title, snapshot.Title, StringComparison.Ordinal) &&
               string.Equals(sessionSnapshot.Artist, snapshot.Artist, StringComparison.Ordinal) &&
               string.Equals(sessionSnapshot.Album, snapshot.Album, StringComparison.Ordinal);
    }

    private static bool ShouldLogIncompleteMetadata(TrackSnapshot rawSnapshot, TrackSnapshot normalizedSnapshot)
    {
        return string.IsNullOrWhiteSpace(rawSnapshot.Artist) ||
               string.IsNullOrWhiteSpace(rawSnapshot.Album) ||
               string.IsNullOrWhiteSpace(normalizedSnapshot.Artist) ||
               string.IsNullOrWhiteSpace(normalizedSnapshot.Album);
    }

    private static DiagnosticsLogger.LogCorrelation CreateSnapshotCorrelation(long snapshotGeneration, TrackSnapshot snapshot) =>
        new(TrackKey: snapshot.UniqueKey, SnapshotGeneration: snapshotGeneration);

    internal GlobalSystemMediaTransportControlsSession? GetPreferredCommandSession()
    {
        lock (_sessionLifecycleSync)
        {
            if (_manager is not { } manager) return _attachedSession;
            try
            {
                return SelectPreferredSession(manager.GetSessions(), manager.GetCurrentSession(), _attachedSession) ?? _attachedSession;
            }
            catch
            {
                return _attachedSession;
            }
        }
    }

    internal static GlobalSystemMediaTransportControlsSession? SelectPreferredSession(
        IEnumerable<GlobalSystemMediaTransportControlsSession> sessions,
        GlobalSystemMediaTransportControlsSession? currentSession,
        GlobalSystemMediaTransportControlsSession? attachedSession)
    {
        var appleMusicSessions = sessions
            .Where(session => IsAppleMusicSessionId(session.SourceAppUserModelId))
            .ToList();
        if (appleMusicSessions.Count == 0)
        {
            return null;
        }

        foreach (var session in appleMusicSessions)
        {
            try
            {
                if (session.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                {
                    return session;
                }
            }
            catch
            {
            }
        }

        if (currentSession is not null &&
            IsAppleMusicSessionId(currentSession.SourceAppUserModelId))
        {
            return appleMusicSessions.FirstOrDefault(session => ReferenceEquals(session, currentSession)) ??
                   appleMusicSessions.FirstOrDefault(session => session.SourceAppUserModelId == currentSession.SourceAppUserModelId) ??
                   currentSession;
        }

        if (attachedSession is not null)
        {
            return appleMusicSessions.FirstOrDefault(session => ReferenceEquals(session, attachedSession)) ??
                   appleMusicSessions.FirstOrDefault(session => session.SourceAppUserModelId == attachedSession.SourceAppUserModelId) ??
                   attachedSession;
        }

        return appleMusicSessions[0];
    }
}
