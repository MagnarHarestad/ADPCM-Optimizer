using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace AdpcmOptimizer.App;

/// <summary>
/// ADPCM Optimizer's look, shared with MagSID-Ultra and MagRolandD50: compact dark controls on a
/// charcoal backdrop, one cyan-blue accent that glows on what is lit or under the pointer,
/// bevelled panels with blue section headings, LED on/off switches and segment buttons, and a
/// blue LCD for the target format.
/// </summary>
internal static class AppTheme
{
    public static readonly Color BackgroundColour = Color.FromRgb(0x11, 0x13, 0x18);
    public static readonly Color FieldColour = Color.FromRgb(0x19, 0x1B, 0x21);
    public static readonly Color CanvasColour = Color.FromRgb(0x0B, 0x0C, 0x10);

    /// <summary>The accent's glow: lit buttons, LEDs, progress, the focused field.</summary>
    public static readonly Color GlowColour = Color.FromRgb(0x2E, 0xA8, 0xFF);

    public static readonly IBrush Background = new SolidColorBrush(BackgroundColour);
    public static readonly IBrush Field = new SolidColorBrush(FieldColour);
    public static readonly IBrush Canvas = new SolidColorBrush(CanvasColour);
    public static readonly IBrush Border = new SolidColorBrush(Color.FromRgb(0x3A, 0x3E, 0x48));
    public static readonly IBrush GridLine = new SolidColorBrush(Color.FromRgb(0x2D, 0x31, 0x38));
    public static readonly IBrush Selection = new SolidColorBrush(Color.FromRgb(0x0F, 0x33, 0x52));
    public static readonly IBrush Title = new SolidColorBrush(Color.FromRgb(0x4F, 0xC3, 0xFF));
    public static readonly IBrush Glow = new SolidColorBrush(GlowColour);
    public static readonly IBrush Subtitle = new SolidColorBrush(Color.FromRgb(0x8A, 0x8A, 0xA8));
    public static readonly IBrush Heading = new SolidColorBrush(Color.FromRgb(0xAA, 0xAA, 0xFF));
    public static readonly IBrush Body = new SolidColorBrush(Color.FromRgb(0xD2, 0xD2, 0xDE));
    public static readonly IBrush Bright = new SolidColorBrush(Color.FromRgb(0xE8, 0xF6, 0xFF));
    public static readonly IBrush Mono = new SolidColorBrush(Color.FromRgb(0x9E, 0xC8, 0xFF));
    public static readonly IBrush Gold = new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0x3C));
    public static readonly IBrush Good = new SolidColorBrush(Color.FromRgb(0x3C, 0xE0, 0x8A));
    public static readonly IBrush Warning = new SolidColorBrush(Color.FromRgb(0xFF, 0xB0, 0x4A));

    public static readonly IBrush Button = Vertical(Color.FromRgb(0x2E, 0x31, 0x38), Color.FromRgb(0x20, 0x22, 0x27));
    public static readonly IBrush ButtonHover = Vertical(Color.FromRgb(0x38, 0x3C, 0x45), Color.FromRgb(0x27, 0x2A, 0x31));

    /// <summary>A panel's face: a touch lighter at the top, as the D-50's brushed sections are.</summary>
    public static readonly IBrush Panel = Vertical(Color.FromArgb(0xF0, 0x1C, 0x1E, 0x24), Color.FromArgb(0xF0, 0x15, 0x16, 0x1B));

    /// <summary>The LCD: deep blue glass, lit from above.</summary>
    public static readonly IBrush Lcd = Vertical(Color.FromRgb(0x0D, 0x2C, 0x52), Color.FromRgb(0x06, 0x16, 0x2C));
    public static readonly IBrush LcdBorder = new SolidColorBrush(Color.FromRgb(0x1E, 0x6F, 0xB0));
    public static readonly IBrush LcdText = new SolidColorBrush(Color.FromRgb(0xA8, 0xE2, 0xFF));
    public static readonly IBrush LcdDim = new SolidColorBrush(Color.FromRgb(0x4F, 0x8F, 0xC4));

    /// <summary>The charcoal behind every window: a soft light from the top centre falling off to
    /// near-black at the edges - MagSID-Ultra's backdrop, drawn instead of loaded.</summary>
    public static readonly IBrush Backdrop = new RadialGradientBrush
    {
        Center = new RelativePoint(0.5, 0.0, RelativeUnit.Relative),
        GradientOrigin = new RelativePoint(0.5, 0.0, RelativeUnit.Relative),
        RadiusX = new RelativeScalar(0.9, RelativeUnit.Relative),
        RadiusY = new RelativeScalar(1.1, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Color.FromRgb(0x20, 0x22, 0x28), 0.0),
            new GradientStop(Color.FromRgb(0x12, 0x13, 0x17), 0.55),
            new GradientStop(Color.FromRgb(0x08, 0x09, 0x0B), 1.0),
        },
    };

    private static readonly IBrush BevelHighlight = new SolidColorBrush(Color.FromArgb(0x4A, 0xE8, 0xF0, 0xFF));
    private static readonly IBrush BevelShadow = new SolidColorBrush(Color.FromArgb(0x9C, 0x00, 0x00, 0x00));

    /// <summary>Segoe UI where there is one, as WinForms uses; the system's own font elsewhere.</summary>
    public static readonly FontFamily UiFont = new("Segoe UI, Inter, Helvetica Neue, Arial, sans-serif");
    public static readonly FontFamily MonoFont = new("Consolas, Menlo, DejaVu Sans Mono, monospace");

    /// <summary>9 points: WinForms' default font size, in Avalonia's pixels.</summary>
    public const double FontSize = 12;
    public const double MonoSize = 12.5;

    private static IBrush Vertical(Color top, Color bottom) => new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(top, 0), new GradientStop(bottom, 1) },
    };

    /// <summary>A soft light around a control, in the accent.</summary>
    public static IEffect GlowEffect(double blur, double opacity) =>
        new DropShadowEffect { Color = GlowColour, BlurRadius = blur, OffsetX = 0, OffsetY = 0, Opacity = opacity };

    /// <summary>A quiet one-pixel light/shadow rim, so a panel sits naturally on the backdrop;
    /// inset reverses it for wells such as the log and the spectrum.</summary>
    public static Border Bevel(Border frame, bool inset = false)
    {
        if (frame.Child is { } content)
        {
            // The rim sits on the frame's edge, outside the content's padding: the padding moves
            // onto an inner border, so the lines run round the panel, not through what it holds.
            frame.Child = null;
            var inner = new Border { Padding = frame.Padding, Child = content };
            frame.Padding = new Thickness(0);
            var rim = new Grid { ClipToBounds = true, Children = { inner } };
            rim.Children.Add(new Border
            {
                BorderBrush = inset ? BevelShadow : BevelHighlight,
                BorderThickness = new Thickness(1, 1, 0, 0),
                CornerRadius = frame.CornerRadius,
                IsHitTestVisible = false,
            });
            rim.Children.Add(new Border
            {
                BorderBrush = inset ? BevelHighlight : BevelShadow,
                BorderThickness = new Thickness(0, 0, 1, 1),
                CornerRadius = frame.CornerRadius,
                IsHitTestVisible = false,
            });
            frame.Child = rim;
        }

        frame.BoxShadow = inset ? new BoxShadows() : BoxShadows.Parse("0 1 3 0 #66000000");
        return frame;
    }

    public static void Apply(Application app)
    {
        // Fluent sizes its controls from these; its defaults make every field and button half as
        // big again as a compact tool wants.
        app.Resources["ControlContentThemeFontSize"] = FontSize;
        app.Resources["ControlContentThemeFontFamily"] = UiFont;
        app.Resources["ContentControlThemeFontFamily"] = UiFont;
        app.Resources["TextControlThemeMinHeight"] = 22.0;
        app.Resources["TextControlThemePadding"] = new Thickness(5, 2, 5, 2);
        app.Resources["ButtonPadding"] = new Thickness(8, 3, 8, 3);
        app.Resources["ComboBoxMinHeight"] = 22.0;
        app.Resources["MenuFlyoutItemThemePadding"] = new Thickness(10, 4, 10, 4);
        app.Resources["MenuFlyoutPresenterThemePadding"] = new Thickness(0, 3, 0, 3);
        app.Resources["MenuFlyoutPresenterBackground"] = Field;
        app.Resources["MenuFlyoutPresenterBorderBrush"] = Border;
        app.Resources["FlyoutPresenterBackground"] = Field;
        app.Resources["FlyoutBorderThemeBrush"] = Border;
        app.Resources["MenuFlyoutItemBackgroundPointerOver"] = ButtonHover;
        app.Resources["MenuFlyoutItemBackgroundPressed"] = Button;
        app.Resources["ComboBoxDropDownBackground"] = Field;
        app.Resources["ComboBoxDropDownBorderBrush"] = Border;
        app.Resources["ComboBoxItemBackgroundPointerOver"] = ButtonHover;
        app.Resources["ComboBoxItemBackgroundSelected"] = Selection;
        app.Resources["ComboBoxItemBackgroundSelectedPointerOver"] = Selection;
        app.Resources["ToolTipBackground"] = Field;
        app.Resources["ToolTipBorderBrush"] = Border;
        app.Resources["ToolTipForeground"] = Body;
        app.Resources["ToolTipContentThemeFontSize"] = FontSize;
        app.Resources["SystemControlHighlightListAccentLowBrush"] = Selection;
        app.Resources["SystemControlHighlightListAccentMediumBrush"] = Selection;
        app.Resources["SystemControlHighlightListAccentHighBrush"] = Selection;
        app.Resources["TextControlSelectionHighlightColor"] = Selection;

        // Every window, the main one and each dialog: Is, not OfType, so subclasses match too.
        var window = new Style(x => x.Is<Window>())
        {
            Setters =
            {
                new Setter(TemplatedControl.FontFamilyProperty, UiFont),
                new Setter(TemplatedControl.FontSizeProperty, FontSize),
                new Setter(TemplatedControl.ForegroundProperty, Body),
                new Setter(TemplatedControl.BackgroundProperty, Backdrop),
            },
        };
        if (AppIcon() is { } icon)
            window.Setters.Add(new Setter(Window.IconProperty, icon));
        app.Styles.Add(window);

        // Windows draws the title bar itself, white unless asked.
        if (OperatingSystem.IsWindows())
            Window.WindowOpenedEvent.AddClassHandler<Window>((opened, _) => DarkTitleBar(opened));

        // Buttons and toggles: a flat face, a thin border, a restrained glow under the pointer.
        foreach (var type in new[] { typeof(Button), typeof(ToggleButton) })
        {
            app.Styles.Add(Of(type, "",
                (TemplatedControl.BackgroundProperty, Button),
                (TemplatedControl.ForegroundProperty, Body),
                (TemplatedControl.BorderBrushProperty, Border),
                (TemplatedControl.BorderThicknessProperty, new Thickness(1)),
                (TemplatedControl.CornerRadiusProperty, new CornerRadius(3)),
                (TemplatedControl.PaddingProperty, new Thickness(8, 3, 8, 3)),
                (ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Center),
                (ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center),
                (Layoutable.MinHeightProperty, 0.0)));
            app.Styles.Add(Of(type, ":pointerover", (Visual.EffectProperty, GlowEffect(8, 0.35))));
            foreach (string state in new[] { ":pointerover", ":pressed" })
            {
                app.Styles.Add(Part(type, state, "PART_ContentPresenter",
                    (ContentPresenter.BackgroundProperty, ButtonHover),
                    (ContentPresenter.BorderBrushProperty, Border),
                    (ContentPresenter.ForegroundProperty, Body)));
            }
            app.Styles.Add(Part(type, ":disabled", "PART_ContentPresenter",
                (ContentPresenter.BackgroundProperty, Field),
                (ContentPresenter.BorderBrushProperty, Button),
                (ContentPresenter.ForegroundProperty, Subtitle)));
        }
        foreach (string state in new[] { ":checked", ":checked:pointerover", ":checked:pressed" })
        {
            app.Styles.Add(Part(typeof(ToggleButton), state, "PART_ContentPresenter",
                (ContentPresenter.BackgroundProperty, Selection),
                (ContentPresenter.BorderBrushProperty, Glow),
                (ContentPresenter.ForegroundProperty, Bright)));
        }
        app.Styles.Add(Of(typeof(ToggleButton), ":checked", (Visual.EffectProperty, GlowEffect(14, 0.85))));

        // The main actions (Convert, Optimize & Convert, a dialog's usual answer), and a command
        // that is running or playing: lit as a chosen toggle is.
        foreach (string cls in new[] { ".accent", ".active" })
        {
            foreach (string state in new[] { "", ":pointerover", ":pressed" })
            {
                app.Styles.Add(Part(typeof(Button), cls + state, "PART_ContentPresenter",
                    (ContentPresenter.BackgroundProperty, state == "" ? Selection : ButtonHover),
                    (ContentPresenter.BorderBrushProperty, Title),
                    (ContentPresenter.ForegroundProperty, Bright)));
            }
        }
        app.Styles.Add(Of(typeof(Button), ".active", (Visual.EffectProperty, GlowEffect(14, 0.85))));
        app.Styles.Add(Part(typeof(Button), ".accent:disabled", "PART_ContentPresenter",
            (ContentPresenter.BackgroundProperty, Field),
            (ContentPresenter.BorderBrushProperty, Button),
            (ContentPresenter.ForegroundProperty, Subtitle)));

        // Toolbar buttons: flat until the pointer is on them.
        app.Styles.Add(Of(typeof(Button), ".strip",
            (TemplatedControl.BackgroundProperty, Brushes.Transparent),
            (TemplatedControl.BorderBrushProperty, Brushes.Transparent)));

        // On/off switches: no frame, an LED that is lit when on, the name grey when off.
        app.Styles.Add(Of(typeof(ToggleButton), ".switch",
            (TemplatedControl.BackgroundProperty, Brushes.Transparent),
            (TemplatedControl.BorderBrushProperty, Brushes.Transparent),
            (TemplatedControl.ForegroundProperty, Subtitle),
            (TemplatedControl.PaddingProperty, new Thickness(4, 2, 6, 2))));
        app.Styles.Add(Of(typeof(ToggleButton), ".switch:checked", (Visual.EffectProperty, null!)));
        foreach (string state in new[] { ":pointerover", ":pressed", ":checked:pointerover", ":checked:pressed" })
        {
            app.Styles.Add(Part(typeof(ToggleButton), ".switch" + state, "PART_ContentPresenter",
                (ContentPresenter.BackgroundProperty, ButtonHover),
                (ContentPresenter.BorderBrushProperty, Brushes.Transparent),
                (ContentPresenter.ForegroundProperty, Body)));
        }
        app.Styles.Add(Part(typeof(ToggleButton), ".switch:checked", "PART_ContentPresenter",
            (ContentPresenter.BackgroundProperty, Brushes.Transparent),
            (ContentPresenter.BorderBrushProperty, Brushes.Transparent),
            (ContentPresenter.ForegroundProperty, Body)));
        app.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("switch").Descendant().OfType<Ellipse>())
        {
            Setters =
            {
                new Setter(Shape.StrokeProperty, Subtitle),
                new Setter(Shape.StrokeThicknessProperty, 1.0),
                new Setter(Shape.FillProperty, Brushes.Transparent),
            },
        });
        app.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("switch").Class(":checked").Descendant().OfType<Ellipse>())
        {
            Setters =
            {
                new Setter(Shape.StrokeProperty, Glow),
                new Setter(Shape.FillProperty, Glow),
                new Setter(Visual.EffectProperty, GlowEffect(10, 1.0)),
            },
        });

        // A choice of segments (Stereo | Mono, On | Off): the ones not chosen are quiet, and the
        // chosen one is drawn over its neighbours so all of its frame shows.
        app.Styles.Add(Of(typeof(ToggleButton), ".segment",
            (TemplatedControl.BackgroundProperty, Field),
            (TemplatedControl.ForegroundProperty, Subtitle),
            (TemplatedControl.CornerRadiusProperty, new CornerRadius(0)),
            (TemplatedControl.PaddingProperty, new Thickness(12, 3, 12, 3))));
        app.Styles.Add(Of(typeof(ToggleButton), ".segment:checked", (Visual.ZIndexProperty, 1)));

        // Text fields: a dark box with a thin border, blue where the caret is.
        app.Styles.Add(Of(typeof(TextBox), "",
            (TemplatedControl.BackgroundProperty, Field),
            (TemplatedControl.BorderBrushProperty, Border),
            (TemplatedControl.BorderThicknessProperty, new Thickness(1)),
            (TemplatedControl.CornerRadiusProperty, new CornerRadius(2)),
            (TemplatedControl.PaddingProperty, new Thickness(5, 2, 5, 2)),
            (TextBox.VerticalContentAlignmentProperty, VerticalAlignment.Center),
            (TextBox.SelectionBrushProperty, Selection),
            (TextBox.CaretBrushProperty, Title),
            (Layoutable.MinHeightProperty, 0.0)));
        app.Styles.Add(Of(typeof(TextBox), ".num", (TextBox.TextAlignmentProperty, TextAlignment.Center)));
        foreach (var (state, border) in new[] { (":pointerover", Border), (":focus", Title) })
        {
            app.Styles.Add(Part(typeof(TextBox), state, "PART_BorderElement",
                (Avalonia.Controls.Border.BackgroundProperty, Field),
                (Avalonia.Controls.Border.BorderBrushProperty, border),
                (Avalonia.Controls.Border.BorderThicknessProperty, new Thickness(1))));
        }
        app.Styles.Add(Of(typeof(TextBox), ":focus", (Visual.EffectProperty, GlowEffect(6, 0.45))));
        app.Styles.Add(Part(typeof(TextBox), ":disabled", "PART_BorderElement",
            (Avalonia.Controls.Border.BackgroundProperty, Field),
            (Avalonia.Controls.Border.BorderBrushProperty, Button)));
        app.Styles.Add(Of(typeof(TextBox), ":disabled", (TemplatedControl.ForegroundProperty, Subtitle)));

        // The log and other read-only text: a well, no border of its own, no focus glow.
        app.Styles.Add(Of(typeof(TextBox), ".well",
            (TemplatedControl.BackgroundProperty, Brushes.Transparent),
            (TemplatedControl.BorderThicknessProperty, new Thickness(0)),
            (TemplatedControl.FontFamilyProperty, MonoFont),
            (TemplatedControl.FontSizeProperty, MonoSize),
            (TemplatedControl.ForegroundProperty, Mono)));
        foreach (string state in new[] { ":pointerover", ":focus", ":disabled" })
        {
            app.Styles.Add(Part(typeof(TextBox), ".well" + state, "PART_BorderElement",
                (Avalonia.Controls.Border.BackgroundProperty, Brushes.Transparent),
                (Avalonia.Controls.Border.BorderThicknessProperty, new Thickness(0))));
        }
        app.Styles.Add(Of(typeof(TextBox), ".well:focus", (Visual.EffectProperty, null!)));

        // Drop-down lists the same as the fields.
        app.Styles.Add(Of(typeof(ComboBox), "",
            (TemplatedControl.BackgroundProperty, Field),
            (TemplatedControl.BorderBrushProperty, Border),
            (TemplatedControl.BorderThicknessProperty, new Thickness(1)),
            (TemplatedControl.CornerRadiusProperty, new CornerRadius(2)),
            (TemplatedControl.PaddingProperty, new Thickness(6, 2, 4, 2)),
            (Layoutable.MinHeightProperty, 0.0)));
        foreach (string state in new[] { ":pointerover", ":pressed", ":focus" })
        {
            app.Styles.Add(Part(typeof(ComboBox), state, "Background",
                (Avalonia.Controls.Border.BackgroundProperty, Field),
                (Avalonia.Controls.Border.BorderBrushProperty, state == ":pointerover" ? Border : Title)));
        }
        app.Styles.Add(Of(typeof(ComboBox), ":focus", (Visual.EffectProperty, GlowEffect(6, 0.45))));

        // Progress: a slim glowing bar in a dark track.
        app.Styles.Add(Of(typeof(ProgressBar), "",
            (TemplatedControl.BackgroundProperty, Field),
            (TemplatedControl.ForegroundProperty, Glow),
            (Layoutable.MinHeightProperty, 0.0),
            (Layoutable.HeightProperty, 6.0),
            (TemplatedControl.CornerRadiusProperty, new CornerRadius(3)),
            (Visual.EffectProperty, GlowEffect(8, 0.6))));

        // List rows (Report History): the selection in the accent's dark blue.
        foreach (string state in new[] { ":selected", ":selected:pointerover", ":selected:focus" })
        {
            app.Styles.Add(Part(typeof(ListBoxItem), state, "PART_ContentPresenter",
                (ContentPresenter.BackgroundProperty, Selection),
                (ContentPresenter.ForegroundProperty, Bright)));
        }
        app.Styles.Add(Part(typeof(ListBoxItem), ":pointerover", "PART_ContentPresenter",
            (ContentPresenter.BackgroundProperty, new SolidColorBrush(Color.FromArgb(0x30, 0x4F, 0xC3, 0xFF)))));
        app.Styles.Add(Of(typeof(ListBoxItem), "",
            (TemplatedControl.PaddingProperty, new Thickness(0)),
            (Layoutable.MinHeightProperty, 0.0)));
        app.Styles.Add(Of(typeof(ListBox), "",
            (TemplatedControl.BackgroundProperty, Brushes.Transparent),
            (TemplatedControl.BorderThicknessProperty, new Thickness(0))));

        app.Styles.Add(Of(typeof(MenuItem), "",
            (TemplatedControl.FontSizeProperty, FontSize),
            (TemplatedControl.ForegroundProperty, Body)));
        app.Styles.Add(Of(typeof(ScrollBar), "",
            (TemplatedControl.BackgroundProperty, Brushes.Transparent)));
        app.Styles.Add(Of(typeof(GridSplitter), "",
            (TemplatedControl.BackgroundProperty, Brushes.Transparent)));
    }

    /// <summary>A dark caption on Windows 10 20H1+ (attribute 20, 19 before it), and on Windows 11
    /// the backdrop's own colour; a Windows that does not know an attribute just ignores it.</summary>
    private static void DarkTitleBar(Window window)
    {
        if (window.TryGetPlatformHandle()?.Handle is not { } handle)
            return;

        int enabled = 1;
        if (DwmSetWindowAttribute(handle, 20, ref enabled, sizeof(int)) != 0)
            DwmSetWindowAttribute(handle, 19, ref enabled, sizeof(int));
        int caption = 0x00151312; // 0x00BBGGRR: #121315
        int text = 0x00DED2D2;
        DwmSetWindowAttribute(handle, 35, ref caption, sizeof(int));
        DwmSetWindowAttribute(handle, 36, ref text, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>app.ico, embedded; null if it is missing, so a build without it still runs.</summary>
    public static WindowIcon? AppIcon()
    {
        using var stream = typeof(AppTheme).Assembly.GetManifestResourceStream("AdpcmOptimizer.app.ico");
        return stream is null ? null : new WindowIcon(stream);
    }

    /// <summary>The icon's largest frame as a picture (the logo in the header and in About).
    /// Every frame of app.ico is a PNG, so the biggest one is read straight out of the ICO.</summary>
    public static Avalonia.Media.Imaging.Bitmap? AppIconImage()
    {
        using var stream = typeof(AppTheme).Assembly.GetManifestResourceStream("AdpcmOptimizer.app.ico");
        if (stream is null)
            return null;
        using var reader = new BinaryReader(stream);
        reader.ReadUInt16();
        reader.ReadUInt16();
        int count = reader.ReadUInt16();
        int bestSize = 0, bestLength = 0, bestOffset = 0;
        for (int i = 0; i < count; i++)
        {
            int width = reader.ReadByte();
            reader.ReadBytes(7);
            int length = reader.ReadInt32();
            int offset = reader.ReadInt32();
            width = width == 0 ? 256 : width;
            if (width > bestSize)
                (bestSize, bestLength, bestOffset) = (width, length, offset);
        }
        if (bestLength <= 0)
            return null;
        stream.Position = bestOffset;
        return new Avalonia.Media.Imaging.Bitmap(new MemoryStream(reader.ReadBytes(bestLength)));
    }

    private static Style Of(Type type, string state, params (AvaloniaProperty Property, object? Value)[] setters)
    {
        var style = new Style(x => Select(x.OfType(type), state));
        foreach (var (property, value) in setters)
            style.Setters.Add(new Setter(property, value));
        return style;
    }

    private static Style Part(Type type, string state, string part, params (AvaloniaProperty Property, object? Value)[] setters)
    {
        var style = new Style(x => Select(x.OfType(type), state).Template().Name(part));
        foreach (var (property, value) in setters)
            style.Setters.Add(new Setter(property, value));
        return style;
    }

    /// <summary>Adds <paramref name="state"/>'s classes: ".switch:checked" is the class "switch"
    /// and the pseudo-class ":checked".</summary>
    private static Selector Select(Selector selector, string state)
    {
        foreach (Match part in Regex.Matches(state, @"([.:])([^.:]+)"))
            selector = selector.Class(part.Groups[1].Value == ":" ? ":" + part.Groups[2].Value : part.Groups[2].Value);
        return selector;
    }
}
