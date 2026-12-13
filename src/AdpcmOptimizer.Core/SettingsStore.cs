using System;
using System.IO;
using System.Text.Json;

namespace AdpcmOptimizer;

public sealed class AppSettings
{
    public string? InputPath { get; set; }
    public string? OutputPath { get; set; }
    public ProcessingOptions Processing { get; set; } = new();
    public AdpcmOptions Adpcm { get; set; } = new();

    // Whether a newer release is looked for at start. Null until the user has been asked, which is
    // the first start (and the first start after updating from a version without this): off until
    // they say yes, as MagPlaySID does.
    public bool? CheckForUpdates { get; set; }
}

public static class SettingsStore
{
    // See AppJson for this project's JSON forward/backward-compatibility policy -- every
    // persisted store shares the same options for exactly that reason.
    private static readonly JsonSerializerOptions JsonOptions = AppJson.Default;

    public static string SettingsPath
    {
        get
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AdpcmOptimizer");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "settings.json");
        }
    }

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
                return new AppSettings();

            string json = File.ReadAllText(SettingsPath);
            return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            string json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
        }
    }
}

/// <summary>
/// Remembers the last paths/options used in the "Export Resampled WAV" window. Kept separate
/// from the main form's settings so a generic WAV export (e.g. 44100 -> 22050Hz) doesn't
/// overwrite the main window's Amiga/ADPCM configuration, and vice versa.
/// </summary>
public sealed class ExportWavSettings
{
    public string? InputPath { get; set; }
    public string? OutputPath { get; set; }
    public ProcessingOptions? Processing { get; set; }
}

public static class ExportWavSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = AppJson.Default;

    public static string SettingsPath
    {
        get
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AdpcmOptimizer");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "export_wav.json");
        }
    }

    public static ExportWavSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
                return new ExportWavSettings();

            string json = File.ReadAllText(SettingsPath);
            return JsonSerializer.Deserialize<ExportWavSettings>(json, JsonOptions) ?? new ExportWavSettings();
        }
        catch
        {
            return new ExportWavSettings();
        }
    }

    public static void Save(ExportWavSettings settings)
    {
        try
        {
            string json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
        }
    }
}

/// <summary>
/// Remembers the last file paths/options used in the "Analyze Existing Files" dialog, so
/// re-cataloging more files from the same folder doesn't require re-browsing every field.
/// </summary>
public sealed class AnalyzeFilesSettings
{
    public string? OriginalPath { get; set; }
    public string? AdpcmPath { get; set; }
    public string? AdpcmPathRight { get; set; }
    public bool TwoMono { get; set; }
    public int? RawSampleRateHz { get; set; }
}

public static class AnalyzeFilesSettingsStore
{
    // See AppJson for this project's JSON forward/backward-compatibility policy -- every
    // persisted store shares the same options for exactly that reason.
    private static readonly JsonSerializerOptions JsonOptions = AppJson.Default;

    public static string SettingsPath
    {
        get
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AdpcmOptimizer");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "analyze_files.json");
        }
    }

    public static AnalyzeFilesSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
                return new AnalyzeFilesSettings();

            string json = File.ReadAllText(SettingsPath);
            return JsonSerializer.Deserialize<AnalyzeFilesSettings>(json, JsonOptions) ?? new AnalyzeFilesSettings();
        }
        catch
        {
            return new AnalyzeFilesSettings();
        }
    }

    public static void Save(AnalyzeFilesSettings settings)
    {
        try
        {
            string json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
        }
    }
}
