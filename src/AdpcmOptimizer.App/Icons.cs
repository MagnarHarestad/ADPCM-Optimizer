using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Path = Avalonia.Controls.Shapes.Path;

namespace AdpcmOptimizer.App;

/// <summary>
/// Toolbar, menu and button glyphs drawn from geometry instead of loaded from image files: plain
/// shapes on a 20x20 grid in one colour, so they stay sharp at any scaling and take the colour of
/// the button they sit on.
/// </summary>
internal static class Icons
{
    public const string Menu = "M3,5 H17 M3,10 H17 M3,15 H17";
    public const string Info = "M10,3 A7,7 0 1 1 9.99,3 Z M10,9 V14 M10,6.2 V6.4";
    public const string Help = "M10,3 A7,7 0 1 1 9.99,3 Z M7.6,8 A2.5,2.4 0 1 1 10.9,10.2 C10.2,10.6 10,11 10,11.7 M10,14.2 V14.4";
    public const string Analyze = "M8,3 A5,5 0 1 1 7.99,3 Z M11.6,11.6 L17,17 M5,8.5 L6.5,6 L8,10 L9.5,6.5 L11,8";
    public const string Export = "M10,13 V3.5 M6,7.5 L10,3.5 L14,7.5 M3.5,12 V16.5 H16.5 V12";
    public const string Folder = "M2.5,15.5 V4.5 H7.5 L9,6.5 H15.5 V9 M2.5,15.5 L5,9 H18 L15.5,15.5 Z";
    public const string Save = "M3,3 H14.5 L17,5.5 V17 H3 Z M6,3 V7.5 H13 V3 M5.5,17 V11 H14.5 V17";
    public const string Copy = "M4.5,6.5 H12.5 V17.5 H4.5 Z M7,6.5 V2.5 H17 V13.5 H12.5";
    public const string Play = "M6,4 L16,10 L6,16 Z";
    public const string Stop = "M5,5 H15 V15 H5 Z";
    public const string Compare = "M2.5,4 H9 V16 H2.5 Z M11.25,4.75 H17.5 V15.25 H11.25 Z";
    public const string History = "M10,3 A7,7 0 1 1 9.99,3 Z M10,6 V10 L13,12";
    public const string Convert = "M2,8 V12 M5,5 V15 M8,7 V13 M11.5,10 H17.5 M14.5,6.8 L17.8,10 L14.5,13.2";
    public const string Optimize = "M8.5,4 L10.4,9.6 L16,11.5 L10.4,13.4 L8.5,19 L6.6,13.4 L1,11.5 L6.6,9.6 Z M15.5,1 L16.4,3.6 L19,4.5 L16.4,5.4 L15.5,8 L14.6,5.4 L12,4.5 L14.6,3.6 Z";
    public const string Update = "M10,3 V12.5 M6,8.5 L10,12.5 L14,8.5 M4,16.5 H16";
    public const string Exit = "M8,3.5 H3.5 V16.5 H8 M12,6 L16,10 L12,14 M16,10 H7.5";

    /// <summary>The shapes that are solid; the rest are line drawings.</summary>
    private static readonly HashSet<string> Filled = [Play, Stop, Optimize];

    /// <summary>A glyph at <paramref name="size"/> pixels; with no brush it follows the
    /// foreground of the control it sits in.</summary>
    public static Control Glyph(string data, double size = 16, IBrush? brush = null)
    {
        var path = new Path
        {
            Data = Geometry.Parse(data),
            Width = 20,
            Height = 20,
            Stretch = Stretch.None,
            StrokeThickness = 1.6,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
        };
        bool filled = Filled.Contains(data);
        if (brush is not null)
        {
            if (filled)
                path.Fill = brush;
            else
                path.Stroke = brush;
        }
        else if (filled)
        {
            path.Bind(Shape.FillProperty, path.GetObservable(TextElement.ForegroundProperty));
        }
        else
        {
            path.Bind(Shape.StrokeProperty, path.GetObservable(TextElement.ForegroundProperty));
        }

        // The geometry is drawn on a 20x20 grid; the Viewbox scales that grid to the size asked.
        return new Viewbox
        {
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new Canvas { Width = 20, Height = 20, Children = { path } },
        };
    }

    /// <summary>A glyph and a caption side by side, as a button's content.</summary>
    public static Control WithText(string data, string text, IBrush? glyphBrush = null) => new StackPanel
    {
        Orientation = Orientation.Horizontal,
        Spacing = 6,
        Children =
        {
            Glyph(data, 15, glyphBrush),
            new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center },
        },
    };
}
