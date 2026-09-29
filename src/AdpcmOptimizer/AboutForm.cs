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
        ClientSize = new Size(580, 640);

        var version = Assembly.GetExecutingAssembly().GetName().Version;
        string versionText = version is null ? "1.0" : $"{version.Major}.{version.Minor}";

        // Title block (as in MagSpriteEd's About): app icon, name, version, and the credit in gold.
        var appIcon = new PictureBox
        {
            Image = AppIcon.Load(LogicalToDeviceUnits(48))?.ToBitmap(),
            SizeMode = PictureBoxSizeMode.Zoom,
            Size = new Size(LogicalToDeviceUnits(48), LogicalToDeviceUnits(48)),
            Margin = new Padding(0, 2, 14, 0),
        };
        var titleStack = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        titleStack.Controls.Add(new Label { AutoSize = true, Text = "ADPCM Optimizer", Font = new Font("Segoe UI", 14f, FontStyle.Bold), Margin = new Padding(0) });
        titleStack.Controls.Add(DarkTheme.AsMuted(new Label { AutoSize = true, Text = $"Version {versionText}", Margin = new Padding(1, 2, 0, 0) }));
        var credit = new Label { AutoSize = true, Text = "(c) 2026 Developed by Magnar Harestad", Margin = new Padding(1, 6, 0, 0) };
        titleStack.Controls.Add(credit);
        var header = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Padding = new Padding(20, 18, 20, 14) };
        header.Controls.Add(appIcon);
        header.Controls.Add(titleStack);

        var text = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            TabStop = false,
            BorderStyle = BorderStyle.None,
            ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 9.5f),
            Text = BuildAboutText(),
        };
        var textHost = DarkTheme.AsCanvas(new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 12, 4, 12) });
        textHost.Controls.Add(text);
        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 0, 20, 0) };
        body.Controls.Add(textHost);

        var btnOk = DarkTheme.AsPrimary(new Button { Text = "OK", Width = 100, Height = 32, DialogResult = DialogResult.OK });
        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(20, 12, 17, 14) };
        footer.Controls.Add(btnOk);

        Controls.Add(body);
        Controls.Add(header);
        Controls.Add(footer);

        AcceptButton = btnOk;
        CancelButton = btnOk;
        ActiveControl = btnOk;

        DarkTheme.Apply(this);
        text.BackColor = DarkTheme.CanvasBackground;
        credit.ForeColor = DarkTheme.Highlight;
    }

    private static string BuildAboutText() =>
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
        "• Export Resampled WAV: convert any WAV to a new sample rate as 16-bit PCM WAV through the same resampling, lowpass, DC-offset, LUFS/True Peak, silence padding and dither chain, each stage switchable" + Environment.NewLine +
        "• Modern dark interface (in the style of MagSpriteEd): command toolbar with a menu button, sectioned settings pane beside a live log/spectrum pane, status bar with progress, dark title bars, and custom-drawn controls and icons that stay sharp at any display scaling" + Environment.NewLine +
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
