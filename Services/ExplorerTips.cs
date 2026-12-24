using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace FolderSizePopup.Services;

public static class ExplorerTips
{
    private const string SettingsKey = @"Software\FolderSizePopup";
    private const string RestoreValue = "RestoreExplorerTips";
    private const uint InfoTipSetting = 0x2000;
    private const uint InfoTipFlag = 0x800;

    public static void Hide()
    {
        if (!AreShown()) return;
        using (var key = Registry.CurrentUser.CreateSubKey(SettingsKey)) key.SetValue(RestoreValue, 1);
        Show(false);
    }

    public static void Restore()
    {
        using var key = Registry.CurrentUser.OpenSubKey(SettingsKey, true);
        if (key?.GetValue(RestoreValue) is null) return;
        Show(true);
        key.DeleteValue(RestoreValue);
    }

    private static bool AreShown()
    {
        var state = new ShellState();
        SHGetSetSettings(ref state, InfoTipSetting, false);
        return (state.Flags & InfoTipFlag) != 0;
    }

    private static void Show(bool show)
    {
        var state = new ShellState { Flags = show ? InfoTipFlag : 0 };
        SHGetSetSettings(ref state, InfoTipSetting, true);
    }

    [StructLayout(LayoutKind.Sequential, Size = 64)]
    private struct ShellState { public uint Flags; }

    [DllImport("shell32.dll")]
    private static extern void SHGetSetSettings(ref ShellState state, uint mask, [MarshalAs(UnmanagedType.Bool)] bool set);
}
