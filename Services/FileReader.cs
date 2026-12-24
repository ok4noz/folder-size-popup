using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

namespace FolderSizePopup.Services;

public static class FileReader
{
    private const uint TypeName = 0x400;
    private const uint UseAttributes = 0x10;
    private const uint NormalFile = 0x80;

    public static FolderScanSnapshot Read(string path)
    {
        if (ArchiveReader.Is(path)) return ArchiveReader.Read(path);
        var file = new FileInfo(path);
        var changed = file.LastWriteTime.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture);
        return new FolderScanSnapshot(file.Name, path, file.Length, 1, 0, [], true, false, TimeSpan.Zero) { Note = $"{TypeOf(path)}  •  {changed}" };
    }

    private static string TypeOf(string path)
    {
        var info = new FileInfoResult();
        SHGetFileInfoW(path, NormalFile, ref info, (uint)Marshal.SizeOf<FileInfoResult>(), TypeName | UseAttributes);
        return string.IsNullOrEmpty(info.Type) ? "File" : info.Type;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileInfoResult
    {
        public nint IconHandle;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string Type;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SHGetFileInfoW(string path, uint attributes, ref FileInfoResult info, uint size, uint flags);
}
