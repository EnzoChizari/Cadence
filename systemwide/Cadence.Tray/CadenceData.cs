using Cadence.Tray.Audio;
using WindowsLosslessSwitcher.Services;

namespace Cadence.Tray;

internal static class CadenceData
{
    internal const string LogName = "Cadence.log";

    internal static void Prepare(string roaming)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roaming);
        var current = AppDataPaths.RootAt(roaming);
        var previous = Path.Combine(roaming, "DX5SourceSwitcher");
        Directory.CreateDirectory(current);
        var hasPrevious = Directory.Exists(previous);
        if (hasPrevious)
        {
            // Never start with defaults just because the settings file is locked.
            // A failed move leaves the source intact for the next launch.
            if (IsLink(previous) || IsLink(current))
                throw new IOException("Cannot move Cadence settings through a linked folder.");
            Move(previous, "settings.json", current, "settings.json");
            foreach (var suffix in new[] { "", ".previous" })
            {
                TryMove(previous, LogName + suffix, current, LogName + suffix);
                TryMove(previous, "switcher.log" + suffix, current, LogName + suffix);
            }
            TryMove(previous, FooyinFormatReport.FileName, current, FooyinFormatReport.FileName);
            BestEffort(() =>
            {
                foreach (var file in Directory.GetFiles(previous, "settings.json.corrupt-*.json"))
                    TryMove(previous, Path.GetFileName(file), current, Path.GetFileName(file));
                DeleteIfEmpty(previous);
            });
        }

        // Older builds shared the audio logger and catalog cache with the
        // standalone upstream app. Never import a separate application's profile.
        if (hasPrevious || File.Exists(Path.Combine(current, "settings.json")))
            BestEffort(() => MoveAudioData(Path.Combine(roaming, "WindowsLosslessSwitcher"), current));
    }

    private static void MoveAudioData(string previous, string current)
    {
        if (!Directory.Exists(previous) || IsLink(previous) || IsLink(current)) return;
        var logs = Path.Combine(previous, "logs");
        var destination = Path.Combine(current, "logs");
        if (Directory.EnumerateFileSystemEntries(previous).Any(path =>
                Path.GetFileName(path) is not ("logs" or "format-cache.json"))) return;
        if (Directory.Exists(logs))
        {
            if (IsLink(logs) || (Directory.Exists(destination) && IsLink(destination))
                || Directory.EnumerateFileSystemEntries(logs).Any(path => Path.GetFileName(path) != "switcher.log"))
                return;
            TryMove(logs, "switcher.log", destination, AppDataPaths.DiagnosticsFileName);
            DeleteIfEmpty(logs);
        }
        TryMove(previous, "format-cache.json", current, "format-cache.json");
        DeleteIfEmpty(previous);
    }

    private static void Move(string from, string name, string to, string newName)
    {
        var source = Path.Combine(from, name);
        if (!File.Exists(source)) return;
        if (IsLink(source)) throw new IOException($"Cannot migrate a linked file: {name}");
        Directory.CreateDirectory(to);
        var target = Path.Combine(to, newName);
        if (File.Exists(target))
            target = Path.Combine(to, $"{newName}.previous-{Guid.NewGuid():N}");
        File.Move(source, target);
    }

    private static bool IsLink(string path) => File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);

    private static void DeleteIfEmpty(string path)
    {
        if (!Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path);
    }

    private static void TryMove(string from, string name, string to, string newName) =>
        BestEffort(() => Move(from, name, to, newName));

    private static void BestEffort(Action migrate)
    {
        try { migrate(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Diagnostics and exports may still be in use. Retry on the next startup.
        }
    }
}
