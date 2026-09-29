using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AdpcmOptimizer;

/// <summary>
/// App-wide dark theme. Layered near-black palette (shared with MagSpriteEd): each step up is
/// a surface that sits "above" the one before it -- canvas (log/spectrum/charts) &lt; window &lt;
/// panels &lt; bars (toolbar/status/menus) &lt; input controls &lt; buttons -- with one blue accent
/// for focus, selection, progress and primary actions.
/// </summary>
public static class DarkTheme
{
    public static readonly Color CanvasBackground = Color.FromArgb(12, 12, 12);
    public static readonly Color FormBackground = Color.FromArgb(18, 18, 18);
    public static readonly Color PanelBackground = Color.FromArgb(22, 22, 22);
    public static readonly Color BarBackground = Color.FromArgb(30, 30, 30);
    public static readonly Color ControlBackground = Color.FromArgb(38, 38, 38);
    public static readonly Color ButtonBackground = Color.FromArgb(45, 45, 45);
    public static readonly Color ButtonHover = Color.FromArgb(65, 65, 65);
    public static readonly Color ButtonPressed = Color.FromArgb(85, 85, 85);
    public static readonly Color Divider = Color.FromArgb(50, 50, 50);
    public static readonly Color ControlBorder = Color.FromArgb(70, 70, 70);
    public static readonly Color ControlBorderHover = Color.FromArgb(100, 100, 100);
    public static readonly Color Text = Color.FromArgb(220, 220, 220);
    public static readonly Color MutedText = Color.FromArgb(140, 140, 140);
    public static readonly Color DisabledText = Color.FromArgb(105, 105, 105);
    public static readonly Color Accent = Color.FromArgb(70, 130, 200);
    public static readonly Color AccentHover = Color.FromArgb(88, 146, 214);
    public static readonly Color AccentPressed = Color.FromArgb(55, 110, 175);
    public static readonly Color AccentChecked = Color.FromArgb(55, 75, 105);
    public static readonly Color Highlight = Color.FromArgb(255, 200, 60);

    public static readonly Font MonoFont = new("Consolas", 9f);

    private enum Role { Primary, Muted, Canvas, Bar }

    private static readonly ConditionalWeakTable<Control, object> Roles = new();

    /// <summary>Accent-filled button for the main action of a window.</summary>
    public static T AsPrimary<T>(T control) where T : Control => SetRole(control, Role.Primary);

    /// <summary>Secondary/hint text in the muted grey.</summary>
    public static T AsMuted<T>(T control) where T : Control => SetRole(control, Role.Muted);

    /// <summary>Darkest surface -- the log, spectrum and chart areas, like MagSpriteEd's canvases.</summary>
    public static T AsCanvas<T>(T control) where T : Control => SetRole(control, Role.Canvas);

    /// <summary>Raised strip (e.g. an action/button row) one step above the window background.</summary>
    public static T AsBar<T>(T control) where T : Control => SetRole(control, Role.Bar);

    private static T SetRole<T>(T control, Role role) where T : Control
    {
        Roles.AddOrUpdate(control, role);
        return control;
    }

    private static bool Has(Control c, Role role) => Roles.TryGetValue(c, out var r) && r is Role actual && actual == role;

    public static void Apply(Form form)
    {
        form.BackColor = FormBackground;
        form.ForeColor = Text;
        DarkTitleBar.Apply(form);
        if (form.AutoScroll)
            UseDarkScrollbars(form);

        ApplyRecursive(form);
        EnableDoubleBuffering(form);

        ToolStripManager.Renderer = new DarkToolStripRenderer();
    }

    private static void ApplyRecursive(Control control)
    {
        foreach (Control child in control.Controls)
        {
            Color parentBack = control.BackColor;
            switch (child)
            {
                case TextBox tb:
                    tb.BackColor = Has(tb, Role.Canvas) ? CanvasBackground : ControlBackground;
                    tb.ForeColor = Text;
                    if (tb.Multiline)
                        UseDarkScrollbars(tb);
                    break;
                case ComboBox cmb:
                    cmb.BackColor = ControlBackground;
                    cmb.ForeColor = Text;
                    cmb.FlatStyle = FlatStyle.Flat;
                    cmb.DrawMode = DrawMode.OwnerDrawFixed;
                    cmb.DrawItem -= ComboBoxDrawItem;
                    cmb.DrawItem += ComboBoxDrawItem;
                    break;
                case Button btn:
                    StyleButton(btn, Has(btn, Role.Primary));
                    break;
                case CheckBox or RadioButton:
                    child.ForeColor = Text;
                    child.BackColor = parentBack;
                    break;
                case Label lbl:
                    lbl.ForeColor = Has(lbl, Role.Muted) ? MutedText : Text;
                    lbl.BackColor = parentBack;
                    break;
                case ProgressBar pb:
                    StyleNativeProgressBar(pb);
                    break;
                case ToolStrip ts: // also MenuStrip / StatusStrip
                    ts.BackColor = BarBackground;
                    ts.ForeColor = Text;
                    ts.Renderer = new DarkToolStripRenderer();
                    ApplyToolStripItems(ts.Items);
                    break;
                case DataGridView grid:
                    StyleDataGridView(grid);
                    break;
                default:
                    // Panels, layout panels, split containers, group boxes and the app's own
                    // custom-drawn controls: a surface role wins, otherwise blend into the parent.
                    child.BackColor = Has(child, Role.Canvas) ? CanvasBackground
                        : Has(child, Role.Bar) ? PanelBackground
                        : parentBack;
                    child.ForeColor = Has(child, Role.Muted) ? MutedText : Text;
                    break;
            }

            if (child.HasChildren)
                ApplyRecursive(child);
        }
    }

    public static void StyleButton(Button btn, bool primary)
    {
        btn.FlatStyle = FlatStyle.Flat;
        btn.FlatAppearance.BorderSize = 1;
        if (primary)
        {
            // A disabled flat button keeps its BackColor, so a disabled primary action would
            // still look like a live blue button -- drop it to the neutral style while disabled.
            ApplyPrimaryColors(btn);
            btn.EnabledChanged -= PrimaryEnabledChanged;
            btn.EnabledChanged += PrimaryEnabledChanged;
        }
        else
        {
            btn.BackColor = ButtonBackground;
            btn.ForeColor = Text;
            btn.FlatAppearance.BorderColor = Color.FromArgb(75, 75, 75);
            btn.FlatAppearance.MouseOverBackColor = ButtonHover;
            btn.FlatAppearance.MouseDownBackColor = ButtonPressed;
        }
    }

    private static void PrimaryEnabledChanged(object? sender, EventArgs e)
    {
        if (sender is Button btn)
            ApplyPrimaryColors(btn);
    }

    private static void ApplyPrimaryColors(Button btn)
    {
        bool on = btn.Enabled;
        btn.BackColor = on ? Accent : ButtonBackground;
        btn.ForeColor = on ? Color.White : DisabledText;
        btn.FlatAppearance.BorderColor = on ? Accent : Color.FromArgb(75, 75, 75);
        btn.FlatAppearance.MouseOverBackColor = on ? AccentHover : ButtonBackground;
        btn.FlatAppearance.MouseDownBackColor = on ? AccentPressed : ButtonBackground;
    }

    private static void ApplyToolStripItems(ToolStripItemCollection items)
    {
        foreach (ToolStripItem item in items)
        {
            if (item.ForeColor != MutedText)
                item.ForeColor = Text;
            if (item is ToolStripDropDownItem dropDown)
            {
                dropDown.DropDown.BackColor = BarBackground;
                ApplyToolStripItems(dropDown.DropDownItems);
            }
        }
    }

    private static void StyleDataGridView(DataGridView grid)
    {
        grid.BackgroundColor = CanvasBackground;
        grid.GridColor = Divider;
        grid.BorderStyle = BorderStyle.None;
        grid.EnableHeadersVisualStyles = false;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grid.ColumnHeadersHeight = Math.Max(grid.ColumnHeadersHeight, 28);

        grid.DefaultCellStyle.BackColor = PanelBackground;
        grid.DefaultCellStyle.ForeColor = Text;
        grid.DefaultCellStyle.SelectionBackColor = AccentChecked;
        grid.DefaultCellStyle.SelectionForeColor = Color.White;

        grid.AlternatingRowsDefaultCellStyle.BackColor = FormBackground;
        grid.AlternatingRowsDefaultCellStyle.ForeColor = Text;
        grid.AlternatingRowsDefaultCellStyle.SelectionBackColor = AccentChecked;
        grid.AlternatingRowsDefaultCellStyle.SelectionForeColor = Color.White;

        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        grid.ColumnHeadersDefaultCellStyle.BackColor = BarBackground;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = MutedText;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = BarBackground;
        grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = MutedText;
        grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 8.25f, FontStyle.Bold);

        grid.RowHeadersDefaultCellStyle.BackColor = PanelBackground;
        grid.RowHeadersDefaultCellStyle.ForeColor = Text;
        grid.RowHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;

        // The grid's scrollbars are real child ScrollBar controls, so they can take the
        // dark scrollbar theme directly.
        foreach (Control c in grid.Controls)
            if (c is ScrollBar)
                UseDarkScrollbars(c);
    }

    private static void ComboBoxDrawItem(object? sender, DrawItemEventArgs e)
    {
        if (sender is not ComboBox combo)
            return;

        bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected
                        && (e.State & DrawItemState.ComboBoxEdit) != DrawItemState.ComboBoxEdit;
        var g = e.Graphics;
        using (var backBrush = new SolidBrush(selected ? Accent : ControlBackground))
            g.FillRectangle(backBrush, e.Bounds);

        if (e.Index >= 0 && e.Index < combo.Items.Count)
        {
            string text = combo.GetItemText(combo.Items[e.Index]) ?? string.Empty;
            var bounds = new Rectangle(e.Bounds.X + 4, e.Bounds.Y, e.Bounds.Width - 4, e.Bounds.Height);
            TextRenderer.DrawText(g, text, e.Font ?? combo.Font, bounds,
                combo.Enabled ? (selected ? Color.White : Text) : DisabledText,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>
    /// Windows 10 1809+/11 dark scrollbars for any window that owns native ones (multiline
    /// text boxes, auto-scrolling forms, grids). Harmless no-op on older systems.
    /// </summary>
    public static void UseDarkScrollbars(Control control)
    {
        if (control.IsHandleCreated)
            NativeMethods.SetWindowTheme(control.Handle, "DarkMode_Explorer", null);
        else
            control.HandleCreated += (_, _) => NativeMethods.SetWindowTheme(control.Handle, "DarkMode_Explorer", null);
    }

    // WinForms only exposes DoubleBuffered as protected, so the stock layout containers never
    // get it and erase-then-repaint straight to the screen -- the flicker you see while
    // resizing or scrolling. Custom-drawn controls already set it themselves.
    private static readonly PropertyInfo? DoubleBufferedProperty =
        typeof(Control).GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic);

    private static void EnableDoubleBuffering(Control root)
    {
        if (root is Panel or UserControl)
            DoubleBufferedProperty?.SetValue(root, true);
        foreach (Control child in root.Controls)
            EnableDoubleBuffering(child);
    }

    // A plain ProgressBar ignores BackColor/ForeColor under visual styles; disabling the theme
    // for just this control lets PBM_SETBARCOLOR/PBM_SETBKCOLOR take effect. (The app's own
    // windows use FlatProgressBar instead; this only covers any leftover native one.)
    private static void StyleNativeProgressBar(ProgressBar pb)
    {
        void Apply()
        {
            NativeMethods.SetWindowTheme(pb.Handle, string.Empty, string.Empty);
            NativeMethods.SendMessage(pb.Handle, NativeMethods.PbmSetBarColor, IntPtr.Zero, ToWin32Color(Accent));
            NativeMethods.SendMessage(pb.Handle, NativeMethods.PbmSetBkColor, IntPtr.Zero, ToWin32Color(ControlBackground));
        }

        if (pb.IsHandleCreated)
            Apply();
        else
            pb.HandleCreated += (_, _) => Apply();
    }

    private static IntPtr ToWin32Color(Color c) => (IntPtr)(c.R | (c.G << 8) | (c.B << 16));

    internal static class NativeMethods
    {
        public const int PbmSetBarColor = 0x0409;
        public const int PbmSetBkColor = 0x2001;

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        public static extern int SetWindowTheme(IntPtr hWnd, string? pszSubAppName, string? pszSubIdList);

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern IntPtr GetWindowDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    }
}

/// <summary>
/// Dark renderer shared by the toolbar, status bar and every dropdown menu. Forces readable
/// text and arrow colours regardless of each item's own ForeColor, since dropdown items don't
/// inherit colours from their owner and would otherwise render black on the dark background.
/// </summary>
internal sealed class DarkToolStripRenderer : ToolStripProfessionalRenderer
{
    public DarkToolStripRenderer() : base(new DarkToolStripColorTable())
    {
        RoundedEdges = false;
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = !e.Item.Enabled ? DarkTheme.DisabledText
            : e.Item.ForeColor == DarkTheme.MutedText ? DarkTheme.MutedText
            : DarkTheme.Text;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = e.Item?.Enabled == false ? DarkTheme.DisabledText : DarkTheme.MutedText;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        // Top-level bars get a single hairline toward the content instead of the default
        // light 3D edge; dropdowns keep a plain 1px frame.
        if (e.ToolStrip is ToolStripDropDown)
        {
            using var pen = new Pen(DarkTheme.ControlBorder);
            e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            return;
        }

        using var line = new Pen(DarkTheme.Divider);
        int y = e.ToolStrip is StatusStrip ? 0 : e.ToolStrip.Height - 1;
        e.Graphics.DrawLine(line, 0, y, e.ToolStrip.Width, y);
    }
}

internal sealed class DarkToolStripColorTable : ProfessionalColorTable
{
    // Without these the professional renderer paints its default light Office-blue gradients
    // regardless of the control's own BackColor.
    public override Color ToolStripGradientBegin => DarkTheme.BarBackground;
    public override Color ToolStripGradientMiddle => DarkTheme.BarBackground;
    public override Color ToolStripGradientEnd => DarkTheme.BarBackground;
    public override Color ToolStripBorder => DarkTheme.Divider;
    public override Color MenuStripGradientBegin => DarkTheme.BarBackground;
    public override Color MenuStripGradientEnd => DarkTheme.BarBackground;
    public override Color StatusStripGradientBegin => DarkTheme.BarBackground;
    public override Color StatusStripGradientEnd => DarkTheme.BarBackground;
    public override Color SeparatorDark => Color.FromArgb(60, 60, 60);
    public override Color SeparatorLight => Color.FromArgb(60, 60, 60);

    public override Color MenuItemSelected => Color.FromArgb(55, 55, 55);
    public override Color MenuItemSelectedGradientBegin => Color.FromArgb(55, 55, 55);
    public override Color MenuItemSelectedGradientEnd => Color.FromArgb(55, 55, 55);
    public override Color MenuItemPressedGradientBegin => Color.FromArgb(55, 55, 55);
    public override Color MenuItemPressedGradientEnd => Color.FromArgb(55, 55, 55);
    public override Color MenuItemBorder => Color.FromArgb(80, 80, 80);
    public override Color MenuBorder => DarkTheme.ControlBorder;
    public override Color ToolStripDropDownBackground => DarkTheme.BarBackground;
    public override Color ImageMarginGradientBegin => DarkTheme.BarBackground;
    public override Color ImageMarginGradientMiddle => DarkTheme.BarBackground;
    public override Color ImageMarginGradientEnd => DarkTheme.BarBackground;

    public override Color ButtonSelectedHighlight => Color.FromArgb(60, 60, 60);
    public override Color ButtonSelectedHighlightBorder => Color.FromArgb(90, 90, 90);
    public override Color ButtonSelectedGradientBegin => Color.FromArgb(60, 60, 60);
    public override Color ButtonSelectedGradientMiddle => Color.FromArgb(60, 60, 60);
    public override Color ButtonSelectedGradientEnd => Color.FromArgb(60, 60, 60);
    public override Color ButtonSelectedBorder => Color.FromArgb(90, 90, 90);
    public override Color ButtonPressedHighlight => Color.FromArgb(80, 80, 80);
    public override Color ButtonPressedHighlightBorder => Color.FromArgb(110, 110, 110);
    public override Color ButtonPressedGradientBegin => Color.FromArgb(80, 80, 80);
    public override Color ButtonPressedGradientMiddle => Color.FromArgb(80, 80, 80);
    public override Color ButtonPressedGradientEnd => Color.FromArgb(80, 80, 80);
    public override Color ButtonPressedBorder => Color.FromArgb(110, 110, 110);
    public override Color ButtonCheckedHighlight => DarkTheme.AccentChecked;
    public override Color ButtonCheckedHighlightBorder => Color.FromArgb(120, 160, 210);
    public override Color ButtonCheckedGradientBegin => DarkTheme.AccentChecked;
    public override Color ButtonCheckedGradientMiddle => DarkTheme.AccentChecked;
    public override Color ButtonCheckedGradientEnd => DarkTheme.AccentChecked;
    public override Color CheckBackground => DarkTheme.AccentChecked;
    public override Color CheckSelectedBackground => DarkTheme.Accent;
    public override Color CheckPressedBackground => DarkTheme.AccentPressed;
}
