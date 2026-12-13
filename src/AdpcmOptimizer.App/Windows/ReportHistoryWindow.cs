using System.Globalization;
using AdpcmOptimizer.App.Views;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace AdpcmOptimizer.App.Windows;

/// <summary>
/// Browses saved runs: a list of past conversions and analyses, a Score/SNR-over-time chart, and
/// reloading a past run's settings into the main window (double-click a row, or select it and
/// Load Settings into Form). Closes with the chosen record, or null.
/// </summary>
internal sealed class ReportHistoryWindow : Window
{
    private const string Columns = "150,190,*,74,80,66,84,74";

    private readonly List<OptimizationReportRecord> _history;
    private readonly ListBox list = new();
    private readonly ScoreChartView chart = new() { MinHeight = 170 };
    private readonly ToggleButton chkSameFileOnly = Ui.Switch("Chart: only entries for the selected row's input file", true);
    private readonly Button btnLoad = new() { Content = "Load Settings into Form", MinWidth = 200, IsEnabled = false };
    private readonly Button btnDelete = new() { Content = "Delete", MinWidth = 90, IsEnabled = false };

    public ReportHistoryWindow(IReadOnlyList<OptimizationReportRecord> history)
    {
        _history = history.OrderByDescending(h => h.TimestampUtc).ToList();

        Title = "Report History";
        Width = 1100;
        Height = 760;
        MinWidth = 900;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        list.ItemTemplate = new FuncDataTemplate<OptimizationReportRecord>((record, _) => Row(record), supportsRecycling: false);
        list.ItemsSource = _history;
        list.SelectionMode = SelectionMode.Single;
        list.DoubleTapped += (_, _) => AcceptSelected();
        list.SelectionChanged += (_, _) =>
        {
            btnLoad.IsEnabled = list.SelectedItem is not null;
            btnDelete.IsEnabled = list.SelectedItem is not null;
            UpdateChart();
        };
        list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
                AcceptSelected();
        };

        var table = new DockPanel();
        var header = Header();
        DockPanel.SetDock(header, Dock.Top);
        table.Children.Add(header);
        table.Children.Add(list);

        chkSameFileOnly.IsCheckedChanged += (_, _) => UpdateChart();
        var chartPanel = new DockPanel();
        DockPanel.SetDock(chkSameFileOnly, Dock.Top);
        chkSameFileOnly.HorizontalAlignment = HorizontalAlignment.Left;
        chkSameFileOnly.Margin = new Thickness(0, 0, 0, 6);
        chartPanel.Children.Add(chkSameFileOnly);
        chartPanel.Children.Add(Ui.Well(chart));

        btnLoad.Classes.Add("accent");
        btnLoad.IsDefault = true;
        btnLoad.Click += (_, _) => AcceptSelected();
        btnDelete.Click += async (_, _) => await DeleteSelectedAsync();
        var close = new Button { Content = "Close", MinWidth = 90, IsCancel = true };
        close.Click += (_, _) => Close(null);

        var hint = Ui.Hint("Double-click a row, or select it and click \"Load Settings into Form\", to refill the main window with that run's settings.");
        var bottom = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { btnDelete, btnLoad, close } };
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        bottom.Children.Add(hint);

        var grid = new Grid { RowDefinitions = new RowDefinitions("*,6,300,Auto"), Margin = new Thickness(14, 12, 14, 12) };
        var runs = Ui.Section($"Runs ({_history.Count})", Ui.Well(table));
        grid.Children.Add(runs);
        var splitter = new GridSplitter { ResizeDirection = GridResizeDirection.Rows };
        Grid.SetRow(splitter, 1);
        grid.Children.Add(splitter);
        var chartSection = Ui.Section("Score and SNR over time", chartPanel);
        Grid.SetRow(chartSection, 2);
        grid.Children.Add(chartSection);
        Grid.SetRow(bottom, 3);
        grid.Children.Add(bottom);
        Content = grid;

        if (_history.Count > 0)
            list.SelectedIndex = 0;
        UpdateChart();
    }

    private static Grid Header()
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(Columns), Margin = new Thickness(8, 2, 8, 6) };
        string[] names = ["Date", "Input file", "Best candidate", "SNR (dB)", "PSNR (dB)", "Score", "Candidates", "Elapsed"];
        for (int i = 0; i < names.Length; i++)
        {
            var text = new TextBlock { Text = names[i].ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeight.Bold, Foreground = AppTheme.Subtitle };
            Grid.SetColumn(text, i);
            grid.Children.Add(text);
        }
        return grid;
    }

    private static Control Row(OptimizationReportRecord record)
    {
        string[] cells =
        [
            record.TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            string.IsNullOrWhiteSpace(record.InputPath) ? "(unknown)" : Path.GetFileName(record.InputPath),
            record.Best.Candidate.ToString(),
            record.Best.SnrDb.ToString("F2", CultureInfo.InvariantCulture),
            record.Best.PsnrDb.ToString("F2", CultureInfo.InvariantCulture),
            record.Best.Score.ToString("F2", CultureInfo.InvariantCulture),
            record.Evaluated.Count.ToString(CultureInfo.InvariantCulture),
            FormatDuration(record.ElapsedSeconds),
        ];
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(Columns), Margin = new Thickness(8, 4) };
        for (int i = 0; i < cells.Length; i++)
        {
            var text = new TextBlock
            {
                Text = cells[i],
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 10, 0),
                FontFamily = i is 0 or >= 3 ? AppTheme.MonoFont : AppTheme.UiFont,
            };
            if (i == 5)
                text.Foreground = AppTheme.Title;
            ToolTip.SetTip(text, cells[i]);
            Grid.SetColumn(text, i);
            grid.Children.Add(text);
        }
        return grid;
    }

    private void AcceptSelected()
    {
        if (list.SelectedItem is OptimizationReportRecord record)
            Close(record);
    }

    private async Task DeleteSelectedAsync()
    {
        if (list.SelectedItem is not OptimizationReportRecord record)
            return;

        string name = string.IsNullOrWhiteSpace(record.InputPath) ? "(unknown)" : Path.GetFileName(record.InputPath);
        if (!await MessageWindow.AskAsync(this, "Delete history entry",
                $"Delete this history entry?\n\n{record.TimestampUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}  {name}\n\nThis cannot be undone."))
            return;

        ReportHistoryStore.Delete(record);
        _history.Remove(record);
        list.ItemsSource = null;
        list.ItemsSource = _history;
        UpdateChart();
    }

    private void UpdateChart()
    {
        var selected = list.SelectedItem as OptimizationReportRecord;

        IEnumerable<OptimizationReportRecord> source = _history;
        if (Ui.On(chkSameFileOnly) && selected is not null && !string.IsNullOrWhiteSpace(selected.InputPath))
            source = _history.Where(h => string.Equals(h.InputPath, selected.InputPath, StringComparison.OrdinalIgnoreCase));

        chart.SetData(source
            .OrderBy(h => h.TimestampUtc)
            .Select(h => (h.TimestampUtc, h.Best.Score, h.Best.SnrDb))
            .ToList());
    }

    private static string FormatDuration(double seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        if (ts.TotalHours >= 1)
            return $"{(int)ts.TotalHours}h {ts.Minutes}m";
        if (ts.TotalMinutes >= 1)
            return $"{ts.Minutes}m {ts.Seconds}s";
        return $"{ts.Seconds}s";
    }
}
