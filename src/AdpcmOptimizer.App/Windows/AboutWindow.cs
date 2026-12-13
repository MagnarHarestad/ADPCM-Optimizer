using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace AdpcmOptimizer.App.Windows;

/// <summary>About: the logo, name, version and credit, then what the app does and whose work it
/// stands on.</summary>
internal sealed class AboutWindow : Window
{
    private static readonly string[] Features =
    [
        "Sample rate conversion (Kaiser-windowed sinc resampling)",
        "Low-pass filtering",
        "DC offset correction",
        "Optional silence padding before the song starts",
        "Loudness normalization (LUFS) with True Peak ceiling, including an optional LUFS-priority mode",
        "Dithering",
        "Noise shaping",
        "Stereo to mono conversion",
        "Preview, A/B comparison and a live A/B frequency spectrum analyzer",
        "Optimize & Convert candidate search with cancellable jobs and live progress",
        "Multi-core ADPCM encoding (automatic, verified byte-identical to single-threaded output)",
        "Analyze Existing Files: catalog ADPCM files made outside the app (or before its later fixes) into Report History, including headerless raw ADPCM streams and stereo material split into two mono files",
        "Report history (JSON-based) with Score/SNR comparison charts, viewable, reloadable and deletable in-app",
        "Save/Load Settings: export the entire current configuration to a JSON file and reload it later, independent of the app's own remembered settings",
        "Export Resampled WAV: convert any WAV to a new sample rate as 16-bit PCM WAV through the same resampling, lowpass, DC-offset, LUFS/True Peak, silence padding and dither chain, each stage switchable",
        "Windows, macOS and Linux: one Avalonia app on .NET 10, in the look of MagSID-Ultra and the D-50 plug-in - bevelled panels, a blue LCD for the target format, LED switches and a glowing accent",
        "Version check: tells you when a newer release is out, with every release and its notes on the website",
    ];

    public AboutWindow()
    {
        Title = "About ADPCM Optimizer";
        Width = 640;
        Height = 720;
        MinWidth = 520;
        MinHeight = 480;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 16,
            Margin = new Thickness(6, 4, 6, 14),
            Children =
            {
                new Image { Source = AppTheme.AppIconImage(), Width = 64, Height = 64, VerticalAlignment = VerticalAlignment.Top },
                new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock { Text = "ADPCM Optimizer", FontSize = 24, FontWeight = FontWeight.Bold, Foreground = AppTheme.Title, Effect = AppTheme.GlowEffect(10, 0.45) },
                        new TextBlock { Text = $"Version {UpdateCheck.Describe(UpdateCheck.Current)[1..]}", Foreground = AppTheme.Subtitle, Margin = new Thickness(1, 2, 0, 0) },
                        new TextBlock { Text = "(c) 2026 Developed by Magnar Harestad", Foreground = AppTheme.Gold, Margin = new Thickness(1, 6, 0, 0) },
                        new TextBlock { Text = "Free software · GNU General Public License, version 2 or later", Foreground = AppTheme.Subtitle, Margin = new Thickness(1, 2, 0, 0) },
                    },
                },
            },
        };

        var body = new StackPanel { Margin = new Thickness(16, 12, 16, 16), Spacing = 2 };
        void Para(string text, IBrush? brush = null, double top = 10) =>
            body.Children.Add(new SelectableTextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = brush ?? AppTheme.Body, Margin = new Thickness(0, top, 0, 0) });
        void Bullet(string text) =>
            body.Children.Add(new SelectableTextBlock { Text = "•  " + text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 1, 0, 1) });

        Para("ADPCM Optimizer is an application for Windows, macOS and Linux for preparing, optimizing and converting audio for the Amiga IMA ADPCM format.", top: 0);
        Para("The application provides an integrated workflow for high-quality sample preparation, including:");
        foreach (string feature in Features)
            Bullet(feature);
        Para("Audio encoding uses an embedded implementation of the open-source adpcm-xq algorithm by David Bryant (BSD-3-Clause license) - no external encoder executable required. " +
             "Preview and A/B playback go through PortAudio (PortAudioSharp2, MIT license) with NAudio's sample providers (MIT license); the windows are Avalonia (MIT license). " +
             "The generated files are intended to be compatible with Hedgehog's Amiga ADPCM replay routine, itself further developed from earlier routines by Mikael Kalms and BriteLite/Dekadence. " +
             "Output compatibility with Hedgehog's routine was verified directly against its assembly source and real converted files. " +
             "Analyze Existing Files' raw ADPCM decoder was separately verified against Mikael Kalms' adpcm-68k reference source (both the C++ codec and the 68000 assembly decoder), used for cataloging pre-existing files made with that encoder.");
        Para("The included Amiga templates are based on the recommended PAL replay frequencies:");
        Bullet("Period 177 - 20,039 Hz");
        Bullet("Period 161 - 22,030 Hz");
        Bullet("Period 124 - 28,604 Hz (Maximum PAL hardware frequency)");
        Para("ADPCM Optimizer is free software under the GNU General Public License, version 2 or later, and comes " +
             "with no warranty. Its source, the license and the third-party notices are on GitHub: https://github.com/MagnarHarestad/ADPCM-Optimizer");
        Para("Website, releases and release notes: " + UpdateCheck.Website, AppTheme.Title);
        Para("Thanks to Nah-Kolor for driving me mad enough to develop this tool. Without Magic and Hedgehog especially pushing me to dig into the ADPCM format and deep-dive into its technical pros and cons, this tool would not have been made.", AppTheme.Subtitle);

        var ok = new Button { Content = "OK", MinWidth = 100, IsDefault = true, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        ok.Classes.Add("accent");
        ok.Click += (_, _) => Close();

        var root = new DockPanel { Margin = new Thickness(14, 12, 14, 12) };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(ok, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(ok);
        root.Children.Add(Ui.Well(new ScrollViewer { Content = body }));
        Content = root;

        Opened += (_, _) => ok.Focus();
    }
}
