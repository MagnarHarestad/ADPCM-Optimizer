using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace AdpcmOptimizer.App.Windows;

/// <summary>Help/FAQ: <see cref="HelpContent"/> laid out as a document - section headings in the
/// accent, questions bright, answers in body text, bullets indented.</summary>
internal sealed class HelpWindow : Window
{
    public HelpWindow()
    {
        Title = "ADPCM Optimizer - Help / FAQ";
        Width = 820;
        Height = 760;
        MinWidth = 560;
        MinHeight = 400;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var document = new StackPanel { Margin = new Thickness(20, 14, 20, 20), MaxWidth = 900 };
        document.Children.Add(new TextBlock { Text = HelpContent.Title, FontSize = 22, FontWeight = FontWeight.Bold, Foreground = AppTheme.Title });
        document.Children.Add(new SelectableTextBlock { Text = HelpContent.Intro, TextWrapping = TextWrapping.Wrap, Foreground = AppTheme.Subtitle, Margin = new Thickness(0, 6, 0, 4) });

        foreach (var block in HelpContent.Build())
        {
            Control control = block.Kind switch
            {
                HelpContent.Kind.Heading => new StackPanel
                {
                    Margin = new Thickness(0, 22, 0, 4),
                    Children =
                    {
                        Ui.Heading(block.Text),
                        new Border { Height = 1, Margin = new Thickness(0, 4, 0, 0), Background = AppTheme.Glow, Opacity = 0.6, Effect = AppTheme.GlowEffect(6, 0.8) },
                    },
                },
                HelpContent.Kind.Question => new SelectableTextBlock
                {
                    Text = block.Text,
                    TextWrapping = TextWrapping.Wrap,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = AppTheme.Bright,
                    FontSize = 13,
                    Margin = new Thickness(0, 12, 0, 3),
                },
                HelpContent.Kind.Bullet => new SelectableTextBlock
                {
                    Text = "•  " + block.Text,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(16, 1, 0, 1),
                },
                _ => new SelectableTextBlock
                {
                    Text = block.Text,
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = 18,
                    Margin = new Thickness(0, 2, 0, 4),
                },
            };
            document.Children.Add(control);
        }

        var close = new Button { Content = "Close", MinWidth = 100, IsDefault = true, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right };
        close.Classes.Add("accent");
        close.Click += (_, _) => Close();

        var root = new DockPanel { Margin = new Thickness(14, 12, 14, 12) };
        DockPanel.SetDock(close, Dock.Bottom);
        close.Margin = new Thickness(0, 10, 0, 0);
        root.Children.Add(close);
        root.Children.Add(Ui.Well(new ScrollViewer { Content = document }));
        Content = root;

        Opened += (_, _) => close.Focus();
    }
}
