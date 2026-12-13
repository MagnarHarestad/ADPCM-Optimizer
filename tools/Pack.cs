// Packs a folder for a release, from any system - the folder becomes the archive's top directory.
//   dotnet run tools/Pack.cs -- <folder> <out.zip | out.tar.gz> [executable name...]
// A .tar.gz keeps Unix permissions, so the Linux package can be made on Windows with its program
// marked executable (a zip, and Windows' own tar, cannot say so); a .zip uses forward slashes,
// which every unzip reads.
using System.Formats.Tar;
using System.IO.Compression;

if (args.Length < 2)
{
    Console.Error.WriteLine("usage: Pack <folder> <out.zip|out.tar.gz> [executable name...]");
    return 2;
}

var folder = new DirectoryInfo(Path.GetFullPath(args[0]));
string output = Path.GetFullPath(args[1]);
if (File.Exists(output))
    File.Delete(output);

if (output.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
{
    ZipFile.CreateFromDirectory(folder.FullName, output, CompressionLevel.SmallestSize, includeBaseDirectory: true);
    Console.WriteLine(output);
    return 0;
}

var executables = new HashSet<string>(args.Skip(2), StringComparer.Ordinal);
const UnixFileMode Executable = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                                UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;
const UnixFileMode Plain = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;

using (var file = File.Create(output))
using (var gzip = new GZipStream(file, CompressionLevel.SmallestSize))
using (var tar = new TarWriter(gzip, TarEntryFormat.Pax, leaveOpen: false))
{
    void Add(DirectoryInfo dir, string name)
    {
        tar.WriteEntry(new PaxTarEntry(TarEntryType.Directory, name + "/") { Mode = Executable, ModificationTime = dir.LastWriteTimeUtc });
        foreach (var sub in dir.GetDirectories().OrderBy(d => d.Name, StringComparer.Ordinal))
            Add(sub, name + "/" + sub.Name);
        foreach (var f in dir.GetFiles().OrderBy(f => f.Name, StringComparer.Ordinal))
        {
            using var data = f.OpenRead();
            tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name + "/" + f.Name)
            {
                Mode = executables.Contains(f.Name) ? Executable : Plain,
                ModificationTime = f.LastWriteTimeUtc,
                DataStream = data,
            });
        }
    }

    Add(folder, folder.Name);
}

Console.WriteLine(output);
return 0;
