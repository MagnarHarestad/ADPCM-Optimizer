using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace AdpcmOptimizer.App.Windows;

/// <summary>
/// Collects the file paths needed to catalog a pre-existing ADPCM file (made outside the app, or
/// before some of its fixes) into Report History: the original source WAV, and either a single
/// ADPCM WAV or two mono ADPCM WAVs (left/right) that together make a stereo pair. Closes with a
/// <see cref="Request"/>, or null when cancelled.
/// </summary>
internal sealed class AnalyzeFilesWindow : Window
{
    public sealed record Request(string OriginalPath, string AdpcmPath, string? AdpcmPathRight, int? RawSampleRateHz);

    private readonly TextBox txtOriginal = Ui.PathField();
    private readonly TextBox txtAdpcm = Ui.PathField();
    private readonly TextBox txtAdpcmRight = Ui.PathField();
    private readonly ComboBox cmbRawTemplate = new() { Width = 260 };
    private readonly TextBox txtRawSampleRate = Ui.Field(84);
    private readonly Button btnBrowseOriginal = Ui.Button("Browse...", Icons.Folder);
    private readonly Button btnBrowseAdpcm = Ui.Button("Browse...", Icons.Folder);
    private readonly Button btnBrowseAdpcmRight = Ui.Button("Browse...", Icons.Folder);
    private readonly ToggleButton chkTwoMono = Ui.Switch("ADPCM is two mono files (Left + Right combine to stereo)");
    private readonly Grid rows = Ui.Rows();
    private bool _syncingRawTemplate;

    public AnalyzeFilesWindow()
    {
        Title = "Analyze Existing Files";
        Width = 820;
        SizeToContent = SizeToContent.Height;
        MinWidth = 720;
        CanResize = true;
        CanMinimize = false;
        CanMaximize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        cmbRawTemplate.Items.Add("Custom");
        foreach (var template in AmigaPeriodTemplates.All)
            cmbRawTemplate.Items.Add(template);
        cmbRawTemplate.SelectedIndex = 0;

        Ui.AddRow(rows, "Original source WAV", Ui.PathRow(txtOriginal, btnBrowseOriginal));
        Ui.AddRow(rows, "", chkTwoMono);
        Ui.AddRow(rows, "Existing ADPCM file", Ui.PathRow(txtAdpcm, btnBrowseAdpcm));
        Ui.AddRow(rows, "...Right (mono)", Ui.PathRow(txtAdpcmRight, btnBrowseAdpcmRight));
        Ui.AddRow(rows, "Sample rate for raw ADPCM", cmbRawTemplate, Ui.Caption("Hz"), txtRawSampleRate);

        var hint = Ui.Hint(
            "Measures LUFS/True Peak on both files directly and estimates SNR/PSNR against the raw " +
            "original (channel/rate-matched). The exact lowpass cutoff and normalization originally " +
            "used aren't recoverable from an ADPCM file, so the result is saved as an \"analyzed\" " +
            "entry, distinguishable from a live conversion. The sample rate field only matters for " +
            "headerless raw ADPCM streams with no WAV container (e.g. from the Kalms adpcm-68k " +
            "encoder) -- leave it blank for standard ADPCM WAV files, which carry their own rate.");
        hint.TextWrapping = TextWrapping.Wrap;
        hint.Margin = new Thickness(0, 6, 0, 0);
        Ui.AddFullRow(rows, hint);

        var analyze = new Button { Content = Icons.WithText(Icons.Analyze, "Analyze"), MinWidth = 110, IsDefault = true };
        analyze.Classes.Add("accent");
        var cancel = new Button { Content = "Cancel", MinWidth = 100, IsCancel = true };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Children = { analyze, cancel },
        };

        Content = new StackPanel
        {
            Margin = new Thickness(14, 12, 14, 14),
            Children = { Ui.Section("Files to analyze", rows), buttons },
        };

        chkTwoMono.IsCheckedChanged += (_, _) => UpdateTwoMono();
        cmbRawTemplate.SelectionChanged += (_, _) =>
        {
            if (_syncingRawTemplate)
                return;
            if (cmbRawTemplate.SelectedItem is AmigaPeriodTemplate template)
            {
                _syncingRawTemplate = true;
                try { txtRawSampleRate.Text = Ui.Invariant(AmigaPeriodTemplates.SampleRateForPeriod(template.Period)); }
                finally { _syncingRawTemplate = false; }
            }
        };
        txtRawSampleRate.TextChanged += (_, _) =>
        {
            if (_syncingRawTemplate)
                return;
            if (cmbRawTemplate.SelectedItem is AmigaPeriodTemplate template &&
                Ui.ParseInt(txtRawSampleRate.Text, -1, int.MinValue, int.MaxValue) == AmigaPeriodTemplates.SampleRateForPeriod(template.Period))
                return;
            if (cmbRawTemplate.SelectedIndex > 0)
            {
                _syncingRawTemplate = true;
                try { cmbRawTemplate.SelectedIndex = 0; }
                finally { _syncingRawTemplate = false; }
            }
        };
        btnBrowseOriginal.Click += async (_, _) => await Browse(txtOriginal, "Choose original source WAV", FileDialogs.Wav);
        btnBrowseAdpcm.Click += async (_, _) => await Browse(txtAdpcm, "Choose existing ADPCM file", FileDialogs.Adpcm);
        btnBrowseAdpcmRight.Click += async (_, _) => await Browse(txtAdpcmRight, "Choose right-channel ADPCM file", FileDialogs.Adpcm);
        cancel.Click += (_, _) => Close(null);
        analyze.Click += async (_, _) => await TryAcceptAsync();

        LoadSavedFields();
        UpdateTwoMono();
    }

    private void UpdateTwoMono()
    {
        bool twoMono = Ui.On(chkTwoMono);
        foreach (var child in rows.Children)
        {
            if (child is TextBlock { Text: "Existing ADPCM file" or "ADPCM Left (mono)" } label)
                label.Text = twoMono ? "ADPCM Left (mono)" : "Existing ADPCM file";
            if (child is TextBlock { Text: "...Right (mono)" } right)
                right.Opacity = twoMono ? 1.0 : 0.45;
        }
        txtAdpcmRight.IsEnabled = twoMono;
        btnBrowseAdpcmRight.IsEnabled = twoMono;
    }

    private void LoadSavedFields()
    {
        var saved = AnalyzeFilesSettingsStore.Load();
        txtOriginal.Text = saved.OriginalPath ?? string.Empty;
        txtAdpcm.Text = saved.AdpcmPath ?? string.Empty;
        txtAdpcmRight.Text = saved.AdpcmPathRight ?? string.Empty;
        chkTwoMono.IsChecked = saved.TwoMono;

        if (saved.RawSampleRateHz is int sr && sr > 0)
        {
            txtRawSampleRate.Text = Ui.Invariant(sr);
            var template = AmigaPeriodTemplates.FromSampleRate(sr);
            _syncingRawTemplate = true;
            try { cmbRawTemplate.SelectedIndex = template is not null ? Array.IndexOf(AmigaPeriodTemplates.All, template) + 1 : 0; }
            finally { _syncingRawTemplate = false; }
        }
    }

    private async Task Browse(TextBox target, string title, Avalonia.Platform.Storage.FilePickerFileType type)
    {
        string? path = await FileDialogs.OpenAsync(this, title, target.Text, type);
        if (path is not null)
            target.Text = path;
    }

    private async Task TryAcceptAsync()
    {
        string original = (txtOriginal.Text ?? "").Trim();
        string adpcm = (txtAdpcm.Text ?? "").Trim();
        string? adpcmRight = Ui.On(chkTwoMono) ? (txtAdpcmRight.Text ?? "").Trim() : null;

        if (string.IsNullOrWhiteSpace(original) || !File.Exists(original))
        {
            await MessageWindow.ShowAsync(this, Title!, "Choose a valid original source WAV file.");
            return;
        }
        if (string.IsNullOrWhiteSpace(adpcm) || !File.Exists(adpcm))
        {
            await MessageWindow.ShowAsync(this, Title!, "Choose a valid existing ADPCM WAV file.");
            return;
        }
        if (Ui.On(chkTwoMono) && (string.IsNullOrWhiteSpace(adpcmRight) || !File.Exists(adpcmRight)))
        {
            await MessageWindow.ShowAsync(this, Title!, "Choose a valid right-channel ADPCM WAV file.");
            return;
        }

        bool anyRaw = !LooksLikeWavFile(adpcm) || (adpcmRight is not null && !LooksLikeWavFile(adpcmRight));
        int? rawSampleRate = null;
        if (anyRaw)
        {
            if (!int.TryParse((txtRawSampleRate.Text ?? "").Trim(), out int sr) || sr <= 0)
            {
                await MessageWindow.ShowAsync(this, Title!,
                    "At least one selected ADPCM file has no WAV header (a headerless raw ADPCM stream), " +
                    "so a valid sample rate in Hz must be entered to decode it.");
                return;
            }
            rawSampleRate = sr;
        }

        AnalyzeFilesSettingsStore.Save(new AnalyzeFilesSettings
        {
            OriginalPath = original,
            AdpcmPath = adpcm,
            AdpcmPathRight = adpcmRight,
            TwoMono = Ui.On(chkTwoMono),
            RawSampleRateHz = rawSampleRate,
        });

        Close(new Request(original, adpcm, adpcmRight, rawSampleRate));
    }

    private static bool LooksLikeWavFile(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            var header = new byte[12];
            int read = fs.Read(header, 0, 12);
            return read == 12 && AdpcmXqCodec.LooksLikeWavFile(header);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true; // let the real decode attempt surface the actual I/O error
        }
    }
}
