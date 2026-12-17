using System.Buffers.Binary;
using System.Runtime.InteropServices;
using NAudio.Wave;
using WindowsLosslessSwitcher.Models;
using WindowsLosslessSwitcher.Services;
using WindowsSourceSwitcher.Core;
using Xunit;

namespace WindowsSourceSwitcher.Tray.Tests;

public sealed class UsbDacFormatTests
{
    [Theory]
    [InlineData(44100)]
    [InlineData(48000)]
    [InlineData(96000)]
    [InlineData(192000)]
    [InlineData(384000)]
    public void SimulatedK11KeepsExactTrackDepthWhenSharedModeRejectsPackedPcm(int rate)
    {
        var formats = EndpointFormatSupport.BuildSupportedFormats(null, 2, [rate], [16, 24, 32],
            wave => wave is WaveFormatExtensible ext && ext.SubFormat == new Guid("00000001-0000-0010-8000-00AA00389B71"));
        var selected = EndpointFormatPolicy.SelectExact(new(rate, 32, 2),
            formats.Select(d => new EndpointFormat(d.Format.SampleRateHz, d.Format.BitDepth, d.Format.Channels)),
            rate, 24);
        Assert.Equal(new EndpointFormat(rate, 24, 2), selected);
        var target = new AudioFormatCandidate(rate, 24, 2);
        var variants = EndpointFormatSupport.GetMatchingDescriptors(formats, target);
        var first = EndpointFormatSupport.SelectBestDescriptor(variants, target, EndpointFormatKind.WaveFormatExtensible, null)!;
        var writes = new List<int>();
        byte[]? accepted = null;
        var result = EndpointFormatSupport.WritePcm(first, variants, wave =>
        {
            writes.Add(wave.BitsPerSample);
            if (wave.BitsPerSample == 24) throw new COMException("Packed PCM rejected", unchecked((int)0x88890008));
            accepted = EndpointFormatSupport.SerializeWaveFormat(wave);
        }, () => true);
        Assert.Equal([24, 32], writes);
        Assert.Equal(EndpointFormatKind.WaveFormatExtensiblePadded, result.Kind);
        var readback = EndpointFormatSupport.TryParseDeviceFormat(accepted!)!;
        Assert.Equal(target, readback.Format);
        Assert.Equal(32, readback.NativeFormat.BitsPerSample);
        Assert.True(EndpointFormatSupport.VerifyTargetFormat(target, 1, TimeSpan.Zero,
            () => new(readback.Format, null), _ => throw new InvalidOperationException()).Success);
    }

    [Fact]
    public void Stereo16BitDriverCanRequireUnspecifiedSpeakerPositions()
    {
        var formats = EndpointFormatSupport.BuildSupportedFormats(null, 2, [44100], [16],
            wave => wave is WaveFormatExtensible &&
                BinaryPrimitives.ReadInt32LittleEndian(EndpointFormatSupport.SerializeWaveFormat(wave).AsSpan(20)) == 0);
        Assert.Equal(new AudioFormatCandidate(44100, 16, 2), Assert.Single(formats).Format);
    }

    [Theory]
    [InlineData(0x8889000A, true)]  // Endpoint busy
    [InlineData(0x88890004, true)]  // Endpoint removed
    [InlineData(0x80070057, false)] // Endpoint changed between calls
    public void BusyOrChangedOutputNeverGetsASecondWrite(uint hresult, bool unchanged)
    {
        var variants = EndpointFormatSupport.BuildSupportedFormats(null, 2, [48000], [24], _ => true);
        var writes = 0;
        Assert.Throws<COMException>(() => EndpointFormatSupport.WritePcm(variants[0], variants, _ =>
        {
            writes++;
            throw new COMException("Unavailable", unchecked((int)hresult));
        }, () => unchanged));
        Assert.Equal(1, writes);
    }

    [Fact]
    public void NoRetryAtDifferentRateDepthOrChannelCountOrAfterSuccess()
    {
        var first = EndpointFormatSupport.CreateDescriptor(new WaveFormat(44100, 24, 2), EndpointFormatOrigin.ExclusiveProbe);
        var others = EndpointFormatSupport.BuildSupportedFormats(null, 2, [48000], [16, 24, 32], _ => true)
            .Concat(EndpointFormatSupport.BuildSupportedFormats(null, 2, [44100], [16, 32], _ => true))
            .Concat(EndpointFormatSupport.BuildSupportedFormats(null, 6, [44100], [24], _ => true)).ToArray();
        var writes = 0;
        Assert.Throws<ArgumentException>(() => EndpointFormatSupport.WritePcm(first, others, _ =>
        {
            writes++;
            throw new ArgumentException();
        }, () => true));
        Assert.Equal(1, writes);
        var matches = EndpointFormatSupport.BuildSupportedFormats(null, 2, [44100], [24], _ => true);
        Assert.Same(first, EndpointFormatSupport.WritePcm(first, matches, _ => writes++, () => true));
        Assert.Equal(2, writes);
    }
}
