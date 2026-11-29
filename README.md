# Folder Size Popup

A lightweight Windows 11 desktop utility that displays a **Frosty Glass** (native DWM Acrylic) popup right next to your open File Explorer window, showing the real-time size, file/folder counts, and top 5 largest items of the currently open folder.

## Features

- **Automatic Open-Folder Tracking**: Opens seamlessly alongside the active File Explorer window (including Windows 11 tabbed Explorer) and follows it as you move, resize, or switch tabs/folders.
- **Native Frosty Glass UI**: Uses Windows 11 DWM Acrylic (`DWMWA_SYSTEMBACKDROP_TYPE`) and native rounded corners with a minimal smoky translucent aesthetic. Never steals keyboard focus (`WS_EX_NOACTIVATE`).
- **Fast Multi-Threaded Scanning**: Parallel directory traversal with live size updates, symlink/junction loop protection, instant cancellation on navigation, and a 60-second in-memory cache.
- **Top 5 Breakdown**: Visual proportional bars for the largest subfolders and files inside the open directory.
- **Quick Controls**: Rescan (`↻`), Pin (`📌`), Close (`✕`), and one-click Copy size.
- **Explorer Context Menu**: Optional right-click **"Show Folder Size"** / **"Show This Folder Size"** entries (registered per-user in `HKCU`, no admin required).
- **System Tray Controls**: Toggle auto-popup, toggle context menu integration, clear cache, or exit from the tray icon.

## Requirements

- Windows 11 (works on Windows 10 as well, with Acrylic backdrop on Windows 11 22H2+)
- [.NET 8 SDK / Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)

## Build & Run

```powershell
git clone https://github.com/ok4noz/folder-size-popup.git
cd folder-size-popup
dotnet build -c Release
.\bin\Release\net8.0-windows\FolderSizePopup.exe
```

Or publish as a standalone executable:

```powershell
dotnet publish -c Release -r win-x64 --self-contained false
```

## License

MIT License — see [LICENSE](LICENSE) for details.
