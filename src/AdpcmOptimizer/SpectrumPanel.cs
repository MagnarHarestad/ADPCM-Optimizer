using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AdpcmOptimizer;

/// <summary>
/// Standard iterative radix-2 Cooley-Tukey FFT. Length must be a power of 2.
/// </summary>
internal static class SimpleFft
{
    public static void Forward(double[] re, double[] im)
    {
        int n = re.Length;

        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1)
                j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = -2 * Math.PI / len;
            double wRe = Math.Cos(ang), wIm = Math.Sin(ang);
            int half = len / 2;
            for (int i = 0; i < n; i += len)
            {
                double curRe = 1.0, curIm = 0.0;
                for (int k = 0; k < half; k++)
                {
                    double uRe = re[i + k], uIm = im[i + k];
                    double vRe = re[i + k + half] * curRe - im[i + k + half] * curIm;
                    double vIm = re[i + k + half] * curIm + im[i + k + half] * curRe;

                    re[i + k] = uRe + vRe;
                    im[i + k] = uIm + vIm;
                    re[i + k + half] = uRe - vRe;
                    im[i + k + half] = uIm - vIm;

                    double nextRe = curRe * wRe - curIm * wIm;
                    double nextIm = curRe * wIm + curIm * wRe;
                    curRe = nextRe;
                    curIm = nextIm;
                }
            }
        }
    }
}

/// <summary>
/// Live A/B/difference spectrum display: three log-frequency, dB-magnitude curves computed
/// from short windows of the original ("A"), decoded ADPCM ("B"), and their difference.
/// Intended to sit where the log panel normally does while A/B Compare is running.
/// </summary>
internal sealed class SpectrumPanel : Panel
{
    public const int WindowSize = 4096;

    private const double MinFreqHz = 20.0;
    private const double MinDb = -100.0;
    private const double MaxDb = 0.0;

    private static readonly Color ColorA = Color.FromArgb(0, 160, 220);
    private static readonly Color ColorB = Color.FromArgb(230, 160, 30);
    private static readonly Color ColorDiff = Color.FromArgb(220, 60, 100);

    private double[]? _dbA;
    private double[]? _dbB;
    private double[]? _dbDiff;
    private int _sampleRate = 44100;
    private bool _hasData;

    // Reused across ticks instead of allocating fresh arrays every update -- at a live
    // (if throttled) refresh rate this was generating enough garbage to add to GC pressure
    // that starves the audio playback thread (see spectrumTimer's interval comment).
    private readonly double[] _reA = new double[WindowSize];
    private readonly double[] _imA = new double[WindowSize];
    private readonly double[] _reB = new double[WindowSize];
    private readonly double[] _imB = new double[WindowSize];

    // GDI+ Pen/Brush/Font objects are relatively expensive native resources -- allocating a
    // fresh set every single OnPaint (as this used to) added real per-frame cost on top of the
    // per-pixel DrawLine calls below, both of which were still enough to starve the audio
    // thread even after the timer interval and FFT-buffer reuse fixes. Created once and reused.
    private readonly Pen _axisPen = new(Color.FromArgb(90, 90, 95));
    private readonly Pen _gridPen = new(Color.FromArgb(50, 50, 55));
    private readonly Pen _curvePenA = new(ColorA, 1.5f);
    private readonly Pen _curvePenB = new(ColorB, 1.5f);
    private readonly Pen _curvePenDiff = new(ColorDiff, 1.5f);
    private readonly Font _labelFont = new(FontFamily.GenericSansSerif, 8f);
    private readonly SolidBrush _textBrush = new(Color.Gray);
    private readonly SolidBrush _brushA = new(ColorA);
    private readonly SolidBrush _brushB = new(ColorB);
    private readonly SolidBrush _brushDiff = new(ColorDiff);

    // Reused point buffers for the batched DrawLines calls below, resized only when the plot
    // width actually changes (i.e. essentially never during a live A/B session).
    private PointF[] _pointsA = Array.Empty<PointF>();
    private PointF[] _pointsB = Array.Empty<PointF>();
    private PointF[] _pointsDiff = Array.Empty<PointF>();

    public SpectrumPanel()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw, true);
    }

    public void UpdateSpectrum(float[] windowA, float[] windowB, int sampleRate)
    {
        _sampleRate = Math.Max(1, sampleRate);
        int n = WindowSize;

        for (int i = 0; i < n; i++)
        {
            // Hann window to reduce spectral leakage.
            double w = 0.5 - 0.5 * Math.Cos(2.0 * Math.PI * i / (n - 1));
            _reA[i] = (i < windowA.Length ? windowA[i] : 0.0) * w;
            _reB[i] = (i < windowB.Length ? windowB[i] : 0.0) * w;
            _imA[i] = 0.0;
            _imB[i] = 0.0;
        }

        SimpleFft.Forward(_reA, _imA);
        SimpleFft.Forward(_reB, _imB);

        int bins = n / 2;
        _dbA ??= new double[bins];
        _dbB ??= new double[bins];
        _dbDiff ??= new double[bins];

        for (int i = 0; i < bins; i++)
        {
            double magA = Math.Sqrt(_reA[i] * _reA[i] + _imA[i] * _imA[i]) / n;
            double magB = Math.Sqrt(_reB[i] * _reB[i] + _imB[i] * _imB[i]) / n;
            double dbA = 20.0 * Math.Log10(Math.Max(magA, 1e-9));
            double dbB = 20.0 * Math.Log10(Math.Max(magB, 1e-9));
            _dbA[i] = dbA;
            _dbB[i] = dbB;
            _dbDiff[i] = dbB - dbA;
        }

        _hasData = true;
        Invalidate();
    }

    public void ClearSpectrum()
    {
        _hasData = false;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        const int marginLeft = 40, marginRight = 16, marginTop = 30, marginBottom = 30;
        var plotRect = new Rectangle(
            ClientRectangle.Left + marginLeft,
            ClientRectangle.Top + marginTop,
            Math.Max(1, ClientRectangle.Width - marginLeft - marginRight),
            Math.Max(1, ClientRectangle.Height - marginTop - marginBottom));

        g.DrawRectangle(_axisPen, plotRect);

        g.DrawString("- Original (A)", _labelFont, _brushA, plotRect.Left, plotRect.Top - 20);
        g.DrawString("- Decoded (B)", _labelFont, _brushB, plotRect.Left + 100, plotRect.Top - 20);
        g.DrawString("- Difference (B-A)", _labelFont, _brushDiff, plotRect.Left + 200, plotRect.Top - 20);

        double nyquist = _sampleRate / 2.0;
        foreach (double f in GenerateLogTicks(MinFreqHz, nyquist))
        {
            float x = FreqToX(f, plotRect, nyquist);
            g.DrawLine(_gridPen, x, plotRect.Top, x, plotRect.Bottom);
            string label = f >= 1000 ? $"{f / 1000:0}k" : $"{f:0}";
            g.DrawString(label, _labelFont, _textBrush, x - 8, plotRect.Bottom + 4);
        }

        if (!_hasData || _dbA is null || _dbB is null || _dbDiff is null)
        {
            g.DrawString("Waiting for A/B playback to start...", Font, _textBrush, plotRect.Left + 10, plotRect.Top + 10);
            return;
        }

        EnsurePointBuffers(plotRect.Width);
        int count = BuildCurvePoints(_pointsA, plotRect, _dbA, nyquist, offsetDb: 0);
        if (count > 1)
            g.DrawLines(_curvePenA, count == _pointsA.Length ? _pointsA : _pointsA[..count]);

        count = BuildCurvePoints(_pointsB, plotRect, _dbB, nyquist, offsetDb: 0);
        if (count > 1)
            g.DrawLines(_curvePenB, count == _pointsB.Length ? _pointsB : _pointsB[..count]);

        count = BuildDifferenceCurvePoints(_pointsDiff, plotRect, _dbDiff, nyquist);
        if (count > 1)
            g.DrawLines(_curvePenDiff, count == _pointsDiff.Length ? _pointsDiff : _pointsDiff[..count]);
    }

    private void EnsurePointBuffers(int plotWidth)
    {
        int needed = plotWidth + 1;
        if (_pointsA.Length == needed)
            return;

        _pointsA = new PointF[needed];
        _pointsB = new PointF[needed];
        _pointsDiff = new PointF[needed];
    }

    // Fills `points` in place and returns how many entries were written -- a single batched
    // Graphics.DrawLines call over the result is dramatically cheaper than one DrawLine call
    // per pixel column (the previous approach), which was substantial GDI+ overhead running
    // at up to several times a second directly alongside live audio playback.
    private static int BuildCurvePoints(PointF[] points, Rectangle plotRect, double[] magnitudesDb, double nyquist, double offsetDb)
    {
        int bins = magnitudesDb.Length;
        int written = 0;

        for (int px = 0; px <= plotRect.Width; px++)
        {
            double freq = XFractionToFreq(px / (double)plotRect.Width, nyquist);
            int bin = (int)(freq / nyquist * bins);
            if (bin < 0 || bin >= bins)
                continue;

            double db = Math.Clamp(magnitudesDb[bin] + offsetDb, MinDb, MaxDb);
            float x = plotRect.Left + px;
            float y = (float)(plotRect.Bottom - (db - MinDb) / (MaxDb - MinDb) * plotRect.Height);
            points[written++] = new PointF(x, y);
        }

        return written;
    }

    private static int BuildDifferenceCurvePoints(PointF[] points, Rectangle plotRect, double[] diffDb, double nyquist)
    {
        // Difference is centered on the vertical midline instead of sharing the absolute
        // dB scale above -- it is a delta, not a level, so it gets its own +/-30 dB range.
        const double range = 30.0;
        int bins = diffDb.Length;
        int written = 0;

        for (int px = 0; px <= plotRect.Width; px++)
        {
            double freq = XFractionToFreq(px / (double)plotRect.Width, nyquist);
            int bin = (int)(freq / nyquist * bins);
            if (bin < 0 || bin >= bins)
                continue;

            double d = Math.Clamp(diffDb[bin], -range, range);
            float x = plotRect.Left + px;
            float y = (float)(plotRect.Top + plotRect.Height / 2.0 - d / range * (plotRect.Height / 2.0));
            points[written++] = new PointF(x, y);
        }

        return written;
    }

    // Standard 1-2-5-per-decade tick sequence (20, 50, 100, 200, 500, 1k, 2k, 5k, 10k, 20k, ...)
    // instead of one gridline per decade -- a plain x10 step leaves the entire 2k-20k range
    // (where ADPCM quantization differences are most audible/visible) with no landmark at all.
    private static IEnumerable<double> GenerateLogTicks(double minFreq, double maxFreq)
    {
        double[] multipliers = { 1.0, 2.0, 5.0 };
        for (double decade = Math.Pow(10, Math.Floor(Math.Log10(minFreq))); decade < maxFreq; decade *= 10)
        {
            foreach (double m in multipliers)
            {
                double f = decade * m;
                if (f >= minFreq && f < maxFreq)
                    yield return f;
            }
        }
    }

    // Log-frequency axis mapping: MinFreqHz maps to the left edge, Nyquist to the right edge.
    private static float FreqToX(double freq, Rectangle plotRect, double nyquist)
    {
        double t = Math.Log(freq / MinFreqHz) / Math.Log(nyquist / MinFreqHz);
        return (float)(plotRect.Left + Math.Clamp(t, 0.0, 1.0) * plotRect.Width);
    }

    private static double XFractionToFreq(double fraction, double nyquist)
        => MinFreqHz * Math.Pow(nyquist / MinFreqHz, fraction);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _axisPen.Dispose();
            _gridPen.Dispose();
            _curvePenA.Dispose();
            _curvePenB.Dispose();
            _curvePenDiff.Dispose();
            _labelFont.Dispose();
            _textBrush.Dispose();
            _brushA.Dispose();
            _brushB.Dispose();
            _brushDiff.Dispose();
        }
        base.Dispose(disposing);
    }
}
