using System.Text.Json;

namespace AdpcmOptimizer.Tests;

/// <summary>The engine moved into AdpcmOptimizer.Core unchanged; these check it still does what it did.</summary>
public class EngineTests
{
    private static AudioBuffer Tone(int sampleRate, double seconds, int channels)
    {
        int n = (int)(sampleRate * seconds);
        var data = new float[channels][];
        for (int ch = 0; ch < channels; ch++)
        {
            data[ch] = new float[n];
            for (int i = 0; i < n; i++)
                data[ch][i] = (float)(0.5 * Math.Sin(2 * Math.PI * (440 + 110 * ch) * i / sampleRate));
        }
        return new AudioBuffer(sampleRate, data);
    }

    [Fact]
    public void EncodeDecode_RoundTripKeepsLengthAndSoundsLikeTheInput()
    {
        var tone = Tone(28604, 1.0, 2);
        var pcm = tone.ToPcm16(DitherModes.None);

        byte[] encoded = AdpcmXqCodec.Encode(pcm, 10, false, 8, null, default);
        var decoded = AdpcmXqCodec.Decode(encoded);

        Assert.Equal(tone.SampleRate, decoded.SampleRate);
        Assert.Equal(tone.ChannelCount, decoded.ChannelCount);
        Assert.Equal(tone.SampleCount, decoded.SampleCount);
        Assert.True(SignalMetrics.Compare(tone, decoded).SnrDb > 25, "a pure tone should survive 4-bit ADPCM with well over 25 dB SNR");
    }

    [Fact]
    public void PrependSilence_AddsZerosAndKeepsTheSignal()
    {
        var tone = Tone(1000, 0.01, 2);
        var padded = tone.PrependSilence(0.5);

        Assert.Equal(510, padded.SampleCount);
        Assert.All(padded.Channels, ch => Assert.All(ch.Take(500), s => Assert.Equal(0f, s)));
        Assert.Equal(tone.Channels[1][9], padded.Channels[1][509]);
    }

    [Fact]
    public void SettingsSavedBeforeTheUpdateCheckExisted_LoadAsNotAskedYet()
    {
        const string old = """{ "InputPath": "a.wav", "Processing": { "SampleRate": 28604 }, "Adpcm": { "LookaheadLevel": 3 } }""";
        var loaded = JsonSerializer.Deserialize<AppSettings>(old, AppJson.Default)!;

        Assert.Null(loaded.CheckForUpdates); // asked at the next start, as on a first start
        Assert.Equal(28604, loaded.Processing.SampleRate);
        Assert.Equal(3, loaded.Adpcm.LookaheadLevel);
    }

    [Fact]
    public void UpdateCheck_DescribesVersionsAsTheReleasesNameThem()
    {
        Assert.Equal("v2.0", App.UpdateCheck.Describe(new Version(2, 0, 0, 0)));
        Assert.Equal("v2.1.3", App.UpdateCheck.Describe(new Version(2, 1, 3, 0)));
        Assert.True(App.UpdateCheck.Current >= new Version(2, 0));
    }
}
