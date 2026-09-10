using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace AdpcmOptimizer;

public sealed class AboutForm : Form
{
    public AboutForm()
    {
        Text = "About ADPCM Optimizer";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(520, 560);
        Padding = new Padding(20);

        var version = Assembly.GetExecutingAssembly().GetName().Version;
        string versionText = version is null ? "1.0" : $"{version.Major}.{version.Minor}";

        var text = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            TabStop = false,
            BorderStyle = BorderStyle.None,
            ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill,
            Font = new Font(FontFamily.GenericSansSerif, 9.5f),
            Text = BuildAboutText(versionText),
        };

        var btnOk = new Button
        {
            Text = "OK",
            Width = 100,
            Height = 32,
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            DialogResult = DialogResult.OK,
        };
        btnOk.Left = ClientSize.Width - btnOk.Width - Padding.Right;
        btnOk.Top = ClientSize.Height - btnOk.Height - Padding.Bottom;

        var textHost = new Panel { Dock = DockStyle.Fill };
        textHost.Controls.Add(text);

        Controls.Add(textHost);
        Controls.Add(btnOk);
        textHost.Height = ClientSize.Height - btnOk.Height - 12;

        AcceptButton = btnOk;
        CancelButton = btnOk;
        ActiveControl = btnOk;

        DarkTheme.Apply(this);
        text.BackColor = DarkTheme.FormBackground;
        text.ForeColor = DarkTheme.Text;
    }

    private static string BuildAboutText(string version) =>
        "ADPCM Optimizer" + Environment.NewLine +
        Environment.NewLine +
        $"Version: {version}" + Environment.NewLine +
        Environment.NewLine +
        "(c) 2026 Developed by Magnar Harestad" + Environment.NewLine +
        Environment.NewLine +
        "ADPCM Optimizer is a Windows application for preparing, optimizing and converting audio for the Amiga IMA ADPCM format." + Environment.NewLine +
        Environment.NewLine +
        "The application provides an integrated workflow for high-quality sample preparation, including:" + Environment.NewLine +
        Environment.NewLine +
        "• Sample rate conversion (Kaiser-windowed sinc resampling)" + Environment.NewLine +
        "• Low-pass filtering" + Environment.NewLine +
        "• DC offset correction" + Environment.NewLine +
        "• Optional silence padding before the song starts" + Environment.NewLine +
        "• Loudness normalization (LUFS) with True Peak ceiling, including an optional LUFS-priority mode" + Environment.NewLine +
        "• Dithering" + Environment.NewLine +
        "• Noise shaping" + Environment.NewLine +
        "• Stereo to mono conversion" + Environment.NewLine +
        "• Preview, A/B comparison and a live A/B frequency spectrum analyzer" + Environment.NewLine +
        "• Optimize & Convert candidate search with cancellable jobs and live progress" + Environment.NewLine +
        "• Multi-core ADPCM encoding (automatic, verified byte-identical to single-threaded output)" + Environment.NewLine +
        "• Analyze Existing Files: catalog ADPCM files made outside the app (or before its later fixes) into Report History, including headerless raw ADPCM streams and stereo material split into two mono files" + Environment.NewLine +
        "• Report history (JSON-based) with Score/SNR comparison charts, viewable, reloadable and deletable in-app" + Environment.NewLine +
        "• Save/Load Settings: export the entire current form configuration to a JSON file and reload it later, independent of the app's own remembered settings" + Environment.NewLine +
        "• Dark mode interface" + Environment.NewLine +
        Environment.NewLine +
        "Audio encoding uses an embedded implementation of the open-source adpcm-xq algorithm by David Bryant (BSD-3-Clause license) - no external encoder executable required. Audio preview and A/B comparison playback uses the open-source NAudio library (MIT license). The generated files are intended to be compatible with Hedgehog's Amiga ADPCM replay routine, itself further developed from earlier routines by Mikael Kalms and BriteLite/Dekadence. Output compatibility with Hedgehog's routine was verified directly against its assembly source and real converted files. Analyze Existing Files' raw ADPCM decoder was separately verified against Mikael Kalms' adpcm-68k reference source (both the C++ codec and the 68000 assembly decoder), used for cataloging pre-existing files made with that encoder." + Environment.NewLine +
        Environment.NewLine +
        "The included Amiga templates are based on the recommended PAL replay frequencies:" + Environment.NewLine +
        Environment.NewLine +
        "• Period 177 - 20,039 Hz" + Environment.NewLine +
        "• Period 161 - 22,030 Hz" + Environment.NewLine +
        "• Period 124 - 28,604 Hz (Maximum PAL hardware frequency)" + Environment.NewLine +
        Environment.NewLine +
        "Thanks to Nah-Kolor for driving me mad enough to develop this tool. Without Magic and Hedgehog especially pushing me to dig into the ADPCM format and deep-dive into its technical pros and cons, this tool would not have been made.";
}
