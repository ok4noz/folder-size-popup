using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace FolderSizePopup.Services;

public sealed partial class FolderResolver
{
    private const string QuickAccess = "shell:::{679f85cb-0220-4080-b29b-5540cc05aab6}";
    private const string LastPinnedPrefix = "End of Quick Access - ";
    private const int MaxItems = 3000;

    private static readonly Guid TopBrowserService = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
    private static readonly Guid ShellBrowser = new("000214E2-0000-0000-C000-000000000046");

    [GeneratedRegex(@"\(([A-Za-z]:)\)")] private static partial Regex DriveName();
    [GeneratedRegex(@"\s+\((pinned|sabitlendi|sabitlenmiş)\)$", RegexOptions.IgnoreCase)] private static partial Regex PinnedSuffix();

    public (string Path, System.Windows.Rect Area)? Resolve(nint window, string windowClass, int x, int y)
    {
        var isExplorer = windowClass is "CabinetWClass" or "ExploreWClass";
        var isDesktop = windowClass is "Progman" or "WorkerW";
        var isDialog = windowClass == "#32770";
        if (!isExplorer && !isDesktop && !isDialog) return null;

        var item = FindItem(ScreenItem.At(x, y));
        if (item is null) return null;
        var name = item.Name;
        if (string.IsNullOrWhiteSpace(name)) return null;

        var path = item.Type == ItemType.TreeItem ? FromTree(item)
            : isDesktop ? FromDesktop(name)
            : isExplorer ? FromExplorer(window, name)
            : FromDialog(window, name);
        return path is null ? null : (path, item.Area);
    }

    private static ScreenItem? FindItem(ScreenItem? element)
    {
        for (var depth = 0; element is not null && depth < 6; depth++)
        {
            var type = element.Type;
            if (type == ItemType.ListItem || type == ItemType.DataItem || type == ItemType.TreeItem) return element;
            if (type == ItemType.Window || type == ItemType.List || type == ItemType.Tree) return null;
            element = element.Parent;
        }
        return null;
    }

    private static string? FromDesktop(string name) =>
        Child(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), name)
        ?? Child(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), name);

    private static string? FromExplorer(nint window, string name)
    {
        var folder = ActiveFolder(window);
        if (folder is null) return null;
        string location = folder.Self.Path;
        if (NetworkPath.Is(location)) return null;
        return Child(location, name) ?? FromItems(folder, name) ?? FromQuickAccess(name);
    }

    private static string? FromDialog(nint window, string name)
    {
        foreach (var bar in ScreenItem.Find(window, ItemType.ToolBar))
        {
            var text = bar.Name;
            var separator = text.IndexOf(": ", StringComparison.Ordinal);
            if (separator < 0) continue;
            var location = text[(separator + 2)..].Trim();
            if (!Path.IsPathRooted(location)) location = FromQuickAccess(location) ?? "";
            if (Child(location, name) is { } path) return path;
        }
        return FromQuickAccess(name);
    }

    private static string? FromTree(ScreenItem item)
    {
        var names = new List<string>();
        for (var current = item; current is not null && current.Type == ItemType.TreeItem; current = current.Parent)
            names.Insert(0, PinnedSuffix().Replace(current.Name, "").Replace(LastPinnedPrefix, ""));

        var drive = names.FindLastIndex(name => DriveName().IsMatch(name));
        if (drive >= 0)
        {
            var root = DriveName().Match(names[drive]).Groups[1].Value + "\\";
            return Usable(Path.Combine([root, .. names.Skip(drive + 1)]));
        }
        for (var start = 0; start < names.Count; start++)
        {
            if (FromQuickAccess(names[start]) is { } top && Usable(Path.Combine([top, .. names.Skip(start + 1)])) is { } path) return path;
        }
        return null;
    }

    private static string? FromQuickAccess(string name)
    {
        dynamic? shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!);
        dynamic? folder = shell?.Namespace(QuickAccess);
        return folder is null ? null : FromItems(folder, name);
    }

    private static string? FromItems(dynamic folder, string name)
    {
        dynamic items = folder.Items();
        var count = Math.Min((int)items.Count, MaxItems);
        for (var i = 0; i < count; i++)
        {
            dynamic? item = items.Item(i);
            if (item is null || !string.Equals((string)item.Name, name, StringComparison.CurrentCultureIgnoreCase)) continue;
            if (Usable((string)item.Path) is { } path) return path;
        }
        return null;
    }

    private static string? Child(string location, string name)
    {
        if (!Path.IsPathRooted(location) || NetworkPath.Is(location) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        var path = Path.Combine(location, name);
        if (Usable(path) is { } folder) return folder;
        if (File.Exists(path + ".lnk")) return Usable(ShortcutTarget(path + ".lnk")) ?? path + ".lnk";
        if (!Directory.Exists(location)) return null;
        var hidden = Directory.EnumerateFiles(location, name + ".*").Where(file => Path.GetFileNameWithoutExtension(file).Equals(name, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return hidden.Length == 1 ? hidden[0] : null;
    }

    private static string ShortcutTarget(string shortcut)
    {
        dynamic? shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!);
        return (string?)shell?.CreateShortcut(shortcut).TargetPath ?? "";
    }

    private static string? Usable(string path)
    {
        if (!Path.IsPathRooted(path) || NetworkPath.Is(path)) return null;
        if (string.Equals(Path.GetPathRoot(path), path.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return null;
        return Directory.Exists(path) || File.Exists(path) ? path : null;
    }

    private static dynamic? ActiveFolder(nint window)
    {
        dynamic? shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!);
        dynamic? windows = shell?.Windows();
        if (windows is null) return null;
        var activeTab = FindWindowExW(window, 0, "ShellTabWindowClass", null);
        dynamic? fallback = null;
        for (var i = 0; i < (int)windows.Count; i++)
        {
            dynamic? view = windows.Item(i);
            if (view is null || (nint)(long)view.HWND != window) continue;
            if (activeTab == 0 || TabOf(view) == activeTab) return view.Document.Folder;
            fallback ??= view.Document.Folder;
        }
        return fallback;
    }

    private static nint TabOf(object view)
    {
        var service = TopBrowserService;
        var type = ShellBrowser;
        return view is IServiceProvider provider && provider.QueryService(ref service, ref type, out var browser) == 0
            && browser is IOleWindow owner && owner.GetWindow(out var tab) == 0 ? tab : 0;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowExW(nint parent, nint after, string windowClass, string? title);

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA004AE837"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        [PreserveSig] int QueryService(ref Guid service, ref Guid type, [MarshalAs(UnmanagedType.IUnknown)] out object? found);
    }

    [ComImport, Guid("00000114-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IOleWindow
    {
        [PreserveSig] int GetWindow(out nint window);
        [PreserveSig] int ContextSensitiveHelp([MarshalAs(UnmanagedType.Bool)] bool enter);
    }
}
