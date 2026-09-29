using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace AdpcmOptimizer;

/// <summary>
/// Collects the file paths needed to catalog a pre-existing ADPCM file (made outside the app,
/// or before some of its fixes) into Report History: the original source WAV, and either a
/// single ADPCM WAV or two mono ADPCM WAVs (left/right) that together make a stereo pair.
/// </summary>
public sealed class AnalyzeFilesForm : Form
{
    public string OriginalPath { get; private set; } = string.Empty;
    public string AdpcmPath { get; private set; } = string.Empty;
    public string? AdpcmPathRight { get; private set; }
    public int? RawSampleRateHz { get; private set; }

    private readonly TextBox txtOriginal = new DarkTextBox { Width = 420 };
    private readonly TextBox txtAdpcm = new DarkTextBox { Width = 420 };
    private readonly TextBox txtAdpcmRight = new DarkTextBox { Width = 420, Enabled = false };
    private readonly ComboBox cmbRawTemplate = new DarkComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    private readonly TextBox txtRawSampleRate = new DarkTextBox { Width = 90 };
    private readonly Button btnBrowseOriginal = new() { Text = "Browse...", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(100, 0), TextImageRelation = TextImageRelation.ImageBeforeText, Padding = new Padding(6, 1, 6, 1) };
    private readonly Button btnBrowseAdpcm = new() { Text = "Browse...", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(100, 0), TextImageRelation = TextImageRelation.ImageBeforeText, Padding = new Padding(6, 1, 6, 1) };
    private readonly Button btnBrowseAdpcmRight = new() { Text = "Browse...", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(100, 0), TextImageRelation = TextImageRelation.ImageBeforeText, Padding = new Padding(6, 1, 6, 1), Enabled = false };
    private readonly CheckBox chkTwoMono = new DarkCheckBox { Text = "ADPCM is two mono files (Left + Right combine to stereo)", AutoSize = true };
    private readonly Label lblAdpcm = new() { Text = "Existing ADPCM file:", AutoSize = true };
    private readonly Label lblAdpcmRight = new() { Text = "  ...Right (mono):", AutoSize = true, Enabled = false };
    private readonly Label lblRawSampleRate = new() { Text = "Sample rate for raw ADPCM:", AutoSize = true };
    private bool _syncingRawTemplate;
    private readonly Label lblHint = DarkTheme.AsMuted(new Label
    {
        AutoSize = true,
        MaximumSize = new Size(640, 0),
        Text = "Measures LUFS/True Peak on both files directly and estimates SNR/PSNR against the raw " +
               "original (channel/rate-matched). The exact lowpass cutoff and normalization originally " +
               "used aren't recoverable from an ADPCM file, so the result is saved as an \"analyzed\" " +
               "entry, distinguishable from a live conversion. The sample rate field only matters for " +
               "headerless raw ADPCM streams with no WAV container (e.g. from the Kalms adpcm-68k " +
               "encoder) -- leave it blank for standard ADPCM WAV files, which carry their own rate.",
    });
    private readonly Button btnOk = DarkTheme.AsPrimary(new Button { Text = "Analyze", Width = 110, Height = 34 });
    private readonly Button btnCancel = new() { Text = "Cancel", Width = 100, Height = 34 };

    public AnalyzeFilesForm()
    {
        Text = "Analyze Existing Files";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        Padding = new Padding(12);
        MinimumSize = new Size(720, 420);
        Size = MinimumSize;

        var root = new TableLayoutPanel { ColumnCount = 3, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        cmbRawTemplate.Items.Add("Custom");
        foreach (var template in AmigaPeriodTemplates.All)
            cmbRawTemplate.Items.Add(template);
        cmbRawTemplate.SelectedIndex = 0;

        var rawRatePanel = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
        cmbRawTemplate.Margin = new Padding(0, 0, 12, 0);
        var lblHz = new Label { Text = "Hz:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 5, 6, 0) };
        txtRawSampleRate.Margin = new Padding(0, 0, 0, 0);
        rawRatePanel.Controls.Add(cmbRawTemplate);
        rawRatePanel.Controls.Add(lblHz);
        rawRatePanel.Controls.Add(txtRawSampleRate);

        int row = 0;
        AddRow(root, row++, "Original source WAV:", txtOriginal, btnBrowseOriginal);
        AddRow(root, row++, "", chkTwoMono, null);
        AddRow(root, row++, lblAdpcm, txtAdpcm, btnBrowseAdpcm);
        AddRow(root, row++, lblAdpcmRight, txtAdpcmRight, btnBrowseAdpcmRight);
        AddRow(root, row++, lblRawSampleRate, rawRatePanel, null);

        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        lblHint.Margin = new Padding(3, 10, 3, 10);
        root.Controls.Add(lblHint, 0, row);
        root.SetColumnSpan(lblHint, 3);
        row++;

        var buttonPanel = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        buttonPanel.Controls.Add(btnCancel);
        buttonPanel.Controls.Add(btnOk);

        Controls.Add(root);
        Controls.Add(buttonPanel);

        chkTwoMono.CheckedChanged += (_, _) =>
        {
            bool twoMono = chkTwoMono.Checked;
            lblAdpcm.Text = twoMono ? "ADPCM Left (mono):" : "Existing ADPCM file:";
            lblAdpcmRight.Enabled = twoMono;
            txtAdpcmRight.Enabled = twoMono;
            btnBrowseAdpcmRight.Enabled = twoMono;
        };
        cmbRawTemplate.SelectedIndexChanged += (_, _) =>
        {
            if (_syncingRawTemplate)
                return;
            if (cmbRawTemplate.SelectedItem is AmigaPeriodTemplate template)
            {
                _syncingRawTemplate = true;
                try { txtRawSampleRate.Text = AmigaPeriodTemplates.SampleRateForPeriod(template.Period).ToString(); }
                finally { _syncingRawTemplate = false; }
            }
        };
        txtRawSampleRate.TextChanged += (_, _) =>
        {
            if (_syncingRawTemplate)
                return;
            if (cmbRawTemplate.SelectedIndex > 0)
            {
                _syncingRawTemplate = true;
                try { cmbRawTemplate.SelectedIndex = 0; }
                finally { _syncingRawTemplate = false; }
            }
        };
        btnBrowseOriginal.Click += (_, _) => Browse(txtOriginal, "Choose original source WAV", WavFilter);
        btnBrowseAdpcm.Click += (_, _) => Browse(txtAdpcm, "Choose existing ADPCM file", AdpcmFilter);
        btnBrowseAdpcmRight.Click += (_, _) => Browse(txtAdpcmRight, "Choose right-channel ADPCM file", AdpcmFilter);
        btnCancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        btnOk.Click += (_, _) => TryAccept();

        LoadSavedFields();

        int iconSize = LogicalToDeviceUnits(16);
        btnBrowseOriginal.Image = Icons.FolderOpen(iconSize);
        btnBrowseAdpcm.Image = Icons.FolderOpen(iconSize);
        btnBrowseAdpcmRight.Image = Icons.FolderOpen(iconSize);
        btnOk.Image = Icons.Analyze(iconSize, Color.White);
        btnOk.TextImageRelation = TextImageRelation.ImageBeforeText;
        AcceptButton = btnOk;
        CancelButton = btnCancel;

        DarkTheme.Apply(this);
    }

    private void LoadSavedFields()
    {
        var saved = AnalyzeFilesSettingsStore.Load();
        txtOriginal.Text = saved.OriginalPath ?? string.Empty;
        txtAdpcm.Text = saved.AdpcmPath ?? string.Empty;
        txtAdpcmRight.Text = saved.AdpcmPathRight ?? string.Empty;
        chkTwoMono.Checked = saved.TwoMono;

        if (saved.RawSampleRateHz is int sr && sr > 0)
        {
            txtRawSampleRate.Text = sr.ToString();
            var template = AmigaPeriodTemplates.FromSampleRate(sr);
            _syncingRawTemplate = true;
            try { cmbRawTemplate.SelectedIndex = template != null ? Array.IndexOf(AmigaPeriodTemplates.All, template) + 1 : 0; }
            finally { _syncingRawTemplate = false; }
        }
    }

    private const string WavFilter = "WAV files (*.wav;*.wave)|*.wav;*.wave|All files (*.*)|*.*";
    private const string AdpcmFilter = "ADPCM files (*.wav;*.wave;*.adpcm;*.raw)|*.wav;*.wave;*.adpcm;*.raw|All files (*.*)|*.*";

    private static void Browse(TextBox target, string title, string filter)
    {
        using var ofd = new OpenFileDialog
        {
            Title = title,
            Filter = filter
        };
        if (ofd.ShowDialog() == DialogResult.OK)
            target.Text = ofd.FileName;
    }

    private void TryAccept()
    {
        string original = txtOriginal.Text.Trim();
        string adpcm = txtAdpcm.Text.Trim();
        string? adpcmRight = chkTwoMono.Checked ? txtAdpcmRight.Text.Trim() : null;

        if (string.IsNullOrWhiteSpace(original) || !File.Exists(original))
        {
            MessageBox.Show(this, "Choose a valid original source WAV file.", "Analyze Existing Files", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (string.IsNullOrWhiteSpace(adpcm) || !File.Exists(adpcm))
        {
            MessageBox.Show(this, "Choose a valid existing ADPCM WAV file.", "Analyze Existing Files", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (chkTwoMono.Checked && (string.IsNullOrWhiteSpace(adpcmRight) || !File.Exists(adpcmRight)))
        {
            MessageBox.Show(this, "Choose a valid right-channel ADPCM WAV file.", "Analyze Existing Files", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        bool anyRaw = !LooksLikeWavFile(adpcm) || (adpcmRight != null && !LooksLikeWavFile(adpcmRight));
        int? rawSampleRate = null;
        if (anyRaw)
        {
            if (!int.TryParse(txtRawSampleRate.Text.Trim(), out int sr) || sr <= 0)
            {
                MessageBox.Show(this,
                    "At least one selected ADPCM file has no WAV header (a headerless raw ADPCM stream), " +
                    "so a valid sample rate in Hz must be entered to decode it.",
                    "Analyze Existing Files", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            rawSampleRate = sr;
        }

        OriginalPath = original;
        AdpcmPath = adpcm;
        AdpcmPathRight = adpcmRight;
        RawSampleRateHz = rawSampleRate;

        AnalyzeFilesSettingsStore.Save(new AnalyzeFilesSettings
        {
            OriginalPath = original,
            AdpcmPath = adpcm,
            AdpcmPathRight = adpcmRight,
            TwoMono = chkTwoMono.Checked,
            RawSampleRateHz = rawSampleRate,
        });

        DialogResult = DialogResult.OK;
        Close();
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
        catch
        {
            return true; // let the real decode attempt surface the actual I/O error
        }
    }

    private static void AddRow(TableLayoutPanel root, int row, string label, Control value, Control? button)
        => AddRow(root, row, new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 3, 3) }, value, button);

    private static void AddRow(TableLayoutPanel root, int row, Label label, Control value, Control? button)
    {
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        label.Margin = new Padding(3, 8, 3, 3);
        root.Controls.Add(label, 0, row);
        value.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        value.Margin = new Padding(3, 3, 3, 3);
        root.Controls.Add(value, 1, row);
        if (button != null)
        {
            button.Anchor = AnchorStyles.Left;
            button.Margin = new Padding(3, 3, 3, 3);
            root.Controls.Add(button, 2, row);
        }
    }
}
