using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using static AdpcmOptimizer.SettingsLayout;

namespace AdpcmOptimizer;

public sealed class MainForm : Form
{
    private readonly TextBox txtInput = new DarkTextBox { Width = 460 };
    private readonly TextBox txtOutput = new DarkTextBox { Width = 460 };

    // AutoSize + a MinimumSize floor (instead of a fixed Width) so the button always grows to
    // fit its own text at whatever DPI/font-scaling is actually in effect -- a hardcoded pixel
    // Width was confirmed too narrow on a different-DPI laptop, clipping "Browse..." mid-word.
    private readonly Button btnBrowseInput = new() { Text = "Browse...", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(100, 0) };
    private readonly Button btnBrowseOutput = new() { Text = "Browse...", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(100, 0) };
    private readonly Button btnCopyOutputFromInput = new() { Text = "Copy from Input", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };

    private readonly TextBox txtSampleRate = new DarkTextBox { Width = 90, Text = "48000" };
    private readonly TextBox txtBitDepth = new DarkTextBox { Width = 50, Text = "16", ReadOnly = true };
    private readonly RadioButton rbStereo = new DarkRadioButton { Text = "Stereo", AutoSize = true, Checked = true };
    private readonly RadioButton rbMono = new DarkRadioButton { Text = "Mono", AutoSize = true };
    private readonly TextBox txtLufs = new DarkTextBox { Width = 70, Text = "-11" };
    private readonly TextBox txtTruePeak = new DarkTextBox { Width = 70, Text = "-2" };
    private readonly CheckBox chkLowpassEnabled = new DarkCheckBox { Text = "Enable", AutoSize = true, Checked = true };
    private readonly TextBox txtLowpass = new DarkTextBox { Width = 90, Text = "16000" };
    private readonly CheckBox chkDcEnabled = new DarkCheckBox { Text = "Enable", AutoSize = true, Checked = true };
    private readonly TextBox txtDcOffset = new DarkTextBox { Width = 90, Text = "0" };
    private readonly CheckBox chkSilencePaddingEnabled = new DarkCheckBox { Text = "Enable", AutoSize = true, Checked = false };
    private readonly TextBox txtSilencePaddingSeconds = new DarkTextBox { Width = 90, Text = "0" };
    private readonly ComboBox cmbDither = new DarkComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
    private readonly CheckBox chkNormEnabled = new DarkCheckBox { Text = "Enable", AutoSize = true, Checked = true };
    private readonly CheckBox chkLufsPriority = new DarkCheckBox { Text = "Prioritize LUFS over True Peak ceiling (still hard-capped at 0 dBTP)", AutoSize = true };

    private readonly TextBox txtBlockSize = new DarkTextBox { Width = 50, Text = "8" };
    private readonly RadioButton rbNoiseOn = new DarkRadioButton { Text = "On", AutoSize = true };
    private readonly RadioButton rbNoiseOff = new DarkRadioButton { Text = "Off", AutoSize = true, Checked = true };
    private readonly TextBox txtLookahead = new DarkTextBox { Width = 50, Text = "10" };
    private readonly TextBox txtOptimizeLookaheadSpec = new DarkTextBox { Width = 180, Text = "9-11" };
    private readonly TextBox txtOptimizeLowpassCutoffsSpec = new DarkTextBox { Width = 180, Text = "" };
    private readonly TextBox txtExcerptCoverage = new DarkTextBox { Width = 70, Text = "100" };
    private readonly TextBox txtExcerptSegment = new DarkTextBox { Width = 70, Text = "3" };
    private readonly Label lblExcerptInfo = DarkTheme.AsMuted(new Label { AutoSize = true });
    private readonly ComboBox cmbAmigaTemplate = new DarkComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly TextBox txtAbInterval = new DarkTextBox { Width = 90, Text = "3000" };

    // Command toolbar (MagSpriteEd-style): hamburger menu + icon/text commands. "&&" because a
    // single '&' in ToolStrip text is a mnemonic marker and would swallow the character.
    private readonly ToolStrip toolbar = new() { GripStyle = ToolStripGripStyle.Hidden, Dock = DockStyle.Top, Padding = new Padding(6, 4, 6, 4), CanOverflow = false };
    private readonly ToolStripDropDownButton menuButton = new() { DisplayStyle = ToolStripItemDisplayStyle.Image, ToolTipText = "Menu", ShowDropDownArrow = false };
    private readonly ToolStripButton btnConvert = new("Convert") { ToolTipText = "Convert the input with the current settings" };
    private readonly ToolStripButton btnOptimize = new("Optimize && Convert") { ToolTipText = "Try every lookahead / noise shaping / lowpass candidate, then convert with the best-scoring one" };
    private readonly ToolStripButton btnPreviewOriginal = new("Preview Original") { ToolTipText = "Play the input file" };
    private readonly ToolStripButton btnPreviewDecoded = new("Preview Decoded") { ToolTipText = "Play the encoded output file, decoded" };
    private readonly ToolStripButton btnAB = new("A/B Compare") { ToolTipText = "Alternate between original and decoded output, sample-synced, with a live spectrum" };
    private readonly ToolStripButton btnOpenReport = new("Report History") { ToolTipText = "Browse past Optimize & Convert runs", Alignment = ToolStripItemAlignment.Right };

    private readonly ToolStripMenuItem menuAbout = new("About ADPCM Optimizer...");
    private readonly ToolStripMenuItem menuHelp = new("Help/FAQ...");
    private readonly ToolStripMenuItem menuAnalyzeExisting = new("Analyze Existing Files...");
    private readonly ToolStripMenuItem menuExportWav = new("Export Resampled WAV...");
    private readonly ToolStripMenuItem menuLoadSettings = new("Load Settings...");
    private readonly ToolStripMenuItem menuSaveSettings = new("Save Settings...");
    private readonly ToolStripMenuItem menuExit = new("Exit");

    private readonly StatusStrip statusStrip = new() { SizingGrip = false, Padding = new Padding(10, 3, 10, 3) };
    private readonly ToolStripStatusLabel lblStatus = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft, Text = "Ready." };
    private readonly ToolStripStatusLabel lblTargetFormat = new() { ForeColor = DarkTheme.MutedText, Margin = new Padding(12, 3, 12, 2) };
    private readonly FlatProgressBar progress = new() { Minimum = 0, Maximum = 100 };
    private readonly ToolStripControlHost progressHost;

    private readonly SectionHeader logHeader = new("Log") { Dock = DockStyle.Top, Height = 34 };
    private readonly TextBox txtLog = DarkTheme.AsCanvas(new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, ReadOnly = true, TabStop = false, BorderStyle = BorderStyle.None, Dock = DockStyle.Fill, Font = DarkTheme.MonoFont });
    private readonly SpectrumPanel spectrumPanel = new() { Dock = DockStyle.Fill, Visible = false };
    // 40ms (25Hz) caused enough sustained FFT+GDI+ CPU/GC load to starve the audio playback
    // thread over time (heard as the track gradually slowing down and crackling during A/B
    // Compare) -- 150ms is still visually responsive for a spectrum display but cuts that
    // load by ~4x.
    private readonly System.Windows.Forms.Timer spectrumTimer = new() { Interval = 150 };
    private readonly SplitContainer split = new() { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, FixedPanel = FixedPanel.Panel1, SplitterWidth = 6 };

    private readonly AppSettings _settings;
    private PlaybackService? _playbackService;
    private bool _syncingAmigaTemplate;
    private string? _lastOutputPath;
    private CancellationTokenSource? _runCts;
    private ActiveRun _activeRun = ActiveRun.None;
    private int _iconSize = 16;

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
        // The exe's own embedded icon (csproj ApplicationIcon) -- without this the title bar and
        // Alt-Tab would still show WinForms' default icon.
        Icon = AppIcon.Load() ?? Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1080, 620);
        _iconSize = LogicalToDeviceUnits(16);
        progressHost = new ToolStripControlHost(progress) { AutoSize = false, Visible = false, Margin = new Padding(8, 7, 0, 6) };
        progressHost.Size = new Size(LogicalToDeviceUnits(220), LogicalToDeviceUnits(7));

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

        var root = BuildSettingsLayout();
        BuildToolbar();
        BuildStatusBar();

        // Left pane: the settings, scrolling on their own (dark scrollbars) so a small screen
        // never pushes the log off the window. Right pane: log / A/B spectrum on the darkest
        // "canvas" surface. The splitter can be dragged; the settings pane keeps its width
        // when the window is resized, so the extra space always goes to the log.
        split.Panel1.AutoScroll = true;
        split.Panel1.Controls.Add(root);
        DarkTheme.UseDarkScrollbars(split.Panel1);

        var logSurface = DarkTheme.AsCanvas(new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 8, 4, 8) });
        logSurface.Controls.Add(spectrumPanel);
        logSurface.Controls.Add(txtLog);
        var logPane = new Panel { Dock = DockStyle.Fill, Padding = new Padding(4, 0, 16, 14) };
        logPane.Controls.Add(logSurface);
        logPane.Controls.Add(logHeader);
        split.Panel2.Controls.Add(logPane);

        Controls.Add(split);
        Controls.Add(toolbar);
        Controls.Add(statusStrip);

        int settingsWidth = root.GetPreferredSize(Size.Empty).Width + SystemInformation.VerticalScrollBarWidth + LogicalToDeviceUnits(4);
        var workArea = Screen.FromPoint(Cursor.Position).WorkingArea;
        Size = new Size(
            Math.Min(workArea.Width - 40, settingsWidth + LogicalToDeviceUnits(720)),
            Math.Min(workArea.Height - 40, LogicalToDeviceUnits(940)));
        Load += (_, _) =>
        {
            // SplitterDistance/Panel1MinSize can only be set once the container has a real
            // size, otherwise WinForms throws for a distance larger than the current width.
            try
            {
                split.Panel1MinSize = Math.Min(settingsWidth, Math.Max(100, split.Width - 320));
                split.SplitterDistance = Math.Min(settingsWidth, Math.Max(split.Panel1MinSize, split.Width - 320));
                split.Panel2MinSize = 280;
            }
            catch (InvalidOperationException) { }
            catch (ArgumentOutOfRangeException) { }
        };

        menuAbout.Click += (_, _) => ShowAbout();
        menuHelp.Click += (_, _) => ShowHelp();
        menuAnalyzeExisting.Click += async (_, _) => await AnalyzeExistingFilesAsync();
        menuExportWav.Click += (_, _) =>
        {
            using var dlg = new ExportWavForm { Icon = Icon };
            dlg.ShowDialog(this);
        };
        menuLoadSettings.Click += (_, _) => LoadSettingsFromFile();
        menuSaveSettings.Click += (_, _) => SaveSettingsToFile();
        menuExit.Click += (_, _) => Close();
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
        txtSampleRate.TextChanged += (_, _) => { OnSampleRateTextChanged(); RefreshTargetFormat(); };
        cmbAmigaTemplate.SelectedIndexChanged += (_, _) => { OnAmigaTemplateChanged(); RefreshTargetFormat(); };
        rbStereo.CheckedChanged += (_, _) => RefreshTargetFormat();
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
        // The first field gets focus on startup, which would otherwise select its whole path.
        Shown += (_, _) => txtInput.Select(txtInput.TextLength, 0);
        UpdatePlaybackButtons();
        UpdateCommandIcons();
        RefreshExcerptIndicator();
        RefreshTargetFormat();

        DarkTheme.Apply(this);
    }

    private TableLayoutPanel BuildSettingsLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(14, 0, 10, 12),
            ColumnCount = 3,
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        // AutoSize (not a fixed pixel width) so this column always grows to fit whatever it
        // actually holds -- a single Browse button on the Input row, or Browse + Copy from
        // Input side by side on the Output row -- at any DPI/font-scaling, same reasoning as
        // the Browse buttons' own AutoSize fix above.
        root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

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

        var outputButtonsPanel = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0) };
        btnBrowseOutput.Margin = new Padding(0, 2, 6, 2);
        btnCopyOutputFromInput.Margin = new Padding(0, 2, 0, 2);
        outputButtonsPanel.Controls.Add(btnBrowseOutput);
        outputButtonsPanel.Controls.Add(btnCopyOutputFromInput);

        int row = 0;
        AddSectionRow(root, row++, "Files");
        AddFileRow(root, row++, "Input file", txtInput, btnBrowseInput);
        AddFileRow(root, row++, "Output file", txtOutput, outputButtonsPanel);

        AddSectionRow(root, row++, "Output format");
        AddInlineRow(root, row++, "Amiga period template (PAL)", cmbAmigaTemplate);
        AddInlineRow(root, row++, "Sample rate (Hz)", txtSampleRate, Caption("Bit depth"), txtBitDepth, Caption("Channels"), rbStereo, rbMono);
        AddInlineRow(root, row++, "Dither", cmbDither);

        AddSectionRow(root, row++, "Processing");
        AddInlineRow(root, row++, "Normalization", chkNormEnabled, Caption("Target LUFS"), txtLufs, Caption("True Peak ceiling (dBTP)"), txtTruePeak);
        AddInlineRow(root, row++, "", chkLufsPriority);
        AddInlineRow(root, row++, "Lowpass filter", chkLowpassEnabled, Caption("Lowpass cutoff (Hz)"), txtLowpass);
        AddInlineRow(root, row++, "DC-offset correction", chkDcEnabled, Caption("Manual offset"), txtDcOffset);
        AddInlineRow(root, row++, "Silence padding before song starts", chkSilencePaddingEnabled, Caption("Seconds"), txtSilencePaddingSeconds);

        AddSectionRow(root, row++, "ADPCM encoder");
        AddInlineRow(root, row++, "ADPCM block size pow2", txtBlockSize, Caption("ADPCM lookahead"), txtLookahead, Hint("block = 2^n bytes (n = 8-15), lookahead 0-16"));
        AddInlineRow(root, row++, "ADPCM noise shaping", rbNoiseOn, rbNoiseOff);

        AddSectionRow(root, row++, "Optimize & Convert search");
        AddInlineRow(root, row++, "Optimize lookahead", txtOptimizeLookaheadSpec, Hint("e.g. 5-7,9,13  (levels 0-16)"));
        AddInlineRow(root, row++, "Optimize lowpass cutoffs (Hz)", txtOptimizeLowpassCutoffsSpec, Hint("e.g. 6000,6500,7900  (blank = Lowpass cutoff)"));
        AddInlineRow(root, row++, "Optimize excerpt coverage (%)", txtExcerptCoverage, Caption("Excerpt segment length (s)"), txtExcerptSegment);
        AddInfoRow(root, row++, lblExcerptInfo);

        AddSectionRow(root, row++, "Preview");
        AddInlineRow(root, row++, "A/B switch interval (ms)", txtAbInterval);

        return root;
    }

    private void BuildToolbar()
    {
        toolbar.ImageScalingSize = new Size(_iconSize, _iconSize);

        menuButton.Image = Icons.Menu(_iconSize);
        menuAbout.Image = Icons.Info(_iconSize);
        menuHelp.Image = Icons.Help(_iconSize);
        menuAnalyzeExisting.Image = Icons.Analyze(_iconSize);
        menuExportWav.Image = Icons.Export(_iconSize);
        menuLoadSettings.Image = Icons.FolderOpen(_iconSize);
        menuSaveSettings.Image = Icons.Save(_iconSize);
        menuHelp.ShortcutKeyDisplayString = "F1";
        menuButton.DropDown.ImageScalingSize = new Size(_iconSize, _iconSize);
        menuButton.DropDownItems.AddRange(new ToolStripItem[]
        {
            menuAbout, menuHelp,
            new ToolStripSeparator(),
            menuAnalyzeExisting, menuExportWav,
            new ToolStripSeparator(),
            menuLoadSettings, menuSaveSettings,
            new ToolStripSeparator(),
            menuExit,
        });
        menuButton.Padding = new Padding(4, 2, 4, 2);

        toolbar.Items.Add(menuButton);
        toolbar.Items.Add(new ToolStripSeparator());
        toolbar.Items.Add(btnConvert);
        toolbar.Items.Add(btnOptimize);
        toolbar.Items.Add(new ToolStripSeparator());
        toolbar.Items.Add(btnPreviewOriginal);
        toolbar.Items.Add(btnPreviewDecoded);
        toolbar.Items.Add(btnAB);
        toolbar.Items.Add(btnOpenReport);

        foreach (var command in new[] { btnConvert, btnOptimize, btnPreviewOriginal, btnPreviewDecoded, btnAB, btnOpenReport })
        {
            command.DisplayStyle = ToolStripItemDisplayStyle.ImageAndText;
            command.TextImageRelation = TextImageRelation.ImageBeforeText;
            command.Padding = new Padding(6, 3, 6, 3);
            command.Margin = new Padding(1, 1, 1, 1);
        }

        // F1 opens Help from anywhere in the window.
        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.F1)
            {
                e.Handled = true;
                ShowHelp();
            }
        };
    }

    private void BuildStatusBar()
    {
        statusStrip.Items.Add(lblStatus);
        statusStrip.Items.Add(progressHost);
        statusStrip.Items.Add(lblTargetFormat);
    }

    // Right-hand status bar summary of what Convert will produce, kept in sync with the fields.
    private void RefreshTargetFormat()
    {
        int rate = ResolveSampleRate();
        lblTargetFormat.Text = $"Target: {rate:N0} Hz  ·  {(rbStereo.Checked ? "Stereo" : "Mono")}  ·  IMA ADPCM";
    }

    // Swaps each command's glyph for its current state: the primary actions (Convert/Optimize)
    // carry the accent colour; whichever command is currently running or playing shows a Stop
    // glyph plus the toolbar's "checked" highlight, next to its Cancel/Stop label.
    private void UpdateCommandIcons()
    {
        var mode = _playbackService?.Mode ?? PlaybackMode.None;
        SetCommandState(btnConvert, _activeRun == ActiveRun.Convert ? Icons.Stop(_iconSize) : Icons.Convert(_iconSize, DarkTheme.Accent), _activeRun == ActiveRun.Convert);
        SetCommandState(btnOptimize, _activeRun == ActiveRun.Optimize ? Icons.Stop(_iconSize) : Icons.Optimize(_iconSize, DarkTheme.Accent), _activeRun == ActiveRun.Optimize);
        SetCommandState(btnPreviewOriginal, mode == PlaybackMode.Original ? Icons.Stop(_iconSize) : Icons.Play(_iconSize), mode == PlaybackMode.Original);
        SetCommandState(btnPreviewDecoded, mode == PlaybackMode.Decoded ? Icons.Stop(_iconSize) : Icons.Play(_iconSize), mode == PlaybackMode.Decoded);
        SetCommandState(btnAB, mode == PlaybackMode.AbCompare ? Icons.Stop(_iconSize) : Icons.Compare(_iconSize), mode == PlaybackMode.AbCompare);
        SetCommandState(btnOpenReport, Icons.History(_iconSize), false);
    }

    private static void SetCommandState(ToolStripButton button, Image image, bool active)
    {
        var old = button.Image;
        button.Image = image;
        old?.Dispose();
        button.Checked = active;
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
        progressHost.Visible = true;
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

        UpdateCommandIcons();

        if (abCompare)
        {
            logHeader.Text = "A/B SPECTRUM";
            txtLog.Visible = false;
            spectrumPanel.Visible = true;
            spectrumTimer.Start();
        }
        else
        {
            logHeader.Text = "LOG";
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
        btnOptimize.Text = optimizeActive ? "Cancel" : "Optimize && Convert";
        btnOptimize.Enabled = !busy || optimizeActive;

        btnPreviewOriginal.Enabled = !busy;
        btnPreviewDecoded.Enabled = !busy;
        btnOpenReport.Enabled = !busy;
        btnAB.Enabled = !busy;
        UpdateCommandIcons();
        progressHost.Visible = busy;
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
