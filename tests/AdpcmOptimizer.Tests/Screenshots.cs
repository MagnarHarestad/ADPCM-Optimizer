using System.Reflection;
using AdpcmOptimizer.App;
using AdpcmOptimizer.App.Playback;
using AdpcmOptimizer.App.Views;
using AdpcmOptimizer.App.Windows;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;

namespace AdpcmOptimizer.Tests;

/// <summary>
/// The website's screenshots, rendered from the real windows. Runs only when ADPCM_SCREENSHOTS
/// names a folder to write them to (docs/screenshots), and uses real audio when the files below
/// are on this machine:
///   $env:ADPCM_SCREENSHOTS = "docs/screenshots"; dotnet test --filter Screenshots
/// The paths shown in the windows are set to neutral ones, so no one's own folders are published.
/// </summary>
public class Screenshots
{
    private static readonly string? OutDir = Environment.GetEnvironmentVariable("ADPCM_SCREENSHOTS");
    private const string Original = @"C:\Users\Magnar\Downloads\Skipp-SonicDreamers-Master-24bit-48kHz.wav";
    private const string Encoded = @"C:\Users\Magnar\Downloads\Skipp-SonicDreamers-Master-28k-adpcm.wav";

    [AvaloniaFact]
    public void Render()
    {
        if (string.IsNullOrWhiteSpace(OutDir))
            return;
        Directory.CreateDirectory(OutDir);

        // The main window after a run: the log holds the newest real report from Report History.
        var main = new MainWindow { Width = 1340, Height = 900 };
        Neutral(main);
        // The real run of the same song the A/B screenshot plays, so the log and the paths agree.
        var latest = ReportHistoryStore.LoadHistory()
            .Where(r => !r.IsAnalyzedFromExistingFiles && r.InputPath.Contains("Skipp", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(r => r.TimestampUtc)
            .FirstOrDefault();
        if (latest is not null)
        {
            string report = OptimizationReport.BuildRunReport(latest)
                .Replace(latest.InputPath, @"C:\Music\Skipp - Sonic Dreamers.wav")
                .Replace(latest.OutputPath, @"C:\Music\Skipp - Sonic Dreamers-adpcm.wav");
            Call(main, "AppendLog", report);
        }
        Call(main, "SetLcdState", "DONE", "SONIC DREAMERS-ADPCM.WAV");
        Save(main, "main.png");

        // The same window during A/B Compare: the spectrum of the real original and its ADPCM.
        if (File.Exists(Original) && File.Exists(Encoded))
        {
            var ab = new MainWindow { Width = 1340, Height = 900 };
            Neutral(ab);
            var provider = AbSampleProvider.Build(WavFile.Load(Original), AdpcmXqCodec.DecodeFile(Encoded));
            var skip = new float[provider.WaveFormat.Channels * 4096];
            for (long read = 0; read < (long)provider.SampleRate * provider.WaveFormat.Channels * 62; read += provider.Read(skip, 0, skip.Length)) { }
            var (a, b) = provider.GetSpectrumWindows(SpectrumView.WindowSize);

            Get<TextBox>(ab, "txtLog").IsVisible = false;
            var spectrum = Get<SpectrumView>(ab, "spectrumView");
            spectrum.IsVisible = true;
            spectrum.UpdateSpectrum(a, b, provider.SampleRate, originalActive: false);
            Get<TextBlock>(ab, "logHeader").Text = "A/B SPECTRUM  ·  A = ORIGINAL, B = DECODED, THIRD LINE = DIFFERENCE";
            var abButton = Get<Button>(ab, "btnAB");
            abButton.Content = Icons.WithText(Icons.Stop, "Stop A/B Compare", AppTheme.Bright);
            abButton.Classes.Set("active", true);
            Call(ab, "SetLcdState", "A/B", "DECODED ACTIVE");
            Save(ab, "ab-compare.png");
        }

        var export = new ExportWavWindow { Width = 900, Height = 820 };
        Get<TextBox>(export, "txtInput").Text = @"C:\Music\Skipp - Sonic Dreamers.wav";
        Get<TextBox>(export, "txtOutput").Text = @"C:\Music\Skipp - Sonic Dreamers-22050Hz.wav";
        Save(export, "export-wav.png");

        // Real runs, with the songs' names replaced by neutral ones (the same song keeps the same
        // name), and the song with the most runs selected so the chart shows a trend.
        var history = ReportHistoryStore.LoadHistory();
        var names = history.Select(r => r.InputPath).Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select((path, i) => (path, name: $@"C:\Music\Song {(char)('A' + i)}.wav"))
            .ToDictionary(x => x.path, x => x.name, StringComparer.OrdinalIgnoreCase);
        foreach (var record in history)
            if (names.TryGetValue(record.InputPath, out var neutral))
                record.InputPath = neutral;
        var historyWindow = new ReportHistoryWindow(history) { Width = 1100, Height = 760 };
        string mostRuns = history.GroupBy(r => r.InputPath).OrderByDescending(g => g.Count()).First().Key;
        var list = Get<ListBox>(historyWindow, "list");
        list.SelectedItem = list.Items.OfType<OptimizationReportRecord>().First(r => r.InputPath == mostRuns);
        Save(historyWindow, "report-history.png");
        Save(new AboutWindow(), "about.png");
    }

    private static void Neutral(MainWindow window)
    {
        Get<TextBox>(window, "txtInput").Text = @"C:\Music\Skipp - Sonic Dreamers.wav";
        Get<TextBox>(window, "txtOutput").Text = @"C:\Music\Skipp - Sonic Dreamers-adpcm.wav";
    }

    private static void Save(Window window, string file)
    {
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame()!.Save(Path.Combine(OutDir!, file));
    }

    private static T Get<T>(object owner, string field) =>
        (T)owner.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    private static void Call(object owner, string method, params object[] args)
    {
        owner.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(owner, args);
        Dispatcher.UIThread.RunJobs();
    }
}
