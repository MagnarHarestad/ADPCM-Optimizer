using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using static AdpcmOptimizer.SettingsLayout;

namespace AdpcmOptimizer;

/// <summary>
/// Stand-alone WAV -> WAV export (e.g. 44100 -> 22050Hz) through the app's full preprocessing
/// chain, each stage individually switchable. Self-contained (own log/progress/settings) so it
/// doesn't disturb the main window's ADPCM configuration or block its buttons while running.
/// </summary>
public sealed class ExportWavForm : Form
{
    private static readonly int[] PresetSampleRates = { 8000, 11025, 16000, 20039, 22030, 22050, 28604, 32000, 44100, 48000, 88200, 96000 };

    private readonly TextBox txtInput = new DarkTextBox { Width = 420 };
    private readonly TextBox txtOutput = new DarkTextBox { Width = 420 };
    private readonly Button btnBrowseInput = new() { Text = "Browse...", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(100, 0) };
    private readonly Button btnBrowseOutput = new() { Text = "Browse...", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(100, 0) };
    private readonly Button btnCopyOutputFromInput = new() { Text = "Copy from Input", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };

    private readonly ComboBox cmbSampleRate = new DarkComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 110 };
    private readonly RadioButton rbStereo = new DarkRadioButton { Text = "Stereo", AutoSize = true, Checked = true };
    private readonly RadioButton rbMono = new DarkRadioButton { Text = "Mono", AutoSize = true };

    private readonly CheckBox chkNormEnabled = new DarkCheckBox { Text = "Enable", AutoSize = true, Checked = true };
    private readonly TextBox txtLufs = new DarkTextBox { Width = 70, Text = "-14" };
    private readonly TextBox txtTruePeak = new DarkTextBox { Width = 70, Text = "-1" };
    private readonly CheckBox chkLufsPriority = new DarkCheckBox { Text = "Prioritize LUFS over True Peak ceiling (0 dBTP is still always enforced)", AutoSize = true };

    private readonly CheckBox chkLowpassEnabled = new DarkCheckBox { Text = "Enable", AutoSize = true, Checked = false };
    private readonly TextBox txtLowpass = new DarkTextBox { Width = 90, Text = "16000" };
    private readonly CheckBox chkDcEnabled = new DarkCheckBox { Text = "Enable", AutoSize = true, Checked = true };
    private readonly TextBox txtDcOffset = new DarkTextBox { Width = 90, Text = "0" };
    private readonly CheckBox chkSilencePaddingEnabled = new DarkCheckBox { Text = "Enable", AutoSize = true, Checked = false };
    private readonly TextBox txtSilencePaddingSeconds = new DarkTextBox { Width = 90, Text = "0" };
    private readonly ComboBox cmbDither = new DarkComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };

    private readonly Button btnExport = DarkTheme.AsPrimary(new Button { Text = "Export WAV", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(140, 34), TextImageRelation = TextImageRelation.ImageBeforeText, Padding = new Padding(10, 0, 10, 0) });
    private readonly Button btnClose = new() { Text = "Close", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(100, 34) };
    private readonly FlatProgressBar progress = new() { Width = 260, Height = 7 };
    private readonly TextBox txtLog = DarkTheme.AsCanvas(new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, ReadOnly = true, TabStop = false, BorderStyle = BorderStyle.None, Dock = DockStyle.Fill, Font = DarkTheme.MonoFont });

    private CancellationTokenSource? _runCts;
    private bool _closeAfterCancel;
    private readonly int _iconSize;

    public ExportWavForm()
    {
        Text = "Export Resampled WAV";
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MinimumSize = new Size(880, 780);
        Size = MinimumSize;
        _iconSize = LogicalToDeviceUnits(16);

        foreach (int rate in PresetSampleRates)
            cmbSampleRate.Items.Add(rate.ToString(CultureInfo.InvariantCulture));
        cmbSampleRate.Text = "22050";
        foreach (var mode in DitherModes.All)
            cmbDither.Items.Add(mode);
        cmbDither.SelectedItem = DitherModes.Tpdf;

        foreach (var (button, image) in new (Button, Image)[]
                 {
                     (btnBrowseInput, Icons.FolderOpen(_iconSize)),
                     (btnBrowseOutput, Icons.FolderOpen(_iconSize)),
                     (btnCopyOutputFromInput, Icons.Copy(_iconSize)),
                 })
        {
            button.Image = image;
            button.TextImageRelation = TextImageRelation.ImageBeforeText;
            button.Padding = new Padding(6, 1, 6, 1);
        }
        btnExport.Image = Icons.Export(_iconSize, Color.White);

        var root = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(14, 0, 14, 8), ColumnCount = 3 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var outputButtons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0) };
        btnBrowseOutput.Margin = new Padding(0, 2, 6, 2);
        btnCopyOutputFromInput.Margin = new Padding(0, 2, 0, 2);
        outputButtons.Controls.Add(btnBrowseOutput);
        outputButtons.Controls.Add(btnCopyOutputFromInput);

        int row = 0;
        AddSectionRow(root, row++, "Files");
        AddFileRow(root, row++, "Input WAV", txtInput, btnBrowseInput);
        AddFileRow(root, row++, "Output WAV", txtOutput, outputButtons);

        AddSectionRow(root, row++, "Output format");
        AddInlineRow(root, row++, "Target sample rate (Hz)", cmbSampleRate, Caption("Channels"), rbStereo, rbMono);
        AddInlineRow(root, row++, "Dither (to 16-bit)", cmbDither, Hint("output is always 16-bit PCM WAV"));

        AddSectionRow(root, row++, "Processing");
        AddInlineRow(root, row++, "Normalization", chkNormEnabled, Caption("Target LUFS"), txtLufs, Caption("True Peak ceiling (dBTP)"), txtTruePeak);
        AddInlineRow(root, row++, "", chkLufsPriority);
        AddInlineRow(root, row++, "Lowpass filter", chkLowpassEnabled, Caption("Cutoff (Hz)"), txtLowpass);
        AddInlineRow(root, row++, "DC-offset correction", chkDcEnabled, Caption("Manual offset"), txtDcOffset);
        AddInlineRow(root, row++, "Silence padding before song starts", chkSilencePaddingEnabled, Caption("Seconds"), txtSilencePaddingSeconds);
        AddInfoRow(root, row++, DarkTheme.AsMuted(new Label
        {
            AutoSize = true,
            MaximumSize = new Size(LogicalToDeviceUnits(760), 0),
            Text = "Resampling always uses the Kaiser-windowed sinc resampler, and True Peak is always measured " +
                   "with oversampling; the ceiling is enforced even with Normalization off, so the export never clips.",
        }));

        // Raised action strip: primary Export on the left, progress alongside it.
        var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Dock = DockStyle.Fill, Margin = new Padding(0) };
        btnExport.Margin = new Padding(0, 0, 8, 0);
        btnClose.Margin = new Padding(0, 0, 18, 0);
        progress.Margin = new Padding(0, 14, 0, 0);
        progress.Visible = false;
        actions.Controls.Add(btnExport);
        actions.Controls.Add(btnClose);
        actions.Controls.Add(progress);
        var actionBar = DarkTheme.AsBar(new Panel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(26, 10, 14, 10) });
        actionBar.Controls.Add(actions);

        var logSurface = DarkTheme.AsCanvas(new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 8, 4, 8) });
        logSurface.Controls.Add(txtLog);
        var logPane = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 0, 14, 14) };
        logPane.Controls.Add(logSurface);
        logPane.Controls.Add(new SectionHeader("Log") { Dock = DockStyle.Top, Height = 34 });

        Controls.Add(logPane);
        Controls.Add(actionBar);
        Controls.Add(root);

        AcceptButton = btnExport;

        btnBrowseInput.Click += (_, _) => BrowseInput();
        btnBrowseOutput.Click += (_, _) => BrowseOutput();
        btnCopyOutputFromInput.Click += (_, _) => CopyOutputPathFromInput();
        btnExport.Click += async (_, _) =>
        {
            if (_runCts is not null) { _runCts.Cancel(); return; }
            await ExportAsync();
        };
        btnClose.Click += (_, _) => Close();
        chkNormEnabled.CheckedChanged += (_, _) => UpdateEnabledStates();
        chkLowpassEnabled.CheckedChanged += (_, _) => UpdateEnabledStates();
        chkDcEnabled.CheckedChanged += (_, _) => UpdateEnabledStates();
        chkSilencePaddingEnabled.CheckedChanged += (_, _) => UpdateEnabledStates();
        FormClosing += OnFormClosing;
        Shown += (_, _) =>
        {
            txtInput.Select(txtInput.TextLength, 0);
            cmbSampleRate.SelectionLength = 0;
        };

        LoadSavedFields();
        UpdateEnabledStates();
        DarkTheme.Apply(this);
    }

    private void UpdateEnabledStates()
    {
        bool idle = _runCts is null;
        txtLufs.Enabled = idle && chkNormEnabled.Checked;
        chkLufsPriority.Enabled = idle && chkNormEnabled.Checked;
        txtLowpass.Enabled = idle && chkLowpassEnabled.Checked;
        txtDcOffset.Enabled = idle && chkDcEnabled.Checked;
        txtSilencePaddingSeconds.Enabled = idle && chkSilencePaddingEnabled.Checked;
    }

    private void LoadSavedFields()
    {
        var saved = ExportWavSettingsStore.Load();
        txtInput.Text = saved.InputPath ?? string.Empty;
        txtOutput.Text = saved.OutputPath ?? string.Empty;
        if (saved.Processing is not { } p)
            return;

        cmbSampleRate.Text = p.SampleRate.ToString(CultureInfo.InvariantCulture);
        rbStereo.Checked = p.Stereo;
        rbMono.Checked = !p.Stereo;
        chkNormEnabled.Checked = p.NormalizeEnabled;
        txtLufs.Text = p.TargetLufs.ToString(CultureInfo.InvariantCulture);
        txtTruePeak.Text = p.TruePeakCeilingDbtp.ToString(CultureInfo.InvariantCulture);
        chkLufsPriority.Checked = p.PrioritizeLufsOverTruePeak;
        chkLowpassEnabled.Checked = p.LowpassEnabled;
        txtLowpass.Text = p.LowpassCutoffHz.ToString(CultureInfo.InvariantCulture);
        chkDcEnabled.Checked = p.DcOffsetEnabled;
        txtDcOffset.Text = p.DcOffsetValue.ToString(CultureInfo.InvariantCulture);
        chkSilencePaddingEnabled.Checked = p.SilencePaddingEnabled;
        txtSilencePaddingSeconds.Text = p.SilencePaddingSeconds.ToString(CultureInfo.InvariantCulture);
        if (Array.IndexOf(DitherModes.All, p.DitherMode) >= 0)
            cmbDither.SelectedItem = p.DitherMode;
    }

    private ProcessingOptions ReadSettings()
    {
        if (!int.TryParse(cmbSampleRate.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int sampleRate) || sampleRate < 4000 || sampleRate > 192000)
            throw new FormatException("Target sample rate must be a whole number of Hz between 4000 and 192000.");

        double lowpass = ParseDoubleStrict(txtLowpass.Text, "Lowpass cutoff (Hz)");
        if (chkLowpassEnabled.Checked && (lowpass <= 0 || lowpass >= sampleRate / 2.0))
            throw new FormatException($"Lowpass cutoff must be above 0 and below the target rate's Nyquist frequency ({sampleRate / 2} Hz), or disable the lowpass filter.");

        return new ProcessingOptions
        {
            SampleRate = sampleRate,
            BitDepth = 16,
            Stereo = rbStereo.Checked,
            NormalizeEnabled = chkNormEnabled.Checked,
            TargetLufs = ParseDoubleStrict(txtLufs.Text, "Target LUFS"),
            TruePeakCeilingDbtp = ParseDoubleStrict(txtTruePeak.Text, "True Peak ceiling (dBTP)"),
            // Only meaningful while normalizing -- left on with Normalization off it would lift
            // the True Peak ceiling to 0 dBTP for no reason.
            PrioritizeLufsOverTruePeak = chkNormEnabled.Checked && chkLufsPriority.Checked,
            LowpassEnabled = chkLowpassEnabled.Checked,
            LowpassCutoffHz = lowpass,
            DcOffsetEnabled = chkDcEnabled.Checked,
            DcOffsetValue = ParseDoubleStrict(txtDcOffset.Text, "DC manual offset"),
            SilencePaddingEnabled = chkSilencePaddingEnabled.Checked,
            SilencePaddingSeconds = Math.Max(0.0, ParseDoubleStrict(txtSilencePaddingSeconds.Text, "Silence padding seconds")),
            DitherMode = cmbDither.SelectedItem?.ToString() ?? DitherModes.Tpdf,
        };
    }

    private async Task ExportAsync()
    {
        string inputPath = txtInput.Text.Trim();
        string outputPath = txtOutput.Text.Trim();
        ProcessingOptions settings;
        try
        {
            if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
                throw new FileNotFoundException("Choose a valid input WAV file.");
            if (string.IsNullOrWhiteSpace(outputPath))
                throw new InvalidOperationException("Choose an output WAV file.");
            if (string.Equals(Path.GetFullPath(inputPath), Path.GetFullPath(outputPath), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Output must be a different file than Input.");
            settings = ReadSettings();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Export Resampled WAV", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (File.Exists(outputPath) &&
            MessageBox.Show(this, $"{Path.GetFileName(outputPath)} already exists. Overwrite it?", "Export Resampled WAV",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        ExportWavSettingsStore.Save(new ExportWavSettings { InputPath = inputPath, OutputPath = outputPath, Processing = settings });

        using var cts = new CancellationTokenSource();
        _runCts = cts;
        SetRunning(true);
        txtLog.Clear();
        SetProgress(0);
        try
        {
            var engine = new OptimizerEngine();
            engine.Log += AppendLog;
            engine.ProgressChanged += SetProgress;
            await engine.ExportWavAsync(inputPath, outputPath, settings, cts.Token);
        }
        catch (OperationCanceledException)
        {
            AppendLog($"Export cancelled at {DateTime.Now:yyyy-MM-dd HH:mm:ss}. Output file was not written.");
            SetProgress(0);
        }
        catch (Exception ex)
        {
            AppendLog($"Export failed: {ex.Message}");
            MessageBox.Show(this, ex.Message, "Export Resampled WAV", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _runCts = null;
            SetRunning(false);
        }

        if (_closeAfterCancel)
            Close();
    }

    private void SetRunning(bool running)
    {
        btnExport.Text = running ? "Cancel" : "Export WAV";
        var oldImage = btnExport.Image;
        btnExport.Image = running ? Icons.Stop(_iconSize, Color.White) : Icons.Export(_iconSize, Color.White);
        oldImage?.Dispose();
        progress.Visible = running || progress.Value > 0;
        foreach (Control c in new Control[] { txtInput, txtOutput, btnBrowseInput, btnBrowseOutput, btnCopyOutputFromInput, cmbSampleRate, rbStereo, rbMono,
                     chkNormEnabled, txtTruePeak, chkLowpassEnabled, chkDcEnabled, chkSilencePaddingEnabled, cmbDither })
            c.Enabled = !running;
        UpdateEnabledStates();
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (_runCts is null)
            return;

        // Don't tear the window down under a running background export -- cancel it and close
        // once it has actually stopped.
        e.Cancel = true;
        _closeAfterCancel = true;
        _runCts.Cancel();
    }

    private void BrowseInput()
    {
        using var ofd = new OpenFileDialog
        {
            Title = "Choose input WAV",
            Filter = "WAV files (*.wav;*.wave)|*.wav;*.wave|All files (*.*)|*.*",
        };
        if (ofd.ShowDialog(this) != DialogResult.OK)
            return;

        txtInput.Text = ofd.FileName;
        if (string.IsNullOrWhiteSpace(txtOutput.Text))
            CopyOutputPathFromInput();
    }

    private void BrowseOutput()
    {
        using var sfd = new SaveFileDialog
        {
            Title = "Choose output WAV",
            Filter = "WAV files (*.wav)|*.wav|All files (*.*)|*.*",
            DefaultExt = "wav",
            AddExtension = true,
            OverwritePrompt = false, // ExportAsync asks right before writing instead
        };
        if (sfd.ShowDialog(this) == DialogResult.OK)
            txtOutput.Text = sfd.FileName;
    }

    // Same idea as the main window's Copy from Input, but tagged with the target rate
    // (e.g. "song.wav" -> "song-22050Hz.wav") since this export's point is the rate change.
    private void CopyOutputPathFromInput()
    {
        string input = txtInput.Text.Trim();
        if (string.IsNullOrEmpty(input))
            return;

        string suffix = int.TryParse(cmbSampleRate.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rate) && rate > 0
            ? $"-{rate}Hz.wav"
            : "-export.wav";
        txtOutput.Text = input.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)
            ? input[..^4] + suffix
            : input + suffix;
    }

    private void AppendLog(string text)
    {
        if (InvokeRequired)
        {
            BeginInvoke(new Action<string>(AppendLog), text);
            return;
        }
        txtLog.AppendText(text + Environment.NewLine);
    }

    private void SetProgress(int value)
    {
        if (InvokeRequired)
        {
            BeginInvoke(new Action<int>(SetProgress), value);
            return;
        }
        progress.Value = Math.Clamp(value, progress.Minimum, progress.Maximum);
    }

    private static double ParseDoubleStrict(string text, string fieldLabel)
    {
        if (!double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || double.IsNaN(value) || double.IsInfinity(value))
            throw new FormatException($"\"{fieldLabel}\" must be a number (use '.' as the decimal separator).");
        return value;
    }
}
