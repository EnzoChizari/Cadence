using WindowsSourceSwitcher.Core;
using WindowsSourceSwitcher.Tray.Audio;

namespace WindowsSourceSwitcher.Tray;

/// <summary>Move preferences to an observed Discord update without aliasing live audio session identities.</summary>
internal sealed record DiscordUpdate(string Identity, Version Release)
{
    private static readonly string Prefix = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Discord\app-");
    private const string Suffix = @"\Discord.exe";

    private static Version? ParseRelease(string? path)
    {
        if (path is null || path.Length <= Prefix.Length + Suffix.Length
            || !path.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
            || !path.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase)) return null;
        var version = path.AsSpan(Prefix.Length, path.Length - Prefix.Length - Suffix.Length);
        foreach (var c in version)
            if (!char.IsAsciiDigit(c) && c != '.') return null;
        return Version.TryParse(version, out var parsed) && parsed.Build >= 0 && parsed.Revision < 0 ? parsed : null;
    }

    public static DiscordUpdate? Find(IReadOnlyList<PlatformAudioSource> sources)
    {
        DiscordUpdate? update = null;
        foreach (var source in sources)
        {
            if (!source.CanPersist || !StringComparer.OrdinalIgnoreCase.Equals(source.Identity, source.ExecutablePath)
                || ParseRelease(source.Identity) is not { } release) continue;
            // Wait until the updater has finished and only one version has sessions.
            if (update is not null) return null;
            update = new(source.Identity, release);
        }
        return update;
    }

    public bool Replaces(string? key) => !StringComparer.OrdinalIgnoreCase.Equals(key, Identity)
        && ParseRelease(key) is { } previous && previous < Release;

    public bool Apply(SourceSettings settings)
    {
        var changed = Move(settings.PinnedSources) | Move(settings.FavoriteSources)
            | Move(settings.ManualSampleRatesHz) | Move(settings.ManualBitDepths);
        if (!Replaces(settings.SelectedSourceKey)) return changed;

        var held = settings.LastKnownSampleRateHz;
        settings.SelectMaster(Identity, settings.SelectedSourceDisplayName!);
        if (held is { } rate) settings.RememberAppliedRate(Identity, rate);
        return true;
    }

    private bool Move<T>(Dictionary<string, T> values)
    {
        // Keep an explicit current value, otherwise prefer the newest saved version.
        var hasCurrent = values.ContainsKey(Identity);
        Version? newest = null;
        T? value = default;
        foreach (var (key, candidate) in values)
        {
            if (StringComparer.OrdinalIgnoreCase.Equals(key, Identity)
                || ParseRelease(key) is not { } previous || previous >= Release) continue;
            values.Remove(key);
            if (newest is null || previous > newest)
            {
                newest = previous;
                value = candidate;
            }
        }
        if (newest is null) return false;
        if (!hasCurrent) values.Add(Identity, value!);
        return true;
    }
}
