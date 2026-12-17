using System.Diagnostics;
using WindowsSourceSwitcher.Core;
using WindowsSourceSwitcher.Tray.Audio;
using Xunit;

namespace WindowsSourceSwitcher.Tray.Tests;

public sealed class FooyinFormatReportTests
{
    private const string Fooyin = @"C:\Music\fooyin.exe";
    private static readonly SourceSnapshot Playing = new(Fooyin, "Fooyin", Fooyin, [42], true, "session");

    [Theory]
    [InlineData(16, 44100)]
    [InlineData(24, 96000)]
    [InlineData(32, 384000)]
    public void TrackDepthSurvivesManualRateAndConvertedStream(int depth, int rate)
    {
        var settings = new SourceSettings { FollowSourceBitDepth = true };
        settings.SelectMaster(Fooyin, "Fooyin");
        var line = FooyinFormatReport.Template.Replace("%isplaying%", "1")
            .Replace("%samplerate%", rate.ToString()).Replace("%bitdepth%", depth.ToString())
            .Replace("%datetime%", "2026-12-17 12:00:01");
        var format = FooyinFormatReport.Parse(line)!.Value;
        var report = new RateObservation(Fooyin, Playing.SessionToken, settings.SelectionRevision,
            format.Rate, RateProvenance.PlayerMetadata, "Fooyin", format.Bits);
        var stream = report with { Provenance = RateProvenance.WasapiStream, SampleRateHz = 48000,
            BitsPerSample = 32, UsesFloatPcm = true };
        RateDecision Resolve(RateObservation? track) => FooyinFormatReport.ResolveDepth(settings, Playing,
            SampleRatePolicy.Evaluate(settings, [Playing], track is null ? [stream] : [stream, track]), track, 44100);

        Assert.Equal(rate, Resolve(report).DesiredSampleRateHz);
        Assert.Equal(depth, Resolve(report).DesiredBitsPerSample);
        settings.ManualSampleRatesHz[Fooyin] = 88200;
        var manualRate = Resolve(report);
        Assert.Equal(88200, manualRate.DesiredSampleRateHz);
        Assert.Equal(depth, manualRate.DesiredBitsPerSample);
        Assert.Equal(RateDecisionReason.PlayerMetadata, manualRate.Reason); // Re-read before writing.
        Assert.False(manualRate.ManualBitDepth);
        Assert.Null(Resolve(null).DesiredBitsPerSample);
        Assert.Null(Resolve(report with { SessionToken = "stale" }).DesiredBitsPerSample);
        Assert.Null(Resolve(report with { SelectionRevision = 0 }).DesiredBitsPerSample);
        Assert.Null(Resolve(report with { BitsPerSample = null }).DesiredBitsPerSample);
        settings.ManualBitDepths[Fooyin] = 16;
        Assert.Equal(16, Resolve(report).DesiredBitsPerSample);
        Assert.True(Resolve(report).ManualBitDepth);
        settings.FollowSourceBitDepth = false;
        Assert.Null(Resolve(report).DesiredBitsPerSample);
    }

    [Fact]
    public void ManualFooyinDepthUsesLiveRateWhenNoRateIsDetected()
    {
        var settings = new SourceSettings { FollowSourceBitDepth = true };
        settings.SelectMaster(Fooyin, "Fooyin");
        settings.ManualBitDepths[Fooyin] = 24;
        var held = SampleRatePolicy.Evaluate(settings, [Playing]) with { DesiredSampleRateHz = 192000 };
        RateDecision Resolve(SourceSnapshot source, RateDecision decision) =>
            FooyinFormatReport.ResolveDepth(settings, source, decision, null, 48000);
        var result = Resolve(Playing, held);
        Assert.Equal(48000, result.DesiredSampleRateHz);
        Assert.Equal(24, result.DesiredBitsPerSample);
        Assert.True(result.ManualBitDepth);
        Assert.Same(held, Resolve(Playing with { IsActive = false }, held));
        Assert.Same(held, Resolve(Playing with { ExecutablePath = @"C:\Music\other.exe" }, held));
        var conflict = held with { Reason = RateDecisionReason.ConflictingObservations };
        Assert.Same(conflict, Resolve(Playing, conflict));
        settings.SwitchingEnabled = false;
        Assert.Same(held, Resolve(Playing, held));
    }

    [Theory]
    [InlineData("SSFOOYIN1|1|96000|24|2026-11-04 14:00:00", 96000, 24)]
    [InlineData("SSFOOYIN1|1|44100||2026-11-04 14:00:00", 44100, null)]
    [InlineData("SSFOOYIN1|1|192000|20|2026-11-04 14:00:00", 192000, null)]
    [InlineData("SSFOOYIN1||96000|24|2026-11-04 14:00:00", null, null)]
    [InlineData("SSFOOYIN1|1|999999|24|2026-11-04 14:00:00", null, null)]
    public void OnlyAnActiveBoundedFormatCanBeUsed(string line, int? rate, int? depth)
    {
        var result = FooyinFormatReport.Parse(line);
        Assert.Equal(rate, result?.Rate);
        Assert.Equal(depth, result?.Bits);
    }

    [Fact]
    public void RejectsStaleOrInactiveReports()
    {
        using var current = Process.GetCurrentProcess();
        var executable = current.MainModule!.FileName;
        var source = new SourceSnapshot(SourceIdentity.FromExecutablePath(executable), "Fooyin test", executable,
            [current.Id], true, "session");
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "SSFOOYIN1|1|96000|24|2026-11-04 14:00:00");
            var observation = Assert.IsType<RateObservation>(FooyinFormatReport.Read(path, source, 1));
            Assert.Equal(96000, observation.SampleRateHz);
            Assert.Equal(24, observation.BitsPerSample);
            Assert.Null(FooyinFormatReport.Read(path, source with { IsActive = false }, 1));
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-1));
            Assert.Null(FooyinFormatReport.Read(path, source, 1));
        }
        finally { File.Delete(path); }
    }
}
