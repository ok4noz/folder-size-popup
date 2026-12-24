# Folder Size Popup

A lightweight Windows 11 utility that shows the size of whatever is under your cursor. Rest the pointer on a file or folder for about half a second and a small card appears next to it; move away and it disappears.

## Features

- **Works where your files are**: File Explorer (list, navigation pane, Windows 11 tabs), the desktop, and Open/Save dialogs.
- **Folders**: total size, file and folder counts, and the five largest items shown as a single colour-coded bar.
- **Archives**: `.zip`, `.jar` and `.nupkg` show file count, unpacked size and the largest entries without extracting anything. Other archive types show their size.
- **Files**: size, type and last modified date.
- **Stays out of the way**: no tray icon, no context menu entries, never takes focus, and clicks pass through the card.
- **No duplicate tooltips**: Explorer's own file tips are turned off while the app runs and restored when you close it.
- **Fast scanning**: parallel traversal with live updates, junction loop protection, cancellation when the pointer leaves, and a 60-second in-memory cache.
- **Local only**: network locations and drive roots are never scanned. Online-only cloud archives are not downloaded.

## Requirements

- Windows 11 (Windows 10 should work without the Acrylic backdrop)
- [.NET 10 SDK / Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)

## Build & Run

```powershell
git clone https://github.com/ok4noz/folder-size-popup.git
cd folder-size-popup
dotnet build -c Release
.\bin\Release\net10.0-windows\FolderSizePopup.exe
```

Start the program again while it is running to close it.

## License

MIT License — see [LICENSE](LICENSE) for details.
