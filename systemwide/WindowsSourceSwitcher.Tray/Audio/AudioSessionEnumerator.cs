using System.Security.Cryptography;
using System.Text;
using WindowsSourceSwitcher.Core;

namespace WindowsSourceSwitcher.Tray.Audio;

/// <summary>
/// Reads session ownership and activity only. Windows session APIs do not disclose the native
/// sample rate of another application's content or its IAudioClient stream format.
/// </summary>
public sealed class AudioSessionEnumerator : IDisposable
{
    private readonly IAudioSessionVolumeStore _store;
    private readonly object _gate = new();
    private bool _disposed;
    public string? LastError { get; private set; }

    public AudioSessionEnumerator() : this(new NativeAudioSessionVolumeStore()) { }
    internal AudioSessionEnumerator(IAudioSessionVolumeStore store) => _store = store ?? throw new ArgumentNullException(nameof(store));

    public IReadOnlyList<PlatformAudioSource> Enumerate(string endpointId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(endpointId);
        lock (_gate)
        {
            LastError = null;
            if (_disposed) { LastError = "Audio session enumeration has closed."; return []; }
            var rows = new List<SessionRow>();
            try
            {
                // Every acquired endpoint/session COM reference is released on this worker.
                // Identity reads never query or adjust volume and do not activate an audio client.
                using var endpoint = _store.Open(endpointId);
                if (!StringComparer.OrdinalIgnoreCase.Equals(endpoint.EndpointId, endpointId))
                { LastError = "The selected output changed while reading audio sessions."; return []; }
                foreach (var session in endpoint.Sessions)
                {
                    try
                    {
                        var state = session.ReadIdentity();
                        if (state is null) continue;
                        if (!StringComparer.OrdinalIgnoreCase.Equals(state.Identity.EndpointId, endpointId)
                            || string.IsNullOrWhiteSpace(state.Identity.SessionInstanceId))
                        { LastError = "An audio session changed while it was being read; the next refresh will retry."; continue; }
                        if (ReadSession(state, endpointId) is { } row) rows.Add(row);
                    }
                    catch (Exception ex) when (AudioSessionVolumeController.IsAudioFailure(ex))
                    { LastError = "An audio session changed while it was being read; the next refresh will retry."; }
                }
                LastError ??= endpoint.Error;
            }
            catch (Exception ex) when (AudioSessionVolumeController.IsAudioFailure(ex))
            { LastError = $"Audio sessions are temporarily unavailable: {ex.Message}"; }
            return GroupRows(endpointId, rows);
        }
    }

    internal static IReadOnlyList<PlatformAudioSource> GroupRows(string endpointId, IReadOnlyList<SessionRow> rows) =>
        rows.GroupBy(row => AppleMusicIdentity.CanonicalPath(row.Key), StringComparer.OrdinalIgnoreCase)
            .Select(group => BuildSource(endpointId, group))
            .OrderByDescending(source => source.IsActive)
            .ThenBy(source => source.ProcessName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static PlatformAudioSource BuildSource(string endpointId, IGrouping<string, SessionRow> group)
    {
        var first = group.First();
        var apple = AppleMusicIdentity.IsOfficialExecutable(first.Path);
        var path = apple ? group.Key : first.Path;
        var name = apple ? "Apple Music" : first.Name;
        var paths = new Dictionary<int, string>();
        var count = group.Count();
        if (count == 1)
        {
            if (first.ProcessId > 0 && first.Path is not null) paths.Add(first.ProcessId, first.Path);
            return new(group.Key, name, path, first.ProcessId > 0 ? [first.ProcessId] : [],
                first.IsActive, path is not null, ComputeToken(endpointId, first.InstanceToken))
            { SessionInstanceIds = [first.SessionInstanceId], ProcessExecutablePaths = paths };
        }

        // The session list preserves discovery order. Only the membership hash and PIDs
        // are sorted, so reordering identical sessions cannot invalidate evidence.
        var tokens = new string[count];
        var instances = new List<string>(count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pids = new HashSet<int>();
        var active = false;
        var persist = true;
        var index = 0;
        foreach (var row in group)
        {
            tokens[index++] = row.InstanceToken;
            if (seen.Add(row.SessionInstanceId)) instances.Add(row.SessionInstanceId);
            active |= row.IsActive;
            persist &= row.Path is not null;
            if (row.ProcessId <= 0) continue;
            pids.Add(row.ProcessId);
            if (row.Path is not null) paths.TryAdd(row.ProcessId, row.Path);
        }
        var processIds = pids.ToArray();
        Array.Sort(processIds);
        Array.Sort(tokens, StringComparer.Ordinal);
        return new(group.Key, name, path, processIds, active, persist, ComputeToken(endpointId, string.Join('\n', tokens)))
        { SessionInstanceIds = instances, ProcessExecutablePaths = paths };
    }

    private static SessionRow? ReadSession(AudioSessionIdentityState session, string endpointId)
    {
        var pid = session.Identity.ProcessId;
        var instance = session.Identity.SessionInstanceId;
        var active = session.IsActive;
        if (session.Identity.IsSystemSounds)
            return new("system-sounds", "System sounds", null, pid, active, instance, instance);

        var path = session.Identity.ExecutablePath;
        if (SourceExclusions.IsExcluded(path, session.Name))
            return null;
        if (path is not null)
        {
            try
            {
                var key = SourceIdentity.FromExecutablePath(path);
                path = Path.GetFullPath(path);
                if (!StringComparer.OrdinalIgnoreCase.Equals(key, path)) key = SourceIdentity.FromExecutablePath(path);
                return new(key, Path.GetFileNameWithoutExtension(path),
                    path, pid, active, $"{pid}:{instance}", instance);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
            {
                path = null;
            }
        }

        // Show access-denied and exited owners, but do not permit selection/persistence by PID.
        // PIDs can be reused by an unrelated app; the instance token keeps their rows separate.
        return new($"unavailable:{endpointId}:{pid}:{instance}", $"{session.Name} (path unavailable)", null,
            pid, active, $"{pid}:{instance}", instance);
    }

    private static string ComputeToken(string endpointId, string sortedInstances)
    {
        var text = endpointId + "\n" + sortedInstances;
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _store.Dispose();
        }
    }

    internal sealed record SessionRow(string Key, string Name, string? Path, int ProcessId, bool IsActive,
        string InstanceToken, string SessionInstanceId);
}
