using System.IO;
using System.Windows;
using FolderSizePopup.Services;

namespace FolderSizePopup;

public partial class App : System.Windows.Application
{
    private const string InstanceName = @"Local\FolderSizePopup_SingleInstance";
    private const string ExitSignalName = @"Local\FolderSizePopup_Exit";

    private readonly FolderSizeScanner _scanner = new();
    private Mutex? _instance;
    private EventWaitHandle? _exitSignal;
    private PopupWindow? _popup;
    private HoverTracker? _tracker;
    private CancellationTokenSource? _scan;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _exitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ExitSignalName);
        _instance = new Mutex(true, InstanceName, out var first);
        if (!first)
        {
            var answer = System.Windows.MessageBox.Show("Folder Size is running in the background.\nHover over a folder to see its size.\n\nDo you want to close it?",
                "Folder Size", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (answer == MessageBoxResult.Yes) _exitSignal.Set();
            Shutdown();
            return;
        }

        ThreadPool.RegisterWaitForSingleObject(_exitSignal, (_, _) => Dispatcher.BeginInvoke(() => Shutdown()), null, Timeout.Infinite, true);
        ContextMenuHelper.Remove();
        ExplorerTips.Hide();
        _popup = new PopupWindow();
        _tracker = new HoverTracker();
        _tracker.Entered += folder => Dispatcher.BeginInvoke(() => ShowFolder(folder));
        _tracker.Left += () => Dispatcher.BeginInvoke(HideFolder);
        _tracker.Start();
    }

    private void ShowFolder(HoveredFolder folder)
    {
        CancelScan();
        var scan = _scan = new CancellationTokenSource();
        var token = scan.Token;
        var progress = new Progress<FolderScanSnapshot>(snapshot =>
        {
            if (token.IsCancellationRequested) return;
            _popup!.UpdateSnapshot(snapshot);
            _popup.ShowAt(folder.Cursor);
        });
        Task.Run(async () =>
        {
            try
            {
                if (File.Exists(folder.Path)) ((IProgress<FolderScanSnapshot>)progress).Report(FileReader.Read(folder.Path));
                else await _scanner.ScanAsync([folder.Path], false, progress, token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or UnauthorizedAccessException)
            {
            }
        });
    }

    private void HideFolder()
    {
        CancelScan();
        _popup?.HideNow();
    }

    private void CancelScan()
    {
        _scan?.Cancel();
        _scan = null;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        CancelScan();
        _tracker?.Dispose();
        if (_tracker is not null) ExplorerTips.Restore();
        _instance?.Dispose();
        base.OnExit(e);
    }
}
