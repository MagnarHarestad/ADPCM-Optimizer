using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AdpcmOptimizer;

/// <summary>
/// Dark title bar with light caption text. The title bar is drawn by Windows (DWM), not
/// WinForms, so BackColor never reaches it -- it has to be requested per window once its
/// handle exists.
/// </summary>
internal static class DarkTitleBar
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE_OLD = 19; // Windows 10 before 20H1
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;     // Windows 10 20H1+ / 11
    private const int DWMWA_CAPTION_COLOR = 35;               // Windows 11 only
    private const int DWMWA_TEXT_COLOR = 36;                  // Windows 11 only

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    public static void Apply(Form form)
    {
        if (form.IsHandleCreated)
            ApplyToHandle(form.Handle);
        else
            form.HandleCreated += (_, _) => ApplyToHandle(form.Handle);
    }

    private static void ApplyToHandle(IntPtr hwnd)
    {
        int on = 1;
        if (DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int)) != 0)
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, ref on, sizeof(int));

        // Windows 11 can match the app's own chrome exactly (COLORREF = 0x00BBGGRR);
        // Windows 10 rejects these two attributes, which is harmless.
        int caption = ToColorRef(DarkTheme.BarBackground);
        int text = ToColorRef(DarkTheme.Text);
        DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
        DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref text, sizeof(int));
    }

    private static int ToColorRef(System.Drawing.Color c) => c.R | (c.G << 8) | (c.B << 16);
}
