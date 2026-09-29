using System;
using System.IO;
using System.Threading.Tasks;
using NAudio.Wave;
using WinFormsTimer = System.Windows.Forms.Timer;

namespace AdpcmOptimizer;

public enum PlaybackMode
{
    None,
    Original,
    Decoded,
    AbCompare
}

public sealed class PlaybackService : IDisposable
{
    private Session? _session;

    public event Action<string>? StatusChanged;

    public PlaybackMode Mode => _session?.Mode ?? PlaybackMode.None;
    public bool IsPlaying => Mode != PlaybackMode.None;
    public bool IsAbCompare => Mode == PlaybackMode.AbCompare;

    public void Stop()
    {
        if (_session is null)
            return;

        _session.Dispose();
        _session = null;
        StatusChanged?.Invoke("Playback stopped.");
    }

    public Task PlayOriginalAsync(string wavPath)
    {
        StartSingle(wavPath, PlaybackMode.Original, "Previewing original...");
        return Task.CompletedTask;
    }

    public async Task PlayDecodedAsync(string encodedWavPath, string? encodedRightPath = null, int? rawSampleRateHz = null)
    {
        Stop();

        string tempDir = CreateTempDir();
        try
        {
            string decodedPath = Path.Combine(tempDir, "decoded.wav");
            await Task.Run(() => DecodeToWav(encodedWavPath, decodedPath, encodedRightPath, rawSampleRateHz)).ConfigureAwait(true);
            StartSingle(decodedPath, PlaybackMode.Decoded, "Previewing decoded ADPCM...", tempDir);
        }
        catch
        {
            TryDeleteDirectory(tempDir);
            throw;
        }
    }

    /// <summary>
    /// Plays the original and the decoded ADPCM output through a single shared audio clock
    /// (a custom <see cref="AbSampleProvider"/>), so switching between them is always exactly
    /// sample-accurate -- unlike two independently-driven media players, which have no shared
    /// clock and can drift, producing an audible jump on every switch.
    /// </summary>
    public async Task StartAbCompareAsync(string originalWavPath, string encodedWavPath, TimeSpan switchInterval, string? encodedRightPath = null, int? rawSampleRateHz = null, double silencePaddingSeconds = 0.0)
    {
        Stop();

        int intervalMs = (int)Math.Clamp(switchInterval.TotalMilliseconds, 100, 60000);

        // Loading, decoding and resampling can take several seconds on a longer file --
        // run it off the UI thread so the window stays responsive (and the "busy" status
        // the caller sets actually gets a chance to paint) instead of freezing until done.
        var provider = await Task.Run(() =>
        {
            var original = LoadOriginalOrAdpcm(originalWavPath);
            // The encoded file already has its silence padding baked in (added at final-encode
            // time), so without this, AbSampleProvider.Build's Math.Min-length trim would play
            // 2s of real "Original" audio against 2s of "Decoded" silence at the start --
            // matching it here keeps both sides on the same timeline.
            if (silencePaddingSeconds > 0.0)
                original = original.PrependSilence(silencePaddingSeconds);
            var decoded = AdpcmXqCodec.DecodeFile(encodedWavPath, encodedRightPath, rawSampleRateHz);
            return AbSampleProvider.Build(original, decoded);
        }).ConfigureAwait(true);

        // 100ms was chosen for snappier A/B switching (a smaller buffer means less already-
        // queued old-side audio has to drain before a switch is heard), but that thin a
        // margin left very little room to absorb any hiccup -- a GC pause, OS scheduling,
        // anything -- without an audible glitch. 200ms roughly doubles that margin while
        // still switching noticeably faster than the 300ms single-preview default.
        var output = new WaveOutEvent { DesiredLatency = 200 };
        output.Init(provider);
        output.Play();

        bool originalActive = true;
        var timer = new WinFormsTimer { Interval = intervalMs };
        timer.Tick += (_, _) =>
        {
            originalActive = !originalActive;
            provider.ActiveIsA = originalActive;
            StatusChanged?.Invoke($"A/B compare running - {(originalActive ? "Original" : "Decoded")} active");
        };
        timer.Start();

        _session = new Session(output, provider, timer, null, PlaybackMode.AbCompare);
        StatusChanged?.Invoke("A/B compare running - Original active");
    }

    /// <summary>
    /// Pulls the current playback-position windows from both signals for spectrum display.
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

        windowA = Array.Empty<float>();
        windowB = Array.Empty<float>();
        sampleRate = 0;
        return false;
    }

    /// <summary>
    /// Loads the "Original" side for A/B Compare. Usually a plain PCM/float source WAV, but the
    /// Input field can also point at an already-encoded ADPCM WAV (e.g. comparing two ADPCM
    /// output files against each other) -- WavFile.Load rejects that WAVE_FORMAT_IMA_ADPCM (17)
    /// tag with NotSupportedException, so fall back to the ADPCM decoder in that case.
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

    private static void DecodeToWav(string encodedWavPath, string decodedWavPath, string? encodedRightPath = null, int? rawSampleRateHz = null)
    {
        var decoded = AdpcmXqCodec.DecodeFile(encodedWavPath, encodedRightPath, rawSampleRateHz);
        decoded.ToPcm16(DitherModes.None).Save(decodedWavPath);
    }

    private void StartSingle(string wavPath, PlaybackMode mode, string status, string? tempDir = null)
    {
        Stop();

        var reader = new AudioFileReader(wavPath);
        // NAudio's own default is 300ms; single-track preview has no switching-latency
        // requirement (unlike A/B compare), so use the safer default instead of a tight
        // buffer that risks underrun crackle.
        var output = new WaveOutEvent { DesiredLatency = 300 };
        output.Init(reader);
        output.Play();

        _session = new Session(output, null, null, tempDir, mode, reader);
        StatusChanged?.Invoke(status);
    }

    private static string CreateTempDir()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "AdpcmOptimizerPreview", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        return tempDir;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, true);
        }
        catch
        {
        }
    }

    public void Dispose()
    {
        Stop();
    }

    private sealed class Session : IDisposable
    {
        private readonly WaveOutEvent _output;
        private readonly WinFormsTimer? _timer;
        private readonly string? _tempDir;
        private readonly IDisposable? _reader;

        public AbSampleProvider? AbProvider { get; }
        public PlaybackMode Mode { get; }

        public Session(WaveOutEvent output, AbSampleProvider? abProvider, WinFormsTimer? timer, string? tempDir, PlaybackMode mode, IDisposable? reader = null)
        {
            _output = output;
            AbProvider = abProvider;
            _timer = timer;
            _tempDir = tempDir;
            _reader = reader;
            Mode = mode;
        }

        public void Dispose()
        {
            try
            {
                _timer?.Stop();
                _timer?.Dispose();
            }
            catch
            {
            }

            try
            {
                _output.Stop();
                _output.Dispose();
            }
            catch
            {
            }

            try
            {
                _reader?.Dispose();
            }
            catch
            {
            }

            if (_tempDir != null)
                TryDeleteDirectory(_tempDir);
        }
    }
}
