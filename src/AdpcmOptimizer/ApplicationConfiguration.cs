using System.Drawing;
using System.Windows.Forms;

namespace AdpcmOptimizer;

internal static class ApplicationConfiguration
{
    public static void Initialize()
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        // Must run before the first window is created -- every control that doesn't set its
        // own Font inherits this instead of WinForms' dated Microsoft Sans Serif 8.25.
        Application.SetDefaultFont(new Font("Segoe UI", 9f));
    }
}
