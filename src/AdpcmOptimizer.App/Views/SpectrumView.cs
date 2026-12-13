using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AdpcmOptimizer.App.Views;

/// <summary>
/// Live A/B/difference spectrum: three log-frequency, dB-magnitude curves computed from short
/// windows of the original ("A"), the decoded ADPCM ("B") and their difference. Shown where the
/// log normally is while A/B Compare runs.
/// </summary>
internal sealed class SpectrumView : Control
{
    public const int WindowSize = 4096;

    private const double MinFreqHz = 20.0;
    private const double MinDb = -100.0;
    private const double MaxDb = 0.0;

    public static readonly Color ColourA = Color.FromRgb(0x2E, 0xA8, 0xFF);
    public static readonly Color ColourB = Color.FromRgb(0xFF, 0xB0, 0x3A);
    public static readonly Color ColourDiff = Color.FromRgb(0xFF, 0x4F, 0x86);

    private static readonly IPen AxisPen = new Pen(new SolidColorBrush(Color.FromRgb(0x3A, 0x3E, 0x48)));
    private static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.FromRgb(0x23, 0x26, 0x2D)));
    private static readonly IPen MidPen = new Pen(new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0x4F, 0x86)), dashStyle: DashStyle.Dash);
    private static readonly IPen PenA = new Pen(new SolidColorBrush(ColourA), 1.6);
    private static readonly IPen PenB = new Pen(new SolidColorBrush(ColourB), 1.6);
    private static readonly IPen PenDiff = new Pen(new SolidColorBrush(ColourDiff), 1.4);

    private double[]? _dbA;
    private double[]? _dbB;
    private double[]? _dbDiff;
    private int _sampleRate = 44100;
    private bool _hasData;
    private bool _originalActive = true;

    // Reused across ticks instead of allocating fresh arrays every update.
    private readonly double[] _reA = new double[WindowSize];
    private readonly double[] _imA = new double[WindowSize];
    private readonly double[] _reB = new double[WindowSize];
    private readonly double[] _imB = new double[WindowSize];

    public SpectrumView()
    {
        ClipToBounds = true;
    }

    public void UpdateSpectrum(float[] windowA, float[] windowB, int sampleRate, bool originalActive)
    {
        _sampleRate = Math.Max(1, sampleRate);
        _originalActive = originalActive;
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
        InvalidateVisual();
    }

    public void ClearSpectrum()
    {
        _hasData = false;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        const double marginLeft = 44, marginRight = 16, marginTop = 34, marginBottom = 30;
        var plot = new Rect(marginLeft, marginTop,
            Math.Max(1, Bounds.Width - marginLeft - marginRight),
            Math.Max(1, Bounds.Height - marginTop - marginBottom));

        double nyquist = _sampleRate / 2.0;
        foreach (double f in LogTicks(MinFreqHz, nyquist))
        {
            double x = FreqToX(f, plot, nyquist);
            context.DrawLine(GridPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
            Text(context, f >= 1000 ? $"{f / 1000:0}k" : $"{f:0}", new Point(x - 8, plot.Bottom + 6), AppTheme.Subtitle, 10.5);
        }
        for (int db = -20; db > MinDb; db -= 20)
        {
            double y = plot.Bottom - (db - MinDb) / (MaxDb - MinDb) * plot.Height;
            context.DrawLine(GridPen, new Point(plot.Left, y), new Point(plot.Right, y));
            Text(context, db.ToString(CultureInfo.InvariantCulture), new Point(8, y - 7), AppTheme.Subtitle, 10.5);
        }
        context.DrawLine(MidPen, new Point(plot.Left, plot.Center.Y), new Point(plot.Right, plot.Center.Y));
        context.DrawRectangle(null, AxisPen, plot);

        // The legend: the side being heard is lit.
        double lx = plot.Left;
        lx = Legend(context, lx, plot.Top - 24, "Original (A)", ColourA, _hasData && _originalActive);
        lx = Legend(context, lx + 18, plot.Top - 24, "Decoded (B)", ColourB, _hasData && !_originalActive);
        Legend(context, lx + 18, plot.Top - 24, "Difference (B-A, ±30 dB)", ColourDiff, false);

        if (!_hasData || _dbA is null || _dbB is null || _dbDiff is null)
        {
            Text(context, "Waiting for A/B playback to start...", new Point(plot.Left + 12, plot.Top + 12), AppTheme.Subtitle, 12);
            return;
        }

        context.DrawGeometry(null, PenA, Curve(plot, _dbA, nyquist, d => plot.Bottom - (Math.Clamp(d, MinDb, MaxDb) - MinDb) / (MaxDb - MinDb) * plot.Height));
        context.DrawGeometry(null, PenB, Curve(plot, _dbB, nyquist, d => plot.Bottom - (Math.Clamp(d, MinDb, MaxDb) - MinDb) / (MaxDb - MinDb) * plot.Height));
        // The difference is a delta, not a level: centred on the midline with its own ±30 dB range.
        context.DrawGeometry(null, PenDiff, Curve(plot, _dbDiff, nyquist, d => plot.Center.Y - Math.Clamp(d, -30.0, 30.0) / 30.0 * (plot.Height / 2.0)));
    }

    private static double Legend(DrawingContext context, double x, double y, string label, Color colour, bool lit)
    {
        var brush = new SolidColorBrush(colour);
        context.DrawRectangle(brush, null, new Rect(x, y + 6, 14, 3), 1.5, 1.5);
        var text = Format(label, lit ? AppTheme.Bright : brush, 11.5, lit ? FontWeight.Bold : FontWeight.Normal);
        context.DrawText(text, new Point(x + 20, y));
        return x + 20 + text.Width;
    }

    private static void Text(DrawingContext context, string text, Point at, IBrush brush, double size) =>
        context.DrawText(Format(text, brush, size, FontWeight.Normal), at);

    private static FormattedText Format(string text, IBrush brush, double size, FontWeight weight) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(AppTheme.UiFont, FontStyle.Normal, weight), size, brush);

    private static StreamGeometry Curve(Rect plot, double[] values, double nyquist, Func<double, double> toY)
    {
        var geometry = new StreamGeometry();
        using var ctx = geometry.Open();
        int bins = values.Length;
        bool started = false;
        int width = (int)plot.Width;
        for (int px = 0; px <= width; px++)
        {
            double freq = MinFreqHz * Math.Pow(nyquist / MinFreqHz, px / plot.Width);
            int bin = (int)(freq / nyquist * bins);
            if (bin < 0 || bin >= bins)
                continue;
            var point = new Point(plot.Left + px, toY(values[bin]));
            if (!started)
            {
                ctx.BeginFigure(point, false);
                started = true;
            }
            else
            {
                ctx.LineTo(point);
            }
        }
        if (started)
            ctx.EndFigure(false);
        return geometry;
    }

    // A 1-2-5 tick sequence per decade (20, 50, 100, 200, 500, 1k, 2k, 5k, 10k...): a plain x10
    // step leaves the whole 2k-20k range, where ADPCM's differences live, without a landmark.
    private static IEnumerable<double> LogTicks(double minFreq, double maxFreq)
    {
        double[] multipliers = [1.0, 2.0, 5.0];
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

    private static double FreqToX(double freq, Rect plot, double nyquist)
    {
        double t = Math.Log(freq / MinFreqHz) / Math.Log(nyquist / MinFreqHz);
        return plot.Left + Math.Clamp(t, 0.0, 1.0) * plot.Width;
    }
}
