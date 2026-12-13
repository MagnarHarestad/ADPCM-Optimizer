using Avalonia.Threading;
using NAudio.Wave;

namespace AdpcmOptimizer.App.Playback;

public enum PlaybackMode
{
    None,
    Original,
    Decoded,
    AbCompare
}

/// <summary>
/// Preview playback: the original, the decoded ADPCM output, or both through one shared clock
/// for A/B Compare. Everything is decoded into memory first - the original through
/// <see cref="WavFile"/> (or the ADPCM decoder, when the input is itself an ADPCM file), the output
/// through <see cref="AdpcmXqCodec"/> - and played through <see cref="PortAudioOutput"/> on
/// Windows, macOS and Linux alike.
/// Status and Stopped are raised on the UI thread.
/// </summary>
public sealed class PlaybackService : IDisposable
{
    private Session? _session;

    public event Action<string>? StatusChanged;

    /// <summary>A single preview reached its end by itself.</summary>
    public event Action? Finished;

    public PlaybackMode Mode => _session?.Mode ?? PlaybackMode.None;
    public bool IsAbCompare => Mode == PlaybackMode.AbCompare;

    public void Stop()
    {
        if (_session is null)
            return;

        _session.Dispose();
        _session = null;
        StatusChanged?.Invoke("Playback stopped.");
    }

    public async Task PlayOriginalAsync(string path)
    {
        Stop();
        var audio = await Task.Run(() => LoadOriginalOrAdpcm(path));
        StartSingle(audio, PlaybackMode.Original, "Previewing original...");
    }

    public async Task PlayDecodedAsync(string encodedWavPath, string? encodedRightPath = null, int? rawSampleRateHz = null)
    {
        Stop();
        var audio = await Task.Run(() => AdpcmXqCodec.DecodeFile(encodedWavPath, encodedRightPath, rawSampleRateHz));
        StartSingle(audio, PlaybackMode.Decoded, "Previewing decoded ADPCM...");
    }

    /// <summary>
    /// Plays the original and the decoded ADPCM output through a single shared audio clock
    /// (<see cref="AbSampleProvider"/>), so switching between them is always exactly
    /// sample-accurate -- unlike two independently-driven players, which have no shared clock and
    /// can drift, producing an audible jump on every switch.
    /// </summary>
    public async Task StartAbCompareAsync(string originalWavPath, string encodedWavPath, TimeSpan switchInterval, string? encodedRightPath = null, int? rawSampleRateHz = null, double silencePaddingSeconds = 0.0)
    {
        Stop();

        int intervalMs = (int)Math.Clamp(switchInterval.TotalMilliseconds, 100, 60000);

        // Loading, decoding and resampling can take several seconds on a longer file -- off the
        // UI thread, so the window stays responsive and the "busy" status gets painted.
        var provider = await Task.Run(() =>
        {
            var original = LoadOriginalOrAdpcm(originalWavPath);
            // The encoded file already has its silence padding baked in (added at final-encode
            // time), so without this, AbSampleProvider.Build's Math.Min-length trim would play
            // real "Original" audio against "Decoded" silence at the start -- matching it here
            // keeps both sides on the same timeline.
            if (silencePaddingSeconds > 0.0)
                original = original.PrependSilence(silencePaddingSeconds);
            var decoded = AdpcmXqCodec.DecodeFile(encodedWavPath, encodedRightPath, rawSampleRateHz);
            return AbSampleProvider.Build(original, decoded);
        });

        // 200ms: snappier switching than the 300ms single-preview buffer (less already-queued
        // old-side audio to drain before a switch is heard), with enough margin to absorb a GC
        // pause or a scheduling hiccup without an audible glitch.
        var output = new PortAudioOutput(provider, latencyMs: 200);
        output.Play();

        bool originalActive = true;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(intervalMs) };
        timer.Tick += (_, _) =>
        {
            originalActive = !originalActive;
            provider.ActiveIsA = originalActive;
            StatusChanged?.Invoke($"A/B compare running - {(originalActive ? "Original" : "Decoded")} active");
        };
        timer.Start();

        _session = new Session(output, provider, timer, PlaybackMode.AbCompare);
        StatusChanged?.Invoke("A/B compare running - Original active");
    }

    /// <summary>Which side A/B Compare is playing now: true for the original.</summary>
    public bool AbOriginalActive => _session?.AbProvider?.ActiveIsA ?? true;

    /// <summary>
    /// Pulls the current playback-position windows from both signals for the spectrum display.
    /// Returns false if A/B compare isn't currently running.
    /// </summary>
    public bool TryGetAbSpectrumWindows(int windowSize, out float[] windowA, out float[] windowB, out int sampleRate)
    {
        if (_session?.AbProvider is { } provider)
        {
            (windowA, windowB) = provider.GetSpectrumWindows(windowSize);
            sampleRate = provider.SampleRate;
            return true;
        }

        windowA = [];
        windowB = [];
        sampleRate = 0;
        return false;
    }

    /// <summary>
    /// The "Original" side. Usually a plain PCM/float source WAV, but Input can also point at an
    /// already-encoded ADPCM WAV (e.g. comparing two ADPCM output files against each other) --
    /// WavFile.Load rejects that WAVE_FORMAT_IMA_ADPCM (17) tag with NotSupportedException, so
    /// fall back to the ADPCM decoder in that case.
    /// </summary>
    private static AudioBuffer LoadOriginalOrAdpcm(string path)
    {
        try
        {
            return WavFile.Load(path);
        }
        catch (NotSupportedException)
        {
            return AdpcmXqCodec.DecodeFile(path);
        }
    }

    private void StartSingle(AudioBuffer audio, PlaybackMode mode, string status)
    {
        Stop();

        var output = new PortAudioOutput(new BufferSampleProvider(audio), latencyMs: 300);
        var session = new Session(output, null, null, mode);
        output.Finished += () => Dispatcher.UIThread.Post(() =>
        {
            // Only the session still playing: a Stop() or a newer preview has already moved on.
            if (!ReferenceEquals(_session, session))
                return;
            _session.Dispose();
            _session = null;
            StatusChanged?.Invoke("Playback finished.");
            Finished?.Invoke();
        });
        output.Play();

        _session = session;
        StatusChanged?.Invoke(status);
    }

    public void Dispose() => Stop();

    private sealed class Session(PortAudioOutput output, AbSampleProvider? abProvider, DispatcherTimer? timer, PlaybackMode mode) : IDisposable
    {
        private bool _disposed;

        public AbSampleProvider? AbProvider { get; } = abProvider;
        public PlaybackMode Mode { get; } = mode;

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            timer?.Stop();
            output.Dispose();
        }
    }

    /// <summary>An <see cref="AudioBuffer"/> played once from start to end, as 32-bit float.</summary>
    private sealed class BufferSampleProvider(AudioBuffer audio) : ISampleProvider
    {
        private int _frame;

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(audio.SampleRate, audio.ChannelCount);

        public int Read(float[] buffer, int offset, int count)
        {
            int channels = audio.ChannelCount;
            int frames = Math.Min(count / channels, audio.SampleCount - _frame);
            for (int i = 0; i < frames; i++)
                for (int c = 0; c < channels; c++)
                    buffer[offset + i * channels + c] = audio.Channels[c][_frame + i];
            _frame += frames;
            return frames * channels;
        }
    }
}
