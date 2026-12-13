using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Threading;

namespace AdpcmOptimizer.App.Windows;

/// <summary>
/// Stand-alone WAV -> WAV export (e.g. 44100 -> 22050Hz) through the app's full preprocessing
/// chain, each stage individually switchable. Self-contained (own log/progress/settings) so it
/// doesn't disturb the main window's ADPCM configuration or block its buttons while running.
/// </summary>
internal sealed class ExportWavWindow : Window
{
    private static readonly int[] PresetSampleRates = [8000, 11025, 16000, 20039, 22030, 22050, 28604, 32000, 44100, 48000, 88200, 96000];

    private readonly TextBox txtInput = Ui.PathField();
    private readonly TextBox txtOutput = Ui.PathField();
    private readonly Button btnBrowseInput = Ui.Button("Browse...", Icons.Folder);
    private readonly Button btnBrowseOutput = Ui.Button("Browse...", Icons.Folder);
    private readonly Button btnCopyOutputFromInput = Ui.Button("Copy from Input", Icons.Copy,
        "Name the output after the input and the target rate: \"song.wav\" becomes \"song-22050Hz.wav\"");

    private readonly ComboBox cmbSampleRate = new() { Width = 110 };
    private readonly TextBox txtSampleRate = Ui.Field(84, "22050");
    private readonly ToggleButton rbStereo = Ui.Segment("Stereo", true);
    private readonly ToggleButton rbMono = Ui.Segment("Mono");

    private readonly ToggleButton chkNormEnabled = Ui.Switch("Enable", true);
    private readonly TextBox txtLufs = Ui.Field(62, "-14");
    private readonly TextBox txtTruePeak = Ui.Field(62, "-1");
    private readonly ToggleButton chkLufsPriority = Ui.Switch("Prioritize LUFS over True Peak ceiling (0 dBTP is still always enforced)");

    private readonly ToggleButton chkLowpassEnabled = Ui.Switch("Enable");
    private readonly TextBox txtLowpass = Ui.Field(84, "16000");
    private readonly ToggleButton chkDcEnabled = Ui.Switch("Enable", true);
    private readonly TextBox txtDcOffset = Ui.Field(84, "0");
    private readonly ToggleButton chkSilencePaddingEnabled = Ui.Switch("Enable");
    private readonly TextBox txtSilencePaddingSeconds = Ui.Field(84, "0");
    private readonly ComboBox cmbDither = new() { Width = 200 };

    private readonly Button btnExport = new() { MinWidth = 140, Padding = new Thickness(14, 6) };
    private readonly Button btnClose = new() { Content = "Close", MinWidth = 100, Padding = new Thickness(14, 6) };
    private readonly ProgressBar progress = new() { Width = 260, Minimum = 0, Maximum = 100, IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox txtLog = Ui.LogBox();
    private readonly StringBuilder _log = new();

    private CancellationTokenSource? _runCts;
    private bool _closeAfterCancel;

    public ExportWavWindow()
    {
        Title = "Export Resampled WAV";
        Width = 900;
        Height = 820;
        MinWidth = 820;
        MinHeight = 700;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        // A preset, or any rate typed beside it: the list fills the field, typing in the field
        // leaves the list on whatever matches.
        foreach (int rate in PresetSampleRates)
            cmbSampleRate.Items.Add(rate.ToString(CultureInfo.InvariantCulture));
        cmbSampleRate.PlaceholderText = "Preset";
        cmbSampleRate.SelectionChanged += (_, _) =>
        {
            if (cmbSampleRate.SelectedItem is string rate)
                txtSampleRate.Text = rate;
        };
        txtSampleRate.TextChanged += (_, _) =>
        {
            string text = (txtSampleRate.Text ?? "").Trim();
            cmbSampleRate.SelectedItem = cmbSampleRate.Items.Contains(text) ? text : null;
        };
        foreach (var mode in DitherModes.All)
            cmbDither.Items.Add(mode);
        cmbDither.SelectedItem = DitherModes.Tpdf;

        var files = Ui.Rows();
        Ui.AddRow(files, "Input WAV", Ui.PathRow(txtInput, btnBrowseInput));
        Ui.AddRow(files, "Output WAV", Ui.PathRow(txtOutput, btnBrowseOutput, btnCopyOutputFromInput));

        var format = Ui.Rows();
        Ui.AddRow(format, "Target sample rate (Hz)", txtSampleRate, cmbSampleRate, Ui.Caption("Channels"), Ui.Segments(rbStereo, rbMono));
        Ui.AddRow(format, "Dither (to 16-bit)", cmbDither, Ui.Hint("output is always 16-bit PCM WAV"));

        var processing = Ui.Rows();
        Ui.AddRow(processing, "Normalization", chkNormEnabled, Ui.Caption("Target LUFS"), txtLufs, Ui.Caption("True Peak ceiling (dBTP)"), txtTruePeak);
        Ui.AddRow(processing, "", chkLufsPriority);
        Ui.AddRow(processing, "Lowpass filter", chkLowpassEnabled, Ui.Caption("Cutoff (Hz)"), txtLowpass);
        Ui.AddRow(processing, "DC-offset correction", chkDcEnabled, Ui.Caption("Manual offset"), txtDcOffset);
        Ui.AddRow(processing, "Silence padding before song starts", chkSilencePaddingEnabled, Ui.Caption("Seconds"), txtSilencePaddingSeconds);
        var note = Ui.Hint("Resampling always uses the Kaiser-windowed sinc resampler, and True Peak is always measured " +
                           "with oversampling; the ceiling is enforced even with Normalization off, so the export never clips.");
        note.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        Ui.AddFullRow(processing, note);

        btnExport.Classes.Add("accent");
        btnExport.IsDefault = true;
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 0, 0, 10),
            Children = { btnExport, btnClose, progress },
        };
        progress.Margin = new Thickness(10, 0, 0, 0);

        var settings = new StackPanel
        {
            Children =
            {
                Ui.Section("Files", files),
                Ui.Section("Output format", format),
                Ui.Section("Processing", processing),
                actions,
            },
        };
        Grid.SetIsSharedSizeScope(settings, true);

        var root = new DockPanel { Margin = new Thickness(14, 12, 14, 4) };
        DockPanel.SetDock(settings, Dock.Top);
        root.Children.Add(settings);
        root.Children.Add(Ui.Section("Log", Ui.Well(txtLog)));
        Content = root;

        btnBrowseInput.Click += async (_, _) => await BrowseInputAsync();
        btnBrowseOutput.Click += async (_, _) => await BrowseOutputAsync();
        btnCopyOutputFromInput.Click += (_, _) => CopyOutputPathFromInput();
        btnExport.Click += async (_, _) =>
        {
            if (_runCts is not null) { _runCts.Cancel(); return; }
            await ExportAsync();
        };
        btnClose.Click += (_, _) => Close();
        foreach (var toggle in new[] { chkNormEnabled, chkLowpassEnabled, chkDcEnabled, chkSilencePaddingEnabled })
            toggle.IsCheckedChanged += (_, _) => UpdateEnabledStates();
        Closing += OnClosing;
        Opened += (_, _) => txtInput.CaretIndex = txtInput.Text?.Length ?? 0;

        LoadSavedFields();
        SetRunning(false);
    }

    private void UpdateEnabledStates()
    {
        bool idle = _runCts is null;
        txtLufs.IsEnabled = idle && Ui.On(chkNormEnabled);
        chkLufsPriority.IsEnabled = idle && Ui.On(chkNormEnabled);
        txtLowpass.IsEnabled = idle && Ui.On(chkLowpassEnabled);
        txtDcOffset.IsEnabled = idle && Ui.On(chkDcEnabled);
        txtSilencePaddingSeconds.IsEnabled = idle && Ui.On(chkSilencePaddingEnabled);
    }

    private void LoadSavedFields()
    {
        var saved = ExportWavSettingsStore.Load();
        txtInput.Text = saved.InputPath ?? string.Empty;
        txtOutput.Text = saved.OutputPath ?? string.Empty;
        if (saved.Processing is not { } p)
            return;

        txtSampleRate.Text = Ui.Invariant(p.SampleRate);
        rbStereo.IsChecked = p.Stereo;
        rbMono.IsChecked = !p.Stereo;
        chkNormEnabled.IsChecked = p.NormalizeEnabled;
        txtLufs.Text = Ui.Invariant(p.TargetLufs);
        txtTruePeak.Text = Ui.Invariant(p.TruePeakCeilingDbtp);
        chkLufsPriority.IsChecked = p.PrioritizeLufsOverTruePeak;
        chkLowpassEnabled.IsChecked = p.LowpassEnabled;
        txtLowpass.Text = Ui.Invariant(p.LowpassCutoffHz);
        chkDcEnabled.IsChecked = p.DcOffsetEnabled;
        txtDcOffset.Text = Ui.Invariant(p.DcOffsetValue);
        chkSilencePaddingEnabled.IsChecked = p.SilencePaddingEnabled;
        txtSilencePaddingSeconds.Text = Ui.Invariant(p.SilencePaddingSeconds);
        if (Array.IndexOf(DitherModes.All, p.DitherMode) >= 0)
            cmbDither.SelectedItem = p.DitherMode;
    }

    private ProcessingOptions ReadSettings()
    {
        if (!int.TryParse((txtSampleRate.Text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int sampleRate) || sampleRate < 4000 || sampleRate > 192000)
            throw new FormatException("Target sample rate must be a whole number of Hz between 4000 and 192000.");

        double lowpass = Ui.ParseDoubleStrict(txtLowpass.Text, "Lowpass cutoff (Hz)");
        if (Ui.On(chkLowpassEnabled) && (lowpass <= 0 || lowpass >= sampleRate / 2.0))
            throw new FormatException($"Lowpass cutoff must be above 0 and below the target rate's Nyquist frequency ({sampleRate / 2} Hz), or disable the lowpass filter.");

        return new ProcessingOptions
        {
            SampleRate = sampleRate,
            BitDepth = 16,
            Stereo = Ui.On(rbStereo),
            NormalizeEnabled = Ui.On(chkNormEnabled),
            TargetLufs = Ui.ParseDoubleStrict(txtLufs.Text, "Target LUFS"),
            TruePeakCeilingDbtp = Ui.ParseDoubleStrict(txtTruePeak.Text, "True Peak ceiling (dBTP)"),
            // Only meaningful while normalizing -- left on with Normalization off it would lift
            // the True Peak ceiling to 0 dBTP for no reason.
            PrioritizeLufsOverTruePeak = Ui.On(chkNormEnabled) && Ui.On(chkLufsPriority),
            LowpassEnabled = Ui.On(chkLowpassEnabled),
            LowpassCutoffHz = lowpass,
            DcOffsetEnabled = Ui.On(chkDcEnabled),
            DcOffsetValue = Ui.ParseDoubleStrict(txtDcOffset.Text, "DC manual offset"),
            SilencePaddingEnabled = Ui.On(chkSilencePaddingEnabled),
            SilencePaddingSeconds = Math.Max(0.0, Ui.ParseDoubleStrict(txtSilencePaddingSeconds.Text, "Silence padding seconds")),
            DitherMode = cmbDither.SelectedItem?.ToString() ?? DitherModes.Tpdf,
        };
    }

    private async Task ExportAsync()
    {
        string inputPath = (txtInput.Text ?? "").Trim();
        string outputPath = (txtOutput.Text ?? "").Trim();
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
            await MessageWindow.ShowAsync(this, "Export Resampled WAV", ex.Message);
            return;
        }

        if (File.Exists(outputPath) &&
            !await MessageWindow.AskAsync(this, "Export Resampled WAV", $"{Path.GetFileName(outputPath)} already exists. Overwrite it?"))
            return;

        ExportWavSettingsStore.Save(new ExportWavSettings { InputPath = inputPath, OutputPath = outputPath, Processing = settings });

        using var cts = new CancellationTokenSource();
        _runCts = cts;
        SetRunning(true);
        _log.Clear();
        txtLog.Text = "";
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
            await MessageWindow.ShowAsync(this, "Export Resampled WAV", ex.Message);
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
        btnExport.Content = Icons.WithText(running ? Icons.Stop : Icons.Export, running ? "Cancel" : "Export WAV");
        btnExport.Classes.Set("active", running);
        progress.IsVisible = running || progress.Value > 0;
        foreach (var control in new Control[] { txtInput, txtOutput, btnBrowseInput, btnBrowseOutput, btnCopyOutputFromInput, txtSampleRate, cmbSampleRate, rbStereo, rbMono,
                     chkNormEnabled, txtTruePeak, chkLowpassEnabled, chkDcEnabled, chkSilencePaddingEnabled, cmbDither })
            control.IsEnabled = !running;
        UpdateEnabledStates();
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_runCts is null)
            return;

        // Don't tear the window down under a running background export -- cancel it and close
        // once it has actually stopped.
        e.Cancel = true;
        _closeAfterCancel = true;
        _runCts.Cancel();
    }

    private async Task BrowseInputAsync()
    {
        string? path = await FileDialogs.OpenAsync(this, "Choose input WAV", txtInput.Text, FileDialogs.Wav);
        if (path is null)
            return;

        txtInput.Text = path;
        if (string.IsNullOrWhiteSpace(txtOutput.Text))
            CopyOutputPathFromInput();
    }

    private async Task BrowseOutputAsync()
    {
        // No overwrite prompt here: ExportAsync asks right before writing instead.
        string? path = await FileDialogs.SaveAsync(this, "Choose output WAV", txtOutput.Text, "wav", FileDialogs.Wav, overwritePrompt: false);
        if (path is not null)
            txtOutput.Text = path;
    }

    // Same idea as the main window's Copy from Input, but tagged with the target rate
    // (e.g. "song.wav" -> "song-22050Hz.wav") since this export's point is the rate change.
    private void CopyOutputPathFromInput()
    {
        string input = (txtInput.Text ?? "").Trim();
        if (string.IsNullOrEmpty(input))
            return;

        string suffix = int.TryParse((txtSampleRate.Text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rate) && rate > 0
            ? $"-{rate}Hz.wav"
            : "-export.wav";
        txtOutput.Text = input.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)
            ? input[..^4] + suffix
            : input + suffix;
    }

    private void AppendLog(string text) => Dispatcher.UIThread.Post(() =>
    {
        _log.Append(text).Append(Environment.NewLine);
        txtLog.Text = _log.ToString();
        txtLog.CaretIndex = txtLog.Text.Length;
    });

    private void SetProgress(int value) => Dispatcher.UIThread.Post(() => progress.Value = Math.Clamp(value, 0, 100));
}
