using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace AdpcmOptimizer.App;

/// <summary>
/// The building blocks every window is made of: bevelled section panels with a blue heading (as
/// the D-50's DCO / LFO / VCF groups), rows of a label and its fields, LED switches, segment
/// choices, and the small text styles.
/// </summary>
internal static class Ui
{
    /// <summary>The label column's shared width group: every section's labels line up.</summary>
    public const string LabelColumn = "label";

    /// <summary>A section heading: blue capitals.</summary>
    public static TextBlock Heading(string title) => new()
    {
        Text = title.ToUpperInvariant(),
        Foreground = AppTheme.Title,
        FontWeight = FontWeight.Bold,
        FontSize = 12.5,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>A panel: the heading in blue capitals over a glowing hairline, then the content.</summary>
    public static Border Section(string title, Control content, Control? headerExtra = null) =>
        Section(Heading(title), content, headerExtra);

    /// <summary>A panel whose heading can change (the log pane's LOG / A/B SPECTRUM); the content
    /// fills whatever height the panel is given.</summary>
    public static Border Section(TextBlock heading, Control content, Control? headerExtra = null)
    {
        var headerRow = new DockPanel { LastChildFill = false };
        headerRow.Children.Add(heading);
        if (headerExtra is not null)
        {
            DockPanel.SetDock(headerExtra, Dock.Right);
            headerRow.Children.Add(headerExtra);
        }

        var rule = new Border
        {
            Height = 1,
            Margin = new Thickness(0, 4, 0, 8),
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(AppTheme.GlowColour, 0),
                    new GradientStop(Color.FromArgb(0x50, 0x2E, 0xA8, 0xFF), 0.45),
                    new GradientStop(Color.FromArgb(0x00, 0x2E, 0xA8, 0xFF), 1),
                },
            },
            Effect = AppTheme.GlowEffect(6, 0.8),
        };

        var layout = new DockPanel();
        DockPanel.SetDock(headerRow, Dock.Top);
        DockPanel.SetDock(rule, Dock.Top);
        layout.Children.Add(headerRow);
        layout.Children.Add(rule);
        layout.Children.Add(content);

        return AppTheme.Bevel(new Border
        {
            Background = AppTheme.Panel,
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(12, 9, 12, 11),
            Margin = new Thickness(0, 0, 0, 10),
            Child = layout,
        });
    }

    /// <summary>A sunken well on the darkest surface, for the log and the charts.</summary>
    public static Border Well(Control content) => AppTheme.Bevel(new Border
    {
        Background = AppTheme.Canvas,
        CornerRadius = new CornerRadius(3),
        Padding = new Thickness(6, 4, 2, 4),
        Child = content,
    }, inset: true);

    /// <summary>A read-only monospace log.</summary>
    public static TextBox LogBox()
    {
        var box = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            VerticalContentAlignment = VerticalAlignment.Top,
        };
        box.Classes.Add("well");
        return box;
    }

    /// <summary>A grid of label/value rows, its label column shared with every other section's.</summary>
    public static Grid Rows()
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions { new(GridLength.Auto) { SharedSizeGroup = LabelColumn }, new(GridLength.Star) } };
        return grid;
    }

    /// <summary>Adds a row: the label, and the parts laid out left to right after it.</summary>
    public static void AddRow(Grid grid, string label, params Control[] parts) =>
        AddRow(grid, label, Inline(parts));

    public static void AddRow(Grid grid, string label, Control value)
    {
        int row = grid.RowDefinitions.Count;
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

        var text = new TextBlock
        {
            Text = label,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 3, 18, 3),
        };
        Grid.SetRow(text, row);
        grid.Children.Add(text);

        value.Margin = new Thickness(0, 3);
        Grid.SetRow(value, row);
        Grid.SetColumn(value, 1);
        grid.Children.Add(value);
    }

    /// <summary>A row with no label, spanning the whole width (a live hint).</summary>
    public static void AddFullRow(Grid grid, Control value)
    {
        int row = grid.RowDefinitions.Count;
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        value.Margin = new Thickness(0, 3);
        Grid.SetRow(value, row);
        Grid.SetColumnSpan(value, 2);
        grid.Children.Add(value);
    }

    /// <summary>Fields, captions, switches and hints left to right; a caption sits close to the
    /// field after it, and each group keeps its distance from the next.</summary>
    public static StackPanel Inline(params Control[] parts)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Control? previous = null;
        foreach (var part in parts)
        {
            double left = previous switch
            {
                null => 0,
                TextBlock => 6,
                _ when part is TextBlock => 18,
                _ => 8,
            };
            part.Margin = new Thickness(left, 0, 0, 0);
            part.VerticalAlignment = VerticalAlignment.Center;
            panel.Children.Add(part);
            previous = part;
        }
        return panel;
    }

    /// <summary>A path field that fills the row, with its buttons after it.</summary>
    public static DockPanel PathRow(TextBox field, params Control[] buttons)
    {
        var dock = new DockPanel();
        for (int i = buttons.Length - 1; i >= 0; i--)
        {
            buttons[i].Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(buttons[i], Dock.Right);
            dock.Children.Add(buttons[i]);
        }
        dock.Children.Add(field);
        return dock;
    }

    public static TextBox Field(double width, string text = "", bool numeric = true)
    {
        var box = new TextBox { Width = width, Text = text };
        if (numeric)
            box.Classes.Add("num");
        return box;
    }

    public static TextBox PathField() => new() { MinWidth = 280, HorizontalAlignment = HorizontalAlignment.Stretch };

    public static TextBlock Caption(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center };

    public static TextBlock Hint(string text) => new() { Text = text, Foreground = AppTheme.Subtitle, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>An on/off switch: an LED, lit when on, and its name.</summary>
    public static ToggleButton Switch(string text, bool on = false)
    {
        var toggle = new ToggleButton
        {
            IsChecked = on,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 7,
                Children =
                {
                    new Ellipse { Width = 9, Height = 9, VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center },
                },
            },
        };
        toggle.Classes.Add("switch");
        return toggle;
    }

    /// <summary>Segments that act as one choice (Stereo | Mono): exactly one is chosen, and
    /// clicking the chosen one again keeps it.</summary>
    public static StackPanel Segments(params ToggleButton[] choices)
    {
        foreach (var choice in choices)
        {
            choice.Classes.Add("segment");
            choice.IsCheckedChanged += (_, _) =>
            {
                if (choice.IsChecked == true)
                {
                    foreach (var other in choices)
                        if (!ReferenceEquals(other, choice))
                            other.IsChecked = false;
                }
                else if (choices.All(c => c.IsChecked != true))
                {
                    choice.IsChecked = true;
                }
            };
        }
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        for (int i = 0; i < choices.Length; i++)
        {
            choices[i].Margin = new Thickness(i == 0 ? 0 : -1, 0, 0, 0);
            choices[i].CornerRadius = new CornerRadius(i == 0 ? 3 : 0, i == choices.Length - 1 ? 3 : 0, i == choices.Length - 1 ? 3 : 0, i == 0 ? 3 : 0);
            panel.Children.Add(choices[i]);
        }
        return panel;
    }

    public static ToggleButton Segment(string text, bool on = false) => new() { Content = text, IsChecked = on };

    public static Button Button(string text, string? glyph = null, string? tip = null)
    {
        var button = new Button { Content = glyph is null ? text : Icons.WithText(glyph, text) };
        if (tip is not null)
            ToolTip.SetTip(button, tip);
        return button;
    }

    public static bool On(ToggleButton toggle) => toggle.IsChecked == true;

    public static string Invariant(double value) => value.ToString(CultureInfo.InvariantCulture);

    public static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);

    public static int ParseInt(string? text, int fallback, int min, int max) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? Math.Clamp(value, min, max) : fallback;

    public static double ParseDouble(string? text, double fallback) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : fallback;

    /// <summary>For fields where a wrong value would silently change what gets encoded: fail loudly.</summary>
    public static int ParseIntStrict(string? text, int min, int max, string fieldLabel)
    {
        if (!int.TryParse((text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) || value < min || value > max)
            throw new FormatException($"{fieldLabel} must be a whole number between {min} and {max}.");
        return value;
    }

    public static double ParseDoubleStrict(string? text, string fieldLabel)
    {
        if (!double.TryParse((text ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || double.IsNaN(value) || double.IsInfinity(value))
            throw new FormatException($"\"{fieldLabel}\" must be a number (use '.' as the decimal separator).");
        return value;
    }
}
