using System.Globalization;
using System.Text;
using System.Text.Json;
using AdpcmOptimizer.App.Playback;
using AdpcmOptimizer.App.Views;
using AdpcmOptimizer.App.Windows;
using Avalonia.Controls;
using Avalonia.Threading;

namespace AdpcmOptimizer.App;

/// <summary>The commands: convert, optimize, preview, A/B, history, analyze, export, settings
/// files, updates - and the status bar, the LCD and the log they report to.</summary>
internal sealed partial class MainWindow
{
    private readonly StringBuilder _log = new();
    private UpdateCheck.Release? _newerRelease;

    // ------------------------------------------------------------------------------------- files

    private async Task BrowseInputAsync()
    {
        string? path = await FileDialogs.OpenAsync(this, "Choose input audio", txtInput.Text, FileDialogs.Wav);
        if (path is null)
            return;

        txtInput.Text = path;
        if (string.IsNullOrWhiteSpace(txtOutput.Text))
            txtOutput.Text = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + "_adpcm.wav");
    }

    private async Task BrowseOutputAsync()
    {
        string? path = await FileDialogs.SaveAsync(this, "Choose output file", txtOutput.Text, "wav", FileDialogs.Wav);
        if (path is not null)
            txtOutput.Text = path;
    }

    private void CopyOutputPathFromInput()
    {
        string input = (txtInput.Text ?? "").Trim();
        if (string.IsNullOrEmpty(input))
            return;

        txtOutput.Text = input.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)
            ? input[..^4] + "-adpcm.wav"
            : input + "-adpcm.wav";
    }

    // ------------------------------------------------------------------------- convert, optimize

    private Task ConvertAsync() => RunAsync(ActiveRun.Convert, "Converting with current settings...", "CONVERTING",
        (engine, input, output, settings, adpcm, cancel) => engine.ConvertAsync(input, output, settings, adpcm, cancel),
        result => $"Done. Wrote {result.Report.OutputPath}", "Conversion");

    private Task OptimizeAsync() => RunAsync(ActiveRun.Optimize, "Optimizing settings and converting...", "OPTIMIZING",
        (engine, input, output, settings, adpcm, cancel) => engine.OptimizeAndConvertAsync(input, output, settings, adpcm, cancel),
        result => $"Done. Best: {result.BestResult.Candidate}", "Optimization");

    private async Task RunAsync(ActiveRun run, string status, string lcd,
        Func<OptimizerEngine, string, string, ProcessingOptions, AdpcmOptions, CancellationToken, Task<OptimizationRunResult>> work,
        Func<OptimizationRunResult, string> done, string what)
    {
        using var cts = new CancellationTokenSource();
        _runCts = cts;
        _activeRun = run;
        _lcdBusy = lcd;
        try
        {
            StopPlayback();
            SetBusy(true, status);
            ClearLog();
            SetProgress(0);

            var settings = ReadProcessingSettings();
            var adpcm = ReadAdpcmSettings();
            var (inputPath, outputPath) = ValidatePaths();

            var engine = new OptimizerEngine();
            engine.Log += AppendLog;
            engine.ProgressChanged += SetProgress;
            var result = await work(engine, inputPath, outputPath, settings, adpcm, cts.Token);

            SetStatus(done(result));
            SetLcdState("DONE", Path.GetFileName(outputPath));
            AppendLog(OptimizationReport.BuildRunReport(result.Report));
            AppendLog($"Saved to history: {result.ReportJsonPath}");
            PersistSettings();
        }
        catch (OperationCanceledException)
        {
            SetStatus("Cancelled.");
            SetLcdState("CANCELLED", "");
            AppendLog($"{what} cancelled at {DateTime.Now:yyyy-MM-dd HH:mm:ss}.");
        }
        catch (Exception ex)
        {
            SetStatus("Failed.");
            SetLcdState("FAILED", "");
            await MessageWindow.ShowAsync(this, "Error", ex.Message);
        }
        finally
        {
            _runCts = null;
            _activeRun = ActiveRun.None;
            _lcdBusy = null;
            SetBusy(false);
        }
    }

    private void CancelRun()
    {
        if (_runCts is null)
            return;

        btnConvert.IsEnabled = false;
        btnOptimize.IsEnabled = false;
        SetStatus("Cancelling...");
        _runCts.Cancel();
    }

    // ---------------------------------------------------------------------------------- preview

    private async Task PreviewOriginalAsync()
    {
        try
        {
            if (_playbackService is { Mode: PlaybackMode.Original })
            {
                StopPlayback();
                return;
            }

            string inputPath = ValidatePreviewInput();
            StopPlayback();
            SetBusy(true, "Preparing original preview...");
            await EnsurePlaybackService().PlayOriginalAsync(inputPath);
        }
        catch (Exception ex)
        {
            await MessageWindow.ShowAsync(this, "Preview error", ex.Message);
        }
        finally
        {
            SetBusy(false);
            UpdatePlaybackButtons();
        }
    }

    private async Task PreviewDecodedAsync()
    {
        try
        {
            if (_playbackService is { Mode: PlaybackMode.Decoded })
            {
                StopPlayback();
                return;
            }

            string outputPath = ValidatePreviewOutput();
            StopPlayback();
            SetBusy(true, "Preparing decoded preview...");
            await EnsurePlaybackService().PlayDecodedAsync(outputPath, _abAdpcmRightPath, _abRawSampleRateHz);
        }
        catch (Exception ex)
        {
            await MessageWindow.ShowAsync(this, "Preview error", ex.Message);
        }
        finally
        {
            SetBusy(false);
            UpdatePlaybackButtons();
        }
    }

    private async Task ToggleAbPreviewAsync()
    {
        try
        {
            // Already running -> just stop, before any path validation can get in the way.
            if (_playbackService is { IsAbCompare: true })
            {
                StopPlayback();
                return;
            }

            var (inputPath, outputPath) = ValidatePreviewPaths();
            StopPlayback();
            SetBusy(true, "Running A/B compare...");
            var interval = TimeSpan.FromMilliseconds(Ui.ParseInt(txtAbInterval.Text, 3000, 100, 60000));
            double silencePaddingSeconds = Ui.On(chkSilencePaddingEnabled)
                ? Math.Max(0.0, Ui.ParseDouble(txtSilencePaddingSeconds.Text, 0.0))
                : 0.0;
            await EnsurePlaybackService().StartAbCompareAsync(inputPath, outputPath, interval, _abAdpcmRightPath, _abRawSampleRateHz, silencePaddingSeconds);
        }
        catch (Exception ex)
        {
            await MessageWindow.ShowAsync(this, "Preview error", ex.Message);
        }
        finally
        {
            SetBusy(false);
            UpdatePlaybackButtons();
        }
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
        _playbackService.StatusChanged += status =>
        {
            SetStatus(status);
            UpdatePlaybackButtons();
        };
        _playbackService.Finished += UpdatePlaybackButtons;
        return _playbackService;
    }

    private void UpdatePlaybackButtons()
    {
        var mode = _playbackService?.Mode ?? PlaybackMode.None;
        bool abCompare = mode == PlaybackMode.AbCompare;

        SetCommand(btnPreviewOriginal, Icons.Play, mode == PlaybackMode.Original ? "Stop Playback" : "Preview Original", mode == PlaybackMode.Original);
        SetCommand(btnPreviewDecoded, Icons.Play, mode == PlaybackMode.Decoded ? "Stop Playback" : "Preview Decoded", mode == PlaybackMode.Decoded);
        SetCommand(btnAB, Icons.Compare, abCompare ? "Stop A/B Compare" : "A/B Compare", abCompare);
        UpdateRunButtons();

        if (abCompare)
        {
            logHeader.Text = "A/B SPECTRUM  ·  A = ORIGINAL, B = DECODED, THIRD LINE = DIFFERENCE";
            txtLog.IsVisible = false;
            spectrumView.IsVisible = true;
            _spectrumTimer.Start();
        }
        else
        {
            logHeader.Text = "LOG";
            _spectrumTimer.Stop();
            spectrumView.IsVisible = false;
            spectrumView.ClearSpectrum();
            txtLog.IsVisible = true;
        }

        if (_lcdBusy is null)
        {
            switch (mode)
            {
                case PlaybackMode.Original: SetLcdState("PLAYING", "ORIGINAL"); break;
                case PlaybackMode.Decoded: SetLcdState("PLAYING", "DECODED ADPCM"); break;
                case PlaybackMode.AbCompare: SetLcdState("A/B", _playbackService!.AbOriginalActive ? "ORIGINAL ACTIVE" : "DECODED ACTIVE"); break;
                default:
                    if (_lcdState is "PLAYING" or "A/B")
                        SetLcdState("READY", "");
                    break;
            }
        }
    }

    private void UpdateSpectrumDisplay()
    {
        if (_playbackService is null)
            return;

        if (_playbackService.TryGetAbSpectrumWindows(SpectrumView.WindowSize, out var windowA, out var windowB, out var sampleRate))
        {
            bool original = _playbackService.AbOriginalActive;
            spectrumView.UpdateSpectrum(windowA, windowB, sampleRate, original);
            if (_lcdBusy is null)
                SetLcdState("A/B", original ? "ORIGINAL ACTIVE" : "DECODED ACTIVE");
        }
    }

    // --------------------------------------------------------------------- history, analyze, export

    private async Task ShowReportHistoryAsync()
    {
        try
        {
            var history = ReportHistoryStore.LoadHistory();
            var record = await new ReportHistoryWindow(history).ShowDialog<OptimizationReportRecord?>(this);
            if (record is not null)
                LoadHistoryRecord(record);
        }
        catch (Exception ex)
        {
            await MessageWindow.ShowAsync(this, "Report history", ex.Message);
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
        RefreshTargetFormat();

        SetStatus($"Loaded settings from {record.TimestampUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}.");
        AppendLog($"Loaded settings from history entry: {record.TimestampUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss} ({(string.IsNullOrWhiteSpace(record.InputPath) ? "unknown file" : Path.GetFileName(record.InputPath))})");
    }

    private async Task AnalyzeExistingFilesAsync()
    {
        var request = await new AnalyzeFilesWindow().ShowDialog<AnalyzeFilesWindow.Request?>(this);
        if (request is null)
            return;

        _lcdBusy = "ANALYZING";
        try
        {
            StopPlayback();
            SetBusy(true, "Analyzing existing files...");
            ClearLog();
            SetProgress(0);

            var engine = new OptimizerEngine();
            engine.Log += AppendLog;
            engine.ProgressChanged += SetProgress;
            var result = await engine.AnalyzeExistingFilesAsync(request.OriginalPath, request.AdpcmPath, request.AdpcmPathRight, request.RawSampleRateHz);

            SetStatus($"Done. Score: {result.BestResult.Score:F2}");
            AppendLog(OptimizationReport.BuildRunReport(result.Report));
            AppendLog($"Saved to history: {result.ReportJsonPath}");
            _lcdBusy = null;
            SetBusy(false);
            SetLcdState("DONE", $"SCORE {result.BestResult.Score.ToString("F2", CultureInfo.InvariantCulture)}");

            if (await MessageWindow.AskAsync(this, "Analyze Existing Files",
                    "Load these files into Input/Output, so Preview and A/B Compare can use them?"))
            {
                StopPlayback();
                _settingAbPathsProgrammatically = true;
                try
                {
                    txtInput.Text = request.OriginalPath;
                    txtOutput.Text = request.AdpcmPath;
                    _abAdpcmRightPath = request.AdpcmPathRight;
                    _abRawSampleRateHz = request.RawSampleRateHz;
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
            SetLcdState("FAILED", "");
            await MessageWindow.ShowAsync(this, "Analyze Existing Files", ex.Message);
        }
        finally
        {
            _lcdBusy = null;
            SetBusy(false);
        }
    }

    private async Task ShowExportWavAsync() => await new ExportWavWindow().ShowDialog(this);

    private void ShowAbout() => _ = new AboutWindow().ShowDialog(this);

    private void ShowHelp() => _ = new HelpWindow().ShowDialog(this);

    // ---------------------------------------------------------------------------- settings files

    private async Task SaveSettingsToFileAsync()
    {
        string? path = await FileDialogs.SaveAsync(this, "Save settings", null, "json", FileDialogs.Json);
        if (path is null)
            return;

        try
        {
            var settings = new AppSettings
            {
                InputPath = (txtInput.Text ?? "").Trim(),
                OutputPath = (txtOutput.Text ?? "").Trim(),
                Processing = ReadProcessingSettings(),
                Adpcm = ReadAdpcmSettings(),
                CheckForUpdates = _settings.CheckForUpdates,
            };
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(settings, AppJson.Default));
            SetStatus($"Settings saved to {path}");
            AppendLog($"Saved settings to: {path}");
        }
        catch (Exception ex)
        {
            await MessageWindow.ShowAsync(this, "Save Settings", ex.Message);
        }
    }

    private async Task LoadSettingsFromFileAsync()
    {
        string? path = await FileDialogs.OpenAsync(this, "Load settings", null, FileDialogs.Json);
        if (path is null)
            return;

        try
        {
            var loaded = JsonSerializer.Deserialize<AppSettings>(await File.ReadAllTextAsync(path), AppJson.Default);
            if (loaded is null)
            {
                await MessageWindow.ShowAsync(this, "Load Settings", "That file doesn't contain valid settings.");
                return;
            }

            txtInput.Text = loaded.InputPath ?? string.Empty;
            txtOutput.Text = loaded.OutputPath ?? string.Empty;
            ApplySettingsToControls(loaded);
            SelectAmigaTemplateFromSampleRate(loaded.Processing.SampleRate);
            EnsureLowpassBelowNyquist();
            RefreshExcerptIndicator();
            RefreshTargetFormat();

            SetStatus($"Settings loaded from {path}");
            AppendLog($"Loaded settings from file: {path}");
        }
        catch (Exception ex)
        {
            await MessageWindow.ShowAsync(this, "Load Settings", ex.Message);
        }
    }

    // ----------------------------------------------------------------------------------- updates

    /// <summary>At start, as MagPlaySID does: the first start asks whether to look for updates -
    /// off until the user says yes, and asked once, either way. Then, when it is on, a newer
    /// release is offered, and the header keeps a lit button for it.</summary>
    private async Task CheckForUpdatesAtStartAsync()
    {
        if (_settings.CheckForUpdates is null)
        {
            _settings.CheckForUpdates = await MessageWindow.AskAsync(this, "Check for updates?",
                "Should ADPCM Optimizer check for a newer version each time it starts? It asks GitHub " +
                "which version is the latest, and nothing else.\n\nThis can be changed later in the menu at the top right.");
            menuCheckUpdates.IsChecked = _settings.CheckForUpdates == true;
            PersistSettings();
        }

        if (_settings.CheckForUpdates != true || await UpdateCheck.NewerReleaseAsync() is not { } newer)
            return;

        ShowUpdateButton(newer);
        if (await MessageWindow.AskAsync(this, "A newer ADPCM Optimizer",
                $"ADPCM Optimizer {newer.Name} is out - this is {UpdateCheck.Describe(UpdateCheck.Current)}. " +
                "Open the website to download it?", "Open the website", "Not now"))
            OpenUpdatePage();
    }

    /// <summary>Menu > Check for Updates Now: always says what it found.</summary>
    private async Task CheckForUpdatesNowAsync()
    {
        var latest = await UpdateCheck.LatestAsync();
        if (latest is null)
        {
            await MessageWindow.ShowAsync(this, "Check for Updates",
                "GitHub didn't answer - you may be offline. Try again later, or see the website:\n" + UpdateCheck.Website);
        }
        else if (latest.Version > UpdateCheck.Current)
        {
            ShowUpdateButton(latest);
            if (await MessageWindow.AskAsync(this, "A newer ADPCM Optimizer",
                    $"ADPCM Optimizer {latest.Name} is out - this is {UpdateCheck.Describe(UpdateCheck.Current)}. " +
                    "Open the website to download it?", "Open the website", "Not now"))
                OpenUpdatePage();
        }
        else
        {
            await MessageWindow.ShowAsync(this, "Check for Updates",
                $"You have the latest version, {UpdateCheck.Describe(UpdateCheck.Current)}.");
        }
    }

    private void ShowUpdateButton(UpdateCheck.Release newer)
    {
        _newerRelease = newer;
        btnUpdate.Content = Icons.WithText(Icons.Update, $"{newer.Name} available");
        ToolTip.SetTip(btnUpdate, $"ADPCM Optimizer {newer.Name} is out. Click to open the website and download it.");
        btnUpdate.IsVisible = true;
    }

    /// <summary>The website: its download buttons always follow the latest release.</summary>
    private void OpenUpdatePage() => _ = Launcher.LaunchUriAsync(new Uri(UpdateCheck.Website));

    // ------------------------------------------------------------------- status, progress, LCD

    private string? _lcdBusy;
    private string _lcdState = "READY";

    private void SetBusy(bool busy, string? status = null)
    {
        UpdateRunButtons(busy);
        btnPreviewOriginal.IsEnabled = !busy;
        btnPreviewDecoded.IsEnabled = !busy;
        btnOpenReport.IsEnabled = !busy;
        btnAB.IsEnabled = !busy;
        progress.IsVisible = busy;
        if (!busy)
            progress.Value = 0;
        if (status is not null)
            lblStatus.Text = status;
        if (busy && _lcdBusy is not null)
            SetLcdState(_lcdBusy, "");
        else if (!busy && _lcdState is "READY" or "CONVERTING" or "OPTIMIZING" or "ANALYZING")
            SetLcdState("READY", "");
    }

    private void UpdateRunButtons(bool? busyOverride = null)
    {
        bool busy = busyOverride ?? _runCts is not null;
        bool convertActive = busy && _activeRun == ActiveRun.Convert;
        bool optimizeActive = busy && _activeRun == ActiveRun.Optimize;
        SetCommand(btnConvert, Icons.Convert, convertActive ? "Cancel" : "Convert", convertActive, accent: true);
        SetCommand(btnOptimize, Icons.Optimize, optimizeActive ? "Cancel" : "Optimize & Convert", optimizeActive, accent: true);
        SetCommand(btnOpenReport, Icons.History, "Report History", false);
        btnConvert.IsEnabled = !busy || convertActive;
        btnOptimize.IsEnabled = !busy || optimizeActive;
    }

    private void SetStatus(string text) => Dispatcher.UIThread.Post(() => lblStatus.Text = text);

    private void SetProgress(int value) => Dispatcher.UIThread.Post(() =>
    {
        int clamped = Math.Clamp(value, 0, 100);
        progress.IsVisible = true;
        progress.Value = clamped;
        if (_lcdBusy is not null)
            SetLcdState(_lcdBusy, $"{clamped}%");
    });

    private void SetLcdState(string state, string detail)
    {
        _lcdState = state;
        lcdState.Text = state;
        lcdStateDetail.Text = detail.ToUpperInvariant();
    }

    /// <summary>What Convert will produce, in the LCD and the status bar, kept in step with the fields.</summary>
    private void RefreshTargetFormat()
    {
        int rate = ResolveSampleRate();
        string hz = rate.ToString("N0", CultureInfo.InvariantCulture).Replace(',', ' ');
        string channels = Ui.On(rbStereo) ? "STEREO" : "MONO";
        lcdTarget.Text = $"{hz} Hz  ·  {channels}";

        string template = cmbAmigaTemplate.SelectedItem is AmigaPeriodTemplate t ? t.Name : "CUSTOM RATE";
        int pow2 = Ui.ParseInt(txtBlockSize.Text, 8, 8, 15);
        int lookahead = Ui.ParseInt(txtLookahead.Text, 10, 0, 16);
        lcdDetail.Text = $"{template.ToUpperInvariant()}  ·  IMA ADPCM  ·  BLOCK {1 << pow2} B  ·  LOOKAHEAD {lookahead}  ·  NOISE SHAPING {(Ui.On(rbNoiseOn) ? "ON" : "OFF")}";
        lblTargetFormat.Text = $"Target: {hz} Hz  ·  {(Ui.On(rbStereo) ? "Stereo" : "Mono")}  ·  IMA ADPCM";
        if (_lcdBusy is null && _lcdState == "READY")
            SetLcdState("READY", "");
    }

    // ---------------------------------------------------------------------------------------- log

    private void ClearLog() => Dispatcher.UIThread.Post(() =>
    {
        _log.Clear();
        txtLog.Text = "";
    });

    private void AppendLog(string text) => Dispatcher.UIThread.Post(() =>
    {
        _log.Append(text).Append(Environment.NewLine);
        txtLog.Text = _log.ToString();
        txtLog.CaretIndex = txtLog.Text.Length;
    });
}
