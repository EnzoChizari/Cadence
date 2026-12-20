using Cadence.Core;
using Cadence.Tray;
using WindowsLosslessSwitcher.Services;
using Xunit;

namespace Cadence.Tray.Tests;

public sealed class CadenceDataTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("cadence-data-");
    private string Previous => Path.Combine(_root.FullName, "DX5SourceSwitcher");
    private string Audio => Path.Combine(_root.FullName, "WindowsLosslessSwitcher");
    private string Current => Path.Combine(_root.FullName, "Cadence");
    public void Dispose() => _root.Delete(recursive: true);

    [Fact]
    public void NewProfileAndAudioServicesUseOnlyCadence()
    {
        CadenceData.Prepare(_root.FullName);
        var logger = new DiagnosticsLogger(_root.FullName);
        logger.Info("new log");
        Assert.Equal(Path.Combine(Current, "logs", "Cadence.Audio.log"), logger.LogPath);
        Assert.Contains("new log", File.ReadAllText(logger.LogPath));
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Cadence", "format-cache.json"), AppDataPaths.FormatCachePath);
        Assert.Equal(Current, Assert.Single(Directory.GetDirectories(_root.FullName)));
    }

    [Fact]
    public async Task UpgradeMovesSettingsLogsCacheAndFooyinOnce()
    {
        Directory.CreateDirectory(Previous);
        const string json = """{"SwitchingEnabled":true,"FollowSourceBitDepth":true,"BrowserRateDetectionEnabled":true}""";
        File.WriteAllText(Path.Combine(Previous, "settings.json"), json);
        File.WriteAllText(Path.Combine(Previous, "settings.json.corrupt-1.json"), "backup");
        File.WriteAllText(Path.Combine(Previous, "switcher.log"), "tray");
        File.WriteAllText(Path.Combine(Previous, "switcher.log.previous"), "older");
        File.WriteAllText(Path.Combine(Previous, "fooyin-format.txt"), "report");
        Directory.CreateDirectory(Path.Combine(Audio, "logs"));
        File.WriteAllText(Path.Combine(Audio, "logs", "switcher.log"), "audio");
        File.WriteAllText(Path.Combine(Audio, "format-cache.json"), "cache");

        CadenceData.Prepare(_root.FullName);
        CadenceData.Prepare(_root.FullName);
        Assert.Equal(Current, Assert.Single(Directory.GetDirectories(_root.FullName)));
        var path = Path.Combine(Current, "settings.json");
        Assert.Equal(json, File.ReadAllText(path));
        var loaded = await new SettingsStore(path).LoadAsync();
        Assert.False(loaded.IsNew);
        Assert.Null(loaded.Warning);
        Assert.True(loaded.Settings.SwitchingEnabled && loaded.Settings.FollowSourceBitDepth);
        Assert.Equal("backup", File.ReadAllText(Path.Combine(Current, "settings.json.corrupt-1.json")));
        Assert.Equal("tray", File.ReadAllText(Path.Combine(Current, "Cadence.log")));
        Assert.Equal("older", File.ReadAllText(Path.Combine(Current, "Cadence.log.previous")));
        Assert.Equal("report", File.ReadAllText(Path.Combine(Current, "fooyin-format.txt")));
        Assert.Equal("audio", File.ReadAllText(Path.Combine(Current, "logs", "Cadence.Audio.log")));
        Assert.Equal("cache", File.ReadAllText(Path.Combine(Current, "format-cache.json")));
    }

    [Fact]
    public void ExistingCadenceFilesWinAndConflictingFilesAreKept()
    {
        Directory.CreateDirectory(Previous);
        Directory.CreateDirectory(Current);
        foreach (var name in new[] { "settings.json", "Cadence.log", "fooyin-format.txt" })
        {
            File.WriteAllText(Path.Combine(Previous, name), "previous");
            File.WriteAllText(Path.Combine(Current, name), "current");
        }
        CadenceData.Prepare(_root.FullName);
        CadenceData.Prepare(_root.FullName);
        Assert.False(Directory.Exists(Previous));
        foreach (var name in new[] { "settings.json", "Cadence.log", "fooyin-format.txt" })
        {
            Assert.Equal("current", File.ReadAllText(Path.Combine(Current, name)));
            Assert.Equal("previous", File.ReadAllText(Assert.Single(Directory.GetFiles(Current, name + ".previous-*"))));
        }
    }

    [Fact]
    public void SeparateUpstreamProfileAndUnknownFilesArePreserved()
    {
        Directory.CreateDirectory(Previous);
        File.WriteAllText(Path.Combine(Previous, "settings.json"), "tray");
        File.WriteAllText(Path.Combine(Previous, "personal.txt"), "mine");
        Directory.CreateDirectory(Path.Combine(Audio, "logs"));
        File.WriteAllText(Path.Combine(Audio, "logs", "switcher.log"), "upstream");
        File.WriteAllText(Path.Combine(Audio, "settings.json"), "separate");
        CadenceData.Prepare(_root.FullName);
        Assert.Equal("tray", File.ReadAllText(Path.Combine(Current, "settings.json")));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(Previous, "personal.txt")));
        Assert.Equal("upstream", File.ReadAllText(Path.Combine(Audio, "logs", "switcher.log")));
        Assert.Equal("separate", File.ReadAllText(Path.Combine(Audio, "settings.json")));
    }

    [Fact]
    public void LockedSettingsCannotSilentlyResetAndLockedLogsRetryLater()
    {
        Directory.CreateDirectory(Previous);
        var settings = Path.Combine(Previous, "settings.json");
        var log = Path.Combine(Previous, "switcher.log");
        File.WriteAllText(settings, "settings");
        File.WriteAllText(log, "locked");
        using (File.OpenRead(settings))
            Assert.Throws<IOException>(() => CadenceData.Prepare(_root.FullName));
        Assert.False(File.Exists(Path.Combine(Current, "settings.json")));
        using (File.OpenRead(log))
        {
            CadenceData.Prepare(_root.FullName);
            Assert.Equal("settings", File.ReadAllText(Path.Combine(Current, "settings.json")));
            Assert.True(File.Exists(log));
        }
        CadenceData.Prepare(_root.FullName);
        Assert.False(Directory.Exists(Previous));
        Assert.Equal("locked", File.ReadAllText(Path.Combine(Current, "Cadence.log")));
    }
}
