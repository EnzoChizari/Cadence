using WindowsSourceSwitcher.Core;
using WindowsSourceSwitcher.Tray.Audio;
using Xunit;

namespace WindowsSourceSwitcher.Tray.Tests;

public sealed class DiscordUpdateTests
{
    private static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static string PathFor(string version) => Path.Combine(Local, $@"Discord\app-{version}\Discord.exe");
    private static readonly string Old = PathFor("1.0.9274").ToUpperInvariant();
    private static readonly string Current = PathFor("1.0.9275").ToUpperInvariant();
    private static PlatformAudioSource Session(string path) =>
        new(path.ToUpperInvariant(), "Discord", path, [101], true, true, "new-session");

    [Fact]
    public async Task Pin_follows_late_session_and_survives_reload_without_a_duplicate()
    {
        var settings = new SourceSettings();
        settings.SetPinned(Old, "Discord", true);
        settings.SelectMaster(@"C:\Player.exe", "Player");
        var revision = settings.SelectionRevision;
        Assert.Null(DiscordUpdate.Find([]));
        Assert.True(settings.IsPinned(Old));
        var live = Session(PathFor("1.0.9275"));
        var update = Assert.IsType<DiscordUpdate>(DiscordUpdate.Find([live]));
        Assert.True(update.Apply(settings));
        Assert.Equal(revision, settings.SelectionRevision);
        Assert.Equal(@"C:\Player.exe", settings.SelectedSourceKey);

        var file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var store = new SettingsStore(file);
            await store.SaveAsync(settings);
            var saved = (await store.LoadAsync()).Settings;
            Assert.False(update.Apply(saved));
            var row = Assert.Single(SourceListPresentation.Build([live], saved), row => row.Name == "Discord");
            Assert.Equal("◆ Discord", row.DisplayName);
            Assert.Equal("Active", row.SessionText);
            Assert.Same(live, row.LiveSource);
            Assert.Equal(1, SourcePrioritySwitchPolicy.Tier(saved, Current));
            Assert.True(saved.SetPinned(Current, "Discord", false));
            Assert.Empty(saved.PinnedSources);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void Selected_favorite_keeps_held_rate_and_manual_settings_but_uses_new_session_evidence()
    {
        var settings = new SourceSettings();
        settings.SetFavorite(Old, "Discord", true);
        settings.SelectMaster(Old, "Chat");
        settings.RememberAppliedRate(Old, 48000);
        settings.ManualSampleRatesHz[Old] = 44100;
        settings.ManualBitDepths[Old] = 24;
        var live = Session(Current) with { IsActive = false };
        var update = Assert.IsType<DiscordUpdate>(DiscordUpdate.Find([live]));
        Assert.True(update.Replaces(settings.SelectedSourceKey));
        Assert.True(update.Apply(settings));
        settings.Validate();
        Assert.Equal(2, settings.SelectionRevision);
        Assert.Equal("Chat", settings.SelectedSourceDisplayName);
        Assert.Equal(Current, settings.LastKnownSourceKey);
        Assert.Equal(48000, settings.LastKnownSampleRateHz);
        Assert.Equal(44100, settings.ManualSampleRatesHz[Current]);
        Assert.Equal(24, settings.ManualBitDepths[Current]);
        var row = Assert.Single(SourceListPresentation.Build([live], settings));
        Assert.True(row.IsMaster && row.IsFavorite);
        Assert.Equal("Idle / paused", row.SessionText);
        Assert.False(update.Apply(settings));
        Assert.Equal(2, settings.SelectionRevision);
    }

    [Fact]
    public void Current_settings_win_then_most_recent_previous_version()
    {
        var settings = new SourceSettings();
        settings.SetPinned(Current, "New", true);
        settings.SetPinned(Old, "Old", true);
        settings.ManualBitDepths[Old] = 24;
        settings.ManualBitDepths[PathFor("1.0.999")] = 16;
        Assert.True(DiscordUpdate.Find([Session(Current)])!.Apply(settings));
        Assert.Equal("New", Assert.Single(settings.PinnedSources).Value);
        Assert.Equal(24, Assert.Single(settings.ManualBitDepths).Value);
    }

    [Fact]
    public void Ambiguous_unverified_or_older_sessions_do_not_move_preferences()
    {
        Assert.Null(DiscordUpdate.Find([Session(Old), Session(Current)]));
        Assert.Null(DiscordUpdate.Find([Session(Current) with { CanPersist = false }]));
        Assert.Null(DiscordUpdate.Find([Session(Current) with { ExecutablePath = Old }]));
        var settings = new SourceSettings();
        settings.SetPinned(Current, "Discord", true);
        Assert.False(DiscordUpdate.Find([Session(Old)])!.Apply(settings));
        Assert.True(settings.IsPinned(Current));
    }

    [Theory]
    [InlineData(@"Other\Discord\app-1.0.9274\Discord.exe")]
    [InlineData(@"DiscordCanary\app-1.0.9274\DiscordCanary.exe")]
    [InlineData(@"Discord\app-1.0.9274\helper.exe")]
    [InlineData(@"Discord\app-1.0.9274\other\Discord.exe")]
    [InlineData(@"Discord\app-1.0.9274-beta\Discord.exe")]
    [InlineData(@"Discord\app-1.0\Discord.exe")]
    public void Similar_paths_remain_distinct(string relative)
    {
        var path = Path.Combine(Local, relative);
        Assert.Null(DiscordUpdate.Find([Session(path)]));
        var settings = new SourceSettings();
        settings.SetPinned(path, "Discord", true);
        Assert.False(DiscordUpdate.Find([Session(Current)])!.Apply(settings));
        Assert.True(settings.IsPinned(path));
    }
}
