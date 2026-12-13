using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AdpcmOptimizer;

/// <summary>
/// Persists each Optimize &amp; Convert run as its own timestamped JSON file, so runs
/// accumulate into a browsable history instead of a single report being overwritten every
/// time. Mirrors <see cref="SettingsStore"/>'s use of the per-user AppData folder.
/// </summary>
public static class ReportHistoryStore
{
    // See AppJson for this project's JSON forward/backward-compatibility policy (including why
    // AllowNamedFloatingPointLiterals is needed here specifically -- some fields, like an
    // "analyzed from existing files" entry's PreparedLufs, are legitimately NaN).
    private static readonly JsonSerializerOptions JsonOptions = AppJson.Default;

    public static string HistoryDirectory
    {
        get
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AdpcmOptimizer", "Reports");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string Save(OptimizationReportRecord record)
    {
        string baseName = string.IsNullOrWhiteSpace(record.InputPath)
            ? "report"
            : Path.GetFileNameWithoutExtension(record.InputPath);
        string safeName = SanitizeFileName(baseName);
        string fileName = $"{record.TimestampUtc:yyyyMMdd_HHmmss}_{safeName}.json";
        string path = Path.Combine(HistoryDirectory, fileName);

        string json = JsonSerializer.Serialize(record, JsonOptions);
        File.WriteAllText(path, json);
        return path;
    }

    public static List<OptimizationReportRecord> LoadHistory(int maxCount = 50)
    {
        var results = new List<OptimizationReportRecord>();
        if (!Directory.Exists(HistoryDirectory))
            return results;

        var files = Directory.GetFiles(HistoryDirectory, "*.json")
            .OrderByDescending(f => f)
            .Take(maxCount);

        foreach (var file in files)
        {
            try
            {
                string json = File.ReadAllText(file);
                var record = JsonSerializer.Deserialize<OptimizationReportRecord>(json, JsonOptions);
                if (record != null)
                {
                    record.SourceFilePath = file;
                    results.Add(record);
                }
            }
            catch
            {
                // Skip unreadable/corrupt history entries rather than failing the whole load.
            }
        }

        return results;
    }

    public static void Delete(OptimizationReportRecord record)
    {
        if (string.IsNullOrEmpty(record.SourceFilePath) || !File.Exists(record.SourceFilePath))
            return;
        File.Delete(record.SourceFilePath);
    }

    private static string SanitizeFileName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name;
    }
}
