using AdpcmOptimizer.App;
using AdpcmOptimizer.App.Windows;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;

namespace AdpcmOptimizer.Tests;

/// <summary>The windows on the headless platform: they build, lay out, draw a frame, and their
/// controls behave.</summary>
public class WindowTests
{
    internal static void ShowAndRender(Window window)
    {
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(window.CaptureRenderedFrame());
    }

    [AvaloniaFact]
    public void MainWindow_ShowsTheTargetFormatInTheLcd()
    {
        var window = new MainWindow();
        ShowAndRender(window);

        var texts = window.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
        Assert.Contains(texts, t => t.EndsWith("Hz  ·  STEREO") || t.EndsWith("Hz  ·  MONO"));
        Assert.Contains(texts, t => t.Contains("IMA ADPCM") && t.Contains("LOOKAHEAD"));
        Assert.Contains("READY", texts);
        Assert.Contains(window.Title, new[] { UpdateCheck.Product });
    }

    [AvaloniaFact]
    public void ChoosingAnAmigaTemplate_StaysChosenAfterItFillsTheRate()
    {
        var window = new MainWindow();
        ShowAndRender(window);
        var templates = window.GetLogicalDescendants().OfType<ComboBox>().Single(c => c.Items.OfType<AmigaPeriodTemplate>().Any());
        var rate = (TextBox)typeof(MainWindow).GetField("txtSampleRate", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(window)!;

        foreach (var template in AmigaPeriodTemplates.All)
        {
            templates.SelectedItem = template;
            Dispatcher.UIThread.RunJobs();

            Assert.Same(template, templates.SelectedItem);
            Assert.Equal(AmigaPeriodTemplates.SampleRateForPeriod(template.Period).ToString(), rate.Text);
        }

        // A rate of its own is a custom rate.
        rate.Text = "44100";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Custom", templates.SelectedItem);
    }

    [AvaloniaFact]
    public void Segments_KeepExactlyOneChosen()
    {
        var stereo = Ui.Segment("Stereo", true);
        var mono = Ui.Segment("Mono");
        Ui.Segments(stereo, mono);

        mono.IsChecked = true;
        Assert.False(stereo.IsChecked);

        mono.IsChecked = false; // un-choosing the only chosen one keeps it chosen
        Assert.True(mono.IsChecked);
    }

    [AvaloniaFact]
    public void Switch_IsAnLedToggle()
    {
        var toggle = Ui.Switch("Enable", true);
        Assert.Contains("switch", toggle.Classes);
        Assert.True(Ui.On(toggle));
        toggle.IsChecked = false;
        Assert.False(Ui.On(toggle));
    }

    [AvaloniaFact]
    public void EveryDialog_BuildsAndDraws()
    {
        ShowAndRender(new AboutWindow());
        ShowAndRender(new HelpWindow());
        ShowAndRender(new ExportWavWindow());
        ShowAndRender(new AnalyzeFilesWindow());
        ShowAndRender(new ReportHistoryWindow([SampleRecord(DateTime.UtcNow.AddDays(-1), 90.1, 31.2), SampleRecord(DateTime.UtcNow, 92.4, 32.8)]));
        ShowAndRender(new ReportHistoryWindow([]));
    }

    [AvaloniaFact]
    public void HelpContent_HasEverySectionAndNoWinFormsLeftovers()
    {
        var blocks = HelpContent.Build();
        Assert.Contains(blocks, b => b.Kind == HelpContent.Kind.Heading && b.Text == "VERSIONS & UPDATES");
        Assert.Contains(blocks, b => b.Kind == HelpContent.Kind.Heading && b.Text == "EXPORT RESAMPLED WAV");
        Assert.DoesNotContain(blocks, b => b.Text.Contains("checkbox", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(blocks, b => b.Text.Contains("MagSpriteEd"));
    }

    internal static OptimizationReportRecord SampleRecord(DateTime when, double score, double snr) => new()
    {
        TimestampUtc = when,
        InputPath = @"C:\Music\Skipp - Sonic Dreamers.wav",
        OutputPath = @"C:\Music\Skipp - Sonic Dreamers-adpcm.wav",
        Best = new OptimizationResult
        {
            Candidate = new OptimizationCandidate { LookaheadLevel = 10, NoiseShapingEnabled = true, LowpassEnabled = true, LowpassCutoffHz = 7900, TruePeakCeilingDbtp = -1 },
            SnrDb = snr,
            PsnrDb = snr + 13,
            Score = score,
        },
        Evaluated = [],
        ElapsedSeconds = 95,
    };
}
