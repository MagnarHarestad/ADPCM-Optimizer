using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace AdpcmOptimizer;

/// <summary>
/// Browses saved Optimize &amp; Convert history: a sortable grid of past runs, a small
/// Score/SNR-over-time chart, and the ability to reload a past run's settings back into the
/// main form (double-click a row, or select + "Load Settings into Form").
/// </summary>
public sealed class ReportHistoryForm : Form
{
    public OptimizationReportRecord? SelectedRecord { get; private set; }

    private readonly List<OptimizationReportRecord> _history;

    private readonly DataGridView grid = new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false,
        AllowUserToOrderColumns = true,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        MultiSelect = false,
        RowHeadersVisible = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
    };

    private readonly ScoreChartPanel chart = DarkTheme.AsCanvas(new ScoreChartPanel { Dock = DockStyle.Fill });
    private readonly CheckBox chkSameFileOnly = new DarkCheckBox { Text = "Chart: only entries for the selected row's input file", AutoSize = true, Checked = true, Margin = new Padding(6) };
    private readonly Button btnLoad = DarkTheme.AsPrimary(new Button { Text = "Load Settings into Form", Width = 220, Height = 32, Enabled = false });
    private readonly Button btnDelete = new() { Text = "Delete", Width = 100, Height = 32, Enabled = false };
    private readonly Button btnClose = new() { Text = "Close", Width = 100, Height = 32 };
    private readonly Label lblHint = DarkTheme.AsMuted(new Label
    {
        AutoSize = true,
        Margin = new Padding(6),
        Text = "Double-click a row, or select it and click \"Load Settings into Form\", to refill the main form with that run's settings.",
    });

    public ReportHistoryForm(IReadOnlyList<OptimizationReportRecord> history)
    {
        _history = history.ToList();

        Text = "Report History";
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(980, 700);
        Size = MinimumSize;
        Padding = new Padding(12);

        SetupGridColumns();
        PopulateGrid();

        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterDistance = 300,
            SplitterWidth = 6,
        };
        split.Panel1.Controls.Add(grid);
        split.Panel2.Controls.Add(chart);
        split.Panel2.Controls.Add(chkSameFileOnly);
        chkSameFileOnly.Dock = DockStyle.Top;

        var buttonPanel = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        buttonPanel.Controls.Add(btnClose);
        buttonPanel.Controls.Add(btnLoad);
        buttonPanel.Controls.Add(btnDelete);

        Controls.Add(split);
        Controls.Add(lblHint);
        Controls.Add(buttonPanel);
        lblHint.Dock = DockStyle.Bottom;

        grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0)
            {
                SelectFromRow(e.RowIndex);
                AcceptAndClose();
            }
        };
        grid.SelectionChanged += (_, _) =>
        {
            btnLoad.Enabled = grid.SelectedRows.Count > 0;
            btnDelete.Enabled = grid.SelectedRows.Count > 0;
            UpdateChart();
        };
        chkSameFileOnly.CheckedChanged += (_, _) => UpdateChart();
        btnLoad.Click += (_, _) =>
        {
            if (grid.SelectedRows.Count > 0)
            {
                SelectFromRow(grid.SelectedRows[0].Index);
                AcceptAndClose();
            }
        };
        btnDelete.Click += (_, _) => DeleteSelected();
        btnClose.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        UpdateChart();

        DarkTheme.Apply(this);
    }

    private void SetupGridColumns()
    {
        grid.Columns.Add("Date", "Date");
        grid.Columns.Add("File", "Input file");
        grid.Columns.Add("Best", "Best candidate");
        grid.Columns.Add("Snr", "SNR (dB)");
        grid.Columns.Add("Psnr", "PSNR (dB)");
        grid.Columns.Add("Score", "Score");
        grid.Columns.Add("Count", "Candidates");
        grid.Columns.Add("Elapsed", "Elapsed");

        grid.Columns["Best"]!.FillWeight = 220;
        grid.Columns["File"]!.FillWeight = 140;
    }

    private void PopulateGrid()
    {
        foreach (var record in _history.OrderByDescending(h => h.TimestampUtc))
        {
            int idx = grid.Rows.Add(
                record.TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"),
                string.IsNullOrWhiteSpace(record.InputPath) ? "(unknown)" : Path.GetFileName(record.InputPath),
                record.Best.Candidate.ToString(),
                record.Best.SnrDb.ToString("F2"),
                record.Best.PsnrDb.ToString("F2"),
                record.Best.Score.ToString("F2"),
                record.Evaluated.Count.ToString(),
                FormatDuration(record.ElapsedSeconds));
            grid.Rows[idx].Tag = record;
        }
    }

    private void SelectFromRow(int rowIndex)
    {
        if (grid.Rows[rowIndex].Tag is OptimizationReportRecord record)
            SelectedRecord = record;
    }

    private void DeleteSelected()
    {
        if (grid.SelectedRows.Count == 0)
            return;
        int rowIndex = grid.SelectedRows[0].Index;
        if (grid.Rows[rowIndex].Tag is not OptimizationReportRecord record)
            return;

        string name = string.IsNullOrWhiteSpace(record.InputPath) ? "(unknown)" : Path.GetFileName(record.InputPath);
        var confirm = MessageBox.Show(this,
            $"Delete this history entry?\n\n{record.TimestampUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}  {name}\n\nThis cannot be undone.",
            "Delete history entry", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (confirm != DialogResult.Yes)
            return;

        ReportHistoryStore.Delete(record);
        _history.Remove(record);
        grid.Rows.RemoveAt(rowIndex);
        UpdateChart();
    }

    private void AcceptAndClose()
    {
        DialogResult = DialogResult.OK;
        Close();
    }

    private void UpdateChart()
    {
        OptimizationReportRecord? selected = grid.SelectedRows.Count > 0 ? grid.SelectedRows[0].Tag as OptimizationReportRecord : null;

        IEnumerable<OptimizationReportRecord> source = _history;
        if (chkSameFileOnly.Checked && selected != null && !string.IsNullOrWhiteSpace(selected.InputPath))
            source = _history.Where(h => string.Equals(h.InputPath, selected.InputPath, StringComparison.OrdinalIgnoreCase));

        var points = source
            .OrderBy(h => h.TimestampUtc)
            .Select(h => (h.TimestampUtc, h.Best.Score, h.Best.SnrDb))
            .ToList();

        chart.SetData(points);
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

/// <summary>
/// Minimal self-drawn line chart (no external charting dependency) for Score/SNR-over-time.
/// Each series is scaled to its own min/max since Score and SNR live on very different
/// ranges -- the point is trend comparison, not a shared absolute axis.
/// </summary>
internal sealed class ScoreChartPanel : Panel
{
    private List<(DateTime Time, double Score, double Snr)> _points = new();

    private static readonly Color ScoreColor = Color.FromArgb(0, 160, 220);
    private static readonly Color SnrColor = Color.FromArgb(230, 160, 30);

    public ScoreChartPanel()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw, true);
    }

    public void SetData(List<(DateTime Time, double Score, double Snr)> points)
    {
        _points = points;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        const int marginLeft = 16, marginRight = 16, marginTop = 28, marginBottom = 26;
        var plotRect = new Rectangle(
            ClientRectangle.Left + marginLeft,
            ClientRectangle.Top + marginTop,
            Math.Max(1, ClientRectangle.Width - marginLeft - marginRight),
            Math.Max(1, ClientRectangle.Height - marginTop - marginBottom));

        using var axisPen = new Pen(Color.FromArgb(90, 90, 95));
        g.DrawRectangle(axisPen, plotRect);

        using var font = new Font(Font.FontFamily, 8f);
        using var textBrush = new SolidBrush(Color.Gray);

        using (var b1 = new SolidBrush(ScoreColor))
            g.DrawString("- Score", font, b1, plotRect.Left, plotRect.Top - 18);
        using (var b2 = new SolidBrush(SnrColor))
            g.DrawString("- SNR (dB)", font, b2, plotRect.Left + 60, plotRect.Top - 18);

        if (_points.Count == 0)
        {
            g.DrawString("No history for this selection yet.", Font, textBrush, plotRect.Left + 10, plotRect.Top + 10);
            return;
        }

        DrawSeries(g, plotRect, _points.Select(p => p.Score).ToList(), ScoreColor);
        DrawSeries(g, plotRect, _points.Select(p => p.Snr).ToList(), SnrColor);

        string firstLabel = _points[0].Time.ToLocalTime().ToString("MM-dd HH:mm");
        g.DrawString(firstLabel, font, textBrush, plotRect.Left, plotRect.Bottom + 4);

        if (_points.Count > 1)
        {
            string lastLabel = _points[^1].Time.ToLocalTime().ToString("MM-dd HH:mm");
            var lastSize = g.MeasureString(lastLabel, font);
            g.DrawString(lastLabel, font, textBrush, plotRect.Right - lastSize.Width, plotRect.Bottom + 4);
        }
    }

    private static void DrawSeries(Graphics g, Rectangle plotRect, List<double> values, Color color)
    {
        if (values.Count == 0)
            return;

        double min = values.Min(), max = values.Max();
        if (Math.Abs(max - min) < 1e-9)
        {
            min -= 1;
            max += 1;
        }

        var points = new PointF[values.Count];
        for (int i = 0; i < values.Count; i++)
        {
            float x = values.Count == 1
                ? plotRect.Left + plotRect.Width / 2f
                : plotRect.Left + i * (plotRect.Width / (float)(values.Count - 1));
            float t = (float)((values[i] - min) / (max - min));
            float y = plotRect.Bottom - t * plotRect.Height;
            points[i] = new PointF(x, y);
        }

        if (points.Length > 1)
        {
            using var pen = new Pen(color, 2f);
            g.DrawLines(pen, points);
        }

        using var dotBrush = new SolidBrush(color);
        foreach (var p in points)
            g.FillEllipse(dotBrush, p.X - 3, p.Y - 3, 6, 6);
    }
}
