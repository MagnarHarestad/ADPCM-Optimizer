using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AdpcmOptimizer;

public sealed class MainForm : Form
{
    private readonly TextBox txtInput = new() { Width = 460 };
    private readonly TextBox txtOutput = new() { Width = 460 };

    // AutoSize + a MinimumSize floor (instead of a fixed Width) so the button always grows to
    // fit its own text at whatever DPI/font-scaling is actually in effect -- a hardcoded pixel
    // Width was confirmed too narrow on a different-DPI laptop, clipping "Browse..." mid-word.
    private readonly Button btnBrowseInput = new() { Text = "Browse...", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(100, 0) };
    private readonly Button btnBrowseOutput = new() { Text = "Browse...", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(100, 0) };
    private readonly Button btnCopyOutputFromInput = new() { Text = "Copy from Input", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };

    private readonly TextBox txtSampleRate = new() { Width = 110, Text = "48000" };
    private readonly TextBox txtBitDepth = new() { Width = 110, Text = "16", ReadOnly = true };
    private readonly RadioButton rbStereo = new() { Text = "Stereo", AutoSize = true, Checked = true };
    private readonly RadioButton rbMono = new() { Text = "Mono", AutoSize = true };
    private readonly TextBox txtLufs = new() { Width = 110, Text = "-11" };
    private readonly TextBox txtTruePeak = new() { Width = 110, Text = "-2" };
    private readonly CheckBox chkLowpassEnabled = new() { Text = "Enable", AutoSize = true, Checked = true };
    private readonly TextBox txtLowpass = new() { Width = 110, Text = "16000" };
    private readonly CheckBox chkDcEnabled = new() { Text = "Enable", AutoSize = true, Checked = true };
    private readonly TextBox txtDcOffset = new() { Width = 110, Text = "0" };
    private readonly CheckBox chkSilencePaddingEnabled = new() { Text = "Enable", AutoSize = true, Checked = false };
    private readonly TextBox txtSilencePaddingSeconds = new() { Width = 110, Text = "0" };
    private readonly ComboBox cmbDither = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
    private readonly CheckBox chkNormEnabled = new() { Text = "Enable", AutoSize = true, Checked = true };
    private readonly CheckBox chkLufsPriority = new() { Text = "Prioritize LUFS over True Peak ceiling (still hard-capped at 0 dBTP)", AutoSize = true };

    private readonly TextBox txtBlockSize = new() { Width = 110, Text = "8" };
    private readonly RadioButton rbNoiseOn = new() { Text = "On", AutoSize = true };
    private readonly RadioButton rbNoiseOff = new() { Text = "Off", AutoSize = true, Checked = true };
    private readonly TextBox txtLookahead = new() { Width = 110, Text = "10" };
    private readonly TextBox txtOptimizeLookaheadSpec = new() { Width = 200, Text = "9-11" };
    private readonly TextBox txtOptimizeLowpassCutoffsSpec = new() { Width = 260, Text = "" };
    private readonly TextBox txtExcerptCoverage = new() { Width = 110, Text = "100" };
    private readonly TextBox txtExcerptSegment = new() { Width = 110, Text = "3" };
    private readonly Label lblExcerptInfo = new() { AutoSize = true, ForeColor = Color.Gray };

    private readonly Button btnConvert = new() { Text = "Convert", Width = 140, Height = 34 };
    private readonly Button btnOptimize = new() { Text = "Optimize & Convert", Width = 180, Height = 34 };
    private readonly Button btnPreviewOriginal = new() { Text = "Preview Original", Width = 150, Height = 34 };
    private readonly Button btnPreviewDecoded = new() { Text = "Preview Decoded", Width = 150, Height = 34 };
    private readonly Button btnAB = new() { Text = "A/B Compare", Width = 150, Height = 34 };
    private readonly ProgressBar progress = new() { Dock = DockStyle.Fill, Style = ProgressBarStyle.Continuous, Minimum = 0, Maximum = 100, Visible = false };
    private readonly Label lblStatus = new() { AutoSize = true, Text = "Ready." };
    private readonly TextBox txtLog = new() { Multiline = true, ScrollBars = ScrollBars.Vertical, ReadOnly = true, Dock = DockStyle.Fill, Font = new Font(FontFamily.GenericMonospace, 9.0f) };
    private readonly SpectrumPanel spectrumPanel = new() { Dock = DockStyle.Fill, Visible = false };
    // 40ms (25Hz) caused enough sustained FFT+GDI+ CPU/GC load to starve the audio playback
    // thread over time (heard as the track gradually slowing down and crackling during A/B
    // Compare) -- 150ms is still visually responsive for a spectrum display but cuts that
    // load by ~4x.
    private readonly System.Windows.Forms.Timer spectrumTimer = new() { Interval = 150 };
    private readonly GroupBox logGroup = new() { Text = "Log", Dock = DockStyle.Fill, Padding = new Padding(10) };
    private readonly Button btnOpenReport = new() { Text = "Report History", Width = 140, Height = 34 };
    private readonly ComboBox cmbAmigaTemplate = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly TextBox txtAbInterval = new() { Width = 110, Text = "3000" };

    private readonly MenuStrip menuStrip = new();
    private readonly ToolStripMenuItem menuAbout = new("About ADPCM Optimizer...");
    private readonly ToolStripMenuItem menuHelp = new("Help/FAQ...");
    private readonly ToolStripMenuItem menuAnalyzeExisting = new("Analyze Existing Files...");
    private readonly ToolStripMenuItem menuLoadSettings = new("Load Settings...");
    private readonly ToolStripMenuItem menuSaveSettings = new("Save Settings...");

    private readonly AppSettings _settings;
    private PlaybackService? _playbackService;
    private bool _syncingAmigaTemplate;
    private string? _lastOutputPath;
    private CancellationTokenSource? _runCts;
    private ActiveRun _activeRun = ActiveRun.None;

    // Set when "Analyze Existing Files" paths are loaded into Input/Output, for cases that a
    // single Output path can't express: a headerless raw ADPCM stream (needs a sample rate) or
    // material split into two mono files (needs the right-channel path too). Cleared whenever
    // Output is edited by anything other than that load, so a stale right-channel/rate doesn't
    // silently get reused against an unrelated Output file.
    private string? _abAdpcmRightPath;
    private int? _abRawSampleRateHz;
    private bool _settingAbPathsProgrammatically;

    private enum ActiveRun { None, Convert, Optimize }

    public MainForm()
    {
        Text = "ADPCM Optimizer";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1040, 980);
        AutoScroll = true;

        _settings = SettingsStore.Load();

        txtInput.Text = _settings.InputPath ?? string.Empty;
        txtOutput.Text = _settings.OutputPath ?? string.Empty;

        cmbDither.Items.AddRange(DitherModes.All.Cast<object>().ToArray());
        if (cmbDither.Items.Contains(_settings.Processing.DitherMode))
            cmbDither.SelectedItem = _settings.Processing.DitherMode;
        else
            cmbDither.SelectedIndex = 0;

        cmbAmigaTemplate.Items.Add("Custom");
        foreach (var template in AmigaPeriodTemplates.All)
            cmbAmigaTemplate.Items.Add(template);

        ApplySettingsToControls(_settings);
        SelectAmigaTemplateFromSampleRate(_settings.Processing.SampleRate);
        EnsureLowpassBelowNyquist();

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(14),
            ColumnCount = 3,
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 240));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        // AutoSize (not a fixed pixel width) so this column always grows to fit whatever it
        // actually holds -- a single Browse button on the Input row, or Browse + Copy from
        // Input side by side on the Output row -- at any DPI/font-scaling, same reasoning as
        // the Browse buttons' own AutoSize fix above.
        root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var outputButtonsPanel = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, FlowDirection = FlowDirection.LeftToRight };
        outputButtonsPanel.Controls.Add(btnBrowseOutput);
        outputButtonsPanel.Controls.Add(btnCopyOutputFromInput);

        int row = 0;
        AddFileRow(root, row++, "Input file", txtInput, btnBrowseInput);
        AddFileRow(root, row++, "Output file", txtOutput, outputButtonsPanel);
        AddComboRow(root, row++, "Amiga period template (PAL)", cmbAmigaTemplate);
        AddFieldPairWithRadioRow(root, row++, "Sample rate (Hz)", txtSampleRate, "Bit depth", txtBitDepth, "Channel mode", rbStereo, rbMono);
        AddCheckWithFieldsRow(root, row++, "Normalization", chkNormEnabled, "Target LUFS", txtLufs, "True Peak ceiling (dBTP)", txtTruePeak);
        AddFieldRow(root, row++, "", chkLufsPriority);
        AddCheckWithFieldRow(root, row++, "Lowpass filter", chkLowpassEnabled, "Lowpass cutoff (Hz)", txtLowpass);
        AddCheckWithFieldRow(root, row++, "DC-offset correction", chkDcEnabled, "Manual offset", txtDcOffset);
        AddCheckWithFieldRow(root, row++, "Silence padding before song starts", chkSilencePaddingEnabled, "Seconds", txtSilencePaddingSeconds);
        AddComboRow(root, row++, "Dither", cmbDither);
        AddFieldPairRow(root, row++, "ADPCM block size pow2", txtBlockSize, "ADPCM lookahead", txtLookahead);
        AddRadioRow(root, row++, "ADPCM noise shaping", rbNoiseOn, rbNoiseOff);
        AddFieldRow(root, row++, "Optimize lookahead (e.g. 5-7,9,13)", txtOptimizeLookaheadSpec);
        AddFieldRow(root, row++, "Optimize lowpass cutoffs Hz (e.g. 6000,6500,7900,9000)", txtOptimizeLowpassCutoffsSpec);
        AddFieldPairRow(root, row++, "Optimize excerpt coverage (%)", txtExcerptCoverage, "Excerpt segment length (s)", txtExcerptSegment);
        AddInfoRow(root, row++, lblExcerptInfo);
        AddFieldRow(root, row++, "A/B switch interval (ms)", txtAbInterval);

        var buttonPanel = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        buttonPanel.Controls.Add(btnConvert);
        buttonPanel.Controls.Add(btnOptimize);
        buttonPanel.Controls.Add(btnPreviewOriginal);
        buttonPanel.Controls.Add(btnPreviewDecoded);
        buttonPanel.Controls.Add(btnAB);
        buttonPanel.Controls.Add(btnOpenReport);

        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(buttonPanel, 1, row++);
        root.SetColumnSpan(buttonPanel, 2);

        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(progress, 1, row++);
        root.SetColumnSpan(progress, 2);

        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(lblStatus, 1, row++);
        root.SetColumnSpan(lblStatus, 2);

        logGroup.Controls.Add(spectrumPanel);
        logGroup.Controls.Add(txtLog);
        txtLog.Dock = DockStyle.Fill;

        var menuRoot = new ToolStripMenuItem("☰ Menu");
        menuRoot.DropDownItems.Add(menuAbout);
        menuRoot.DropDownItems.Add(menuHelp);
        menuRoot.DropDownItems.Add(menuAnalyzeExisting);
        menuRoot.DropDownItems.Add(menuLoadSettings);
        menuRoot.DropDownItems.Add(menuSaveSettings);
        menuStrip.Items.Add(menuRoot);
        MainMenuStrip = menuStrip;

        Controls.Add(logGroup);
        Controls.Add(root);
        Controls.Add(menuStrip);

        menuAbout.Click += (_, _) => ShowAbout();
        menuHelp.Click += (_, _) => ShowHelp();
        menuAnalyzeExisting.Click += async (_, _) => await AnalyzeExistingFilesAsync();
        menuLoadSettings.Click += (_, _) => LoadSettingsFromFile();
        menuSaveSettings.Click += (_, _) => SaveSettingsToFile();
        btnBrowseInput.Click += (_, _) => BrowseInput();
        btnBrowseOutput.Click += (_, _) => BrowseOutput();
        btnCopyOutputFromInput.Click += (_, _) => CopyOutputPathFromInput();
        btnConvert.Click += async (_, _) =>
        {
            if (_activeRun == ActiveRun.Convert) { CancelRun(); return; }
            await ConvertAsync();
        };
        btnOptimize.Click += async (_, _) =>
        {
            if (_activeRun == ActiveRun.Optimize) { CancelRun(); return; }
            await OptimizeAsync();
        };
        btnPreviewOriginal.Click += async (_, _) => await PreviewOriginalAsync();
        btnPreviewDecoded.Click += async (_, _) => await PreviewDecodedAsync();
        btnAB.Click += async (_, _) => await ToggleAbPreviewAsync();
        btnOpenReport.Click += (_, _) => ShowReportHistory();
        txtSampleRate.TextChanged += (_, _) => OnSampleRateTextChanged();
        cmbAmigaTemplate.SelectedIndexChanged += (_, _) => OnAmigaTemplateChanged();
        txtInput.TextChanged += (_, _) => RefreshExcerptIndicator();
        txtOutput.TextChanged += (_, _) =>
        {
            if (_settingAbPathsProgrammatically)
                return;
            _abAdpcmRightPath = null;
            _abRawSampleRateHz = null;
        };
        txtExcerptCoverage.TextChanged += (_, _) => RefreshExcerptIndicator();
        txtExcerptSegment.TextChanged += (_, _) => RefreshExcerptIndicator();
        spectrumTimer.Tick += (_, _) => UpdateSpectrumDisplay();

        FormClosing += (_, _) => { StopPlayback(); PersistSettings(); };
        UpdatePlaybackButtons();
        RefreshExcerptIndicator();

        DarkTheme.Apply(this);
    }

    private void RefreshExcerptIndicator()
    {
        double coverage = Math.Clamp(ParseDouble(txtExcerptCoverage.Text, 100.0), 0.0, 100.0);
        double segmentSeconds = Math.Max(0.25, ParseDouble(txtExcerptSegment.Text, 3.0));

        if (coverage >= 100.0)
        {
            lblExcerptInfo.Text = "100% = scores candidates against the whole file (no excerpting).";
            return;
        }

        double? duration = string.IsNullOrWhiteSpace(txtInput.Text) ? null : WavFile.TryReadDurationSeconds(txtInput.Text.Trim());
        if (duration is null || duration <= 0)
        {
            lblExcerptInfo.Text = "Choose an input file to preview the resulting excerpt plan.";
            return;
        }

        var plan = ExcerptPlanner.Compute(duration.Value, coverage, segmentSeconds);
        double actualPercent = plan.TotalSeconds / duration.Value * 100.0;
        lblExcerptInfo.Text = $"-> {plan.SegmentCount} x {plan.SegmentSeconds:F1}s excerpts = {plan.TotalSeconds:F1}s total (~{actualPercent:F0}% of {duration.Value:F1}s). The final file is always encoded in full.";
    }

    private void ShowAbout()
    {
        using var about = new AboutForm();
        about.ShowDialog(this);
    }

    private void ShowHelp()
    {
        using var help = new HelpForm();
        help.ShowDialog(this);
    }

    private void ApplySettingsToControls(AppSettings settings)
    {
        txtSampleRate.Text = settings.Processing.SampleRate.ToString(CultureInfo.InvariantCulture);
        txtBitDepth.Text = settings.Processing.BitDepth.ToString(CultureInfo.InvariantCulture);
        rbStereo.Checked = settings.Processing.Stereo;
        rbMono.Checked = !settings.Processing.Stereo;
        txtLufs.Text = settings.Processing.TargetLufs.ToString(CultureInfo.InvariantCulture);
        txtTruePeak.Text = settings.Processing.TruePeakCeilingDbtp.ToString(CultureInfo.InvariantCulture);
        chkLowpassEnabled.Checked = settings.Processing.LowpassEnabled;
        txtLowpass.Text = settings.Processing.LowpassCutoffHz.ToString(CultureInfo.InvariantCulture);
        chkDcEnabled.Checked = settings.Processing.DcOffsetEnabled;
        txtDcOffset.Text = settings.Processing.DcOffsetValue.ToString(CultureInfo.InvariantCulture);
        chkSilencePaddingEnabled.Checked = settings.Processing.SilencePaddingEnabled;
        txtSilencePaddingSeconds.Text = settings.Processing.SilencePaddingSeconds.ToString(CultureInfo.InvariantCulture);
        chkNormEnabled.Checked = settings.Processing.NormalizeEnabled;
        chkLufsPriority.Checked = settings.Processing.PrioritizeLufsOverTruePeak;
        txtBlockSize.Text = settings.Adpcm.BlockSizePow2.ToString(CultureInfo.InvariantCulture);
        rbNoiseOn.Checked = settings.Adpcm.NoiseShapingEnabled;
        rbNoiseOff.Checked = !settings.Adpcm.NoiseShapingEnabled;
        txtLookahead.Text = settings.Adpcm.LookaheadLevel.ToString(CultureInfo.InvariantCulture);
        txtOptimizeLookaheadSpec.Text = ResolveLookaheadSpecForDisplay(settings.Adpcm);
        txtOptimizeLowpassCutoffsSpec.Text = ResolveLowpassCutoffsSpecForDisplay(settings);
        txtExcerptCoverage.Text = settings.Adpcm.ExcerptCoveragePercent.ToString(CultureInfo.InvariantCulture);
        txtExcerptSegment.Text = settings.Adpcm.ExcerptSegmentSeconds.ToString(CultureInfo.InvariantCulture);
    }

    private static void AddFileRow(TableLayoutPanel root, int row, string label, Control value, Control button)
        => AddRow(root, row, label, value, button);

    // For short-value fields (a handful of digits) -- keeps the control at its own declared
    // width instead of stretching it across the whole value column like a file-path field.
    private static void AddFieldRow(TableLayoutPanel root, int row, string label, Control value)
    {
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var lbl = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 3, 3) };
        root.Controls.Add(lbl, 0, row);
        value.Anchor = AnchorStyles.Left;
        value.Margin = new Padding(3, 3, 3, 3);
        root.Controls.Add(value, 1, row);
    }

    // Packs two short-value fields (e.g. numeric settings that only ever hold a handful of
    // characters) onto a single row instead of each claiming a full-width row on its own.
    // label1 sits in column 0 like every other row's label, so field1 lines up with the
    // value column (same X position as Lowpass cutoff, A/B interval, file paths, etc.).
    private static void AddFieldPairRow(TableLayoutPanel root, int row, string label1, Control field1, string label2, Control field2)
    {
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var lbl1 = new Label { Text = label1, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 3, 3) };
        root.Controls.Add(lbl1, 0, row);

        var panel = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };

        field1.Anchor = AnchorStyles.Left;
        field1.Margin = new Padding(0, 3, 24, 3);

        var lbl2 = new Label { Text = label2, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 6, 3) };
        field2.Anchor = AnchorStyles.Left;
        field2.Margin = new Padding(0, 3, 3, 3);

        panel.Controls.Add(field1);
        panel.Controls.Add(lbl2);
        panel.Controls.Add(field2);

        root.Controls.Add(panel, 1, row);
        root.SetColumnSpan(panel, 2);
    }

    // Same idea as AddFieldPairRow, with a trailing radio-button group appended for a third
    // related setting on the same line (e.g. Sample rate / Bit depth / Channel mode).
    private static void AddFieldPairWithRadioRow(TableLayoutPanel root, int row, string label1, Control field1, string label2, Control field2, string radioLabel, RadioButton radio1, RadioButton radio2)
    {
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var lbl1 = new Label { Text = label1, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 3, 3) };
        root.Controls.Add(lbl1, 0, row);

        var panel = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };

        field1.Anchor = AnchorStyles.Left;
        field1.Margin = new Padding(0, 3, 24, 3);

        var lbl2 = new Label { Text = label2, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 6, 3) };
        field2.Anchor = AnchorStyles.Left;
        field2.Margin = new Padding(0, 3, 24, 3);

        var lbl3 = new Label { Text = radioLabel, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 6, 3) };
        radio1.Margin = new Padding(0, 3, 12, 3);
        radio2.Margin = new Padding(0, 3, 3, 3);

        panel.Controls.Add(field1);
        panel.Controls.Add(lbl2);
        panel.Controls.Add(field2);
        panel.Controls.Add(lbl3);
        panel.Controls.Add(radio1);
        panel.Controls.Add(radio2);

        root.Controls.Add(panel, 1, row);
        root.SetColumnSpan(panel, 2);
    }

    // Full-width, no-label informational text row (e.g. a computed hint that updates live).
    private static void AddInfoRow(TableLayoutPanel root, int row, Label info)
    {
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        info.Margin = new Padding(3, 0, 3, 8);
        root.Controls.Add(info, 0, row);
        root.SetColumnSpan(info, 3);
    }

    private static void AddComboRow(TableLayoutPanel root, int row, string label, ComboBox combo)
    {
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var lbl = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 3, 3) };
        root.Controls.Add(lbl, 0, row);
        combo.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        root.Controls.Add(combo, 1, row);
        root.SetColumnSpan(combo, 2);
    }

    private static void AddRadioRow(TableLayoutPanel root, int row, string label, RadioButton first, RadioButton second)
    {
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var lbl = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 3, 3) };
        var panel = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
        panel.Controls.Add(first);
        panel.Controls.Add(second);
        root.Controls.Add(lbl, 0, row);
        root.Controls.Add(panel, 1, row);
        root.SetColumnSpan(panel, 2);
    }

    // A single "Enable" checkbox with one dependent field on the same row, e.g. "Lowpass
    // filter | [x] Enable   Lowpass cutoff (Hz) [____]" -- the checkbox directly controls
    // whether the field alongside it has any effect, so they read as one unit instead of
    // being split across two rows.
    private static void AddCheckWithFieldRow(TableLayoutPanel root, int row, string label, CheckBox check, string fieldLabel, Control field)
    {
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var lbl = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 3, 3) };
        root.Controls.Add(lbl, 0, row);

        var panel = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
        check.Margin = new Padding(0, 3, 24, 3);
        panel.Controls.Add(check);

        var fieldLbl = new Label { Text = fieldLabel, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 8, 6, 3) };
        field.Anchor = AnchorStyles.Left;
        field.Margin = new Padding(0, 3, 3, 3);
        panel.Controls.Add(fieldLbl);
        panel.Controls.Add(field);

        root.Controls.Add(panel, 1, row);
        root.SetColumnSpan(panel, 2);
    }

    // Same idea as AddCheckWithFieldRow but for two dependent fields, e.g.
    // "Normalization | [x] Enable   Target LUFS [___]   True Peak ceiling (dBTP) [___]".
    private static void AddCheckWithFieldsRow(TableLayoutPanel root, int row, string label, CheckBox check, string field1Label, Control field1, string field2Label, Control field2)
    {
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var lbl = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 3, 3) };
        root.Controls.Add(lbl, 0, row);

        var panel = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
        check.Margin = new Padding(0, 3, 24, 3);
        panel.Controls.Add(check);

        var lbl1 = new Label { Text = field1Label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 8, 6, 3) };
        field1.Anchor = AnchorStyles.Left;
        field1.Margin = new Padding(0, 3, 24, 3);
        panel.Controls.Add(lbl1);
        panel.Controls.Add(field1);

        var lbl2 = new Label { Text = field2Label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 8, 6, 3) };
        field2.Anchor = AnchorStyles.Left;
        field2.Margin = new Padding(0, 3, 3, 3);
        panel.Controls.Add(lbl2);
        panel.Controls.Add(field2);

        root.Controls.Add(panel, 1, row);
        root.SetColumnSpan(panel, 2);
    }

    private static void AddRow(TableLayoutPanel root, int row, string label, Control? value, Control? button)
    {
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var lbl = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 3, 3) };
        root.Controls.Add(lbl, 0, row);
        value.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        root.Controls.Add(value, 1, row);
        if (button != null)
        {
            button.Anchor = AnchorStyles.Left;
            root.Controls.Add(button, 2, row);
        }
    }

    private void BrowseInput()
    {
        using var ofd = new OpenFileDialog
        {
            Title = "Choose input audio",
            Filter = "Audio files (*.wav;*.wave;*.aif;*.aiff;*.flac;*.mp3;*.m4a)|*.wav;*.wave;*.aif;*.aiff;*.flac;*.mp3;*.m4a|All files (*.*)|*.*"
        };
        if (ofd.ShowDialog(this) == DialogResult.OK)
        {
            txtInput.Text = ofd.FileName;
            if (string.IsNullOrWhiteSpace(txtOutput.Text))
            {
                txtOutput.Text = Path.Combine(Path.GetDirectoryName(ofd.FileName)!, Path.GetFileNameWithoutExtension(ofd.FileName) + "_adpcm.wav");
            }
        }
    }

    private void BrowseOutput()
    {
        using var sfd = new SaveFileDialog
        {
            Title = "Choose output file",
            Filter = "WAV files (*.wav)|*.wav|All files (*.*)|*.*",
            DefaultExt = "wav",
            AddExtension = true
        };
        if (sfd.ShowDialog(this) == DialogResult.OK)
            txtOutput.Text = sfd.FileName;
    }

    private void CopyOutputPathFromInput()
    {
        string input = txtInput.Text.Trim();
        if (string.IsNullOrEmpty(input))
            return;

        txtOutput.Text = input.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)
            ? input[..^4] + "-adpcm.wav"
            : input + "-adpcm.wav";
    }

    private async Task ConvertAsync()
    {
        using var cts = new CancellationTokenSource();
        _runCts = cts;
        _activeRun = ActiveRun.Convert;
        try
        {
            StopPlayback();
            SetBusy(true, "Converting with current settings...");
            ClearLog();
            SetProgress(0);

            var settings = ReadProcessingSettings();
            var adpcm = ReadAdpcmSettings();
            ValidatePaths(out var inputPath, out var outputPath);

            var engine = new OptimizerEngine();
            engine.Log += AppendLog;
            engine.ProgressChanged += SetProgress;
            var result = await engine.ConvertAsync(inputPath, outputPath, settings, adpcm, cts.Token);

            _lastOutputPath = outputPath;
            SetStatus($"Done. Wrote {outputPath}");
            AppendLog(OptimizationReport.BuildRunReport(result.Report));
            AppendLog($"Saved to history: {result.ReportJsonPath}");
            PersistSettings();
        }
        catch (OperationCanceledException)
        {
            SetStatus("Cancelled.");
            AppendLog($"Conversion cancelled at {DateTime.Now:yyyy-MM-dd HH:mm:ss}.");
        }
        catch (Exception ex)
        {
            SetStatus("Failed.");
            MessageBox.Show(this, ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _runCts = null;
            _activeRun = ActiveRun.None;
            SetBusy(false);
        }
    }

    private async Task OptimizeAsync()
    {
        using var cts = new CancellationTokenSource();
        _runCts = cts;
        _activeRun = ActiveRun.Optimize;
        try
        {
            StopPlayback();
            SetBusy(true, "Optimizing settings and converting...");
            ClearLog();
            SetProgress(0);

            var settings = ReadProcessingSettings();
            var adpcm = ReadAdpcmSettings();
            ValidatePaths(out var inputPath, out var outputPath);

            var engine = new OptimizerEngine();
            engine.Log += AppendLog;
            engine.ProgressChanged += SetProgress;
            var result = await engine.OptimizeAndConvertAsync(inputPath, outputPath, settings, adpcm, cts.Token);

            _lastOutputPath = outputPath;
            SetStatus($"Done. Best: {result.BestResult.Candidate}");
            AppendLog(OptimizationReport.BuildRunReport(result.Report));
            AppendLog($"Saved to history: {result.ReportJsonPath}");
            PersistSettings();
        }
        catch (OperationCanceledException)
        {
            SetStatus("Cancelled.");
            AppendLog($"Optimization cancelled at {DateTime.Now:yyyy-MM-dd HH:mm:ss}.");
        }
        catch (Exception ex)
        {
            SetStatus("Failed.");
            MessageBox.Show(this, ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _runCts = null;
            _activeRun = ActiveRun.None;
            SetBusy(false);
        }
    }

    private void CancelRun()
    {
        if (_runCts is null)
            return;

        btnConvert.Enabled = false;
        btnOptimize.Enabled = false;
        SetStatus("Cancelling...");
        _runCts.Cancel();
    }

    private async Task PreviewOriginalAsync()
    {
        try
        {
            if (_playbackService is not null && _playbackService.Mode == PlaybackMode.Original)
            {
                StopPlayback();
                return;
            }

            ValidatePreviewInput(out var inputPath, out _);
            StopPlayback();
            SetStatus("Previewing original...");
            await EnsurePlaybackService().PlayOriginalAsync(inputPath);
            UpdatePlaybackButtons();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Preview error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task PreviewDecodedAsync()
    {
        try
        {
            if (_playbackService is not null && _playbackService.Mode == PlaybackMode.Decoded)
            {
                StopPlayback();
                return;
            }

            ValidatePreviewOutput(out var outputPath);
            StopPlayback();
            SetBusy(true, "Preparing decoded preview...");
            await EnsurePlaybackService().PlayDecodedAsync(outputPath, _abAdpcmRightPath, _abRawSampleRateHz);
            SetStatus("Previewing decoded ADPCM...");
            UpdatePlaybackButtons();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Preview error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task ToggleAbPreviewAsync()
    {
        try
        {
            if (_playbackService is not null && _playbackService.IsAbCompare)
            {
                StopPlayback();
                return;
            }

            ValidatePreviewPaths(out var inputPath, out var outputPath);
            StopPlayback();
            SetBusy(true, "Running A/B compare...");
            var interval = TimeSpan.FromMilliseconds(ParseInt(txtAbInterval.Text, 3000, 100, 60000));
            double silencePaddingSeconds = chkSilencePaddingEnabled.Checked
                ? Math.Max(0.0, ParseDouble(txtSilencePaddingSeconds.Text, 0.0))
                : 0.0;
            var playback = EnsurePlaybackService();
            await playback.StartAbCompareAsync(inputPath, outputPath, interval, _abAdpcmRightPath, _abRawSampleRateHz, silencePaddingSeconds);
            SetStatus("A/B compare running - Original active");
            UpdatePlaybackButtons();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Preview error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void ShowReportHistory()
    {
        try
        {
            var history = ReportHistoryStore.LoadHistory();
            using var dlg = new ReportHistoryForm(history);
            if (dlg.ShowDialog(this) == DialogResult.OK && dlg.SelectedRecord != null)
                LoadHistoryRecord(dlg.SelectedRecord);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Report history", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task AnalyzeExistingFilesAsync()
    {
        using var dlg = new AnalyzeFilesForm();
        if (dlg.ShowDialog(this) != DialogResult.OK)
            return;

        try
        {
            StopPlayback();
            SetBusy(true, "Analyzing existing files...");
            ClearLog();
            SetProgress(0);

            var engine = new OptimizerEngine();
            engine.Log += AppendLog;
            engine.ProgressChanged += SetProgress;
            var result = await engine.AnalyzeExistingFilesAsync(dlg.OriginalPath, dlg.AdpcmPath, dlg.AdpcmPathRight, dlg.RawSampleRateHz);

            SetStatus($"Done. Score: {result.BestResult.Score:F2}");
            AppendLog(OptimizationReport.BuildRunReport(result.Report));
            AppendLog($"Saved to history: {result.ReportJsonPath}");

            var load = MessageBox.Show(this,
                "Load these files into Input/Output, so Preview and A/B Compare can use them?",
                "Analyze Existing Files", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (load == DialogResult.Yes)
            {
                StopPlayback();
                _settingAbPathsProgrammatically = true;
                try
                {
                    txtInput.Text = dlg.OriginalPath;
                    txtOutput.Text = dlg.AdpcmPath;
                    _abAdpcmRightPath = dlg.AdpcmPathRight;
                    _abRawSampleRateHz = dlg.RawSampleRateHz;
                }
                finally
                {
                    _settingAbPathsProgrammatically = false;
                }
                UpdatePlaybackButtons();
                AppendLog("Loaded into Input/Output for Preview and A/B Compare.");
            }
        }
        catch (Exception ex)
        {
            SetStatus("Failed.");
            MessageBox.Show(this, ex.Message, "Analyze Existing Files", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void LoadHistoryRecord(OptimizationReportRecord record)
    {
        txtInput.Text = record.InputPath;
        txtOutput.Text = record.OutputPath;

        var loaded = new AppSettings
        {
            InputPath = record.InputPath,
            OutputPath = record.OutputPath,
            Processing = record.Processing,
            Adpcm = record.Adpcm,
        };
        ApplySettingsToControls(loaded);
        SelectAmigaTemplateFromSampleRate(record.Processing.SampleRate);
        EnsureLowpassBelowNyquist();
        RefreshExcerptIndicator();

        SetStatus($"Loaded settings from {record.TimestampUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}.");
        AppendLog($"Loaded settings from history entry: {record.TimestampUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss} ({(string.IsNullOrWhiteSpace(record.InputPath) ? "unknown file" : Path.GetFileName(record.InputPath))})");
    }

    private void SaveSettingsToFile()
    {
        using var sfd = new SaveFileDialog
        {
            Title = "Save settings",
            Filter = "JSON files (*.json)|*.json|All files (*.*)|*.*",
            DefaultExt = "json",
            AddExtension = true,
        };
        if (sfd.ShowDialog(this) != DialogResult.OK)
            return;

        try
        {
            var settings = new AppSettings
            {
                InputPath = txtInput.Text.Trim(),
                OutputPath = txtOutput.Text.Trim(),
                Processing = ReadProcessingSettings(),
                Adpcm = ReadAdpcmSettings(),
            };
            string json = JsonSerializer.Serialize(settings, AppJson.Default);
            File.WriteAllText(sfd.FileName, json);
            SetStatus($"Settings saved to {sfd.FileName}");
            AppendLog($"Saved settings to: {sfd.FileName}");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Save Settings", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void LoadSettingsFromFile()
    {
        using var ofd = new OpenFileDialog
        {
            Title = "Load settings",
            Filter = "JSON files (*.json)|*.json|All files (*.*)|*.*",
        };
        if (ofd.ShowDialog(this) != DialogResult.OK)
            return;

        try
        {
            string json = File.ReadAllText(ofd.FileName);
            var loaded = JsonSerializer.Deserialize<AppSettings>(json, AppJson.Default);
            if (loaded is null)
            {
                MessageBox.Show(this, "That file doesn't contain valid settings.", "Load Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            txtInput.Text = loaded.InputPath ?? string.Empty;
            txtOutput.Text = loaded.OutputPath ?? string.Empty;
            ApplySettingsToControls(loaded);
            SelectAmigaTemplateFromSampleRate(loaded.Processing.SampleRate);
            EnsureLowpassBelowNyquist();
            RefreshExcerptIndicator();

            SetStatus($"Settings loaded from {ofd.FileName}");
            AppendLog($"Loaded settings from file: {ofd.FileName}");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Load Settings", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private ProcessingOptions ReadProcessingSettings()
    {
        int sampleRate = ResolveSampleRate();
        int bitDepth = ParseInt(txtBitDepth.Text, 16, 16, 16);
        double lufs = ParseDouble(txtLufs.Text, -11.0);
        double tp = ParseDouble(txtTruePeak.Text, -2.0);
        double lowpass = ParseDouble(txtLowpass.Text, 16000.0);
        double dc = ParseDouble(txtDcOffset.Text, 0.0);
        double silencePaddingSeconds = Math.Max(0.0, ParseDouble(txtSilencePaddingSeconds.Text, 0.0));

        if (bitDepth != 16)
            throw new NotSupportedException("This workflow requires 16-bit PCM before adpcm-xq.");

        return new ProcessingOptions
        {
            SampleRate = sampleRate,
            BitDepth = bitDepth,
            Stereo = rbStereo.Checked,
            TargetLufs = lufs,
            TruePeakCeilingDbtp = tp,
            LowpassEnabled = chkLowpassEnabled.Checked,
            LowpassCutoffHz = lowpass,
            DcOffsetEnabled = chkDcEnabled.Checked,
            DcOffsetValue = dc,
            SilencePaddingEnabled = chkSilencePaddingEnabled.Checked,
            SilencePaddingSeconds = silencePaddingSeconds,
            NormalizeEnabled = chkNormEnabled.Checked,
            PrioritizeLufsOverTruePeak = chkLufsPriority.Checked,
            DitherMode = cmbDither.SelectedItem?.ToString() ?? DitherModes.Tpdf,
        };
    }

    private AdpcmOptions ReadAdpcmSettings()
    {
        int blockSizePow2 = ParseIntStrict(txtBlockSize.Text, 8, 15, "ADPCM block size pow2 (block size = 2^n bytes)");

        string lookaheadSpec = txtOptimizeLookaheadSpec.Text.Trim();
        AdpcmOptions.ValidateLookaheadSpec(lookaheadSpec);
        int[] lookaheadLevels = AdpcmOptions.ParseLookaheadSpec(lookaheadSpec);

        string lowpassCutoffsSpec = txtOptimizeLowpassCutoffsSpec.Text.Trim();
        AdpcmOptions.ValidateLowpassCutoffsSpec(lowpassCutoffsSpec);

        return new AdpcmOptions
        {
            BlockSizePow2 = blockSizePow2,
            NoiseShapingEnabled = rbNoiseOn.Checked,
            LookaheadLevel = ParseInt(txtLookahead.Text, 10, 0, 16),
            OptimizeLookaheadSpec = lookaheadSpec,
            OptimizeLookaheadStart = lookaheadLevels.Min(),
            OptimizeLookaheadStop = lookaheadLevels.Max(),
            OptimizeLowpassCutoffsSpec = lowpassCutoffsSpec,
            ExcerptCoveragePercent = Math.Clamp(ParseDouble(txtExcerptCoverage.Text, 100.0), 0.0, 100.0),
            ExcerptSegmentSeconds = Math.Max(0.25, ParseDouble(txtExcerptSegment.Text, 3.0)),
        };
    }

    private void ValidatePaths(out string inputPath, out string outputPath)
    {
        inputPath = txtInput.Text.Trim();
        outputPath = txtOutput.Text.Trim();

        if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
            throw new FileNotFoundException("Choose a valid input file.", inputPath);
        if (string.IsNullOrWhiteSpace(outputPath))
            throw new InvalidOperationException("Choose an output file.");
    }

    private void ValidatePreviewInput(out string inputPath, out string outputPath)
    {
        inputPath = txtInput.Text.Trim();
        outputPath = txtOutput.Text.Trim();

        if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
            throw new FileNotFoundException("Choose a valid input file.", inputPath);
    }

    private void ValidatePreviewOutput(out string outputPath)
    {
        outputPath = txtOutput.Text.Trim();
        if (string.IsNullOrWhiteSpace(outputPath) || !File.Exists(outputPath))
            throw new FileNotFoundException("Choose a valid encoded output file first.", outputPath);
    }

    private void ValidatePreviewPaths(out string inputPath, out string outputPath)
    {
        ValidatePaths(out inputPath, out outputPath);
        if (!File.Exists(outputPath))
            throw new FileNotFoundException("Run Convert or Optimize first so the encoded output exists.", outputPath);
    }

    private void SetProgress(int value)
    {
        if (InvokeRequired)
        {
            BeginInvoke(new Action<int>(SetProgress), value);
            return;
        }

        int clamped = Math.Clamp(value, 0, 100);
        if (clamped > progress.Maximum)
            clamped = progress.Maximum;
        progress.Visible = true;
        progress.Style = ProgressBarStyle.Continuous;
        progress.Value = clamped;
    }

    private void StopPlayback()
    {
        if (_playbackService is null)
            return;

        _playbackService.Stop();
        UpdatePlaybackButtons();
    }

    private PlaybackService EnsurePlaybackService()
    {
        if (_playbackService is not null)
            return _playbackService;

        _playbackService = new PlaybackService();
        _playbackService.StatusChanged += OnPlaybackStatusChanged;
        UpdatePlaybackButtons();
        return _playbackService;
    }

    private void OnPlaybackStatusChanged(string status) => SetStatus(status);

    private void UpdatePlaybackButtons()
    {
        var mode = _playbackService?.Mode ?? PlaybackMode.None;
        bool abCompare = mode == PlaybackMode.AbCompare;

        btnPreviewOriginal.Text = mode == PlaybackMode.Original ? "Stop Playback" : "Preview Original";
        btnPreviewDecoded.Text = mode == PlaybackMode.Decoded ? "Stop Playback" : "Preview Decoded";
        btnAB.Text = abCompare ? "Stop A/B Compare" : "A/B Compare";

        if (abCompare)
        {
            logGroup.Text = "A/B Spectrum (A = original, B = decoded, third line = difference)";
            txtLog.Visible = false;
            spectrumPanel.Visible = true;
            spectrumTimer.Start();
        }
        else
        {
            logGroup.Text = "Log";
            spectrumTimer.Stop();
            spectrumPanel.Visible = false;
            spectrumPanel.ClearSpectrum();
            txtLog.Visible = true;
        }
    }

    private void UpdateSpectrumDisplay()
    {
        if (_playbackService is null)
            return;

        if (_playbackService.TryGetAbSpectrumWindows(SpectrumPanel.WindowSize, out var windowA, out var windowB, out var sampleRate))
            spectrumPanel.UpdateSpectrum(windowA, windowB, sampleRate);
    }

    private int ResolveSampleRate()
    {
        if (cmbAmigaTemplate.SelectedItem is AmigaPeriodTemplate template)
            return AmigaPeriodTemplates.SampleRateForPeriod(template.Period);

        return ParseInt(txtSampleRate.Text, 48000, 8000, 384000);
    }

    private void OnSampleRateTextChanged()
    {
        if (_syncingAmigaTemplate)
            return;

        if (cmbAmigaTemplate.SelectedIndex > 0)
            cmbAmigaTemplate.SelectedIndex = 0;
    }

    private void OnAmigaTemplateChanged()
    {
        if (_syncingAmigaTemplate)
            return;

        try
        {
            _syncingAmigaTemplate = true;
            if (cmbAmigaTemplate.SelectedItem is AmigaPeriodTemplate template)
            {
                int rate = AmigaPeriodTemplates.SampleRateForPeriod(template.Period);
                txtSampleRate.Text = rate.ToString(CultureInfo.InvariantCulture);
                txtLowpass.Text = SuggestLowpassCutoffHz(rate).ToString(CultureInfo.InvariantCulture);
            }
        }
        finally
        {
            _syncingAmigaTemplate = false;
        }
    }

    // A flat 16000Hz default (fine for the general-purpose 48kHz "Custom" case) is silently
    // a no-op filter for every Amiga period template -- they all target rates well below
    // 32kHz (e.g. 28604Hz -> 14302Hz Nyquist), so nothing above ~1.5kHz was being pre-filtered
    // before 4-bit IMA-ADPCM, which can't track fast/high-frequency deltas well and produces
    // audible/measurable noise there. ~55% of Nyquist matches listening-test results (clean to
    // ~1.5kHz, badly degraded past ~7.5kHz at a 28604Hz/14302Hz-Nyquist target).
    private static int SuggestLowpassCutoffHz(int sampleRate)
    {
        double nyquist = sampleRate / 2.0;
        double suggested = Math.Min(16000.0, nyquist * 0.55);
        return (int)Math.Round(suggested / 100.0) * 100;
    }

    // Corrects a loaded/persisted lowpass value that's provably a no-op for the current
    // sample rate (>= Nyquist) -- e.g. settings saved before this fix existed, or a history
    // entry from back then. Only touches it when it's definitely broken, never when it's just
    // not the "ideal" suggested value, so a deliberate custom choice is never overwritten.
    private void EnsureLowpassBelowNyquist()
    {
        int sampleRate = ResolveSampleRate();
        double nyquist = sampleRate / 2.0;
        double lowpass = ParseDouble(txtLowpass.Text, 16000.0);

        if (lowpass >= nyquist)
            txtLowpass.Text = SuggestLowpassCutoffHz(sampleRate).ToString(CultureInfo.InvariantCulture);
    }

    private void SelectAmigaTemplateFromSampleRate(int sampleRate)
    {
        try
        {
            _syncingAmigaTemplate = true;
            var template = AmigaPeriodTemplates.FromSampleRate(sampleRate);
            if (template is null)
                cmbAmigaTemplate.SelectedIndex = 0;
            else
                cmbAmigaTemplate.SelectedIndex = template.Period == 177 ? 1 : template.Period == 161 ? 2 : 3;
        }
        finally
        {
            _syncingAmigaTemplate = false;
        }
    }

    private void SetBusy(bool busy, string? status = null)
    {
        bool convertActive = busy && _activeRun == ActiveRun.Convert;
        bool optimizeActive = busy && _activeRun == ActiveRun.Optimize;

        btnConvert.Text = convertActive ? "Cancel" : "Convert";
        btnConvert.Enabled = !busy || convertActive;
        btnOptimize.Text = optimizeActive ? "Cancel" : "Optimize & Convert";
        btnOptimize.Enabled = !busy || optimizeActive;

        btnPreviewOriginal.Enabled = !busy;
        btnPreviewDecoded.Enabled = !busy;
        btnOpenReport.Enabled = !busy;
        btnAB.Enabled = !busy;
        progress.Visible = busy;
        progress.Style = ProgressBarStyle.Continuous;
        if (!busy)
            progress.Value = 0;
        if (status != null)
            lblStatus.Text = status;
    }

    private void SetStatus(string text)
    {
        if (InvokeRequired)
        {
            BeginInvoke(new Action(() => lblStatus.Text = text));
            return;
        }
        lblStatus.Text = text;
    }

    private void ClearLog()
    {
        if (InvokeRequired)
        {
            BeginInvoke(new Action(ClearLog));
            return;
        }
        txtLog.Clear();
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

    private void PersistSettings()
    {
        // Called from FormClosing, among other places -- ReadProcessingSettings/ReadAdpcmSettings
        // can throw for an invalid field (bit depth, block size, lookahead spec), and the app
        // closing is not the moment to surface that; just skip saving rather than crash on exit.
        try
        {
            _settings.InputPath = txtInput.Text.Trim();
            _settings.OutputPath = txtOutput.Text.Trim();
            _settings.Processing = ReadProcessingSettings();
            _settings.Adpcm = ReadAdpcmSettings();
            SettingsStore.Save(_settings);
        }
        catch
        {
        }
    }

    private static int ParseInt(string text, int fallback, int min, int max)
    {
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
            return fallback;
        return Math.Clamp(value, min, max);
    }

    // Unlike ParseInt above (which silently falls back/clamps -- fine for fields where any
    // reasonable value is harmless), this is for fields where an out-of-range or unparseable
    // value would silently change what actually gets encoded (block size) or searched
    // (lookahead spec) without the user noticing -- so it fails loudly instead, at the UI
    // boundary in ReadAdpcmSettings, matching how bit depth validation already works.
    private static int ParseIntStrict(string text, int min, int max, string fieldLabel)
    {
        if (!int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) || value < min || value > max)
            throw new FormatException($"{fieldLabel} must be a whole number between {min} and {max}.");
        return value;
    }

    // Backward compatibility: a settings/report file saved before OptimizeLookaheadSpec
    // existed has it sitting at the class default ("9-11") regardless of what its
    // OptimizeLookaheadStart/Stop actually were. If those were customized away from their own
    // defaults in that case, reconstruct the spec from them instead of silently discarding
    // that customization when displaying it.
    private static string ResolveLookaheadSpecForDisplay(AdpcmOptions adpcm)
    {
        if (adpcm.OptimizeLookaheadSpec == "9-11" && (adpcm.OptimizeLookaheadStart != 9 || adpcm.OptimizeLookaheadStop != 11))
        {
            return adpcm.OptimizeLookaheadStart == adpcm.OptimizeLookaheadStop
                ? adpcm.OptimizeLookaheadStart.ToString(CultureInfo.InvariantCulture)
                : $"{adpcm.OptimizeLookaheadStart}-{adpcm.OptimizeLookaheadStop}";
        }
        return adpcm.OptimizeLookaheadSpec;
    }

    // Same backward-compatibility idea as ResolveLookaheadSpecForDisplay above, for the old
    // step-based lowpass sweep: a settings/report file saved before OptimizeLowpassCutoffsSpec
    // existed has it blank regardless of what OptimizeLowpassStepHz actually was. If that step
    // was customized away from its own default in that case, reconstruct the old
    // baseline-step/baseline/baseline+step candidate list from it (using the Lowpass cutoff
    // (Hz) field from the same saved settings as the baseline) instead of silently discarding
    // that customization when displaying it.
    private static string ResolveLowpassCutoffsSpecForDisplay(AppSettings settings)
    {
        var adpcm = settings.Adpcm;
        if (string.IsNullOrWhiteSpace(adpcm.OptimizeLowpassCutoffsSpec) && Math.Abs(adpcm.OptimizeLowpassStepHz - 1000.0) > 0.001)
        {
            double baseline = settings.Processing.LowpassCutoffHz;
            double step = Math.Max(1.0, adpcm.OptimizeLowpassStepHz);
            var values = new[] { baseline - step, baseline, baseline + step }
                .Select(v => Math.Round(v, 1))
                .Distinct()
                .OrderBy(v => v)
                .Select(v => v.ToString(CultureInfo.InvariantCulture));
            return string.Join(",", values);
        }
        return adpcm.OptimizeLowpassCutoffsSpec;
    }

    private static double ParseDouble(string text, double fallback)
    {
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
            return fallback;
        return value;
    }
}
