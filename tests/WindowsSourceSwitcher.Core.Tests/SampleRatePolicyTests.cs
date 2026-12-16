using WindowsSourceSwitcher.Core;
using Xunit;

namespace WindowsSourceSwitcher.Core.Tests;

public sealed class SampleRatePolicyTests
{
    private const string PlayerKey = @"C:\Apps\Music\player.exe";
    private const string OtherKey = @"C:\Apps\Browser\browser.exe";

    [Fact]
    public void DepthIsOptInAndRequiresUnambiguousCurrentPcm()
    {
        var settings = SelectedWithHeldRate();
        var stream = Observation(settings, 48000) with { Provenance = RateProvenance.WasapiStream, BitsPerSample = 24 };
        Assert.Null(SampleRatePolicy.Evaluate(settings, [Source()], [stream]).DesiredBitsPerSample);
        settings.FollowSourceBitDepth = true;
        Assert.Equal(24, SampleRatePolicy.Evaluate(settings, [Source()], [stream]).DesiredBitsPerSample);
        Assert.Null(SampleRatePolicy.Evaluate(settings, [Source()], [stream, stream with { BitsPerSample = null }]).DesiredBitsPerSample);
        Assert.Null(SampleRatePolicy.Evaluate(settings, [Source(active: false)], [stream]).DesiredBitsPerSample);
        Assert.Null(SampleRatePolicy.Evaluate(settings, [Source(token: "new-session")], [stream]).DesiredBitsPerSample);
        settings.ManualSampleRatesHz[PlayerKey] = 48000;
        Assert.Null(SampleRatePolicy.Evaluate(settings, [Source()], [stream]).DesiredBitsPerSample);
    }

    [Theory]
    [InlineData(true, 192000, RateDecisionReason.CatalogMetadata, 24)]
    [InlineData(false, 48000, RateDecisionReason.WasapiStream, null)]
    public void AppleAutoUsesCatalogPrecisionAndIgnoresSubmittedDepth(bool catalogEnabled, int expectedRate,
        RateDecisionReason expectedReason, int? expectedDepth)
    {
        var settings = new SourceSettings { CatalogRateDetectionEnabled = catalogEnabled, FollowSourceBitDepth = true };
        const string apple = @"C:\Program Files\WindowsApps\AppleInc.AppleMusicWin_1.2.3.4_x64__nzyj5cx40ttqa\AppleMusic.exe";
        settings.SelectMaster(apple, "Apple Music");
        var source = Source(apple) with { ExecutablePath = apple };
        var catalog = Observation(settings, 192000) with { SourceKey = apple, Provenance = RateProvenance.CatalogMetadata, BitsPerSample = 24 };
        var stream = catalog with { Provenance = RateProvenance.WasapiStream, SampleRateHz = 48000, BitsPerSample = 16 };
        var decision = SampleRatePolicy.Evaluate(settings, [source], [catalog, stream]);
        Assert.Equal(expectedReason, decision.Reason);
        Assert.Equal(expectedRate, decision.DesiredSampleRateHz);
        Assert.Equal(expectedDepth, decision.DesiredBitsPerSample);
        Assert.Null(SampleRatePolicy.Evaluate(settings, [source], [catalog, catalog with { BitsPerSample = 16 }]).DesiredBitsPerSample);
        Assert.Null(SampleRatePolicy.Evaluate(settings, [source with { IsActive = false }], [catalog, stream]).DesiredBitsPerSample);
        settings.ManualBitDepths[apple] = 24;
        var manual = SampleRatePolicy.Evaluate(settings, [source], [catalog, stream]);
        Assert.Equal(expectedRate, manual.DesiredSampleRateHz);
        Assert.Equal(24, manual.DesiredBitsPerSample);
        Assert.True(manual.ManualBitDepth);
    }

    [Theory]
    [InlineData(16)]
    [InlineData(24)]
    [InlineData(32)]
    public void SpotifyStreamLeavesDepthUnchangedUnlessUserOverridesIt(int submittedDepth)
    {
        var settings = new SourceSettings { FollowSourceBitDepth = true };
        const string spotify = @"C:\Apps\Spotify.exe";
        settings.SelectMaster(spotify, "Spotify");
        var source = Source(spotify) with { ExecutablePath = spotify };
        var stream = Observation(settings, 44100) with { SourceKey = spotify, Provenance = RateProvenance.WasapiStream, BitsPerSample = submittedDepth };
        var auto = SampleRatePolicy.Evaluate(settings, [source], [stream]);
        Assert.Equal(44100, auto.DesiredSampleRateHz);
        Assert.Null(auto.DesiredBitsPerSample);
        settings.ManualBitDepths[spotify] = 24;
        var manual = SampleRatePolicy.Evaluate(settings, [source], [stream]);
        Assert.Equal(24, manual.DesiredBitsPerSample);
        Assert.True(manual.ManualBitDepth);
        settings.FollowSourceBitDepth = false;
        Assert.Null(SampleRatePolicy.Evaluate(settings, [source], [stream]).DesiredBitsPerSample);
    }

    [Theory]
    [InlineData("fooyin", true)]
    [InlineData("fooyin", false)]
    [InlineData("vlc", true)]
    [InlineData("vlc", false)]
    [InlineData("chrome", false)]
    public void MediaEnginePcmFollowsRateButCannotEstablishTrackDepth(string player, bool floatingPoint)
    {
        var key = $@"C:\Apps\{player}.exe";
        var settings = new SourceSettings { FollowSourceBitDepth = true };
        settings.SelectMaster(key, player);
        var source = Source(key) with { ExecutablePath = key };
        var stream = Observation(settings, 44100) with { SourceKey = key, Provenance = RateProvenance.WasapiStream,
            BitsPerSample = 32, UsesFloatPcm = floatingPoint };
        var automatic = SampleRatePolicy.Evaluate(settings, [source], [stream]);
        Assert.Equal(44100, automatic.DesiredSampleRateHz);
        Assert.Null(automatic.DesiredBitsPerSample);
        settings.ManualBitDepths[key] = 16;
        var manual = SampleRatePolicy.Evaluate(settings, [source], [stream]);
        Assert.Equal(16, manual.DesiredBitsPerSample);
        Assert.True(manual.ManualBitDepth);
    }

    [Fact]
    public void GameFollowsUnambiguousIntegerPcmButKeepsDepthWithFloat()
    {
        const string game = @"C:\Games\game.exe";
        var settings = new SourceSettings { FollowSourceBitDepth = true };
        settings.SelectMaster(game, "Game");
        var stream = Observation(settings, 48000) with { SourceKey = game, Provenance = RateProvenance.WasapiStream, BitsPerSample = 24 };
        Assert.Equal(24, SampleRatePolicy.Evaluate(settings, [Source(game)], [stream]).DesiredBitsPerSample);
        Assert.Null(SampleRatePolicy.Evaluate(settings, [Source(game)], [stream with { UsesFloatPcm = true }]).DesiredBitsPerSample);
    }

    [Fact]
    public void FooyinTrackReportWinsOverTheConvertedWindowsStream()
    {
        const string key = @"C:\Apps\fooyin.exe";
        var settings = new SourceSettings { FollowSourceBitDepth = true };
        settings.SelectMaster(key, "Fooyin");
        var track = Observation(settings, 96000) with
        { SourceKey = key, Provenance = RateProvenance.PlayerMetadata, BitsPerSample = 24 };
        var converted = track with { Provenance = RateProvenance.WasapiStream, SampleRateHz = 48000, BitsPerSample = 32 };
        var result = SampleRatePolicy.Evaluate(settings, [Source(key)], [converted, track]);
        Assert.Equal(RateDecisionReason.PlayerMetadata, result.Reason);
        Assert.Equal(96000, result.DesiredSampleRateHz);
        Assert.Equal(24, result.DesiredBitsPerSample);
    }

    [Theory]
    [InlineData(16)]
    [InlineData(24)]
    public void SpotifyFileQualityWinsOverFloatPcmOnlyForTheCurrentSession(int depth)
    {
        const string key = @"C:\Apps\Spotify.exe";
        var settings = new SourceSettings { FollowSourceBitDepth = true };
        settings.SelectMaster(key, "Spotify");
        var track = Observation(settings, 44100) with
        { SourceKey = key, Provenance = RateProvenance.PlayerMetadata, BitsPerSample = depth };
        var stream = track with { Provenance = RateProvenance.WasapiStream, BitsPerSample = 32, UsesFloatPcm = true };
        var decision = SampleRatePolicy.Evaluate(settings, [Source(key)], [stream, track]);
        Assert.Equal(RateDecisionReason.PlayerMetadata, decision.Reason);
        Assert.Equal(depth, decision.DesiredBitsPerSample);
        var stale = SampleRatePolicy.Evaluate(settings, [Source(key)], [stream, track with { SessionToken = "old" }]);
        Assert.Equal(RateDecisionReason.WasapiStream, stale.Reason);
        Assert.Null(stale.DesiredBitsPerSample);
        settings.ManualBitDepths[key] = 32;
        Assert.Equal(32, SampleRatePolicy.Evaluate(settings, [Source(key)], [stream, track]).DesiredBitsPerSample);
    }

    [Fact]
    public void NoSelectionDoesNotUseAnActiveApplication()
    {
        var decision = SampleRatePolicy.Evaluate(new(), [Source(OtherKey)]);
        Assert.Null(decision.DesiredSampleRateHz);
        Assert.Equal(RateDecisionReason.NoMasterSelected, decision.Reason);
    }

    [Fact]
    public void SelectingADifferentMasterNeverInheritsPreviousRate()
    {
        var settings = SelectedWithHeldRate();
        settings.SelectMaster(OtherKey, "Browser");
        Assert.Null(settings.LastKnownSampleRateHz);
        Assert.Null(SampleRatePolicy.Evaluate(settings, [Source(OtherKey)]).DesiredSampleRateHz);
    }

    [Fact]
    public void PausePreservesRateAndIgnoresOtherActiveApps()
    {
        var settings = SelectedWithHeldRate();
        var decision = SampleRatePolicy.Evaluate(settings, [Source(active: false), Source(OtherKey)],
            [Observation(settings, 192000), Observation(settings, 48000) with { SourceKey = OtherKey }]);
        Assert.Equal(44100, decision.DesiredSampleRateHz);
        Assert.Equal(RateDecisionReason.SourcePaused, decision.Reason);
    }

    [Fact]
    public void MissingMasterKeepsHeldRateWithoutFallingBack()
    {
        var settings = SelectedWithHeldRate();
        var decision = SampleRatePolicy.Evaluate(settings, [Source(OtherKey)],
            [Observation(settings, 48000) with { SourceKey = OtherKey }]);
        Assert.Equal(44100, decision.DesiredSampleRateHz);
        Assert.Equal(RateDecisionReason.SourceUnavailable, decision.Reason);
    }

    [Fact]
    public void RestartWithNewPidRemainsSelectedAndAcceptsNewSessionEvidence()
    {
        var settings = SelectedWithHeldRate();
        var restarted = Source(token: "new-session") with { ProcessIds = [9001] };
        var decision = SampleRatePolicy.Evaluate(settings, [restarted],
            [Observation(settings, 96000) with { SessionToken = "new-session" }]);
        Assert.Equal(96000, decision.DesiredSampleRateHz);
        Assert.Equal(PlayerKey, settings.SelectedSourceKey);
        // Evaluation is pure; a failed endpoint operation must not persist an unapplied rate.
        Assert.Equal(44100, settings.LastKnownSampleRateHz);
    }

    [Fact]
    public void RestartRejectsEvidenceFromAnOldSession()
    {
        var settings = SelectedWithHeldRate();
        var decision = SampleRatePolicy.Evaluate(settings, [Source(token: "new-session")], [Observation(settings, 192000)]);
        Assert.Equal(44100, decision.DesiredSampleRateHz);
        Assert.Equal(RateDecisionReason.NativeRateUnknown, decision.Reason);
    }

    [Fact]
    public void ReselectionRejectsEvidenceFromEarlierSelectionEvenForSameSource()
    {
        var settings = SelectedWithHeldRate();
        var oldObservation = Observation(settings, 192000);
        settings.SelectMaster(PlayerKey, "Player");
        var decision = SampleRatePolicy.Evaluate(settings, [Source()], [oldObservation]);
        Assert.Equal(44100, decision.DesiredSampleRateHz);
    }

    [Theory]
    [InlineData(RateProvenance.Unknown)]
    [InlineData(RateProvenance.WindowsMixFormat)]
    [InlineData(RateProvenance.ApplicationReported)]
    [InlineData(RateProvenance.CatalogMetadata)]
    public void UnverifiedRatesDoNotPretendToBeNative(RateProvenance provenance)
    {
        var settings = SelectedWithHeldRate();
        var decision = SampleRatePolicy.Evaluate(settings, [Source()], [Observation(settings, 192000) with { Provenance = provenance }]);
        Assert.Equal(44100, decision.DesiredSampleRateHz);
        Assert.Equal(RateDecisionReason.NativeRateUnknown, decision.Reason);
    }

    [Fact]
    public void OptedInCatalogEstimateIsExplicitlyLabeled()
    {
        var settings = SelectedWithHeldRate();
        settings.CatalogRateDetectionEnabled = true;
        var decision = SampleRatePolicy.Evaluate(settings, [Source()],
            [Observation(settings, 96000) with { Provenance = RateProvenance.CatalogMetadata }]);
        Assert.Equal(96000, decision.DesiredSampleRateHz);
        Assert.Equal(RateDecisionReason.CatalogMetadata, decision.Reason);
        Assert.Contains("estimate", decision.Detail);
    }

    [Fact]
    public void VerifiedNativeEvidenceTakesPriorityOverCatalogEstimate()
    {
        var settings = SelectedWithHeldRate();
        settings.CatalogRateDetectionEnabled = true;
        var decision = SampleRatePolicy.Evaluate(settings, [Source()],
            [Observation(settings, 48000), Observation(settings, 192000) with { Provenance = RateProvenance.CatalogMetadata }]);
        Assert.Equal(48000, decision.DesiredSampleRateHz);
        Assert.Equal(RateDecisionReason.VerifiedNative, decision.Reason);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ManualOverrideAppliesWhilePausedOrMissing(bool present)
    {
        var settings = SelectedWithHeldRate();
        settings.ManualSampleRatesHz[PlayerKey] = 88200;
        var decision = SampleRatePolicy.Evaluate(settings, present ? [Source(active: false)] : [], [Observation(settings, 192000)]);
        Assert.Equal(88200, decision.DesiredSampleRateHz);
        Assert.Equal(RateDecisionReason.ManualOverride, decision.Reason);
    }

    [Fact]
    public void ManualOverrideTakesPriorityOverConflictingEvidence()
    {
        var settings = SelectedWithHeldRate();
        settings.ManualSampleRatesHz[PlayerKey.ToUpperInvariant()] = 48000;
        var decision = SampleRatePolicy.Evaluate(settings, [Source()], [Observation(settings, 96000), Observation(settings, 192000)]);
        Assert.Equal(48000, decision.DesiredSampleRateHz);
    }

    [Fact]
    public void ConflictingVerifiedRatesHoldInsteadOfPickingTheFirst()
    {
        var settings = SelectedWithHeldRate();
        var decision = SampleRatePolicy.Evaluate(settings, [Source()], [Observation(settings, 96000), Observation(settings, 192000)]);
        Assert.Equal(44100, decision.DesiredSampleRateHz);
        Assert.Equal(RateDecisionReason.ConflictingObservations, decision.Reason);
    }

    [Fact]
    public void IdenticalVerifiedRatesFromMultipleSessionsAreNotAConflict()
    {
        var settings = SelectedWithHeldRate();
        var decision = SampleRatePolicy.Evaluate(settings, [Source()], [Observation(settings, 96000), Observation(settings, 96000)]);
        Assert.Equal(96000, decision.DesiredSampleRateHz);
    }

    [Fact]
    public void ConflictingCatalogEstimatesHoldEvenWhenOptedIn()
    {
        var settings = SelectedWithHeldRate();
        settings.CatalogRateDetectionEnabled = true;
        var decision = SampleRatePolicy.Evaluate(settings, [Source()],
            [Observation(settings, 96000) with { Provenance = RateProvenance.CatalogMetadata },
             Observation(settings, 192000) with { Provenance = RateProvenance.CatalogMetadata }]);
        Assert.Equal(44100, decision.DesiredSampleRateHz);
        Assert.Equal(RateDecisionReason.ConflictingObservations, decision.Reason);
    }

    [Fact]
    public void MissingSessionIdentityCannotBeTreatedAsFreshVerifiedEvidence()
    {
        var settings = SelectedWithHeldRate();
        var decision = SampleRatePolicy.Evaluate(settings, [Source(token: "")],
            [Observation(settings, 192000) with { SessionToken = "" }]);
        Assert.Equal(44100, decision.DesiredSampleRateHz);
        Assert.Equal(RateDecisionReason.NativeRateUnknown, decision.Reason);
    }

    [Fact]
    public void UnknownRateWithoutHistoryRequestsNoChange()
    {
        var settings = new SourceSettings();
        settings.SelectMaster(PlayerKey, "Player");
        var decision = SampleRatePolicy.Evaluate(settings, [Source()]);
        Assert.Null(decision.DesiredSampleRateHz);
    }

    [Fact]
    public void DisabledSwitchingDoesNotRequestEvenAnExplicitOverride()
    {
        var settings = SelectedWithHeldRate();
        settings.SwitchingEnabled = false;
        settings.ManualSampleRatesHz[PlayerKey] = 96000;
        Assert.Null(SampleRatePolicy.Evaluate(settings, [Source()]).DesiredSampleRateHz);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-44100)]
    [InlineData(7999)]
    [InlineData(768001)]
    public void ImplausibleVerifiedValuesAreIgnored(int hz)
    {
        var settings = SelectedWithHeldRate();
        Assert.Equal(44100, SampleRatePolicy.Evaluate(settings, [Source()], [Observation(settings, hz)]).DesiredSampleRateHz);
    }

    [Fact]
    public void RememberingAppliedRateRequiresTheCurrentlySelectedMaster()
    {
        var settings = SelectedWithHeldRate();
        Assert.Throws<InvalidOperationException>(() => settings.RememberAppliedRate(OtherKey, 96000));
        settings.RememberAppliedRate(PlayerKey, 96000);
        Assert.Equal(96000, settings.LastKnownSampleRateHz);
    }

    [Fact]
    public void SourceIdentityIgnoresCaseAndSlashStyle()
    {
        Assert.Equal(SourceIdentity.FromExecutablePath(@"c:\Apps\player.exe"),
            SourceIdentity.FromExecutablePath("C:/apps/PLAYER.EXE"));
        Assert.Throws<ArgumentException>(() => SourceIdentity.FromExecutablePath("player.exe"));
    }

    [Theory]
    [InlineData(@"C:\Apps\.\player.exe")]
    [InlineData(@"C:\Apps\..")]
    [InlineData(@"C:/Apps/.")]
    [InlineData(@"\\server\share\..\player.exe")]
    public void SourceIdentityRejectsDotSegments(string path) =>
        Assert.Throws<ArgumentException>(() => SourceIdentity.FromExecutablePath(path));

    [Fact]
    public void SourceIdentityPreservesDotsInFileAndDirectoryNames() =>
        Assert.Equal(@"C:\.APPS\1.2.3\PLAYER.EXE", SourceIdentity.FromExecutablePath(@"C:\.Apps\1.2.3\Player.exe"));

    private static SourceSettings SelectedWithHeldRate()
    {
        var settings = new SourceSettings();
        settings.SelectMaster(PlayerKey, "Player");
        settings.RememberAppliedRate(PlayerKey, 44100);
        return settings;
    }

    private static SourceSnapshot Source(string key = PlayerKey, bool active = true, string token = "session-1") =>
        new(key, "Player", key, [100], active, token);

    private static RateObservation Observation(SourceSettings settings, int rate) =>
        new(PlayerKey, "session-1", settings.SelectionRevision, rate, RateProvenance.VerifiedNative, "Test-provided source evidence");
}
