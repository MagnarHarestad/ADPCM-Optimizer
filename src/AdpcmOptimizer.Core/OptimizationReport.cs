using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace AdpcmOptimizer;

/// <summary>
/// Formats optimization results as plain text for display directly in the application's log
/// window, instead of writing a separate HTML report file that has to be opened externally.
/// The persisted, structured form of the same data lives in <see cref="ReportHistoryStore"/>.
/// </summary>
public static class OptimizationReport
{
    public static string BuildRunReport(OptimizationReportRecord record)
    {
        var sb = new StringBuilder();
        sb.AppendLine("==================== Optimization report ====================");
        if (record.IsAnalyzedFromExistingFiles)
            sb.AppendLine("(Analyzed from existing files -- not a live conversion; see note below)");
        sb.AppendLine($"Time:      {record.TimestampUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Input:     {record.InputPath}");
        sb.AppendLine($"Output:    {record.OutputPath}");
        if (!record.IsAnalyzedFromExistingFiles)
            sb.AppendLine($"Elapsed:   {FormatDuration(record.ElapsedSeconds)}");
        sb.AppendLine();
        sb.AppendLine("Loudness / True Peak");
        sb.AppendLine($"  Original file:               {record.SourceLufs:F2} LUFS, {record.SourceTruePeakDbtp:F2} dBTP");
        if (!record.IsAnalyzedFromExistingFiles)
            sb.AppendLine($"  Prepared (ready to encode):  {record.PreparedLufs:F2} LUFS, {record.PreparedTruePeakDbtp:F2} dBTP");
        sb.AppendLine($"  Final ADPCM file (decoded): {record.FinalLufs:F2} LUFS, {record.FinalTruePeakDbtp:F2} dBTP");
        sb.AppendLine();
        sb.AppendLine("Best result");
        sb.AppendLine($"  {record.Best.Candidate}");
        sb.AppendLine($"  SNR:         {record.Best.SnrDb:F2} dB");
        sb.AppendLine($"  PSNR:        {record.Best.PsnrDb:F2} dB");
        sb.AppendLine($"  RMSE(x1000): {record.Best.Rmse * 1000:F3}");
        sb.AppendLine($"  Peak error:  {record.Best.PeakErrorDb:F2} dBFS");
        sb.AppendLine($"  Score:       {record.Best.Score:F2}");
        sb.AppendLine();
        if (record.IsAnalyzedFromExistingFiles)
        {
            sb.AppendLine("Note: this entry catalogs a pre-existing ADPCM file, not a live conversion.");
            sb.AppendLine("Encoder settings (lookahead, noise shaping, lowpass cutoff) aren't recoverable");
            sb.AppendLine("from an ADPCM file and are shown as unknown. SNR/PSNR/Score are approximate --");
            sb.AppendLine("compared against the raw original resampled/channel-matched to the ADPCM file's");
            sb.AppendLine("format, not the fully prepared (lowpass-filtered, normalized) audio a live run");
            sb.AppendLine("would compare against.");
        }
        else
        {
            sb.AppendLine($"All {record.Evaluated.Count} candidates (best first)");
            foreach (var r in record.Evaluated.OrderByDescending(r => r.Score))
                sb.AppendLine($"  {r}");
        }
        sb.AppendLine("===============================================================");
        return sb.ToString();
    }

    public static string BuildHistorySummary(IReadOnlyList<OptimizationReportRecord> history)
    {
        var sb = new StringBuilder();

        if (history.Count == 0)
        {
            sb.AppendLine("No optimization history yet -- run Optimize & Convert at least once.");
            return sb.ToString();
        }

        sb.AppendLine($"==================== Report history ({history.Count}) ====================");
        foreach (var record in history)
        {
            string name = string.IsNullOrWhiteSpace(record.InputPath) ? "(unknown input)" : System.IO.Path.GetFileName(record.InputPath);
            string tag = record.IsAnalyzedFromExistingFiles ? "  [analyzed]" : string.Empty;
            sb.AppendLine($"{record.TimestampUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}  {name}{tag}");
            sb.AppendLine($"  Best: {record.Best.Candidate}");
            sb.AppendLine($"  SNR={record.Best.SnrDb:F2} dB  PSNR={record.Best.PsnrDb:F2} dB  Score={record.Best.Score:F2}  ({record.Evaluated.Count} candidates, {FormatDuration(record.ElapsedSeconds)})");
        }
        sb.AppendLine("===============================================================");
        sb.AppendLine($"(Full JSON reports saved in {ReportHistoryStore.HistoryDirectory})");
        return sb.ToString();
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
