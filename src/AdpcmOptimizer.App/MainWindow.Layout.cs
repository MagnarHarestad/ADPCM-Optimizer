using AdpcmOptimizer.App.Views;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace AdpcmOptimizer.App;

/// <summary>The window's layout: header (logo, LCD, menu), command bar, settings sections, the
/// log/spectrum pane and the status bar.</summary>
internal sealed partial class MainWindow
{
    private readonly Button btnConvert = new();
    private readonly Button btnOptimize = new();
    private readonly Button btnPreviewOriginal = new();
    private readonly Button btnPreviewDecoded = new();
    private readonly Button btnAB = new();
    private readonly Button btnOpenReport = new();
    private readonly Button btnBrowseInput = Ui.Button("Browse...", Icons.Folder);
    private readonly Button btnBrowseOutput = Ui.Button("Browse...", Icons.Folder);
    private readonly Button btnCopyOutputFromInput = Ui.Button("Copy from Input", Icons.Copy,
        "Fill Output from Input: \".wav\" becomes \"-adpcm.wav\"");
    private readonly Button btnMenu = new() { Content = Icons.Glyph(Icons.Menu, 18), Padding = new Thickness(7, 5) };
    private readonly Button btnUpdate = new() { IsVisible = false };
    private readonly MenuItem menuCheckUpdates = new() { Header = "Check for updates at start", ToggleType = MenuItemToggleType.CheckBox };

    private readonly TextBlock lcdTarget = new() { FontSize = 22, FontWeight = FontWeight.SemiBold };
    private readonly TextBlock lcdDetail = new() { FontSize = 12 };
    private readonly TextBlock lcdState = new() { FontSize = 22, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly TextBlock lcdStateDetail = new() { FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right };

    private readonly TextBox txtLog = Ui.LogBox();
    private readonly SpectrumView spectrumView = new() { IsVisible = false };
    private readonly TextBlock logHeader = new();

    private readonly TextBlock lblStatus = new() { Text = "Ready.", VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly ProgressBar progress = new() { Width = 240, Minimum = 0, Maximum = 100, IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock lblTargetFormat = new() { Foreground = AppTheme.Subtitle, VerticalAlignment = VerticalAlignment.Center };

    private Control BuildLayout()
    {
        var root = new DockPanel();

        var header = BuildHeader();
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        var commands = BuildCommandBar();
        DockPanel.SetDock(commands, Dock.Top);
        root.Children.Add(commands);

        var status = BuildStatusBar();
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(status);

        // Settings on the left, scrolling on their own so a short window never pushes the log
        // away; the log or the A/B spectrum on the right. The splitter between them can be dragged.
        var body = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,6,*"),
            Margin = new Thickness(14, 4, 14, 8),
        };
        var settings = new ScrollViewer
        {
            Content = BuildSettings(),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 10, 0),
        };
        Grid.SetIsSharedSizeScope(settings, true);
        body.Children.Add(settings);
        var splitter = new GridSplitter { ResizeDirection = GridResizeDirection.Columns };
        Grid.SetColumn(splitter, 1);
        body.Children.Add(splitter);
        var log = BuildLogPane();
        Grid.SetColumn(log, 2);
        body.Children.Add(log);
        root.Children.Add(body);

        return root;
    }

    // ------------------------------------------------------------------------------------ header

    private Control BuildHeader()
    {
        // The name as the D-50 wears its own: big, in the glowing blue, with the kind of
        // instrument it is beside it in small capitals.
        var logo = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new Image { Source = AppIconBitmap(), Width = 46, Height = 46, VerticalAlignment = VerticalAlignment.Center },
                new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = "ADPCM",
                            FontSize = 34,
                            FontWeight = FontWeight.Black,
                            Foreground = AppTheme.Title,
                            Effect = AppTheme.GlowEffect(12, 0.55),
                            Margin = new Thickness(0, -6, 0, -4),
                        },
                        new TextBlock { Text = "OPTIMIZER", FontSize = 13, FontWeight = FontWeight.Bold, Foreground = AppTheme.Title, Margin = new Thickness(2, 0, 0, 0) },
                        new TextBlock { Text = $"AMIGA IMA ADPCM ENCODER  ·  {UpdateCheck.Describe(UpdateCheck.Current)}", FontSize = 9.5, Foreground = AppTheme.Subtitle, Margin = new Thickness(2, 1, 0, 0) },
                    },
                },
            },
        };

        var lcd = BuildLcd();

        btnUpdate.Classes.Add("accent");
        btnUpdate.VerticalAlignment = VerticalAlignment.Center;
        btnUpdate.Click += (_, _) => OpenUpdatePage();
        btnMenu.Flyout = BuildMenu();
        btnMenu.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(btnMenu, "Menu");
        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { btnUpdate, btnMenu },
        };

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            Margin = new Thickness(16, 12, 16, 8),
        };
        grid.Children.Add(logo);
        Grid.SetColumn(lcd, 1);
        grid.Children.Add(lcd);
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);
        return grid;
    }

    /// <summary>The LCD: what Convert will produce on the left, what the app is doing on the right.</summary>
    private Control BuildLcd()
    {
        foreach (var text in new[] { lcdTarget, lcdDetail, lcdState, lcdStateDetail })
        {
            text.FontFamily = AppTheme.MonoFont;
            text.Foreground = text == lcdTarget || text == lcdState ? AppTheme.LcdText : AppTheme.LcdDim;
        }
        lcdTarget.Effect = AppTheme.GlowEffect(10, 0.7);
        lcdState.Effect = AppTheme.GlowEffect(10, 0.7);

        var left = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = "TARGET", FontFamily = AppTheme.MonoFont, FontSize = 11, Foreground = AppTheme.LcdDim },
                lcdTarget,
                lcdDetail,
            },
        };
        var right = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            Children =
            {
                new TextBlock { Text = "STATUS", FontFamily = AppTheme.MonoFont, FontSize = 11, Foreground = AppTheme.LcdDim, HorizontalAlignment = HorizontalAlignment.Right },
                lcdState,
                lcdStateDetail,
            },
        };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(left);
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);

        // Glass over the text: a faint reflection across the top half.
        var glass = new Border
        {
            IsHitTestVisible = false,
            CornerRadius = new CornerRadius(4, 4, 0, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Height = 32,
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF), 0),
                    new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 1),
                },
            },
        };

        return new Border
        {
            Margin = new Thickness(28, 0, 20, 0),
            MaxWidth = 760,
            Padding = new Thickness(3),
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Color.FromRgb(0x08, 0x09, 0x0C)),
            BorderBrush = AppTheme.Border,
            BorderThickness = new Thickness(1),
            BoxShadow = BoxShadows.Parse("0 2 6 0 #AA000000"),
            Child = new Border
            {
                CornerRadius = new CornerRadius(4),
                Background = AppTheme.Lcd,
                BorderBrush = AppTheme.LcdBorder,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(14, 6, 14, 7),
                Effect = AppTheme.GlowEffect(14, 0.35),
                Child = new Panel { Children = { grid, glass } },
            },
        };
    }

    private MenuFlyout BuildMenu()
    {
        MenuItem Item(string header, string glyph, Action action, string? gesture = null)
        {
            var item = new MenuItem { Header = header, Icon = Icons.Glyph(glyph, 15), InputGesture = gesture is null ? null : Avalonia.Input.KeyGesture.Parse(gesture) };
            item.Click += (_, _) => action();
            return item;
        }

        menuCheckUpdates.IsChecked = _settings.CheckForUpdates == true;
        menuCheckUpdates.Click += (_, _) =>
        {
            _settings.CheckForUpdates = menuCheckUpdates.IsChecked;
            PersistSettings();
        };

        var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        flyout.Items.Add(Item("About ADPCM Optimizer...", Icons.Info, ShowAbout));
        flyout.Items.Add(Item("Help/FAQ...", Icons.Help, ShowHelp, "F1"));
        flyout.Items.Add(new Separator());
        flyout.Items.Add(Item("Analyze Existing Files...", Icons.Analyze, () => _ = AnalyzeExistingFilesAsync()));
        flyout.Items.Add(Item("Export Resampled WAV...", Icons.Export, () => _ = ShowExportWavAsync()));
        flyout.Items.Add(new Separator());
        flyout.Items.Add(Item("Load Settings...", Icons.Folder, () => _ = LoadSettingsFromFileAsync()));
        flyout.Items.Add(Item("Save Settings...", Icons.Save, () => _ = SaveSettingsToFileAsync()));
        flyout.Items.Add(new Separator());
        flyout.Items.Add(Item("Check for Updates Now", Icons.Update, () => _ = CheckForUpdatesNowAsync()));
        flyout.Items.Add(menuCheckUpdates);
        flyout.Items.Add(new Separator());
        flyout.Items.Add(Item("Exit", Icons.Exit, Close));
        return flyout;
    }

    // ------------------------------------------------------------------------------- command bar

    private Control BuildCommandBar()
    {
        btnConvert.Classes.Add("accent");
        btnOptimize.Classes.Add("accent");
        foreach (var button in new[] { btnConvert, btnOptimize, btnPreviewOriginal, btnPreviewDecoded, btnAB, btnOpenReport })
        {
            button.Padding = new Thickness(12, 6);
            button.MinWidth = 120;
        }
        ToolTip.SetTip(btnConvert, "Convert the input with the current settings");
        ToolTip.SetTip(btnOptimize, "Try every lookahead / noise shaping / lowpass candidate, then convert with the best-scoring one");
        ToolTip.SetTip(btnPreviewOriginal, "Play the input file");
        ToolTip.SetTip(btnPreviewDecoded, "Play the encoded output file, decoded");
        ToolTip.SetTip(btnAB, "Alternate between the original and the decoded output, sample-synced, with a live spectrum");
        ToolTip.SetTip(btnOpenReport, "Browse past runs, compare their scores, and reload their settings");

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
        btnOpenReport.Click += async (_, _) => await ShowReportHistoryAsync();
        btnBrowseInput.Click += async (_, _) => await BrowseInputAsync();
        btnBrowseOutput.Click += async (_, _) => await BrowseOutputAsync();
        btnCopyOutputFromInput.Click += (_, _) => CopyOutputPathFromInput();

        static Border Divider() => new() { Width = 1, Margin = new Thickness(8, 4), Background = AppTheme.Border };

        var row = new DockPanel { LastChildFill = false };
        var left = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { btnConvert, btnOptimize, Divider(), btnPreviewOriginal, btnPreviewDecoded, btnAB },
        };
        row.Children.Add(left);
        DockPanel.SetDock(btnOpenReport, Dock.Right);
        row.Children.Add(btnOpenReport);

        return new Border
        {
            Margin = new Thickness(14, 2, 14, 10),
            Padding = new Thickness(10, 8),
            CornerRadius = new CornerRadius(4),
            Background = AppTheme.Panel,
            Child = row,
        }.Also(b => AppTheme.Bevel(b));
    }

    /// <summary>A command's face for its state: running or playing shows Stop and the lit
    /// "active" look beside its Cancel/Stop label; Convert and Optimize keep the accent.</summary>
    private static void SetCommand(Button button, string glyph, string text, bool active, bool accent = false)
    {
        button.Content = Icons.WithText(active ? Icons.Stop : glyph, text, active ? AppTheme.Bright : accent ? AppTheme.Title : null);
        button.Classes.Set("active", active);
    }

    // ---------------------------------------------------------------------------------- settings

    private Control BuildSettings()
    {
        var files = Ui.Rows();
        Ui.AddRow(files, "Input file", Ui.PathRow(txtInput, btnBrowseInput));
        Ui.AddRow(files, "Output file", Ui.PathRow(txtOutput, btnBrowseOutput, btnCopyOutputFromInput));

        var format = Ui.Rows();
        Ui.AddRow(format, "Amiga period template (PAL)", cmbAmigaTemplate);
        Ui.AddRow(format, "Sample rate (Hz)", txtSampleRate, Ui.Caption("Bit depth"), txtBitDepth, Ui.Caption("Channels"), Ui.Segments(rbStereo, rbMono));
        Ui.AddRow(format, "Dither", cmbDither);

        var processing = Ui.Rows();
        Ui.AddRow(processing, "Normalization", chkNormEnabled, Ui.Caption("Target LUFS"), txtLufs, Ui.Caption("True Peak ceiling (dBTP)"), txtTruePeak);
        Ui.AddRow(processing, "", chkLufsPriority);
        Ui.AddRow(processing, "Lowpass filter", chkLowpassEnabled, Ui.Caption("Lowpass cutoff (Hz)"), txtLowpass);
        Ui.AddRow(processing, "DC-offset correction", chkDcEnabled, Ui.Caption("Manual offset"), txtDcOffset);
        Ui.AddRow(processing, "Silence padding before song starts", chkSilencePaddingEnabled, Ui.Caption("Seconds"), txtSilencePaddingSeconds);

        var encoder = Ui.Rows();
        Ui.AddRow(encoder, "ADPCM block size pow2", txtBlockSize, Ui.Caption("ADPCM lookahead"), txtLookahead, Ui.Hint("block = 2^n bytes (n = 8-15), lookahead 0-16"));
        Ui.AddRow(encoder, "ADPCM noise shaping", Ui.Segments(rbNoiseOn, rbNoiseOff));

        var search = Ui.Rows();
        Ui.AddRow(search, "Optimize lookahead", txtOptimizeLookaheadSpec, Ui.Hint("e.g. 5-7,9,13  (levels 0-16)"));
        Ui.AddRow(search, "Optimize lowpass cutoffs (Hz)", txtOptimizeLowpassCutoffsSpec, Ui.Hint("e.g. 6000,6500,7900  (blank = Lowpass cutoff)"));
        Ui.AddRow(search, "Optimize excerpt coverage (%)", txtExcerptCoverage, Ui.Caption("Excerpt segment length (s)"), txtExcerptSegment);
        lblExcerptInfo.TextWrapping = TextWrapping.Wrap;
        Ui.AddFullRow(search, lblExcerptInfo);

        var preview = Ui.Rows();
        Ui.AddRow(preview, "A/B switch interval (ms)", txtAbInterval);

        return new StackPanel
        {
            MaxWidth = 760,
            Children =
            {
                Ui.Section("Files", files),
                Ui.Section("Output format", format),
                Ui.Section("Processing", processing),
                Ui.Section("ADPCM encoder", encoder),
                Ui.Section("Optimize & Convert search", search),
                Ui.Section("Preview", preview),
            },
        };
    }

    // ------------------------------------------------------------------------------- log, status

    private Control BuildLogPane()
    {
        logHeader.Text = "LOG";
        logHeader.Foreground = AppTheme.Title;
        logHeader.FontWeight = FontWeight.Bold;
        logHeader.FontSize = 12.5;
        var pane = Ui.Section(logHeader, Ui.Well(new Panel { Children = { txtLog, spectrumView } }));
        pane.Margin = new Thickness(4, 0, 0, 10);
        return pane;
    }

    private Control BuildStatusBar()
    {
        var bar = new DockPanel { Margin = new Thickness(16, 6, 16, 8) };
        DockPanel.SetDock(lblTargetFormat, Dock.Right);
        bar.Children.Add(lblTargetFormat);
        progress.Margin = new Thickness(16, 0);
        DockPanel.SetDock(progress, Dock.Right);
        bar.Children.Add(progress);
        bar.Children.Add(lblStatus);

        return new Border
        {
            BorderBrush = AppTheme.Border,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Background = new SolidColorBrush(Color.FromArgb(0xC0, 0x0B, 0x0C, 0x10)),
            Child = bar,
        };
    }

    private static Avalonia.Media.Imaging.Bitmap? AppIconBitmap() => AppTheme.AppIconImage();
}

internal static class ControlExtensions
{
    /// <summary>Runs <paramref name="action"/> on <paramref name="value"/> and returns it, for
    /// building a control in one expression.</summary>
    public static T Also<T>(this T value, Action<T> action)
    {
        action(value);
        return value;
    }
}
