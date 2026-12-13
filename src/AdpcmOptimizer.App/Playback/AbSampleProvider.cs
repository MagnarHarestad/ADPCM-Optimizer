using System;
using System.Collections.Generic;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace AdpcmOptimizer.App.Playback;

/// <summary>
/// Feeds a single NAudio output stream from one of two pre-decoded, length- and
/// rate-matched buffers ("A" = original, "B" = decoded ADPCM), switching which one is
/// audible by simply changing which array is read from at the current shared frame
/// position. Because both signals advance from the exact same position counter, a switch
/// can never introduce drift or a time jump the way two independently-clocked players can.
/// </summary>
internal sealed class AbSampleProvider : ISampleProvider
{
    private readonly float[] _interleavedA;
    private readonly float[] _interleavedB;
    private readonly int _channels;

    // Deliberately unsynchronized: Read() (the sole writer) runs on NAudio's dedicated audio
    // callback thread and must never block; GetSpectrumWindows() (a reader, on the UI timer)
    // used to share a lock with it, which meant a UI-thread pause while holding that lock --
    // from a GC pause, OS scheduling, anything -- stalled audio playback until it let go. A
    // volatile int is atomic on its own (no torn reads), and a spectrum reader seeing a
    // position that's a tick stale is imperceptible, so there is nothing here actually worth
    // blocking the audio thread over.
    private volatile int _frame;

    public readonly float[] MonoA;
    public readonly float[] MonoB;

    public volatile bool ActiveIsA = true;
    public WaveFormat WaveFormat { get; }
    public int TotalFrames { get; }
    public int SampleRate { get; }

    private AbSampleProvider(float[] interleavedA, float[] interleavedB, float[] monoA, float[] monoB, int sampleRate, int channels)
    {
        _interleavedA = interleavedA;
        _interleavedB = interleavedB;
        MonoA = monoA;
        MonoB = monoB;
        _channels = channels;
        SampleRate = sampleRate;
        TotalFrames = monoA.Length;
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
    }

    /// <summary>
    /// Prepares both signals for comparison: matches channel count, resamples the
    /// lower-rate one up to the higher-rate one's sample rate (so neither reference gets
    /// further degraded just for playback), and trims both to the same length.
    /// </summary>
    public static AbSampleProvider Build(AudioBuffer original, AudioBuffer decoded)
    {
        int channels = Math.Clamp(Math.Max(original.ChannelCount, decoded.ChannelCount), 1, 2);
        var a = original.ConvertChannels(channels);
        var b = decoded.ConvertChannels(channels);

        int targetRate = Math.Max(a.SampleRate, b.SampleRate);
        a = FastResample(a, targetRate);
        b = FastResample(b, targetRate);

        int frames = Math.Min(a.SampleCount, b.SampleCount);

        var interleavedA = new float[frames * channels];
        var interleavedB = new float[frames * channels];
        var monoA = new float[frames];
        var monoB = new float[frames];

        for (int i = 0; i < frames; i++)
        {
            double sumA = 0, sumB = 0;
            for (int ch = 0; ch < channels; ch++)
            {
                float va = a.Channels[ch][i];
                float vb = b.Channels[ch][i];
                interleavedA[i * channels + ch] = va;
                interleavedB[i * channels + ch] = vb;
                sumA += va;
                sumB += vb;
            }
            monoA[i] = (float)(sumA / channels);
            monoB[i] = (float)(sumB / channels);
        }

        return new AbSampleProvider(interleavedA, interleavedB, monoA, monoB, targetRate, channels);
    }

    // The app's own SincResampler (used for actual ADPCM mastering) is a mastering-grade,
    // ~2048-phase Kaiser-windowed sinc resampler -- excellent quality, but far more expensive
    // than this quick-listen preview needs (resampling a full ~100s track from 28604 to
    // 48000Hz took ~8 seconds with it, which is exactly the "long delay before A/B starts"
    // the UI feels). NAudio's WdlResamplingSampleProvider is a real-time-oriented resampler
    // built for playback, not offline mastering -- same job here in a few hundred ms instead.
    // The actual encoded ADPCM output is untouched; this only affects what you hear in A/B.
    private static AudioBuffer FastResample(AudioBuffer buf, int targetRate)
    {
        if (targetRate == buf.SampleRate)
            return buf;

        int channels = buf.ChannelCount;
        var resampler = new WdlResamplingSampleProvider(new ArraySampleProvider(buf), targetRate);

        var chunks = new List<float[]>();
        int total = 0;
        var tmp = new float[8192 * channels];
        int read;
        while ((read = resampler.Read(tmp, 0, tmp.Length)) > 0)
        {
            var chunk = new float[read];
            Array.Copy(tmp, chunk, read);
            chunks.Add(chunk);
            total += read;
        }

        int frames = total / channels;
        var outCh = new float[channels][];
        for (int c = 0; c < channels; c++)
            outCh[c] = new float[frames];

        int frame = 0;
        foreach (var chunk in chunks)
        {
            int chunkFrames = chunk.Length / channels;
            for (int i = 0; i < chunkFrames; i++)
                for (int c = 0; c < channels; c++)
                    outCh[c][frame + i] = chunk[i * channels + c];
            frame += chunkFrames;
        }

        return new AudioBuffer(targetRate, outCh);
    }

    // Simple finite ISampleProvider over an in-memory AudioBuffer, for feeding
    // WdlResamplingSampleProvider above.
    private sealed class ArraySampleProvider : ISampleProvider
    {
        private readonly AudioBuffer _buf;
        private int _frame;

        public ArraySampleProvider(AudioBuffer buf)
        {
            _buf = buf;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(buf.SampleRate, buf.ChannelCount);
        }

        public WaveFormat WaveFormat { get; }

        public int Read(float[] buffer, int offset, int count)
        {
            int channels = _buf.ChannelCount;
            int framesRequested = count / channels;
            int framesAvail = _buf.SampleCount - _frame;
            int n = Math.Min(framesRequested, framesAvail);
            for (int i = 0; i < n; i++)
                for (int c = 0; c < channels; c++)
                    buffer[offset + i * channels + c] = _buf.Channels[c][_frame + i];
            _frame += n;
            return n * channels;
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        if (TotalFrames <= 0)
        {
            Array.Clear(buffer, offset, count);
            return count;
        }

        int framesRequested = count / _channels;
        var src = ActiveIsA ? _interleavedA : _interleavedB;
        int written = 0;

        while (written < framesRequested)
        {
            int framesAvail = TotalFrames - _frame;
            int n = Math.Min(framesRequested - written, framesAvail);
            if (n > 0)
            {
                // Buffer.BlockCopy, not Array.Copy: NAudio's output buffer here is a
                // pooled WaveBuffer reinterpreted from byte[] to float[], which isn't a
                // "real" float[] as far as the CLR's array-type-tag check is concerned --
                // Array.Copy throws ArrayTypeMismatchException against it (silently
                // swallowed by WaveOutEvent's playback thread, which just stops with no
                // error surfacing). BlockCopy works on raw bytes and skips that check.
                Buffer.BlockCopy(src, _frame * _channels * sizeof(float), buffer, (offset + written * _channels) * sizeof(float), n * _channels * sizeof(float));
                _frame += n;
                written += n;
            }
            if (_frame >= TotalFrames)
                _frame = 0; // loop continuously for an ongoing A/B comparison session
        }

        return written * _channels;
    }

    private float[] _spectrumBufferA = Array.Empty<float>();
    private float[] _spectrumBufferB = Array.Empty<float>();

    /// <summary>
    /// Extracts the trailing window of samples up to the current playback position from
    /// both signals, for spectrum analysis. Both windows always represent the exact same
    /// point in time regardless of which one is currently audible.
    /// </summary>
    /// <remarks>
    /// Called from a UI timer (every 150ms) while audio is actively playing on its own
    /// thread. Reuses its own buffers instead of allocating fresh ones every call -- at that
    /// rate the allocations alone were ~213KB/sec, enough on their own to trigger a Gen0
    /// collection roughly every several seconds, which pauses every thread in the process
    /// (including the audio thread) for its duration. The caller (SpectrumPanel.UpdateSpectrum)
    /// consumes the returned arrays synchronously before the next tick, so reusing them is safe.
    /// </remarks>
    public (float[] windowA, float[] windowB) GetSpectrumWindows(int windowSize)
    {
        if (_spectrumBufferA.Length != windowSize)
        {
            _spectrumBufferA = new float[windowSize];
            _spectrumBufferB = new float[windowSize];
        }

        var wa = _spectrumBufferA;
        var wb = _spectrumBufferB;

        int start = _frame - windowSize;
        for (int i = 0; i < windowSize; i++)
        {
            int idx = start + i;
            if (idx >= 0 && idx < TotalFrames)
            {
                wa[i] = MonoA[idx];
                wb[i] = MonoB[idx];
            }
            else
            {
                wa[i] = 0f;
                wb[i] = 0f;
            }
        }

        return (wa, wb);
    }
}
