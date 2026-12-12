namespace WindowsSourceSwitcher.Core;

/// <summary>The host owns fullscreen priority. This policy chooses favorites, pins, then
/// regular applications, with continuous target-specific confirmation and no peak/silence guesses.</summary>
public sealed class SourcePrioritySwitchPolicy
{
    public static readonly TimeSpan Confirmation = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan ActivityConfirmation = TimeSpan.FromSeconds(2);
    private string? _candidate, _candidateSession, _selected;
    private int _candidateTier;
    private TimeSpan _confirmation;
    private long _revision = -1;
    private TimeSpan? _since, _last, _recoveryUntil;
    public bool HasPendingHandoff => _candidate is not null && _since is not null;

    public void CancelPendingHandoff() => Reset();

    public FavoriteAutoSwitchDecision Update(SourceSettings settings, IReadOnlyList<SourceSnapshot> sources,
        IReadOnlyDictionary<string, FavoritePlaybackState> playback, TimeSpan now, bool allowFromNoMaster = false,
        IReadOnlyDictionary<string, FavoritePlaybackState>? mediaPlayback = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(now.Ticks);
        if (_last is { } last && now < last) { Reset(); _recoveryUntil = null; }
        _last = now;
        if (_revision != settings.SelectionRevision || !Same(_selected, settings.SelectedSourceKey))
        { Reset(); _selected = settings.SelectedSourceKey; _revision = settings.SelectionRevision; }
        if (!settings.SwitchingEnabled || !settings.FavoriteAutoSwitchEnabled
            || (settings.SelectedSourceKey is null && !allowFromNoMaster))
        { Reset(); _recoveryUntil = null; return Hold("Automatic source priority is off or the master was released."); }
        if (_recoveryUntil is { } until && now < until)
            return Hold("Waiting for playback recovery after the format change.", until - now);
        _recoveryUntil = null;

        // Normalize once per poll. Conflicting aliases cannot confirm playback.
        var states = new Dictionary<string, FavoritePlaybackState>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, state) in playback)
        {
            if (!SourceFavorites.CanFavorite(path, "Application")) continue;
            var key = SourceIdentity.FromExecutablePath(path);
            if (!states.TryAdd(key, state) || !Enum.IsDefined(state))
                states[key] = FavoritePlaybackState.Unknown;
        }
        var current = settings.SelectedSourceKey;
        var currentState = FavoritePlaybackState.NotPlaying;
        string? next = null, session = null;
        var nextTier = int.MaxValue;
        var confirmation = Confirmation;
        foreach (var source in sources)
        {
            if (!source.IsActive || !SourceFavorites.CanFavorite(source.Key, source.ProcessName)
                || !SourceFavorites.CanFavorite(source.ExecutablePath, source.ProcessName)) continue;
            var key = SourceIdentity.FromExecutablePath(source.Key);
            if (!Same(key, SourceIdentity.FromExecutablePath(source.ExecutablePath))) continue;
            var state = states.GetValueOrDefault(key, FavoritePlaybackState.Unknown);
            if (Same(current, key)) currentState = state;
            if (state != FavoritePlaybackState.Playing) continue;

            var tier = Tier(settings, key);
            // A Windows session alone may be a short notification. An explicit media
            // report or a user preference is stronger evidence of intentional playback.
            var delay = settings.FilterBriefSounds && tier == 2 && mediaPlayback is not null
                && mediaPlayback.GetValueOrDefault(key) != FavoritePlaybackState.Playing
                ? ActivityConfirmation : Confirmation;
            if (tier > nextTier || (tier == nextTier && (delay > confirmation
                || (delay == confirmation && StringComparer.OrdinalIgnoreCase.Compare(key, next) >= 0)))) continue;
            next = key;
            nextTier = tier;
            session = source.SessionToken;
            confirmation = delay;
        }
        if (currentState == FavoritePlaybackState.Unknown)
        { Reset(); return Hold("Current playback is uncertain; keeping the master."); }
        if (next is null) { Reset(); return Hold("No eligible application is confirmed playing; holding the rate."); }
        // Keep a playing peer within the winning tier instead of oscillating by name.
        if (currentState == FavoritePlaybackState.Playing && current is not null
            && Tier(settings, current) <= nextTier)
        { Reset(); return Hold("Current master is playing in the highest eligible priority tier."); }
        if (!Same(_candidate, next) || _candidateTier != nextTier || _candidateSession != session || _confirmation != confirmation)
        {
            _candidate = next;
            _candidateTier = nextTier;
            _candidateSession = session;
            _confirmation = confirmation;
            _since = now;
        }
        var remaining = confirmation - (now - _since!.Value);
        var reason = confirmation == ActivityConfirmation
            ? "Waiting for 2 seconds of continuous audio activity."
            : "Confirming the next playing source by priority.";
        return remaining > TimeSpan.Zero ? Hold(reason, remaining)
            : new(next, null, "Selected the highest playing tier: favorites → pinned → regular apps.");
    }

    public void SuspendForRecovery(TimeSpan now, TimeSpan duration)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(now.Ticks);
        ArgumentOutOfRangeException.ThrowIfNegative(duration.Ticks);
        Reset(); _last = now;
        _recoveryUntil = now.Ticks > TimeSpan.MaxValue.Ticks - duration.Ticks ? TimeSpan.MaxValue : now + duration;
    }
    public static int Tier(SourceSettings settings, string key) => settings.IsFavorite(key) ? 0 : settings.IsPinned(key) ? 1 : 2;
    private void Reset() { _candidate = null; _since = null; }
    private static bool Same(string? a, string? b) => StringComparer.OrdinalIgnoreCase.Equals(a, b);
    private static FavoriteAutoSwitchDecision Hold(string detail, TimeSpan? delay = null) => new(null, delay, detail);
}
