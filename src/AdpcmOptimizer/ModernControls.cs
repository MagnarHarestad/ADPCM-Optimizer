using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AdpcmOptimizer;

internal static class Shapes
{
    public static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0.5f)
        {
            path.AddRectangle(r);
            return path;
        }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

/// <summary>
/// TextBox whose 1px border follows the dark theme: idle grey, lighter on hover, accent while
/// focused (same states as MagSpriteEd's number box). The native FixedSingle border is drawn by
/// Windows in the non-client area, so it's repainted over after every WM_NCPAINT.
/// </summary>
internal class DarkTextBox : TextBox
{
    private const int WM_NCPAINT = 0x0085;
    private bool _hover;

    public DarkTextBox()
    {
        BorderStyle = BorderStyle.FixedSingle;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // A few pixels of inner padding so text doesn't sit hard against the left border.
        const int EM_SETMARGINS = 0x00D3, EC_LEFTMARGIN = 0x1, EC_RIGHTMARGIN = 0x2;
        int margin = LogicalToDeviceUnits(4);
        DarkTheme.NativeMethods.SendMessage(Handle, EM_SETMARGINS, (IntPtr)(EC_LEFTMARGIN | EC_RIGHTMARGIN), (IntPtr)(margin | (margin << 16)));
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == WM_NCPAINT)
            PaintBorder();
    }

    private void PaintBorder()
    {
        if (!IsHandleCreated || BorderStyle != BorderStyle.FixedSingle)
            return;

        IntPtr hdc = DarkTheme.NativeMethods.GetWindowDC(Handle);
        if (hdc == IntPtr.Zero)
            return;
        try
        {
            using var g = Graphics.FromHdc(hdc);
            var color = !Enabled ? DarkTheme.Divider
                : Focused ? DarkTheme.Accent
                : _hover ? DarkTheme.ControlBorderHover
                : DarkTheme.ControlBorder;
            using var pen = new Pen(color);
            g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }
        finally
        {
            DarkTheme.NativeMethods.ReleaseDC(Handle, hdc);
        }
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); PaintBorder(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); PaintBorder(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); PaintBorder(); }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; PaintBorder(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; PaintBorder(); }
}

/// <summary>
/// ComboBox whose frame and drop-down button follow the dark theme. WinForms' own flat combo
/// painting always fills the drop-down button with the light system Control colour, so the
/// button and border are repainted over it after every WM_PAINT: dark button with a muted
/// chevron, and the same idle/hover/focus border states as <see cref="DarkTextBox"/>.
/// </summary>
internal sealed class DarkComboBox : ComboBox
{
    private const int WM_PAINT = 0x000F;
    private bool _hover;

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == WM_PAINT)
            PaintChrome();
    }

    private void PaintChrome()
    {
        if (!IsHandleCreated)
            return;

        using var g = CreateGraphics();
        int buttonWidth = SystemInformation.VerticalScrollBarWidth + LogicalToDeviceUnits(2);
        var button = new Rectangle(Width - buttonWidth - 1, 1, buttonWidth, Height - 2);
        using (var back = new SolidBrush(DarkTheme.ControlBackground))
            g.FillRectangle(back, button);

        g.SmoothingMode = SmoothingMode.AntiAlias;
        float cx = button.X + button.Width / 2f, cy = button.Y + button.Height / 2f;
        float s = LogicalToDeviceUnits(4);
        using (var chevron = new Pen(Enabled ? DarkTheme.MutedText : DarkTheme.DisabledText, LogicalToDeviceUnits(1) * 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            g.DrawLines(chevron, new[] { new PointF(cx - s, cy - s / 2), new PointF(cx, cy + s / 2), new PointF(cx + s, cy - s / 2) });
        g.SmoothingMode = SmoothingMode.None;

        var border = !Enabled ? DarkTheme.Divider
            : (Focused || DroppedDown) ? DarkTheme.Accent
            : _hover ? DarkTheme.ControlBorderHover
            : DarkTheme.ControlBorder;
        using var pen = new Pen(border);
        g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        // For an editable combo the mouse "leaves" into its own child edit box; only drop the
        // hover state once the pointer is really outside the whole control.
        if (!ClientRectangle.Contains(PointToClient(Cursor.Position)))
        {
            _hover = false;
            Invalidate();
        }
    }
    protected override void OnDropDownClosed(EventArgs e) { base.OnDropDownClosed(e); Invalidate(); }
}

/// <summary>The app's own multi-size icon, embedded in the assembly (see the .csproj).</summary>
internal static class AppIcon
{
    public static Icon? Load(int size = 0)
    {
        using var stream = typeof(AppIcon).Assembly.GetManifestResourceStream("AdpcmOptimizer.app.ico");
        if (stream is null)
            return null;
        return size > 0 ? new Icon(stream, size, size) : new Icon(stream);
    }
}

/// <summary>
/// Custom-drawn check box: rounded dark box that fills with the accent colour and a white tick
/// when checked. Behaviour (Checked, CheckedChanged, keyboard, AutoSize) is the stock CheckBox's.
/// </summary>
internal sealed class DarkCheckBox : CheckBox
{
    private const int Box = 14, Gap = 6;
    private bool _hover;

    public DarkCheckBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    public override Size GetPreferredSize(Size proposedSize) => ToggleGlyph.PreferredSize(this, Box, Gap);

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var box = new RectangleF(Padding.Left + 0.5f, (Height - Box) / 2f + 0.5f, Box - 1, Box - 1);
        bool on = Checked;
        Color fill = on ? (!Enabled ? DarkTheme.Divider : _hover ? DarkTheme.AccentHover : DarkTheme.Accent) : DarkTheme.ControlBackground;
        Color border = on ? fill : !Enabled ? DarkTheme.Divider : (_hover || Focused) ? DarkTheme.ControlBorderHover : DarkTheme.ControlBorder;

        using (var path = Shapes.RoundedRect(box, 3f))
        using (var brush = new SolidBrush(fill))
        using (var pen = new Pen(border))
        {
            g.FillPath(brush, path);
            g.DrawPath(pen, path);
        }

        if (on)
        {
            using var tick = new Pen(Enabled ? Color.White : DarkTheme.MutedText, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawLines(tick, new[]
            {
                new PointF(box.X + 3.2f, box.Y + 6.8f),
                new PointF(box.X + 5.6f, box.Y + 9.3f),
                new PointF(box.X + 10.2f, box.Y + 3.9f),
            });
        }

        ToggleGlyph.DrawText(this, g, Box, Gap);
    }
}

/// <summary>Custom-drawn radio button: dark ring that turns accent with an inner dot when selected.</summary>
internal sealed class DarkRadioButton : RadioButton
{
    private const int Box = 14, Gap = 6;
    private bool _hover;

    public DarkRadioButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    public override Size GetPreferredSize(Size proposedSize) => ToggleGlyph.PreferredSize(this, Box, Gap);

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var ring = new RectangleF(Padding.Left + 0.5f, (Height - Box) / 2f + 0.5f, Box - 1, Box - 1);
        bool on = Checked;
        Color accent = !Enabled ? DarkTheme.Divider : _hover ? DarkTheme.AccentHover : DarkTheme.Accent;
        Color border = on ? accent : !Enabled ? DarkTheme.Divider : (_hover || Focused) ? DarkTheme.ControlBorderHover : DarkTheme.ControlBorder;

        using (var back = new SolidBrush(DarkTheme.ControlBackground))
            g.FillEllipse(back, ring);
        using (var pen = new Pen(border, on ? 1.6f : 1f))
            g.DrawEllipse(pen, ring);

        if (on)
        {
            var dot = RectangleF.Inflate(ring, -3.6f, -3.6f);
            using var brush = new SolidBrush(accent);
            g.FillEllipse(brush, dot);
        }

        ToggleGlyph.DrawText(this, g, Box, Gap);
    }
}

internal static class ToggleGlyph
{
    private const TextFormatFlags Flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;

    public static Size PreferredSize(ButtonBase control, int box, int gap)
    {
        var text = string.IsNullOrEmpty(control.Text) ? Size.Empty : TextRenderer.MeasureText(control.Text, control.Font, Size.Empty, Flags);
        int width = control.Padding.Horizontal + box + (text.Width > 0 ? gap + text.Width + 2 : 0);
        int height = control.Padding.Vertical + Math.Max(box, text.Height) + 6;
        return new Size(width, height);
    }

    public static void DrawText(ButtonBase control, Graphics g, int box, int gap)
    {
        if (string.IsNullOrEmpty(control.Text))
            return;
        int x = control.Padding.Left + box + gap;
        var bounds = new Rectangle(x, 0, Math.Max(0, control.Width - x), control.Height);
        TextRenderer.DrawText(g, control.Text, control.Font, bounds,
            control.Enabled ? control.ForeColor : DarkTheme.DisabledText, Flags | TextFormatFlags.EndEllipsis);
    }
}

/// <summary>Slim rounded progress bar: dark track with an accent fill, no chrome.</summary>
internal sealed class FlatProgressBar : Control
{
    private int _minimum, _maximum = 100, _value;

    public FlatProgressBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        Height = 6;
    }

    [DefaultValue(0)]
    public int Minimum
    {
        get => _minimum;
        set { _minimum = value; if (_maximum < value) _maximum = value; Value = _value; Invalidate(); }
    }

    [DefaultValue(100)]
    public int Maximum
    {
        get => _maximum;
        set { _maximum = value; if (_minimum > value) _minimum = value; Value = _value; Invalidate(); }
    }

    [DefaultValue(0)]
    public int Value
    {
        get => _value;
        set
        {
            int v = Math.Clamp(value, _minimum, _maximum);
            if (v == _value)
                return;
            _value = v;
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var track = new RectangleF(0, 0, Width - 1, Height - 1);
        float radius = track.Height / 2f;
        using (var path = Shapes.RoundedRect(track, radius))
        using (var brush = new SolidBrush(DarkTheme.ControlBackground))
            g.FillPath(brush, path);

        int range = _maximum - _minimum;
        if (range <= 0 || _value <= _minimum)
            return;

        float w = track.Width * (_value - _minimum) / range;
        var fill = new RectangleF(track.X, track.Y, Math.Max(track.Height, w), track.Height);
        using (var path = Shapes.RoundedRect(fill, radius))
        using (var brush = new SolidBrush(DarkTheme.Accent))
            g.FillPath(brush, path);
    }
}

/// <summary>
/// Section title for a group of settings: a small accent tick, the title in muted bold caps,
/// and a hairline divider running to the right edge -- replaces boxed GroupBoxes with a flat,
/// lighter-weight grouping (as MagSpriteEd does).
/// </summary>
internal sealed class SectionHeader : Control
{
    private static readonly Font HeaderFont = new("Segoe UI", 8.25f, FontStyle.Bold);

    public SectionHeader(string title)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        Text = title.ToUpperInvariant();
        Font = HeaderFont;
        Height = 22;
        Margin = new Padding(0, 12, 0, 4);
        Anchor = AnchorStyles.Left | AnchorStyles.Right;
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        int mid = Height / 2;

        using (var accent = new SolidBrush(DarkTheme.Accent))
            g.FillRectangle(accent, 3, mid - 6, 3, 12);

        const TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        int textX = 13;
        var size = TextRenderer.MeasureText(g, Text, Font, Size.Empty, flags);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(textX, 0, Width - textX, Height), Color.FromArgb(165, 165, 172), flags);

        int lineX = textX + size.Width + 10;
        if (lineX < Width - 3)
        {
            using var pen = new Pen(DarkTheme.Divider);
            g.DrawLine(pen, lineX, mid, Width - 3, mid);
        }
    }
}

/// <summary>
/// Shared row builders for the settings-style windows (main window, Export Resampled WAV):
/// flat section headers, a label column, and inline rows of fields/captions/toggles/hints.
/// </summary>
internal static class SettingsLayout
{
    public static void AddSectionRow(TableLayoutPanel root, int row, string title)
    {
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var header = new SectionHeader(title);
        root.Controls.Add(header, 0, row);
        root.SetColumnSpan(header, 3);
    }

    public static Label RowLabel(string text) =>
        new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(12, 1, 18, 5) };

    // Inline caption for a second/third field on the same row, e.g. "Target LUFS".
    public static Label Caption(string text) => new() { Text = text, AutoSize = true };

    // Muted helper text after a field (examples / valid ranges), instead of cramming them into
    // the row label.
    public static Label Hint(string text) => DarkTheme.AsMuted(new Label { Text = text, AutoSize = true });

    // A path field that stretches across the value column, with its button(s) in the last column.
    public static void AddFileRow(TableLayoutPanel root, int row, string label, Control value, Control button)
    {
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(RowLabel(label), 0, row);
        value.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        value.Margin = new Padding(0, 4, 8, 4);
        root.Controls.Add(value, 1, row);
        button.Anchor = AnchorStyles.Left;
        if (button is Button)
            button.Margin = new Padding(0, 2, 0, 2);
        root.Controls.Add(button, 2, row);
    }

    // One labelled row holding any mix of fields, captions, check boxes, radio buttons and
    // hints laid out left to right, spaced so each caption reads as belonging to the field
    // after it and each group is visibly separated from the next.
    public static void AddInlineRow(TableLayoutPanel root, int row, string label, params Control[] parts)
    {
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(RowLabel(label), 0, row);

        var panel = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0) };
        Control? previous = null;
        foreach (var part in parts)
        {
            bool first = previous is null;
            part.Anchor = AnchorStyles.Left;
            part.Margin = part switch
            {
                Label => new Padding(first ? 0 : 18, 3, 6, 3),
                CheckBox or RadioButton => new Padding(first ? 0 : previous is RadioButton ? 14 : previous is Label ? 0 : 18, 4, 0, 3),
                _ => new Padding(first || previous is Label ? 0 : 8, 4, 0, 4),
            };
            panel.Controls.Add(part);
            previous = part;
        }

        root.Controls.Add(panel, 1, row);
        root.SetColumnSpan(panel, 2);
    }

    // Full-width, no-label informational text row (e.g. a computed hint that updates live).
    public static void AddInfoRow(TableLayoutPanel root, int row, Label info)
    {
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        info.Margin = new Padding(12, 2, 3, 6);
        root.Controls.Add(info, 0, row);
        root.SetColumnSpan(info, 3);
    }
}
