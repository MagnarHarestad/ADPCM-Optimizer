using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace AdpcmOptimizer;

/// <summary>
/// Toolbar/menu/button glyphs drawn with GDI+ instead of loaded from image files (the same
/// approach as MagSpriteEd): plain geometric shapes in one colour, designed on a 20x20 grid and
/// rendered at whatever pixel size the caller asks for, so they stay crisp at any DPI.
/// </summary>
internal static class Icons
{
    private static Color Default => DarkTheme.Text;

    private static Bitmap Make(int size, Action<Graphics> draw)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.ScaleTransform(size / 20f, size / 20f);
        draw(g);
        return bmp;
    }

    private static Pen Stroke(Color c, float width) =>
        new(c, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

    public static Bitmap Menu(int size, Color? color = null) => Make(size, g =>
    {
        using var pen = Stroke(color ?? Default, 2f);
        g.DrawLine(pen, 3, 5, 17, 5);
        g.DrawLine(pen, 3, 10, 17, 10);
        g.DrawLine(pen, 3, 15, 17, 15);
    });

    public static Bitmap Info(int size, Color? color = null) => Make(size, g =>
    {
        var c = color ?? Default;
        using var pen = new Pen(c, 1.6f);
        g.DrawEllipse(pen, 3, 3, 14, 14);
        using var b = new SolidBrush(c);
        g.FillRectangle(b, 9.1f, 8.5f, 1.8f, 5.8f);
        g.FillEllipse(b, 9, 5.3f, 2, 2);
    });

    public static Bitmap Help(int size, Color? color = null) => Make(size, g =>
    {
        var c = color ?? Default;
        using var pen = new Pen(c, 1.6f);
        g.DrawEllipse(pen, 3, 3, 14, 14);
        using var q = Stroke(c, 1.7f);
        g.DrawArc(q, 7.3f, 5.6f, 5.4f, 5f, 190, 250);
        g.DrawLine(q, 10, 10.6f, 10, 11.6f);
        using var b = new SolidBrush(c);
        g.FillEllipse(b, 9.05f, 13.2f, 1.9f, 1.9f);
    });

    public static Bitmap Analyze(int size, Color? color = null) => Make(size, g =>
    {
        var c = color ?? Default;
        using var lens = new Pen(c, 1.7f);
        g.DrawEllipse(lens, 3, 3, 10, 10);
        using var handle = Stroke(c, 2.4f);
        g.DrawLine(handle, 12, 12, 17, 17);
        using var wave = Stroke(c, 1.3f);
        g.DrawLines(wave, new PointF[] { new(5, 8.5f), new(6.5f, 6), new(8, 10), new(9.5f, 6.5f), new(11, 8) });
    });

    public static Bitmap Export(int size, Color? color = null) => Make(size, g =>
    {
        var c = color ?? Default;
        using var arrow = Stroke(c, 1.8f);
        g.DrawLine(arrow, 10, 13, 10, 3.5f);
        g.DrawLines(arrow, new PointF[] { new(6, 7.5f), new(10, 3.5f), new(14, 7.5f) });
        using var tray = Stroke(c, 1.6f);
        g.DrawLines(tray, new PointF[] { new(3.5f, 12), new(3.5f, 16.5f), new(16.5f, 16.5f), new(16.5f, 12) });
    });

    public static Bitmap FolderOpen(int size, Color? color = null) => Make(size, g =>
    {
        using var pen = new Pen(color ?? Default, 1.6f) { LineJoin = LineJoin.Round };
        g.DrawLines(pen, new PointF[]
        {
            new(2.5f, 15.5f), new(2.5f, 4.5f), new(7.5f, 4.5f), new(9, 6.5f), new(15.5f, 6.5f), new(15.5f, 9),
        });
        g.DrawPolygon(pen, new PointF[] { new(2.5f, 15.5f), new(5, 9), new(18, 9), new(15.5f, 15.5f) });
    });

    public static Bitmap Save(int size, Color? color = null) => Make(size, g =>
    {
        using var pen = new Pen(color ?? Default, 1.6f) { LineJoin = LineJoin.Round };
        g.DrawPolygon(pen, new PointF[] { new(3, 3), new(14.5f, 3), new(17, 5.5f), new(17, 17), new(3, 17) });
        g.DrawRectangle(pen, 6, 3, 7, 4.5f);
        g.DrawRectangle(pen, 5.5f, 11, 9, 6);
    });

    public static Bitmap Copy(int size, Color? color = null) => Make(size, g =>
    {
        using var pen = new Pen(color ?? Default, 1.6f) { LineJoin = LineJoin.Round };
        using (var path = Shapes.RoundedRect(new RectangleF(3, 6.5f, 9.5f, 11), 1.5f))
            g.DrawPath(pen, path);
        g.DrawLines(pen, new PointF[] { new(7, 6.5f), new(7, 2.5f), new(17, 2.5f), new(17, 13.5f), new(12.5f, 13.5f) });
    });

    /// <summary>Waveform bars flowing into an arrow: turn audio into ADPCM.</summary>
    public static Bitmap Convert(int size, Color? color = null) => Make(size, g =>
    {
        var c = color ?? Default;
        using var b = new SolidBrush(c);
        g.FillRectangle(b, 2, 8, 2, 4);
        g.FillRectangle(b, 5, 5, 2, 10);
        g.FillRectangle(b, 8, 7, 2, 6);
        using var arrow = Stroke(c, 1.8f);
        g.DrawLine(arrow, 11.5f, 10, 17.5f, 10);
        g.DrawLines(arrow, new PointF[] { new(14.5f, 6.8f), new(17.8f, 10), new(14.5f, 13.2f) });
    });

    /// <summary>Sparkles: search for the best settings.</summary>
    public static Bitmap Optimize(int size, Color? color = null) => Make(size, g =>
    {
        using var b = new SolidBrush(color ?? Default);
        g.FillPolygon(b, Star(8.5f, 11.5f, 7.5f, 1.9f));
        g.FillPolygon(b, Star(15.5f, 4.5f, 3.6f, 1f));
    });

    private static PointF[] Star(float cx, float cy, float outer, float inner) => new PointF[]
    {
        new(cx, cy - outer), new(cx + inner, cy - inner), new(cx + outer, cy), new(cx + inner, cy + inner),
        new(cx, cy + outer), new(cx - inner, cy + inner), new(cx - outer, cy), new(cx - inner, cy - inner),
    };

    public static Bitmap Play(int size, Color? color = null) => Make(size, g =>
    {
        using var b = new SolidBrush(color ?? Default);
        using var pen = Stroke(color ?? Default, 1.4f);
        var tri = new PointF[] { new(6, 4), new(6, 16), new(16, 10) };
        g.FillPolygon(b, tri);
        g.DrawPolygon(pen, tri);
    });

    public static Bitmap Stop(int size, Color? color = null) => Make(size, g =>
    {
        using var b = new SolidBrush(color ?? Default);
        using var path = Shapes.RoundedRect(new RectangleF(5, 5, 10, 10), 1.6f);
        g.FillPath(b, path);
    });

    /// <summary>Two halves side by side, one solid and one outlined: compare A against B.</summary>
    public static Bitmap Compare(int size, Color? color = null) => Make(size, g =>
    {
        var c = color ?? Default;
        using (var b = new SolidBrush(c))
        using (var left = Shapes.RoundedRect(new RectangleF(2.5f, 4, 6.5f, 12), 1.5f))
            g.FillPath(b, left);
        using var pen = new Pen(c, 1.5f);
        using (var right = Shapes.RoundedRect(new RectangleF(11.25f, 4.75f, 6.25f, 10.5f), 1.5f))
            g.DrawPath(pen, right);
    });

    public static Bitmap History(int size, Color? color = null) => Make(size, g =>
    {
        var c = color ?? Default;
        using var pen = new Pen(c, 1.6f);
        g.DrawEllipse(pen, 3, 3, 14, 14);
        using var hands = Stroke(c, 1.7f);
        g.DrawLines(hands, new PointF[] { new(10, 6), new(10, 10), new(13, 12) });
    });

    public static Bitmap Close(int size, Color? color = null) => Make(size, g =>
    {
        using var pen = Stroke(color ?? Default, 2f);
        g.DrawLine(pen, 5.5f, 5.5f, 14.5f, 14.5f);
        g.DrawLine(pen, 14.5f, 5.5f, 5.5f, 14.5f);
    });
}
