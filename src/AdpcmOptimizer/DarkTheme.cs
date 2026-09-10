using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AdpcmOptimizer;

public static class DarkTheme
{
    public static readonly Color FormBackground = Color.FromArgb(30, 30, 30);
    public static readonly Color PanelBackground = Color.FromArgb(37, 37, 38);
    public static readonly Color ControlBackground = Color.FromArgb(51, 51, 55);
    public static readonly Color ControlBorder = Color.FromArgb(63, 63, 70);
    public static readonly Color ButtonBackground = Color.FromArgb(62, 62, 66);
    public static readonly Color ButtonHover = Color.FromArgb(80, 80, 85);
    public static readonly Color ButtonPressed = Color.FromArgb(45, 45, 48);
    public static readonly Color Text = Color.FromArgb(224, 224, 224);
    public static readonly Color Accent = Color.FromArgb(0, 122, 204);

    public static void Apply(Form form)
    {
        form.BackColor = FormBackground;
        form.ForeColor = Text;
        ApplyRecursive(form);

        ToolStripManager.Renderer = new ToolStripProfessionalRenderer(new DarkMenuColorTable());
    }

    private static void ApplyRecursive(Control control)
    {
        foreach (Control child in control.Controls)
        {
            switch (child)
            {
                case TextBox tb:
                    tb.BackColor = ControlBackground;
                    tb.ForeColor = Text;
                    tb.BorderStyle = BorderStyle.FixedSingle;
                    break;
                case ComboBox cmb:
                    cmb.BackColor = ControlBackground;
                    cmb.ForeColor = Text;
                    cmb.FlatStyle = FlatStyle.Flat;
                    cmb.DrawMode = DrawMode.OwnerDrawFixed;
                    cmb.DrawItem += ComboBoxDrawItem;
                    break;
                case Button btn:
                    btn.BackColor = ButtonBackground;
                    btn.ForeColor = Text;
                    btn.FlatStyle = FlatStyle.Flat;
                    btn.FlatAppearance.BorderColor = ControlBorder;
                    btn.FlatAppearance.MouseOverBackColor = ButtonHover;
                    btn.FlatAppearance.MouseDownBackColor = ButtonPressed;
                    break;
                case RadioButton rb:
                    rb.ForeColor = Text;
                    rb.BackColor = control.BackColor;
                    break;
                case CheckBox cb:
                    cb.ForeColor = Text;
                    cb.BackColor = control.BackColor;
                    break;
                case GroupBox gb:
                    gb.ForeColor = Text;
                    gb.BackColor = PanelBackground;
                    break;
                case Label lbl:
                    lbl.ForeColor = Text;
                    lbl.BackColor = control.BackColor;
                    break;
                case ProgressBar pb:
                    StyleProgressBar(pb);
                    break;
                case MenuStrip ms:
                    ms.BackColor = PanelBackground;
                    ms.ForeColor = Text;
                    ms.Renderer = new ToolStripProfessionalRenderer(new DarkMenuColorTable());
                    // MenuStrip.Items (and their DropDownItems) are ToolStripItems, not
                    // Controls -- this recursion never reaches them, so their text color has
                    // to be set separately or it's left at the default black.
                    ApplyMenuItemsRecursive(ms.Items);
                    break;
                case Panel or TableLayoutPanel or FlowLayoutPanel:
                    child.BackColor = control.BackColor;
                    break;
                case DataGridView grid:
                    StyleDataGridView(grid);
                    break;
                case SplitContainer split:
                    // Panel1/Panel2 are SplitterPanel (a Panel subclass), so the generic
                    // Panel case below picks them up during recursion and matches this color.
                    split.BackColor = control.BackColor;
                    break;
            }

            if (child.HasChildren)
                ApplyRecursive(child);
        }
    }

    private static void ApplyMenuItemsRecursive(ToolStripItemCollection items)
    {
        foreach (ToolStripItem item in items)
        {
            item.ForeColor = Text;
            if (item is ToolStripDropDownItem dropDown)
                ApplyMenuItemsRecursive(dropDown.DropDownItems);
        }
    }

    private static void StyleDataGridView(DataGridView grid)
    {
        grid.BackgroundColor = FormBackground;
        grid.GridColor = ControlBorder;
        grid.BorderStyle = BorderStyle.None;
        grid.EnableHeadersVisualStyles = false;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;

        grid.DefaultCellStyle.BackColor = PanelBackground;
        grid.DefaultCellStyle.ForeColor = Text;
        grid.DefaultCellStyle.SelectionBackColor = Accent;
        grid.DefaultCellStyle.SelectionForeColor = Text;

        grid.AlternatingRowsDefaultCellStyle.BackColor = ControlBackground;
        grid.AlternatingRowsDefaultCellStyle.ForeColor = Text;
        grid.AlternatingRowsDefaultCellStyle.SelectionBackColor = Accent;
        grid.AlternatingRowsDefaultCellStyle.SelectionForeColor = Text;

        grid.ColumnHeadersDefaultCellStyle.BackColor = ButtonBackground;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Text;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = ButtonBackground;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;

        grid.RowHeadersDefaultCellStyle.BackColor = PanelBackground;
        grid.RowHeadersDefaultCellStyle.ForeColor = Text;
        grid.RowHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
    }

    private static void ComboBoxDrawItem(object? sender, DrawItemEventArgs e)
    {
        if (sender is not ComboBox combo)
            return;

        bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
        var backColor = selected ? Accent : ControlBackground;
        using (var backBrush = new SolidBrush(backColor))
            e.Graphics.FillRectangle(backBrush, e.Bounds);

        if (e.Index >= 0 && e.Index < combo.Items.Count)
        {
            string text = combo.Items[e.Index]?.ToString() ?? string.Empty;
            using var foreBrush = new SolidBrush(Text);
            e.Graphics.DrawString(text, e.Font ?? combo.Font, foreBrush, e.Bounds);
        }

        e.DrawFocusRectangle();
    }

    // ProgressBar ignores BackColor/ForeColor under visual styles; disabling the theme for
    // just this control lets the classic PBM_SETBARCOLOR/PBM_SETBKCOLOR messages take effect.
    private static void StyleProgressBar(ProgressBar pb)
    {
        pb.BackColor = ControlBackground;
        pb.ForeColor = Accent;
        if (pb.IsHandleCreated)
            ApplyProgressBarColors(pb);
        else
            pb.HandleCreated += (_, _) => ApplyProgressBarColors(pb);
    }

    private static void ApplyProgressBarColors(ProgressBar pb)
    {
        NativeMethods.SetWindowTheme(pb.Handle, string.Empty, string.Empty);
        NativeMethods.SendMessage(pb.Handle, NativeMethods.PbmSetBarColor, IntPtr.Zero, ToWin32Color(Accent));
        NativeMethods.SendMessage(pb.Handle, NativeMethods.PbmSetBkColor, IntPtr.Zero, ToWin32Color(ControlBackground));
    }

    private static IntPtr ToWin32Color(Color c) => (IntPtr)(c.R | (c.G << 8) | (c.B << 16));

    private static class NativeMethods
    {
        public const int PbmSetBarColor = 0x0409;
        public const int PbmSetBkColor = 0x2001;

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        public static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string pszSubIdList);

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    }

    private sealed class DarkMenuColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => PanelBackground;
        public override Color ImageMarginGradientBegin => PanelBackground;
        public override Color ImageMarginGradientMiddle => PanelBackground;
        public override Color ImageMarginGradientEnd => PanelBackground;
        public override Color MenuBorder => ControlBorder;
        public override Color MenuItemBorder => Accent;
        public override Color MenuItemSelected => ButtonBackground;
        public override Color MenuItemSelectedGradientBegin => ButtonBackground;
        public override Color MenuItemSelectedGradientEnd => ButtonBackground;
        public override Color MenuStripGradientBegin => PanelBackground;
        public override Color MenuStripGradientEnd => PanelBackground;
        public override Color MenuItemPressedGradientBegin => Accent;
        public override Color MenuItemPressedGradientEnd => Accent;
        public override Color SeparatorDark => ControlBorder;
        public override Color SeparatorLight => ControlBorder;
    }
}
