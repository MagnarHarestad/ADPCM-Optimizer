using System.Globalization;
using AdpcmOptimizer.App.Playback;
using AdpcmOptimizer.App.Views;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Threading;

namespace AdpcmOptimizer.App;

/// <summary>
/// The main window: the settings on the left in sections, the log - or the live A/B spectrum - on
/// the right, the command bar and the LCD above, the status bar below. The work itself is
/// <see cref="OptimizerEngine"/>'s; this file holds the fields and moves settings in and out of
/// them, MainWindow.Layout.cs builds the window, MainWindow.Actions.cs runs the commands.
/// </summary>
internal sealed partial class MainWindow : Window
{
    private readonly TextBox txtInput = Ui.PathField();
    private readonly TextBox txtOutput = Ui.PathField();

    private readonly ComboBox cmbAmigaTemplate = new() { Width = 280 };
    private readonly TextBox txtSampleRate = Ui.Field(84, "48000");
    private readonly TextBox txtBitDepth = Ui.Field(44, "16");
    private readonly ToggleButton rbStereo = Ui.Segment("Stereo", true);
    private readonly ToggleButton rbMono = Ui.Segment("Mono");
    private readonly ComboBox cmbDither = new() { Width = 200 };

    private readonly ToggleButton chkNormEnabled = Ui.Switch("Enable", true);
    private readonly TextBox txtLufs = Ui.Field(62, "-11");
    private readonly TextBox txtTruePeak = Ui.Field(62, "-2");
    private readonly ToggleButton chkLufsPriority = Ui.Switch("Prioritize LUFS over True Peak ceiling (still hard-capped at 0 dBTP)");
    private readonly ToggleButton chkLowpassEnabled = Ui.Switch("Enable", true);
    private readonly TextBox txtLowpass = Ui.Field(84, "16000");
    private readonly ToggleButton chkDcEnabled = Ui.Switch("Enable", true);
    private readonly TextBox txtDcOffset = Ui.Field(84, "0");
    private readonly ToggleButton chkSilencePaddingEnabled = Ui.Switch("Enable");
    private readonly TextBox txtSilencePaddingSeconds = Ui.Field(84, "0");

    private readonly TextBox txtBlockSize = Ui.Field(44, "8");
    private readonly TextBox txtLookahead = Ui.Field(44, "10");
    private readonly ToggleButton rbNoiseOn = Ui.Segment("On");
    private readonly ToggleButton rbNoiseOff = Ui.Segment("Off", true);

    private readonly TextBox txtOptimizeLookaheadSpec = Ui.Field(170, "9-11", numeric: false);
    private readonly TextBox txtOptimizeLowpassCutoffsSpec = Ui.Field(170, "", numeric: false);
    private readonly TextBox txtExcerptCoverage = Ui.Field(62, "100");
    private readonly TextBox txtExcerptSegment = Ui.Field(62, "3");
    private readonly TextBlock lblExcerptInfo = Ui.Hint("");
    private readonly TextBox txtAbInterval = Ui.Field(84, "3000");

    private readonly AppSettings _settings;
    private PlaybackService? _playbackService;
    private bool _syncingAmigaTemplate;
    private CancellationTokenSource? _runCts;
    private ActiveRun _activeRun = ActiveRun.None;
    private readonly DispatcherTimer _spectrumTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };

    // Set when "Analyze Existing Files" paths are loaded into Input/Output, for cases that a
    // single Output path can't express: a headerless raw ADPCM stream (needs a sample rate) or
    // material split into two mono files (needs the right-channel path too). Cleared whenever
    // Output is edited by anything other than that load, so a stale right-channel/rate doesn't
    // silently get reused against an unrelated Output file.
    private string? _abAdpcmRightPath;
    private int? _abRawSampleRateHz;
    private bool _settingAbPathsProgrammatically;

    private enum ActiveRun { None, Convert, Optimize }

    /// <summary>Set by the app before the window opens, so a desktop start looks for a newer
    /// release; a test run never does.</summary>
    public bool CheckForUpdatesOnOpen { get; init; }

    public MainWindow()
    {
        Title = UpdateCheck.Product;
        Width = 1340;
        Height = 900;
        MinWidth = 1100;
        MinHeight = 640;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _settings = SettingsStore.Load();

        txtInput.Text = _settings.InputPath ?? string.Empty;
        txtOutput.Text = _settings.OutputPath ?? string.Empty;
        txtBitDepth.IsReadOnly = true;

        foreach (var mode in DitherModes.All)
            cmbDither.Items.Add(mode);
        cmbDither.SelectedItem = cmbDither.Items.Contains(_settings.Processing.DitherMode) ? _settings.Processing.DitherMode : DitherModes.All[0];

        cmbAmigaTemplate.Items.Add("Custom");
        foreach (var template in AmigaPeriodTemplates.All)
            cmbAmigaTemplate.Items.Add(template);

        ApplySettingsToControls(_settings);
        SelectAmigaTemplateFromSampleRate(_settings.Processing.SampleRate);
        EnsureLowpassBelowNyquist();

        Content = BuildLayout();
        WireEvents();

        UpdatePlaybackButtons();
        RefreshExcerptIndicator();
        RefreshTargetFormat();

        Closing += (_, _) =>
        {
            StopPlayback();
            PersistSettings();
        };
        Opened += (_, _) =>
        {
            // The first field gets focus on startup, which would otherwise select its whole path.
            txtInput.CaretIndex = txtInput.Text?.Length ?? 0;
            if (CheckForUpdatesOnOpen)
                _ = CheckForUpdatesAtStartAsync();
        };
    }

    private void WireEvents()
    {
        txtSampleRate.TextChanged += (_, _) => { OnSampleRateTextChanged(); RefreshTargetFormat(); };
        cmbAmigaTemplate.SelectionChanged += (_, _) => { OnAmigaTemplateChanged(); RefreshTargetFormat(); };
        rbStereo.IsCheckedChanged += (_, _) => RefreshTargetFormat();
        rbNoiseOn.IsCheckedChanged += (_, _) => RefreshTargetFormat();
        txtBlockSize.TextChanged += (_, _) => RefreshTargetFormat();
        txtLookahead.TextChanged += (_, _) => RefreshTargetFormat();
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
        _spectrumTimer.Tick += (_, _) => UpdateSpectrumDisplay();

        // F1 opens Help from anywhere in the window.
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.F1)
            {
                e.Handled = true;
                ShowHelp();
            }
        };
    }

    private void RefreshExcerptIndicator()
    {
        double coverage = Math.Clamp(Ui.ParseDouble(txtExcerptCoverage.Text, 100.0), 0.0, 100.0);
        double segmentSeconds = Math.Max(0.25, Ui.ParseDouble(txtExcerptSegment.Text, 3.0));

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

    private void ApplySettingsToControls(AppSettings settings)
    {
        txtSampleRate.Text = Ui.Invariant(settings.Processing.SampleRate);
        txtBitDepth.Text = Ui.Invariant(settings.Processing.BitDepth);
        rbStereo.IsChecked = settings.Processing.Stereo;
        rbMono.IsChecked = !settings.Processing.Stereo;
        txtLufs.Text = Ui.Invariant(settings.Processing.TargetLufs);
        txtTruePeak.Text = Ui.Invariant(settings.Processing.TruePeakCeilingDbtp);
        chkLowpassEnabled.IsChecked = settings.Processing.LowpassEnabled;
        txtLowpass.Text = Ui.Invariant(settings.Processing.LowpassCutoffHz);
        chkDcEnabled.IsChecked = settings.Processing.DcOffsetEnabled;
        txtDcOffset.Text = Ui.Invariant(settings.Processing.DcOffsetValue);
        chkSilencePaddingEnabled.IsChecked = settings.Processing.SilencePaddingEnabled;
        txtSilencePaddingSeconds.Text = Ui.Invariant(settings.Processing.SilencePaddingSeconds);
        chkNormEnabled.IsChecked = settings.Processing.NormalizeEnabled;
        chkLufsPriority.IsChecked = settings.Processing.PrioritizeLufsOverTruePeak;
        if (cmbDither.Items.Contains(settings.Processing.DitherMode))
            cmbDither.SelectedItem = settings.Processing.DitherMode;
        txtBlockSize.Text = Ui.Invariant(settings.Adpcm.BlockSizePow2);
        rbNoiseOn.IsChecked = settings.Adpcm.NoiseShapingEnabled;
        rbNoiseOff.IsChecked = !settings.Adpcm.NoiseShapingEnabled;
        txtLookahead.Text = Ui.Invariant(settings.Adpcm.LookaheadLevel);
        txtOptimizeLookaheadSpec.Text = ResolveLookaheadSpecForDisplay(settings.Adpcm);
        txtOptimizeLowpassCutoffsSpec.Text = ResolveLowpassCutoffsSpecForDisplay(settings);
        txtExcerptCoverage.Text = Ui.Invariant(settings.Adpcm.ExcerptCoveragePercent);
        txtExcerptSegment.Text = Ui.Invariant(settings.Adpcm.ExcerptSegmentSeconds);
    }

    private ProcessingOptions ReadProcessingSettings()
    {
        int sampleRate = ResolveSampleRate();
        int bitDepth = Ui.ParseInt(txtBitDepth.Text, 16, 16, 16);
        double lufs = Ui.ParseDouble(txtLufs.Text, -11.0);
        double tp = Ui.ParseDouble(txtTruePeak.Text, -2.0);
        double lowpass = Ui.ParseDouble(txtLowpass.Text, 16000.0);
        double dc = Ui.ParseDouble(txtDcOffset.Text, 0.0);
        double silencePaddingSeconds = Math.Max(0.0, Ui.ParseDouble(txtSilencePaddingSeconds.Text, 0.0));

        if (bitDepth != 16)
            throw new NotSupportedException("This workflow requires 16-bit PCM before adpcm-xq.");

        return new ProcessingOptions
        {
            SampleRate = sampleRate,
            BitDepth = bitDepth,
            Stereo = Ui.On(rbStereo),
            TargetLufs = lufs,
            TruePeakCeilingDbtp = tp,
            LowpassEnabled = Ui.On(chkLowpassEnabled),
            LowpassCutoffHz = lowpass,
            DcOffsetEnabled = Ui.On(chkDcEnabled),
            DcOffsetValue = dc,
            SilencePaddingEnabled = Ui.On(chkSilencePaddingEnabled),
            SilencePaddingSeconds = silencePaddingSeconds,
            NormalizeEnabled = Ui.On(chkNormEnabled),
            PrioritizeLufsOverTruePeak = Ui.On(chkLufsPriority),
            DitherMode = cmbDither.SelectedItem?.ToString() ?? DitherModes.Tpdf,
        };
    }

    private AdpcmOptions ReadAdpcmSettings()
    {
        int blockSizePow2 = Ui.ParseIntStrict(txtBlockSize.Text, 8, 15, "ADPCM block size pow2 (block size = 2^n bytes)");

        string lookaheadSpec = (txtOptimizeLookaheadSpec.Text ?? "").Trim();
        AdpcmOptions.ValidateLookaheadSpec(lookaheadSpec);
        int[] lookaheadLevels = AdpcmOptions.ParseLookaheadSpec(lookaheadSpec);

        string lowpassCutoffsSpec = (txtOptimizeLowpassCutoffsSpec.Text ?? "").Trim();
        AdpcmOptions.ValidateLowpassCutoffsSpec(lowpassCutoffsSpec);

        return new AdpcmOptions
        {
            BlockSizePow2 = blockSizePow2,
            NoiseShapingEnabled = Ui.On(rbNoiseOn),
            LookaheadLevel = Ui.ParseInt(txtLookahead.Text, 10, 0, 16),
            OptimizeLookaheadSpec = lookaheadSpec,
            OptimizeLookaheadStart = lookaheadLevels.Min(),
            OptimizeLookaheadStop = lookaheadLevels.Max(),
            OptimizeLowpassCutoffsSpec = lowpassCutoffsSpec,
            ExcerptCoveragePercent = Math.Clamp(Ui.ParseDouble(txtExcerptCoverage.Text, 100.0), 0.0, 100.0),
            ExcerptSegmentSeconds = Math.Max(0.25, Ui.ParseDouble(txtExcerptSegment.Text, 3.0)),
        };
    }

    private (string Input, string Output) ValidatePaths()
    {
        string inputPath = (txtInput.Text ?? "").Trim();
        string outputPath = (txtOutput.Text ?? "").Trim();

        if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
            throw new FileNotFoundException("Choose a valid input file.", inputPath);
        if (string.IsNullOrWhiteSpace(outputPath))
            throw new InvalidOperationException("Choose an output file.");
        return (inputPath, outputPath);
    }

    private string ValidatePreviewInput()
    {
        string inputPath = (txtInput.Text ?? "").Trim();
        if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
            throw new FileNotFoundException("Choose a valid input file.", inputPath);
        return inputPath;
    }

    private string ValidatePreviewOutput()
    {
        string outputPath = (txtOutput.Text ?? "").Trim();
        if (string.IsNullOrWhiteSpace(outputPath) || !File.Exists(outputPath))
            throw new FileNotFoundException("Choose a valid encoded output file first.", outputPath);
        return outputPath;
    }

    private (string Input, string Output) ValidatePreviewPaths()
    {
        var paths = ValidatePaths();
        if (!File.Exists(paths.Output))
            throw new FileNotFoundException("Run Convert or Optimize first so the encoded output exists.", paths.Output);
        return paths;
    }

    private int ResolveSampleRate()
    {
        if (cmbAmigaTemplate.SelectedItem is AmigaPeriodTemplate template)
            return AmigaPeriodTemplates.SampleRateForPeriod(template.Period);

        return Ui.ParseInt(txtSampleRate.Text, 48000, 8000, 384000);
    }

    private void OnSampleRateTextChanged()
    {
        if (_syncingAmigaTemplate)
            return;

        // Typing the template's own rate keeps the template; any other rate is a custom one.
        // (Avalonia raises TextChanged after the change, so this also runs for the text the
        // template itself filled in, once the sync flag is already down.)
        if (cmbAmigaTemplate.SelectedItem is AmigaPeriodTemplate template &&
            Ui.ParseInt(txtSampleRate.Text, -1, int.MinValue, int.MaxValue) == AmigaPeriodTemplates.SampleRateForPeriod(template.Period))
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
                txtSampleRate.Text = Ui.Invariant(rate);
                txtLowpass.Text = Ui.Invariant(SuggestLowpassCutoffHz(rate));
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
        double lowpass = Ui.ParseDouble(txtLowpass.Text, 16000.0);

        if (lowpass >= nyquist)
            txtLowpass.Text = Ui.Invariant(SuggestLowpassCutoffHz(sampleRate));
    }

    private void SelectAmigaTemplateFromSampleRate(int sampleRate)
    {
        try
        {
            _syncingAmigaTemplate = true;
            var template = AmigaPeriodTemplates.FromSampleRate(sampleRate);
            cmbAmigaTemplate.SelectedIndex = template is null ? 0 : Array.IndexOf(AmigaPeriodTemplates.All, template) + 1;
        }
        finally
        {
            _syncingAmigaTemplate = false;
        }
    }

    private void PersistSettings()
    {
        // Called on closing, among other places -- ReadProcessingSettings/ReadAdpcmSettings can
        // throw for an invalid field (bit depth, block size, lookahead spec), and the app closing
        // is not the moment to surface that; just skip saving rather than crash on exit.
        try
        {
            _settings.InputPath = (txtInput.Text ?? "").Trim();
            _settings.OutputPath = (txtOutput.Text ?? "").Trim();
            _settings.Processing = ReadProcessingSettings();
            _settings.Adpcm = ReadAdpcmSettings();
            SettingsStore.Save(_settings);
        }
        catch (Exception ex) when (ex is FormatException or NotSupportedException or ArgumentException)
        {
        }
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
                ? Ui.Invariant(adpcm.OptimizeLookaheadStart)
                : $"{adpcm.OptimizeLookaheadStart}-{adpcm.OptimizeLookaheadStop}";
        }
        return adpcm.OptimizeLookaheadSpec;
    }

    // Same idea for the old step-based lowpass sweep: a file saved before
    // OptimizeLowpassCutoffsSpec existed has it blank regardless of what OptimizeLowpassStepHz
    // was. If that step was customized, rebuild the old baseline-step/baseline/baseline+step list
    // from it (with that file's own Lowpass cutoff as the baseline).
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
}
