using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AdpcmOptimizer.App.Views;

/// <summary>
/// A small self-drawn line chart of Score and SNR over time. Each series is scaled to its own
/// min/max, since Score and SNR live on very different ranges -- the point is the trend, not a
/// shared absolute axis.
/// </summary>
internal sealed class ScoreChartView : Control
{
    private List<(DateTime Time, double Score, double Snr)> _points = [];

    private static readonly Color ScoreColour = Color.FromRgb(0x2E, 0xA8, 0xFF);
    private static readonly Color SnrColour = Color.FromRgb(0xFF, 0xB0, 0x3A);
    private static readonly IPen AxisPen = new Pen(new SolidColorBrush(Color.FromRgb(0x3A, 0x3E, 0x48)));

    public void SetData(List<(DateTime Time, double Score, double Snr)> points)
    {
        _points = points;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        const double marginLeft = 16, marginRight = 16, marginTop = 30, marginBottom = 26;
        var plot = new Rect(marginLeft, marginTop,
            Math.Max(1, Bounds.Width - marginLeft - marginRight),
            Math.Max(1, Bounds.Height - marginTop - marginBottom));

        context.DrawRectangle(null, AxisPen, plot);
        double x = Legend(context, plot.Left, plot.Top - 22, "Score", ScoreColour);
        Legend(context, x + 18, plot.Top - 22, "SNR (dB)", SnrColour);

        if (_points.Count == 0)
        {
            context.DrawText(Text("No history for this selection yet.", AppTheme.Subtitle, 12), new Point(plot.Left + 10, plot.Top + 10));
            return;
        }

        Series(context, plot, _points.Select(p => p.Score).ToList(), ScoreColour);
        Series(context, plot, _points.Select(p => p.Snr).ToList(), SnrColour);

        var first = Text(_points[0].Time.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture), AppTheme.Subtitle, 10.5);
        context.DrawText(first, new Point(plot.Left, plot.Bottom + 5));
        if (_points.Count > 1)
        {
            var last = Text(_points[^1].Time.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture), AppTheme.Subtitle, 10.5);
            context.DrawText(last, new Point(plot.Right - last.Width, plot.Bottom + 5));
        }
    }

    private static double Legend(DrawingContext context, double x, double y, string label, Color colour)
    {
        var brush = new SolidColorBrush(colour);
        context.DrawRectangle(brush, null, new Rect(x, y + 6, 14, 3), 1.5, 1.5);
        var text = Text(label, brush, 11.5);
        context.DrawText(text, new Point(x + 20, y));
        return x + 20 + text.Width;
    }

    private static FormattedText Text(string text, IBrush brush, double size) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(AppTheme.UiFont), size, brush);

    private static void Series(DrawingContext context, Rect plot, List<double> values, Color colour)
    {
        double min = values.Min(), max = values.Max();
        if (Math.Abs(max - min) < 1e-9)
        {
            min -= 1;
            max += 1;
        }

        var points = new Point[values.Count];
        for (int i = 0; i < values.Count; i++)
        {
            double px = values.Count == 1 ? plot.Center.X : plot.Left + i * (plot.Width / (values.Count - 1));
            double t = (values[i] - min) / (max - min);
            points[i] = new Point(px, plot.Bottom - 6 - t * (plot.Height - 12));
        }

        var brush = new SolidColorBrush(colour);
        if (points.Length > 1)
        {
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(points[0], false);
                foreach (var p in points.Skip(1))
                    ctx.LineTo(p);
                ctx.EndFigure(false);
            }
            context.DrawGeometry(null, new Pen(brush, 2), geometry);
        }
        foreach (var p in points)
            context.DrawEllipse(brush, null, p, 3, 3);
    }
}
