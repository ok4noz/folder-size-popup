using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;

namespace FolderSizePopup.Services;

public static class ArchiveReader
{
    private const FileAttributes OnlineOnly = (FileAttributes)0x00400000 | (FileAttributes)0x00040000 | FileAttributes.Offline;
    private static readonly string[] ZipTypes = [".zip", ".jar", ".nupkg"];

    private static readonly string[] Types = [.. ZipTypes, ".rar", ".7z", ".tar", ".gz", ".tgz", ".bz2", ".xz", ".zst", ".cab", ".iso"];

    public static bool Is(string path) => Types.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase) && File.Exists(path);

    public static FolderScanSnapshot Read(string path)
    {
        var clock = Stopwatch.StartNew();
        var file = new FileInfo(path);
        var result = new FolderScanSnapshot(file.Name, path, file.Length, 0, 0, [], true, false, clock.Elapsed) { Note = "Archive" };
        if (!ZipTypes.Contains(file.Extension, StringComparer.OrdinalIgnoreCase)) return result;
        if ((file.Attributes & OnlineOnly) != 0) return result with { Note = "Archive (online only)" };
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            var entries = zip.Entries.Select(entry => (Parts: entry.FullName.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries), entry.Length, IsFile: entry.Name.Length > 0))
                .Where(entry => entry.IsFile && entry.Parts.Length > 0).ToArray();
            var unpacked = entries.Sum(entry => entry.Length);
            var top = entries.GroupBy(entry => entry.Parts[0]).Select(group => new ChildSizeItem(group.Key, group.Sum(entry => entry.Length), group.Any(entry => entry.Parts.Length > 1)))
                .Where(child => child.Bytes > 0).OrderByDescending(child => child.Bytes).Take(5).ToArray();
            var count = entries.Length.ToString("N0", CultureInfo.InvariantCulture);
            return result with
            {
                TopChildren = top,
                ChildrenTotal = unpacked,
                Note = $"{count} {(entries.Length == 1 ? "file" : "files")}  •  {FolderSizeScanner.FormatBytes(unpacked)} unpacked"
            };
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return result with { Note = "Archive (contents can't be read)" };
        }
    }
}
