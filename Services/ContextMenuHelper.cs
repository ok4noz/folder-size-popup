using System.IO;
using System.IO.Pipes;
using Microsoft.Win32;

namespace FolderSizePopup.Services;

public static class ContextMenuHelper
{
    private const string PipeName = "FolderSizePopup_OpenPath_Pipe";
    private const string DirShellKey = @"Software\Classes\Directory\shell\FolderSizePopup";
    private const string DirBgShellKey = @"Software\Classes\Directory\Background\shell\FolderSizePopup";

    public static bool IsRegistered()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(DirShellKey);
            return k != null;
        }
        catch
        {
            return false;
        }
    }

    public static void Register(string exePath)
    {
        try
        {
            using (var k = Registry.CurrentUser.CreateSubKey(DirShellKey))
            {
                k.SetValue("", "Show Folder Size");
                k.SetValue("Icon", $"\"{exePath}\",0");
                using var cmd = k.CreateSubKey("command");
                cmd.SetValue("", $"\"{exePath}\" \"%1\"");
            }

            using (var k = Registry.CurrentUser.CreateSubKey(DirBgShellKey))
            {
                k.SetValue("", "Show This Folder Size");
                k.SetValue("Icon", $"\"{exePath}\",0");
                using var cmd = k.CreateSubKey("command");
                cmd.SetValue("", $"\"{exePath}\" \"%V\"");
            }
        }
        catch
        {
            // Ignore registry errors
        }
    }

    public static void Unregister()
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(DirShellKey, false); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(DirBgShellKey, false); } catch { }
    }

    public static bool TrySendPathToRunningInstance(string folderPath)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(800);
            using var writer = new StreamWriter(client) { AutoFlush = true };
            writer.WriteLine(folderPath);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void StartPipeListener(Action<string> onPathReceived, CancellationToken ct)
    {
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync(ct);
                    using var reader = new StreamReader(server);
                    string? path = await reader.ReadLineAsync(ct);
                    if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
                    {
                        onPathReceived(path);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    await Task.Delay(250, ct);
                }
            }
        }, ct);
    }
}
