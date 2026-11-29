using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows;
using FolderSizePopup.Services;
using WinForms = System.Windows.Forms;

namespace FolderSizePopup;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private WinForms.NotifyIcon? _trayIcon;
    private PopupWindow? _popup;
    private FolderSizeScanner? _scanner;
    private ExplorerTracker? _tracker;
    private CancellationTokenSource? _scanCts;
    private readonly CancellationTokenSource _appCts = new();

    private OpenFolderState? _currentExplorerState;
    private string? _manualFolderPath;
    private System.Drawing.Point? _manualAnchorPx;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        string? initialFolderArg = e.Args.Length > 0 && Directory.Exists(e.Args[0]) ? e.Args[0] : null;

        _singleInstanceMutex = new Mutex(true, "Global\\FolderSizePopup_SingleInstance_Mutex", out bool isNew);
        if (!isNew)
        {
            if (initialFolderArg != null)
            {
                ContextMenuHelper.TrySendPathToRunningInstance(initialFolderArg);
            }
            Shutdown();
            return;
        }

        string exePath = Environment.ProcessPath ?? string.Empty;
        if (!string.IsNullOrEmpty(exePath))
        {
            ContextMenuHelper.Register(exePath);
        }

        _scanner = new FolderSizeScanner();
        _popup = new PopupWindow();
        _popup.RefreshRequested += OnRefreshRequested;
        _popup.DismissRequested += OnDismissRequested;

        _tracker = new ExplorerTracker(
            isPopupHoveredOrPinned: () => _popup.IsHoveredOrPinned,
            getPopupHwnd: () => _popup.Hwnd,
            uiDispatcher: Dispatcher);

        _tracker.FolderChanged += OnFolderChanged;
        _tracker.WindowMoved += OnWindowMoved;
        _tracker.FolderCleared += OnFolderCleared;

        SetupTrayIcon(exePath);
        _tracker.Start();

        ContextMenuHelper.StartPipeListener(path =>
        {
            Dispatcher.BeginInvoke(() => ShowManualFolderAtCursor(path));
        }, _appCts.Token);

        if (initialFolderArg != null)
        {
            ShowManualFolderAtCursor(initialFolderArg);
        }
        else
        {
            _trayIcon?.ShowBalloonTip(
                2800,
                "Folder Size Popup is Running",
                "Open any folder in File Explorer to see its size right next to the window.",
                WinForms.ToolTipIcon.Info);
        }
    }

    private void ShowManualFolderAtCursor(string folderPath)
    {
        _tracker?.HoldFor(TimeSpan.FromSeconds(6));
        ExplorerTracker.GetCursorPos(out var pt);
        _currentExplorerState = null;
        _manualFolderPath = folderPath;
        _manualAnchorPx = new System.Drawing.Point(pt.X + 18, pt.Y + 12);
        StartScan(folderPath, bypassCache: false);
    }

    private void SetupTrayIcon(string exePath)
    {
        var menu = new WinForms.ContextMenuStrip();

        var enabledItem = new WinForms.ToolStripMenuItem("Auto-Show for Open Folder")
        {
            Checked = true,
            CheckOnClick = true
        };
        enabledItem.CheckedChanged += (_, _) =>
        {
            if (_tracker != null)
            {
                _tracker.IsEnabled = enabledItem.Checked;
                if (enabledItem.Checked) _tracker.ResetDismissed();
            }
        };

        var ctxMenuItem = new WinForms.ToolStripMenuItem("Explorer Context Menu (Show Folder Size)")
        {
            Checked = ContextMenuHelper.IsRegistered(),
            CheckOnClick = true
        };
        ctxMenuItem.CheckedChanged += (_, _) =>
        {
            if (ctxMenuItem.Checked && !string.IsNullOrEmpty(exePath))
                ContextMenuHelper.Register(exePath);
            else
                ContextMenuHelper.Unregister();
        };

        var clearCacheItem = new WinForms.ToolStripMenuItem("Clear Cache");
        clearCacheItem.Click += (_, _) => _scanner?.ClearCache();

        var exitItem = new WinForms.ToolStripMenuItem("Exit");
        exitItem.Click += (_, _) => Shutdown();

        menu.Items.Add(enabledItem);
        menu.Items.Add(ctxMenuItem);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(clearCacheItem);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(exitItem);

        _trayIcon = new WinForms.NotifyIcon
        {
            Icon = CreateFolderTrayIcon(),
            Text = "Folder Size Popup (Active)",
            ContextMenuStrip = menu,
            Visible = true
        };
    }

    private void OnFolderChanged(OpenFolderState state)
    {
        _currentExplorerState = state;
        _manualFolderPath = null;
        _manualAnchorPx = null;
        StartScan(state.FolderPath, bypassCache: false);
    }

    private void OnWindowMoved(OpenFolderState state)
    {
        _currentExplorerState = state;
        if (_popup != null && _popup.IsVisible)
        {
            _popup.PositionBesideExplorer(state.ExplorerBoundsPx, state.IsMaximized);
        }
    }

    private void OnFolderCleared()
    {
        CancelCurrentScan();
        _currentExplorerState = null;
        _manualFolderPath = null;
        _popup?.HideSmooth();
    }

    private void OnRefreshRequested()
    {
        string? target = _currentExplorerState?.FolderPath ?? _manualFolderPath;
        if (!string.IsNullOrEmpty(target))
        {
            StartScan(target, bypassCache: true);
        }
    }

    private void OnDismissRequested()
    {
        CancelCurrentScan();
        _tracker?.DismissCurrent();
    }

    private void PositionPopup()
    {
        if (_popup == null) return;
        if (_currentExplorerState != null)
        {
            _popup.PositionBesideExplorer(_currentExplorerState.ExplorerBoundsPx, _currentExplorerState.IsMaximized);
        }
        else if (_manualAnchorPx.HasValue)
        {
            _popup.PositionNear(_manualAnchorPx.Value, null);
        }
    }

    private void StartScan(string folderPath, bool bypassCache)
    {
        CancelCurrentScan();
        if (_popup == null || _scanner == null) return;

        var cts = new CancellationTokenSource();
        _scanCts = cts;

        bool shownOnce = false;
        var progress = new Progress<FolderScanSnapshot>(snap =>
        {
            if (cts.IsCancellationRequested) return;
            _popup.UpdateSnapshot(snap);
            if (!shownOnce)
            {
                shownOnce = true;
                PositionPopup();
                _popup.ShowSmooth();
            }
            else if (snap.IsComplete)
            {
                PositionPopup();
            }
        });

        _ = Task.Run(async () =>
        {
            try
            {
                await _scanner.ScanAsync([folderPath], bypassCache, progress, cts.Token);
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
            }
        });
    }

    private void CancelCurrentScan()
    {
        if (_scanCts != null)
        {
            try { _scanCts.Cancel(); } catch { }
            try { _scanCts.Dispose(); } catch { }
            _scanCts = null;
        }
    }

    private static Icon CreateFolderTrayIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        using var tabBrush = new SolidBrush(Color.FromArgb(245, 196, 81));
        g.FillRectangle(tabBrush, 3, 6, 11, 5);

        using var bodyPath = RoundedRect(new Rectangle(3, 9, 26, 18), 4);
        using var bodyBrush = new LinearGradientBrush(
            new Rectangle(3, 9, 26, 18),
            Color.FromArgb(250, 204, 85),
            Color.FromArgb(217, 152, 26),
            LinearGradientMode.Vertical);
        g.FillPath(bodyBrush, bodyPath);

        using var badgeBrush = new SolidBrush(Color.FromArgb(59, 130, 246));
        g.FillEllipse(badgeBrush, 19, 17, 11, 11);
        using var pen = new Pen(Color.White, 1.8f);
        g.DrawEllipse(pen, 19, 17, 11, 11);

        IntPtr hIcon = bmp.GetHicon();
        return Icon.FromHandle(hIcon);
    }

    private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
    {
        int d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _appCts.Cancel();
        CancelCurrentScan();
        _tracker?.Dispose();
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        _singleInstanceMutex?.Dispose();
        _appCts.Dispose();
        base.OnExit(e);
    }
}
