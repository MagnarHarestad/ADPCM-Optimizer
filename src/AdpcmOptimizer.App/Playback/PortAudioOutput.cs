using System.Runtime.InteropServices;
using NAudio.Wave;
using PortAudioSharp;
using Pa = PortAudioSharp.PortAudio;

namespace AdpcmOptimizer.App.Playback;

/// <summary>
/// The default sound device through PortAudio: Core Audio on a Mac, ALSA (and PulseAudio/PipeWire
/// through it) on Linux, MME/WASAPI on Windows. The native library ships inside the PortAudioSharp2
/// package for each of those systems, so nothing has to be installed - the same approach as
/// MagSID-Ultra and MagPlaySID.
///
/// PortAudio asks for samples from its own thread; the callback reads the provider for exactly
/// what the device wants, as 32-bit float. When the provider runs dry the stream completes and
/// <see cref="Finished"/> is raised (on PortAudio's thread).
/// </summary>
internal sealed class PortAudioOutput : IDisposable
{
    private static readonly object InitLock = new();
    private static bool _initialized;

    private readonly ISampleProvider _source;
    private readonly PortAudioSharp.Stream _stream;

    // Held for the stream's lifetime: PortAudio keeps only a native pointer to it, and a collected
    // delegate is a crash on the audio thread.
    private readonly PortAudioSharp.Stream.Callback _callback;

    private readonly int _channels;
    private float[] _buffer = [];
    private bool _started;
    private bool _disposed;

    public PortAudioOutput(ISampleProvider source, int latencyMs)
    {
        var format = source.WaveFormat;
        if (format.Encoding != WaveFormatEncoding.IeeeFloat)
            throw new ArgumentException("PortAudioOutput plays 32-bit float samples.", nameof(source));

        EnsureInitialized();

        int device = Pa.DefaultOutputDevice;
        if (device == Pa.NoDevice)
            throw new InvalidOperationException("There is no audio output device.");

        var info = Pa.GetDeviceInfo(device);
        var parameters = new StreamParameters
        {
            device = device,
            channelCount = format.Channels,
            sampleFormat = SampleFormat.Float32,
            suggestedLatency = Math.Max(info.defaultLowOutputLatency, latencyMs / 1000.0),
            hostApiSpecificStreamInfo = IntPtr.Zero,
        };

        _source = source;
        _channels = format.Channels;
        _callback = Render;
        _stream = new PortAudioSharp.Stream(null, parameters, format.SampleRate,
            Pa.FramesPerBufferUnspecified, StreamFlags.ClipOff, _callback, null!);
        _stream.SetFinishedCallback(_ => Finished?.Invoke());
    }

    /// <summary>The provider ran dry and the device has played the last of it.</summary>
    public event Action? Finished;

    private static void EnsureInitialized()
    {
        lock (InitLock)
        {
            if (_initialized)
                return;

            Pa.Initialize();
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Pa.Terminate();
            _initialized = true;
        }
    }

    public void Play()
    {
        if (_started)
            return;
        _stream.Start();
        _started = true;
    }

    private StreamCallbackResult Render(IntPtr input, IntPtr output, uint frameCount,
        ref StreamCallbackTimeInfo timeInfo, StreamCallbackFlags statusFlags, IntPtr userData)
    {
        int count = (int)frameCount * _channels;
        if (_buffer.Length < count)
            _buffer = new float[count];

        int read;
        try
        {
            read = _source.Read(_buffer, 0, count);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IndexOutOfRangeException or ArgumentException)
        {
            return StreamCallbackResult.Abort;
        }

        if (read < count)
            Array.Clear(_buffer, read, count - read);
        Marshal.Copy(_buffer, 0, output, count);

        // The last, partly filled buffer still plays; Complete lets it drain before Finished.
        return read < count ? StreamCallbackResult.Complete : StreamCallbackResult.Continue;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        try
        {
            if (_started)
                _stream.Abort();
        }
        catch (PortAudioException)
        {
        }

        _stream.Dispose();
    }
}
