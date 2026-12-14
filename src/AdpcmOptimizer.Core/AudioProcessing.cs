using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace AdpcmOptimizer;

public sealed class AudioBuffer
{
    public int SampleRate { get; }
    public float[][] Channels { get; }
    public int ChannelCount => Channels.Length;
    public int SampleCount => Channels.Length == 0 ? 0 : Channels[0].Length;

    public AudioBuffer(int sampleRate, float[][] channels)
    {
        SampleRate = sampleRate;
        Channels = channels;
    }

    public AudioBuffer ConvertChannels(int targetChannels)
    {
        if (targetChannels == ChannelCount)
            return this;

        if (targetChannels == 1)
        {
            var mono = new float[SampleCount];
            for (int i = 0; i < SampleCount; i++)
            {
                double sum = 0;
                for (int c = 0; c < ChannelCount; c++)
                    sum += Channels[c][i];
                mono[i] = (float)(sum / ChannelCount);
            }
            return new AudioBuffer(SampleRate, new float[][] { mono });
        }

        var left = new float[SampleCount];
        var right = new float[SampleCount];
        if (ChannelCount == 1)
        {
            Array.Copy(Channels[0], left, SampleCount);
            Array.Copy(Channels[0], right, SampleCount);
        }
        else
        {
            Array.Copy(Channels[0], left, SampleCount);
            Array.Copy(Channels[Math.Min(1, ChannelCount - 1)], right, SampleCount);
        }
        return new AudioBuffer(SampleRate, new float[][] { left, right });
    }

    public AudioBuffer Resample(int targetSampleRate, CancellationToken cancellationToken = default)
    {
        if (targetSampleRate == SampleRate)
            return this;

        var outCh = new float[ChannelCount][];
        for (int ch = 0; ch < ChannelCount; ch++)
            outCh[ch] = SincResampler.Resample(Channels[ch], SampleRate, targetSampleRate, cancellationToken);
        return new AudioBuffer(targetSampleRate, outCh);
    }

    public AudioBuffer PrependSilence(double seconds)
    {
        if (seconds <= 0.0)
            return this;

        int silenceSamples = (int)Math.Round(seconds * SampleRate);
        if (silenceSamples <= 0)
            return this;

        var outCh = new float[ChannelCount][];
        for (int ch = 0; ch < ChannelCount; ch++)
        {
            var dst = new float[silenceSamples + SampleCount];
            Array.Copy(Channels[ch], 0, dst, silenceSamples, SampleCount);
            outCh[ch] = dst;
        }
        return new AudioBuffer(SampleRate, outCh);
    }

    public AudioBuffer ApplyDcOffset(double manualOffset)
    {
        var outCh = new float[ChannelCount][];
        for (int ch = 0; ch < ChannelCount; ch++)
        {
            var src = Channels[ch];
            var dst = new float[src.Length];
            double mean = (src.Length > 0 ? src.Average(v => (double)v) : 0.0) + manualOffset;
            for (int i = 0; i < src.Length; i++)
                dst[i] = (float)(src[i] - mean);
            outCh[ch] = dst;
        }
        return new AudioBuffer(SampleRate, outCh);
    }

    public AudioBuffer ApplyLowpass(double cutoffHz, CancellationToken cancellationToken = default)
    {
        var outCh = new float[ChannelCount][];
        for (int ch = 0; ch < ChannelCount; ch++)
            outCh[ch] = FirLowpassFilter.Lowpass(Channels[ch], SampleRate, cutoffHz, cancellationToken: cancellationToken);
        return new AudioBuffer(SampleRate, outCh);
    }

    public AudioBuffer ApplyGainDb(double gainDb)
    {
        if (Math.Abs(gainDb) < 0.000001)
            return this;

        float gain = (float)Math.Pow(10.0, gainDb / 20.0);
        var outCh = new float[ChannelCount][];
        for (int ch = 0; ch < ChannelCount; ch++)
        {
            var src = Channels[ch];
            var dst = new float[src.Length];
            for (int i = 0; i < src.Length; i++)
                dst[i] = src[i] * gain;
            outCh[ch] = dst;
        }
        return new AudioBuffer(SampleRate, outCh);
    }

    public double MeasureTruePeakDbtp(int oversample = 4, CancellationToken cancellationToken = default)
    {
        double peak = 0.0;
        for (int ch = 0; ch < ChannelCount; ch++)
        {
            var x = Channels[ch];
            if (x.Length == 0)
                continue;

            peak = Math.Max(peak, TruePeakOversampler.PeakOf(x, oversample, cancellationToken));
        }

        return LinearToDb(peak);
    }

    public double MeasureIntegratedLufs(CancellationToken cancellationToken = default)
    {
        if (SampleCount == 0)
            return -70.0;

        var weighted = new float[ChannelCount][];
        for (int ch = 0; ch < ChannelCount; ch++)
        {
            var x = BiquadFilter.HighPass(Channels[ch], SampleRate, 38.13547087602444, 0.5003270373253953);
            x = BiquadFilter.HighShelf(x, SampleRate, 1681.974450955533, 4.0, 0.7071752369554196);
            weighted[ch] = x;
        }

        int blockSize = Math.Max(1, (int)Math.Round(SampleRate * 0.400));
        int hop = Math.Max(1, (int)Math.Round(SampleRate * 0.100));
        if (SampleCount < blockSize)
            return -70.0;

        var blocks = new List<double>();
        for (int start = 0; start + blockSize <= SampleCount; start += hop)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // ITU-R BS.1770: sum each channel's own mean-square power (weight 1.0 for
            // standard L/R), don't average across channels. The old code accumulated every
            // channel's squared samples into one pool and divided by the total sample count
            // across all channels -- for stereo that's an extra /2, a flat 10*log10(2) =
            // ~3.01dB under-measurement versus the standard (and versus reference tools like
            // Sound Forge), confirmed against a real file: -12.52 (ours) vs -9.39 (Sound
            // Forge) is a -3.13dB delta, matching the theoretical 3.01dB bug signature.
            double channelWeightedSum = 0.0;
            for (int ch = 0; ch < ChannelCount; ch++)
            {
                var x = weighted[ch];
                double sum = 0.0;
                for (int i = start; i < start + blockSize; i++)
                {
                    double s = x[i];
                    sum += s * s;
                }
                channelWeightedSum += sum / blockSize;
            }

            if (channelWeightedSum <= 0)
                continue;

            double lufs = -0.691 + 10.0 * Math.Log10(channelWeightedSum);
            if (lufs > -70.0)
                blocks.Add(lufs);
        }

        if (blocks.Count == 0)
            return -70.0;

        double ungatedLinearMean = LinearMeanFromLufs(blocks);
        double ungatedLufs = LufsFromLinearMean(ungatedLinearMean);
        double gate = ungatedLufs - 10.0;
        var gated = blocks.Where(v => v >= gate).ToList();
        if (gated.Count == 0)
            gated = blocks;

        return LufsFromLinearMean(LinearMeanFromLufs(gated));
    }

    public Pcm16Buffer ToPcm16(string ditherMode)
    {
        var outCh = new short[ChannelCount][];
        var rng = new Random(12345);

        for (int ch = 0; ch < ChannelCount; ch++)
        {
            var src = Channels[ch];
            var dst = new short[src.Length];
            double previousError = 0.0;

            for (int i = 0; i < src.Length; i++)
            {
                double x = Math.Clamp(src[i], -1.0, 0.999969482421875);
                double dither = ditherMode switch
                {
                    DitherModes.Rectangular => (rng.NextDouble() - 0.5) / 32768.0,
                    DitherModes.HighPassTpdf => ((rng.NextDouble() - rng.NextDouble()) / 32768.0) - previousError * 0.5,
                    DitherModes.None => 0.0,
                    _ => (rng.NextDouble() - rng.NextDouble()) / 32768.0,
                };
                x += dither;
                int q = (int)Math.Round(x * 32767.0);
                q = Math.Clamp(q, short.MinValue, short.MaxValue);
                double quantized = q / 32767.0;
                previousError = x - quantized;
                dst[i] = (short)q;
            }
            outCh[ch] = dst;
        }

        return new Pcm16Buffer(SampleRate, outCh);
    }

    public AudioBuffer TrimToShortest(AudioBuffer other)
    {
        int ch = Math.Min(ChannelCount, other.ChannelCount);
        int samples = Math.Min(SampleCount, other.SampleCount);
        var outCh = new float[ch][];
        for (int c = 0; c < ch; c++)
        {
            outCh[c] = new float[samples];
            Array.Copy(Channels[c], outCh[c], samples);
        }
        return new AudioBuffer(SampleRate, outCh);
    }

    internal static double LinearToDb(double value)
        => value <= 0 ? double.NegativeInfinity : 20.0 * Math.Log10(value);

    internal static double LinearMeanFromLufs(IEnumerable<double> lufsValues)
        => lufsValues.Select(v => Math.Pow(10.0, (v + 0.691) / 10.0)).Average();

    internal static double LufsFromLinearMean(double meanSquare)
        => -0.691 + 10.0 * Math.Log10(Math.Max(meanSquare, 1e-20));
}

public sealed class Pcm16Buffer
{
    public int SampleRate { get; }
    public short[][] Channels { get; }
    public int ChannelCount => Channels.Length;
    public int SampleCount => Channels.Length == 0 ? 0 : Channels[0].Length;

    public Pcm16Buffer(int sampleRate, short[][] channels)
    {
        SampleRate = sampleRate;
        Channels = channels;
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);

        using var bw = new BinaryWriter(File.Create(path), Encoding.ASCII);
        int dataBytes = SampleCount * ChannelCount * 2;
        int riffSize = 4 + (8 + 16) + (8 + dataBytes);

        bw.Write(Encoding.ASCII.GetBytes("RIFF"));
        bw.Write(riffSize);
        bw.Write(Encoding.ASCII.GetBytes("WAVE"));

        bw.Write(Encoding.ASCII.GetBytes("fmt "));
        bw.Write(16);
        bw.Write((short)1);
        bw.Write((short)ChannelCount);
        bw.Write(SampleRate);
        bw.Write(SampleRate * ChannelCount * 2);
        bw.Write((short)(ChannelCount * 2));
        bw.Write((short)16);

        bw.Write(Encoding.ASCII.GetBytes("data"));
        bw.Write(dataBytes);

        for (int i = 0; i < SampleCount; i++)
        {
            for (int ch = 0; ch < ChannelCount; ch++)
                bw.Write(Channels[ch][i]);
        }
    }
}

/// <summary>
/// What actually happened during <see cref="AudioPreprocessor.FinishFromBase(AudioBuffer, ProcessingOptions, out NormalizationResult)"/>'s
/// loudness normalization step -- the requested target isn't always reached, since the
/// true-peak ceiling is enforced as a hard limit and can force the gain lower than what the
/// LUFS target alone would ask for.
/// </summary>
public readonly record struct NormalizationResult(
    bool NormalizationEnabled,
    double TargetLufs,
    double SourceLufs,
    double AchievedLufs,
    double TruePeakCeilingDbtp,
    double AchievedTruePeakDbtp,
    bool LimitedByHardCeiling,
    bool PrioritizeLufsOverTruePeak);

public static class AudioPreprocessor
{
    /// <summary>
    /// Channel mix + sample-rate conversion + DC offset: the part of the chain that is
    /// identical for every candidate the optimizer evaluates, so callers can compute it
    /// once and reuse it via <see cref="FinishFromBase"/> instead of re-resampling per candidate.
    /// </summary>
    public static AudioBuffer PrepareBase(AudioBuffer input, ProcessingOptions settings, CancellationToken cancellationToken = default)
    {
        if (settings.BitDepth != 16)
            throw new NotSupportedException("This workflow exports 16-bit PCM before adpcm-xq.");

        AudioBuffer audio = input;
        audio = audio.ConvertChannels(settings.Stereo ? 2 : 1);
        audio = audio.Resample(settings.SampleRate, cancellationToken);

        if (settings.DcOffsetEnabled)
            audio = audio.ApplyDcOffset(settings.DcOffsetValue);

        return audio;
    }

    public static AudioBuffer FinishFromBase(AudioBuffer baseAudio, ProcessingOptions settings, CancellationToken cancellationToken = default)
        => FinishFromBase(baseAudio, settings, out _, cancellationToken);

    public static AudioBuffer FinishFromBase(AudioBuffer baseAudio, ProcessingOptions settings, out NormalizationResult normalization, CancellationToken cancellationToken = default)
    {
        AudioBuffer audio = baseAudio;

        if (settings.LowpassEnabled)
            audio = audio.ApplyLowpass(settings.LowpassCutoffHz, cancellationToken);

        // Always measured now (not just when NormalizeEnabled) so callers can report the
        // prepared audio's actual LUFS/dBTP even when normalization itself is off.
        double gainDb = 0.0;
        double sourceLufs = audio.MeasureIntegratedLufs(cancellationToken);
        if (settings.NormalizeEnabled)
            gainDb += settings.TargetLufs - sourceLufs;

        double currentTruePeak = audio.MeasureTruePeakDbtp(cancellationToken: cancellationToken);
        double projectedPeak = currentTruePeak + gainDb;

        // Normally the configured true-peak ceiling is the hard limit. PrioritizeLufsOverTruePeak
        // lets that configured value be exceeded to reach the LUFS target instead, but 0dBTP
        // (true digital full scale) is always enforced regardless -- 16-bit PCM has no headroom
        // above that at all, so exceeding it means real sample clipping, not just lost
        // mastering headroom. Math.Min also preserves the old behavior for the edge case of a
        // configured ceiling above 0dBTP in normal (non-priority) mode.
        double hardCeiling = settings.PrioritizeLufsOverTruePeak ? 0.0 : Math.Min(0.0, settings.TruePeakCeilingDbtp);
        bool limitedByHardCeiling = false;
        if (projectedPeak > hardCeiling)
        {
            gainDb += hardCeiling - projectedPeak;
            projectedPeak = hardCeiling;
            limitedByHardCeiling = true;
        }

        audio = audio.ApplyGainDb(gainDb);

        // ApplyGainDb is an exact linear scalar multiply, so the peak after gain is exactly
        // currentTruePeak + gainDb (= projectedPeak), and LUFS scales in lockstep with a pure
        // gain change too (shifts the K-weighted loudness measurement by exactly the applied
        // dB) -- no need to re-run either (expensive, oversampled) measurement a second time.
        double achievedLufs = sourceLufs + gainDb;

        normalization = new NormalizationResult(
            settings.NormalizeEnabled,
            settings.TargetLufs,
            sourceLufs,
            achievedLufs,
            settings.TruePeakCeilingDbtp,
            projectedPeak,
            limitedByHardCeiling,
            settings.PrioritizeLufsOverTruePeak);

        return audio;
    }

    public static AudioBuffer Prepare(AudioBuffer input, ProcessingOptions settings, CancellationToken cancellationToken = default)
        => FinishFromBase(PrepareBase(input, settings, cancellationToken), settings, cancellationToken);

    public static AudioBuffer Prepare(AudioBuffer input, ProcessingOptions settings, out NormalizationResult normalization, CancellationToken cancellationToken = default)
        => FinishFromBase(PrepareBase(input, settings, cancellationToken), settings, out normalization, cancellationToken);
}

/// <summary>
/// Plans and extracts a set of evenly-distributed excerpts covering a target percentage of
/// a file's duration, used to score Optimize &amp; Convert candidates against a representative
/// sample instead of encoding the entire file for every candidate. 100% coverage is treated
/// as "use the whole file" (no excerpting).
/// </summary>
public static class ExcerptPlanner
{
    private const int MaxSegments = 200;

    public readonly record struct Plan(int SegmentCount, double SegmentSeconds, double TotalSeconds, bool IsWholeFile);

    public static Plan Compute(double totalDurationSeconds, double coveragePercent, double requestedSegmentSeconds)
    {
        coveragePercent = Math.Clamp(coveragePercent, 0.0, 100.0);

        if (coveragePercent >= 100.0 || totalDurationSeconds <= 0.0)
            return new Plan(1, totalDurationSeconds, totalDurationSeconds, true);

        double segLen = Math.Clamp(requestedSegmentSeconds, 0.25, totalDurationSeconds);
        double targetTotal = totalDurationSeconds * (coveragePercent / 100.0);

        int segments = Math.Max(1, (int)Math.Round(targetTotal / segLen));
        int maxPossibleSegments = Math.Max(1, (int)(totalDurationSeconds / segLen));
        segments = Math.Clamp(segments, 1, Math.Min(maxPossibleSegments, MaxSegments));

        double actualTotal = segments * segLen;
        return new Plan(segments, segLen, actualTotal, false);
    }

    public static AudioBuffer Extract(AudioBuffer source, Plan plan)
    {
        if (plan.IsWholeFile || source.SampleCount == 0)
            return source;

        int segLenSamples = Math.Clamp((int)Math.Round(plan.SegmentSeconds * source.SampleRate), 1, source.SampleCount);
        int segmentCount = plan.SegmentCount;

        var starts = new int[segmentCount];
        int maxStart = Math.Max(0, source.SampleCount - segLenSamples);
        if (segmentCount == 1)
        {
            starts[0] = maxStart / 2;
        }
        else
        {
            for (int i = 0; i < segmentCount; i++)
                starts[i] = (int)Math.Round(i * (double)maxStart / (segmentCount - 1));
        }

        var outCh = new float[source.ChannelCount][];
        for (int ch = 0; ch < source.ChannelCount; ch++)
            outCh[ch] = new float[segmentCount * segLenSamples];

        for (int s = 0; s < segmentCount; s++)
        {
            int start = starts[s];
            int len = Math.Min(segLenSamples, source.SampleCount - start);
            for (int ch = 0; ch < source.ChannelCount; ch++)
                Array.Copy(source.Channels[ch], start, outCh[ch], s * segLenSamples, len);
        }

        return new AudioBuffer(source.SampleRate, outCh);
    }
}

public static class SignalMetrics
{
    public static SignalMetricsResult Compare(AudioBuffer original, AudioBuffer decoded)
    {
        int channels = Math.Min(original.ChannelCount, decoded.ChannelCount);
        int samples = Math.Min(original.SampleCount, decoded.SampleCount);
        if (channels == 0 || samples == 0)
            return new SignalMetricsResult
            {
                SnrDb = double.NegativeInfinity,
                PsnrDb = double.NegativeInfinity,
                Rmse = double.PositiveInfinity,
                PeakErrorDb = double.PositiveInfinity,
                Correlation = 0.0,
            };

        double signalPower = 0.0;
        double errorPower = 0.0;
        double peakError = 0.0;
        double cross = 0.0;
        long n = 0;

        for (int ch = 0; ch < channels; ch++)
        {
            var o = original.Channels[ch];
            var d = decoded.Channels[ch];
            for (int i = 0; i < samples; i++)
            {
                double diff = o[i] - d[i];
                signalPower += o[i] * o[i];
                errorPower += diff * diff;
                peakError = Math.Max(peakError, Math.Abs(diff));
                cross += o[i] * d[i];
                n++;
            }
        }

        double mse = errorPower / Math.Max(1, n);
        double rmse = Math.Sqrt(mse);
        double snr = 10.0 * Math.Log10(signalPower / Math.Max(errorPower, 1e-20));
        double psnr = 10.0 * Math.Log10(1.0 / Math.Max(mse, 1e-20));
        double peakErrorDb = peakError <= 0 ? double.NegativeInfinity : 20.0 * Math.Log10(peakError);
        double corr = cross / Math.Sqrt(Math.Max(signalPower, 1e-20) * Math.Max(errorPower + signalPower, 1e-20));

        return new SignalMetricsResult
        {
            SnrDb = snr,
            PsnrDb = psnr,
            Rmse = rmse,
            PeakErrorDb = peakErrorDb,
            Correlation = Math.Clamp(corr, -1.0, 1.0),
        };
    }
}

public sealed class SignalMetricsResult
{
    public double SnrDb { get; set; }
    public double PsnrDb { get; set; }
    public double Rmse { get; set; }
    public double PeakErrorDb { get; set; }
    public double Correlation { get; set; }
}

public static class WavFile
{
    private const short WaveFormatExtensible = unchecked((short)0xFFFE);

    /// <summary>
    /// Reads just enough of the header to compute duration, without decoding any samples --
    /// used for live UI previews (e.g. excerpt-length indicators) where decoding the whole
    /// file would be wasteful.
    /// </summary>
    public static double? TryReadDurationSeconds(string path)
    {
        try
        {
            using var br = new BinaryReader(File.OpenRead(path), Encoding.ASCII);
            if (ReadFourCC(br) != "RIFF")
                return null;
            _ = br.ReadInt32();
            if (ReadFourCC(br) != "WAVE")
                return null;

            int sampleRate = 0, blockAlign = 0;
            long dataBytes = 0;

            while (br.BaseStream.Position < br.BaseStream.Length)
            {
                string chunkId = ReadFourCC(br);
                int chunkSize = br.ReadInt32();
                long next = br.BaseStream.Position + chunkSize;

                if (chunkId == "fmt ")
                {
                    _ = br.ReadInt16();
                    _ = br.ReadInt16();
                    sampleRate = br.ReadInt32();
                    _ = br.ReadInt32();
                    blockAlign = br.ReadInt16();
                }
                else if (chunkId == "data")
                {
                    dataBytes = chunkSize;
                }

                if (next > br.BaseStream.Length)
                    break;
                br.BaseStream.Position = next + (chunkSize & 1);
            }

            if (sampleRate <= 0 || blockAlign <= 0 || dataBytes <= 0)
                return null;

            return (double)(dataBytes / blockAlign) / sampleRate;
        }
        catch
        {
            return null;
        }
    }

    public static AudioBuffer Load(string path, CancellationToken cancellationToken = default)
    {
        using var br = new BinaryReader(File.OpenRead(path), Encoding.ASCII);
        if (ReadFourCC(br) != "RIFF")
            throw new InvalidDataException("Not a RIFF file.");

        _ = br.ReadInt32();
        if (ReadFourCC(br) != "WAVE")
            throw new InvalidDataException("Not a WAVE file.");

        short audioFormat = 0;
        short channels = 0;
        int sampleRate = 0;
        short bitsPerSample = 0;
        byte[]? data = null;

        while (br.BaseStream.Position < br.BaseStream.Length)
        {
            string chunkId = ReadFourCC(br);
            int chunkSize = br.ReadInt32();
            long next = br.BaseStream.Position + chunkSize;

            if (chunkId == "fmt ")
            {
                audioFormat = br.ReadInt16();
                channels = br.ReadInt16();
                sampleRate = br.ReadInt32();
                _ = br.ReadInt32();
                _ = br.ReadInt16();
                bitsPerSample = br.ReadInt16();

                // WAVE_FORMAT_EXTENSIBLE (many DAWs/exporters use this for 24-bit and
                // multichannel WAV): the real format hides in a sub-format GUID after the
                // standard 16 bytes. Its first 4 bytes are the same PCM(1)/IEEE-float(3) tag
                // used by the plain format, so resolve it and carry on as usual.
                if (audioFormat == WaveFormatExtensible && chunkSize >= 40)
                {
                    _ = br.ReadInt16(); // cbSize
                    _ = br.ReadInt16(); // validBitsPerSample
                    _ = br.ReadInt32(); // channelMask
                    audioFormat = (short)br.ReadInt32(); // SubFormat GUID Data1
                }
            }
            else if (chunkId == "data")
            {
                data = br.ReadBytes(chunkSize);
            }

            br.BaseStream.Position = next + (chunkSize & 1);
        }

        if (data is null)
            throw new InvalidDataException("No data chunk found.");

        if (channels <= 0 || sampleRate <= 0)
            throw new InvalidDataException("Invalid WAV file.");

        if (audioFormat != 1 && audioFormat != 3)
            throw new NotSupportedException($"Only PCM (1) and IEEE float (3) WAV are supported. Found {audioFormat}.");

        int bytesPerSample = bitsPerSample / 8;
        if (bytesPerSample <= 0)
            throw new NotSupportedException($"Unsupported bit depth {bitsPerSample}.");

        int frames = data.Length / (bytesPerSample * channels);
        var chData = new float[channels][];
        for (int ch = 0; ch < channels; ch++)
            chData[ch] = new float[frames];

        using var ms = new MemoryStream(data);
        using var rdr = new BinaryReader(ms);
        for (int i = 0; i < frames; i++)
        {
            if ((i & 65535) == 0)
                cancellationToken.ThrowIfCancellationRequested();

            for (int ch = 0; ch < channels; ch++)
            {
                float sample = (audioFormat, bitsPerSample) switch
                {
                    (1, 8) => (rdr.ReadByte() - 128) / 128f,
                    (1, 16) => rdr.ReadInt16() / 32768f,
                    (1, 24) => ReadInt24(rdr) / 8388608f,
                    (1, 32) => rdr.ReadInt32() / 2147483648f,
                    (3, 32) => rdr.ReadSingle(),
                    (3, 64) => (float)rdr.ReadDouble(),
                    _ => throw new NotSupportedException($"Unsupported WAV format fmt={audioFormat} bits={bitsPerSample}")
                };
                chData[ch][i] = sample;
            }
        }

        return new AudioBuffer(sampleRate, chData);
    }

    private static string ReadFourCC(BinaryReader br) => Encoding.ASCII.GetString(br.ReadBytes(4));

    private static int ReadInt24(BinaryReader br)
    {
        int b0 = br.ReadByte();
        int b1 = br.ReadByte();
        int b2 = br.ReadByte();
        int v = b0 | (b1 << 8) | (b2 << 16);
        if ((v & 0x800000) != 0)
            v |= unchecked((int)0xFF000000);
        return v;
    }
}

public static class BiquadFilter
{
    public static float[] Lowpass(float[] input, int sampleRate, double cutoffHz, double q)
    {
        var (b0, b1, b2, a1, a2) = DesignLowpass(sampleRate, cutoffHz, q);
        return Process(input, b0, b1, b2, a1, a2);
    }

    public static float[] HighPass(float[] input, int sampleRate, double cutoffHz, double q)
    {
        var (b0, b1, b2, a1, a2) = DesignHighPass(sampleRate, cutoffHz, q);
        return Process(input, b0, b1, b2, a1, a2);
    }

    public static float[] HighShelf(float[] input, int sampleRate, double cutoffHz, double gainDb, double q)
    {
        var (b0, b1, b2, a1, a2) = DesignHighShelf(sampleRate, cutoffHz, gainDb, q);
        return Process(input, b0, b1, b2, a1, a2);
    }

    private static float[] Process(float[] input, double b0, double b1, double b2, double a1, double a2)
    {
        var output = new float[input.Length];
        double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
        for (int i = 0; i < input.Length; i++)
        {
            double x0 = input[i];
            double y0 = b0 * x0 + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
            output[i] = (float)y0;
            x2 = x1;
            x1 = x0;
            y2 = y1;
            y1 = y0;
        }
        return output;
    }

    private static (double b0, double b1, double b2, double a1, double a2) DesignLowpass(int sr, double f0, double q)
    {
        double w0 = 2 * Math.PI * f0 / sr;
        double cos = Math.Cos(w0);
        double sin = Math.Sin(w0);
        double alpha = sin / (2 * q);
        double b0 = (1 - cos) / 2;
        double b1 = 1 - cos;
        double b2 = (1 - cos) / 2;
        double a0 = 1 + alpha;
        double a1 = -2 * cos;
        double a2 = 1 - alpha;
        return (b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
    }

    private static (double b0, double b1, double b2, double a1, double a2) DesignHighPass(int sr, double f0, double q)
    {
        double w0 = 2 * Math.PI * f0 / sr;
        double cos = Math.Cos(w0);
        double sin = Math.Sin(w0);
        double alpha = sin / (2 * q);
        double b0 = (1 + cos) / 2;
        double b1 = -(1 + cos);
        double b2 = (1 + cos) / 2;
        double a0 = 1 + alpha;
        double a1 = -2 * cos;
        double a2 = 1 - alpha;
        return (b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
    }

    private static (double b0, double b1, double b2, double a1, double a2) DesignHighShelf(int sr, double f0, double gainDb, double q)
    {
        double A = Math.Pow(10, gainDb / 40.0);
        double w0 = 2 * Math.PI * f0 / sr;
        double cos = Math.Cos(w0);
        double sin = Math.Sin(w0);
        double alpha = sin / 2.0 * Math.Sqrt((A + 1 / A) * (1 / q - 1) + 2);
        double beta = 2 * Math.Sqrt(A) * alpha;

        double b0 = A * ((A + 1) + (A - 1) * cos + beta);
        double b1 = -2 * A * ((A - 1) + (A + 1) * cos);
        double b2 = A * ((A + 1) + (A - 1) * cos - beta);
        double a0 = (A + 1) - (A - 1) * cos + beta;
        double a1 = 2 * ((A - 1) - (A + 1) * cos);
        double a2 = (A + 1) - (A - 1) * cos - beta;
        return (b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
    }
}

public static class FirLowpassFilter
{
    private const int DefaultTaps = 63;
    private static readonly object CacheLock = new();
    private static readonly Dictionary<string, float[]> CoefficientCache = new(StringComparer.Ordinal);

    public static float[] Lowpass(float[] input, int sampleRate, double cutoffHz, int taps = DefaultTaps, CancellationToken cancellationToken = default)
    {
        if (input.Length == 0)
            return Array.Empty<float>();

        if (sampleRate <= 1)
            return (float[])input.Clone();

        double nyquist = sampleRate * 0.5;
        // 0.99, not 0.495: this clamp means "stay just under Nyquist" (matches the sibling
        // nyquistSafe = sampleRate * 0.495 pattern in OptimizerEngine.BuildLowpassSet, which is
        // the same value expressed as a fraction of sampleRate instead of nyquist). Using
        // nyquist * 0.495 here was an accidental extra halving -- it silently capped the cutoff
        // at ~49.5% of Nyquist instead of ~99%, which for a 28604Hz Amiga target (Nyquist
        // 14302Hz) clamped everything above ~7079Hz down to that single value. Confirmed on a
        // real file: three configured cutoffs (7900/9900/11900Hz) all produced byte-identical
        // filtered output and identical downstream SNR/LUFS, since all three collapsed to the
        // same ~7079Hz filter -- the lowpass search dimension had been silently inert.
        double safeCutoff = Math.Clamp(cutoffHz, 1.0, nyquist * 0.99);
        int safeTaps = Math.Max(15, taps);
        if ((safeTaps & 1) == 0)
            safeTaps++;

        float[] coefficients = GetCoefficients(sampleRate, safeCutoff, safeTaps);

        var output = new float[input.Length];
        int half = safeTaps / 2;

        // Each output sample depends only on the input, so ranges of them are filtered on all
        // cores with the same arithmetic - the output is bit-identical to one pass.
        ParallelRanges.For(input.Length, 1 << 16, cancellationToken, (_, from, to) =>
        {
            for (int n = from; n < to; n++)
            {
                double acc = 0.0;
                int start = n - half;
                for (int k = 0; k < safeTaps; k++)
                {
                    int idx = start + k;
                    if ((uint)idx < (uint)input.Length)
                        acc += input[idx] * coefficients[k];
                }
                output[n] = (float)acc;
            }
        });

        return output;
    }

    private static float[] GetCoefficients(int sampleRate, double cutoffHz, int taps)
    {
        string cacheKey = sampleRate.ToString(CultureInfo.InvariantCulture)
            + ":" + cutoffHz.ToString("F3", CultureInfo.InvariantCulture)
            + ":" + taps.ToString(CultureInfo.InvariantCulture);

        lock (CacheLock)
        {
            if (CoefficientCache.TryGetValue(cacheKey, out float[]? cached))
                return cached;
        }

        double[] coeffs = new double[taps];
        double normalizedCutoff = cutoffHz / sampleRate;
        int mid = taps / 2;
        double denominator = taps - 1.0;
        double sum = 0.0;

        for (int n = 0; n < taps; n++)
        {
            double m = n - mid;
            double sinc = Math.Abs(m) < 1e-12
                ? 2.0 * normalizedCutoff
                : Math.Sin(2.0 * Math.PI * normalizedCutoff * m) / (Math.PI * m);

            double window = 0.42
                - 0.5 * Math.Cos(2.0 * Math.PI * n / denominator)
                + 0.08 * Math.Cos(4.0 * Math.PI * n / denominator);

            double value = sinc * window;
            coeffs[n] = value;
            sum += value;
        }

        if (Math.Abs(sum) < 1e-20)
            sum = 1.0;

        var normalized = new float[taps];
        for (int i = 0; i < taps; i++)
            normalized[i] = (float)(coeffs[i] / sum);

        lock (CacheLock)
        {
            CoefficientCache[cacheKey] = normalized;
        }

        return normalized;
    }
}

/// <summary>
/// Arbitrary-ratio sample-rate conversion using a Kaiser-windowed sinc kernel — the same
/// family of algorithm SoX's "rate" effect and libsamplerate's sinc converters use. Unlike
/// linear interpolation, the anti-aliasing lowpass is baked directly into the resampling
/// kernel (cutoff pinned to the lower of the source/target Nyquist frequencies), so it is
/// safe to use on its own without a separate pre-filter.
/// </summary>
public static class SincResampler
{
    // Fixed fractional-delay resolution for the polyphase kernel table. Every output sample's
    // exact fractional offset gets linearly interpolated between its two nearest precomputed
    // phases, which avoids evaluating Sin/Bessel per output sample (the actual cost driver)
    // while keeping interpolation error far below the filter's own stopband floor.
    private const int PhaseCount = 2048;
    private const double StopbandAttenuationDb = 110.0;
    private const double TransitionBandFraction = 0.10;
    private const int MinHalfTaps = 8;
    private const int MaxHalfTaps = 800;

    public static float[] Resample(float[] input, int sourceRate, int targetRate, CancellationToken cancellationToken = default)
    {
        if (sourceRate == targetRate)
            return (float[])input.Clone();
        if (input.Length == 0)
            return Array.Empty<float>();

        double nyquist = Math.Min(sourceRate, targetRate) * 0.5;
        double transitionWidth = Math.Max(nyquist * TransitionBandFraction, 1.0);
        double passbandEdge = Math.Max(nyquist - transitionWidth, nyquist * 0.5);
        double cutoffHz = passbandEdge + transitionWidth * 0.5;
        double fcNorm = cutoffHz / sourceRate;

        double beta = WindowedSincMath.KaiserBeta(StopbandAttenuationDb);
        double deltaOmega = 2.0 * Math.PI * (transitionWidth / sourceRate);
        int halfTaps = (int)Math.Ceiling((StopbandAttenuationDb - 8.0) / (2.285 * deltaOmega));
        halfTaps = Math.Clamp(halfTaps, MinHalfTaps, MaxHalfTaps);
        int taps = halfTaps * 2 + 1;

        float[][] phaseTable = GetPhaseTable(sourceRate, targetRate, halfTaps, fcNorm, beta, cancellationToken);

        double srcPerOut = sourceRate / (double)targetRate;
        int outCount = Math.Max(1, (int)Math.Round(input.Length * (targetRate / (double)sourceRate)));
        var output = new float[outCount];

        // Every output sample is computed on its own from the input, so ranges of them run on
        // all cores with unchanged arithmetic: the output is bit-identical to one pass, and 5x
        // faster on an i7-7700 (30 s of 48 kHz stereo to 28604 Hz: 2.3 s -> 0.46 s).
        ParallelRanges.For(outCount, 1 << 14, cancellationToken, (_, from, to) =>
            ResampleRange(input, output, from, to, srcPerOut, phaseTable, halfTaps, taps));

        return output;
    }

    private static readonly object PhaseCacheLock = new();
    private static readonly Dictionary<(int, int), float[][]> PhaseCache = new();

    // The table depends only on the two rates, and every channel (and every run) at the same
    // rates uses it - built once instead of once per channel.
    private static float[][] GetPhaseTable(int sourceRate, int targetRate, int halfTaps, double fcNorm, double beta, CancellationToken cancellationToken)
    {
        lock (PhaseCacheLock)
        {
            if (PhaseCache.TryGetValue((sourceRate, targetRate), out var cached))
                return cached;
        }

        var table = BuildPhaseTable(halfTaps, fcNorm, beta, cancellationToken);
        lock (PhaseCacheLock)
        {
            if (PhaseCache.Count >= 8)
                PhaseCache.Clear(); // a few MB each; a handful of rate pairs is all a session uses
            PhaseCache[(sourceRate, targetRate)] = table;
        }
        return table;
    }

    private static void ResampleRange(float[] input, float[] output, int from, int to, double srcPerOut, float[][] phaseTable, int halfTaps, int taps)
    {
        for (int n = from; n < to; n++)
        {
            double srcPos = n * srcPerOut;
            int baseIdx = (int)Math.Floor(srcPos);
            double frac = srcPos - baseIdx;

            double phasePos = frac * PhaseCount;
            int phaseIdx = (int)phasePos;
            double phaseFrac = phasePos - phaseIdx;
            float[] k0 = phaseTable[phaseIdx];
            float[] k1 = phaseTable[Math.Min(phaseIdx + 1, PhaseCount - 1)];

            int start = baseIdx - halfTaps;
            int tStart = start < 0 ? -start : 0;
            int end = start + taps - 1;
            int tEnd = end >= input.Length ? taps - (end - input.Length + 1) : taps;

            double acc = 0.0;
            for (int t = tStart; t < tEnd; t++)
            {
                double coeff = k0[t] + (k1[t] - k0[t]) * phaseFrac;
                acc += input[start + t] * coeff;
            }
            output[n] = (float)acc;
        }
    }

    private static float[][] BuildPhaseTable(int halfTaps, double fcNorm, double beta, CancellationToken cancellationToken)
    {
        int taps = halfTaps * 2 + 1;
        double windowHalfWidth = halfTaps + 1.0;
        var table = new float[PhaseCount][];

        // Each phase is computed on its own; built on all cores.
        ParallelRanges.For(PhaseCount, 64, cancellationToken, (_, from, to) =>
        {
            for (int p = from; p < to; p++)
                table[p] = BuildPhase(p, taps, halfTaps, windowHalfWidth, fcNorm, beta);
        });

        return table;
    }

    private static float[] BuildPhase(int p, int taps, int halfTaps, double windowHalfWidth, double fcNorm, double beta)
    {
        double frac = p / (double)PhaseCount;
        var kernel = new double[taps];
        double sum = 0.0;

        for (int t = 0; t < taps; t++)
        {
            double d = frac - (t - halfTaps);
            double s = WindowedSincMath.Sinc(2.0 * fcNorm * d) * 2.0 * fcNorm;
            double w = WindowedSincMath.KaiserWindow(d / windowHalfWidth, beta);
            double v = s * w;
            kernel[t] = v;
            sum += v;
        }

        if (Math.Abs(sum) < 1e-12)
            sum = 1.0;

        var normalized = new float[taps];
        for (int t = 0; t < taps; t++)
            normalized[t] = (float)(kernel[t] / sum);
        return normalized;
    }
}

/// <summary>
/// Runs a loop over [0, count) in ranges of <c>chunk</c> on all cores. For work whose result
/// does not depend on the order ranges finish in (each range writes its own outputs), so it
/// is bit-identical to one sequential pass. Cancellation is checked before every range and
/// surfaces as an <see cref="OperationCanceledException"/>, as the sequential loops did.
/// </summary>
internal static class ParallelRanges
{
    public static int Count(int count, int chunk) => (count + chunk - 1) / chunk;

    public static void For(int count, int chunk, CancellationToken cancellationToken, Action<int, int, int> body)
    {
        cancellationToken.ThrowIfCancellationRequested();
        int ranges = Count(count, chunk);
        if (ranges <= 1)
        {
            if (count > 0)
                body(0, 0, count);
            return;
        }

        Parallel.For(0, ranges, (r, state) =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                state.Stop();
                return;
            }
            body(r, r * chunk, Math.Min(count, (r + 1) * chunk));
        });
        cancellationToken.ThrowIfCancellationRequested();
    }
}

/// <summary>
/// Kaiser-window / sinc math shared by <see cref="SincResampler"/> and
/// <see cref="TruePeakOversampler"/> — each builds a windowed-sinc FIR kernel for a
/// different purpose (arbitrary-ratio resampling vs. fixed 4x intersample-peak reconstruction).
/// </summary>
internal static class WindowedSincMath
{
    public static double Sinc(double x)
        => Math.Abs(x) < 1e-9 ? 1.0 : Math.Sin(Math.PI * x) / (Math.PI * x);

    public static double KaiserWindow(double x, double beta)
    {
        if (x <= -1.0 || x >= 1.0)
            return 0.0;
        double arg = beta * Math.Sqrt(Math.Max(0.0, 1.0 - x * x));
        return BesselI0(arg) / BesselI0(beta);
    }

    public static double BesselI0(double x)
    {
        double sum = 1.0;
        double term = 1.0;
        double xh = x * 0.5;
        for (int k = 1; k < 64; k++)
        {
            term *= xh / k;
            double add = term * term;
            sum += add;
            if (add < sum * 1e-15)
                break;
        }
        return sum;
    }

    // Kaiser's empirical formula for the window shape parameter beta from the desired
    // stopband attenuation (Oppenheim & Schafer, "Discrete-Time Signal Processing").
    public static double KaiserBeta(double stopbandAttenuationDb)
    {
        double a = stopbandAttenuationDb;
        if (a > 50.0)
            return 0.1102 * (a - 8.7);
        if (a >= 21.0)
            return 0.5842 * Math.Pow(a - 21.0, 0.4) + 0.07886 * (a - 21.0);
        return 0.0;
    }
}

/// <summary>
/// Estimates the true (intersample) peak by reconstructing the band-limited waveform at N
/// times the sample rate, instead of taking a plain per-sample max — which misses the
/// overshoot that occurs between samples for near-full-scale, high-frequency, or
/// clipped/limited material (the classic "meters read 0 dBFS but the DAC output overs"
/// scenario true-peak metering exists to catch).
///
/// This is deliberately NOT <see cref="SincResampler"/>: that filter's cutoff sits ~10%
/// below Nyquist (an anti-aliasing margin appropriate when actually changing sample rate),
/// which would wrongly attenuate genuine near-Nyquist peaks. True-peak reconstruction needs
/// the passband to extend all the way to Nyquist. Tap count is deliberately modest (fixed,
/// not derived from a stopband-attenuation target like SincResampler's) because this runs
/// on every candidate the optimizer evaluates -- 32 taps/phase recovers the large majority
/// of real-world intersample overshoot at a small fraction of SincResampler's cost.
/// </summary>
internal static class TruePeakOversampler
{
    private const int HalfTaps = 32;
    private const double Beta = 10.0;
    private const double CutoffFractionOfNyquist = 0.999;

    private static readonly object CacheLock = new();
    private static readonly Dictionary<int, double[][]> KernelCache = new();

    public static double PeakOf(float[] x, int oversampleFactor, CancellationToken cancellationToken = default)
    {
        if (x.Length == 0)
            return 0.0;

        if (oversampleFactor <= 1)
        {
            double p0 = 0.0;
            foreach (var v in x)
                p0 = Math.Max(p0, Math.Abs(v));
            return p0;
        }

        double[][] kernels = GetKernels(oversampleFactor);

        // The file is cut into chunks measured on all cores; the peak is the largest chunk peak.
        // Every interpolated value is computed exactly as one pass over the whole file would (same
        // taps, same summation order), and a maximum does not depend on the order it is taken
        // in, so the reading is bit-for-bit what the single-threaded meter gave - 7.3 s -> 0.5 s
        // on a 3-minute 48 kHz stereo file (i7-7700).
        var peaks = new double[ParallelRanges.Count(x.Length, PeakChunk)];
        ParallelRanges.For(x.Length, PeakChunk, cancellationToken,
            (c, from, to) => peaks[c] = PeakOfRange(x, kernels, oversampleFactor, from, to));

        double peak = 0.0;
        foreach (double p in peaks)
            peak = Math.Max(peak, p);
        return peak;
    }

    private const int PeakChunk = 1 << 16;

    private static double PeakOfRange(float[] x, double[][] kernels, int oversampleFactor, int from, int to)
    {
        int taps = HalfTaps * 2 + 1;
        double peak = 0.0;

        for (int i = from; i < to; i++)
        {
            peak = Math.Max(peak, Math.Abs(x[i]));

            int start = i - HalfTaps;
            int tStart = start < 0 ? -start : 0;
            int end = start + taps - 1;
            int tEnd = end >= x.Length ? taps - (end - x.Length + 1) : taps;

            if (oversampleFactor == 4)
            {
                // The meter's own setting: the three in-between phases in one pass over the input,
                // each still summed tap by tap in the same order (2.4x faster on one core).
                double[] k1 = kernels[1], k2 = kernels[2], k3 = kernels[3];
                double a1 = 0.0, a2 = 0.0, a3 = 0.0;
                for (int t = tStart; t < tEnd; t++)
                {
                    double v = x[start + t];
                    a1 += v * k1[t];
                    a2 += v * k2[t];
                    a3 += v * k3[t];
                }
                peak = Math.Max(peak, Math.Abs(a1));
                peak = Math.Max(peak, Math.Abs(a2));
                peak = Math.Max(peak, Math.Abs(a3));
                continue;
            }

            for (int p = 1; p < oversampleFactor; p++)
            {
                double[] kernel = kernels[p];
                double acc = 0.0;
                for (int t = tStart; t < tEnd; t++)
                    acc += x[start + t] * kernel[t];
                peak = Math.Max(peak, Math.Abs(acc));
            }
        }

        return peak;
    }

    private static double[][] GetKernels(int oversampleFactor)
    {
        lock (CacheLock)
        {
            if (KernelCache.TryGetValue(oversampleFactor, out double[][]? cached))
                return cached;
        }

        // fcNorm is the reconstruction filter's cutoff as a fraction of the ORIGINAL sample
        // rate (taps index the original, non-oversampled array via x[start+t], and `d` below
        // is computed in original-sample-period units) -- it must stay pinned near Nyquist
        // (~0.5) regardless of oversampleFactor. Dividing it by oversampleFactor (the previous
        // code) shrinks the filter's passband as oversampling increases, which is why higher
        // oversample factors were producing WORSE readings, not better: confirmed on a real
        // file where oversample=4 (the app's default) read +0.57dBTP against two independent
        // reference tools (Sound Forge, Orban) both reading ~-0.2dBTP, and oversample=16/32
        // collapsed all the way back down to the plain (non-oversampled) sample peak because
        // the erroneously narrow filter passed through almost none of the real signal content.
        int taps = HalfTaps * 2 + 1;
        double fcNorm = 0.5 * CutoffFractionOfNyquist;
        var kernels = new double[oversampleFactor][];

        for (int p = 0; p < oversampleFactor; p++)
        {
            double frac = p / (double)oversampleFactor;
            var kernel = new double[taps];
            double sum = 0.0;

            for (int t = 0; t < taps; t++)
            {
                double d = frac - (t - HalfTaps);
                double s = WindowedSincMath.Sinc(2.0 * fcNorm * d) * 2.0 * fcNorm;
                double w = WindowedSincMath.KaiserWindow(d / (HalfTaps + 1.0), Beta);
                kernel[t] = s * w;
                sum += kernel[t];
            }

            if (Math.Abs(sum) < 1e-12)
                sum = 1.0;
            for (int t = 0; t < taps; t++)
                kernel[t] /= sum;
            kernels[p] = kernel;
        }

        lock (CacheLock)
        {
            KernelCache[oversampleFactor] = kernels;
        }

        return kernels;
    }
}

public static class LoudnessMeter
{
    public static double MeasureIntegratedLufs(AudioBuffer audio, CancellationToken cancellationToken = default) => audio.MeasureIntegratedLufs(cancellationToken);
}

public static class TruePeakMeter
{
    public static double MeasureDbtp(AudioBuffer audio, int oversample = 4, CancellationToken cancellationToken = default) => audio.MeasureTruePeakDbtp(oversample, cancellationToken);
}
