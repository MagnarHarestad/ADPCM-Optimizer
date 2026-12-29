using System.Security.Cryptography;

namespace AdpcmOptimizer.Tests;

/// <summary>
/// The encoder, resampler, lowpass and true-peak meter run on several cores and the encoder's
/// search uses lookup tables (after the 2.0 release) - all promised to give exactly the
/// output of the single-threaded code before them. These pin that output: the expected hashes
/// were produced by the code before those changes (commit 2a07d84) and by the code after, which
/// agreed bit for bit. A change that alters one byte or one reading fails here.
/// </summary>
public class ExactnessTests
{
    // Music-like test signal: a few tones, a chirp and noise, different on each channel, so the
    // encoder's lookahead search branches and noise shaping has something to shape.
    internal static AudioBuffer Signal(int sampleRate, double seconds, int channels)
    {
        int n = (int)(sampleRate * seconds);
        var rng = new Random(7);
        var data = new float[channels][];
        for (int ch = 0; ch < channels; ch++)
        {
            data[ch] = new float[n];
            for (int i = 0; i < n; i++)
            {
                double t = i / (double)sampleRate;
                data[ch][i] = (float)(0.35 * Math.Sin(2 * Math.PI * (220 + 55 * ch) * t)
                    + 0.2 * Math.Sin(2 * Math.PI * (300 + 2500 * t) * t)
                    + 0.15 * Math.Sin(2 * Math.PI * 5100 * t) * Math.Sin(2 * Math.PI * 3 * t)
                    + 0.1 * (rng.NextDouble() - 0.5));
            }
        }
        return new AudioBuffer(sampleRate, data);
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes))[..32];

    private static string Hash(float[] samples)
    {
        var bytes = new byte[samples.Length * 4];
        Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);
        return Hash(bytes);
    }

    [Theory]
    [InlineData(2, 3, true, 8, "90C6714A02B9B24CCD77714E6EB13BBB")]  // stereo, noise shaping: the two channels on two cores
    [InlineData(2, 3, false, 8, "53A759464C7DDDD83DFFF8B04B41202F")] // stereo, no noise shaping: blocks on all cores
    [InlineData(2, 1, false, 9, "B8AD37486935DF7576CCC770269D7ADA")] // stereo, lookahead below 3: the channels on two cores
    [InlineData(1, 5, true, 8, "6E76B211A347F6EFA3D227942532A2DF")]  // mono, noise shaping: one core
    public void Encode_GivesTheSameBytesAsBefore(int channels, int lookahead, bool noiseShaping, int blockPow2, string expected)
    {
        var pcm = Signal(28604, 2.0, channels).ToPcm16(DitherModes.Tpdf);
        Assert.Equal(expected, Hash(AdpcmXqCodec.Encode(pcm, lookahead, noiseShaping, blockPow2)));
    }

    [Fact]
    public void Encode_StaticNoiseShapingAbove64kHz_GivesTheSameBytesAsBefore()
    {
        var pcm = Signal(96000, 0.5, 2).ToPcm16(DitherModes.Tpdf);
        Assert.Equal("8A293D66BCDF7726DB043005B6133F9A", Hash(AdpcmXqCodec.Encode(pcm, 2, true, 10)));
    }

    // The lookahead search and the encoding of noise-shaped blocks in parallel runs came after 2.1;
    // these hashes are from the code before them (commit cb5845e). The first two end in a block that
    // is only a header, which takes its step index from the block before it. The jumping, clipping
    // ones reach every part of the search: the merged levels, the lower limit on the error, and
    // adpcm-xq's own search where the predictor clips.
    [Theory]
    [InlineData(505 * 64 + 1, 1, false, 4, true, "5FE029C870923F191B8E1C30F5292A18")]
    [InlineData(249 * 64 + 1, 2, false, 4, true, "5ECD91D0C2776DF0C39EB46FC1E85747")]
    [InlineData(60000, 2, true, 6, true, "708A44F3F9423ED932F7E75AFF51F71D")]
    [InlineData(20000, 2, true, 8, false, "F95C9F3C603EDDA0624F3E5FFA747A9C")]
    public void Encode_HardCases_GiveTheSameBytesAsBefore(int samples, int channels, bool jumps, int lookahead, bool noiseShaping, string expected)
    {
        var audio = Signal(28604, (samples + 0.5) / 28604, channels);
        if (jumps)
            foreach (var channel in audio.Channels)
                for (int i = 0; i < channel.Length; i++)
                    channel[i] = JumpingSample(i, channel[i]);
        Assert.Equal(samples, audio.SampleCount);
        Assert.Equal(expected, Hash(AdpcmXqCodec.Encode(audio.ToPcm16(DitherModes.Tpdf), lookahead, noiseShaping, 8)));
    }

    // Quiet and far too loud by turns.
    private static float JumpingSample(int i, float value) => i % 700 < 350 ? value * 0.1f : Math.Clamp(value * -2.2f, -1f, 1f);

    [Fact]
    public void ResampleAndLowpass_GiveTheSameSamplesAsBefore()
    {
        var resampled = Signal(48000, 3.0, 2).Resample(28604);
        Assert.Equal("8B8C5DE470FB3F5061AC37EE37EA5C28C2F7D18F5B18CE163F8CF3AC9649A59A", Hash(resampled.Channels[0]) + Hash(resampled.Channels[1]));
        Assert.Equal("BDB0FFADA3B7E1D7EE3611E1637A594E", Hash(resampled.ApplyLowpass(6000).Channels[1]));
    }

    [Fact]
    public void TruePeakAndLoudness_ReadTheSameAsBefore()
    {
        var audio = Signal(48000, 3.0, 2);
        Assert.Equal(-4610729544322632587L, BitConverter.DoubleToInt64Bits(TruePeakMeter.MeasureDbtp(audio)));
        Assert.Equal(-4603967348825031077L, BitConverter.DoubleToInt64Bits(LoudnessMeter.MeasureIntegratedLufs(audio)));
    }

    [Fact]
    public void Cancel_StopsTheParallelWorkWithOperationCanceled()
    {
        // The app's Cancel handling catches OperationCanceledException - the parallel paths must
        // not hand it over wrapped in an AggregateException.
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var audio = Signal(48000, 3.0, 2);
        var pcm = Signal(28604, 3.0, 2).ToPcm16(DitherModes.None);

        Assert.ThrowsAny<OperationCanceledException>(() => audio.Resample(28604, cancelled.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => audio.ApplyLowpass(6000, cancelled.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => audio.MeasureTruePeakDbtp(cancellationToken: cancelled.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => AdpcmXqCodec.Encode(pcm, 3, true, 8, null, cancelled.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => AdpcmXqCodec.Encode(pcm, 3, false, 8, null, cancelled.Token));

        // And cancelled part-way through, from another thread, while both channels are encoding.
        using var midway = new CancellationTokenSource();
        var longPcm = Signal(28604, 20.0, 2).ToPcm16(DitherModes.None);
        midway.CancelAfter(150);
        Assert.ThrowsAny<OperationCanceledException>(() => AdpcmXqCodec.Encode(longPcm, 8, true, 8, null, midway.Token));
    }
}
