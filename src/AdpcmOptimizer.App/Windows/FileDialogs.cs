using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace AdpcmOptimizer.App.Windows;

/// <summary>Open and save pickers that answer with a local path, starting in the folder of the
/// path already in the field when there is one.</summary>
internal static class FileDialogs
{
    public static readonly FilePickerFileType Wav = new("WAV files") { Patterns = ["*.wav", "*.wave"] };
    public static readonly FilePickerFileType Adpcm = new("ADPCM files") { Patterns = ["*.wav", "*.wave", "*.adpcm", "*.raw"] };
    public static readonly FilePickerFileType Json = new("JSON files") { Patterns = ["*.json"] };

    public static async Task<string?> OpenAsync(Window owner, string title, string? current, params FilePickerFileType[] types)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [.. types, FilePickerFileTypes.All],
            SuggestedStartLocation = await FolderOf(owner, current),
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public static async Task<string?> SaveAsync(Window owner, string title, string? current, string defaultExtension, FilePickerFileType type, bool overwritePrompt = true)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            DefaultExtension = defaultExtension,
            FileTypeChoices = [type, FilePickerFileTypes.All],
            SuggestedFileName = string.IsNullOrWhiteSpace(current) ? null : Path.GetFileName(current),
            SuggestedStartLocation = await FolderOf(owner, current),
            ShowOverwritePrompt = overwritePrompt,
        });
        return file?.TryGetLocalPath();
    }

    private static async Task<IStorageFolder?> FolderOf(Window owner, string? path)
    {
        try
        {
            string? dir = string.IsNullOrWhiteSpace(path) ? null : Path.GetDirectoryName(Path.GetFullPath(path.Trim()));
            return dir is not null && Directory.Exists(dir) ? await owner.StorageProvider.TryGetFolderFromPathAsync(dir) : null;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
