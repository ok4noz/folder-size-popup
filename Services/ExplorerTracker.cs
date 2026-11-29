using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace FolderSizePopup.Services;

public sealed record OpenFolderState(
    string FolderPath,
    IntPtr ExplorerHwnd,
    System.Drawing.Rectangle ExplorerBoundsPx,
    bool IsMaximized);

public sealed class ExplorerTracker : IDisposable
{
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

    private static readonly Guid SID_STopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
    private static readonly Guid IID_IShellBrowser = new("000214E2-0000-0000-C000-000000000046");

    private readonly Func<bool> _isPopupHoveredOrPinned;
    private readonly Func<IntPtr> _getPopupHwnd;
    private readonly System.Windows.Threading.Dispatcher _uiDispatcher;
    private readonly CancellationTokenSource _cts = new();
    private readonly Thread _workerThread;

    private string _activePath = string.Empty;
    private IntPtr _activeHwnd = IntPtr.Zero;
    private System.Drawing.Rectangle _lastBounds = System.Drawing.Rectangle.Empty;
    private string _dismissedKey = string.Empty;
    private DateTime _manualHoldUntilUtc = DateTime.MinValue;

    public volatile bool IsEnabled = true;

    public event Action<OpenFolderState>? FolderChanged;
    public event Action<OpenFolderState>? WindowMoved;
    public event Action? FolderCleared;

    public ExplorerTracker(
        Func<bool> isPopupHoveredOrPinned,
        Func<IntPtr> getPopupHwnd,
        System.Windows.Threading.Dispatcher uiDispatcher)
    {
        _isPopupHoveredOrPinned = isPopupHoveredOrPinned;
        _getPopupHwnd = getPopupHwnd;
        _uiDispatcher = uiDispatcher;

        _workerThread = new Thread(PollLoop)
        {
            IsBackground = true,
            Name = "ExplorerOpenFolderSTA"
        };
        _workerThread.SetApartmentState(ApartmentState.STA);
    }

    public void Start() => _workerThread.Start();

    public void HoldFor(TimeSpan duration)
    {
        _manualHoldUntilUtc = DateTime.UtcNow + duration;
        _dismissedKey = string.Empty;
    }

    public void DismissCurrent()
    {
        _manualHoldUntilUtc = DateTime.MinValue;
        _dismissedKey = MakeKey(_activeHwnd, _activePath);
        _activePath = string.Empty;
        _activeHwnd = IntPtr.Zero;
        _lastBounds = System.Drawing.Rectangle.Empty;
        RaiseCleared();
    }

    public void ResetDismissed()
    {
        _dismissedKey = string.Empty;
        _activePath = string.Empty;
        _activeHwnd = IntPtr.Zero;
        _lastBounds = System.Drawing.Rectangle.Empty;
    }

    private void PollLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                PollOnce();
            }
            catch
            {
                // Resilient to transient COM / Win32 errors
            }

            try
            {
                Thread.Sleep(100);
            }
            catch (ThreadInterruptedException)
            {
                break;
            }
        }
    }

    private void PollOnce()
    {
        if (!IsEnabled)
        {
            ClearIfActive();
            return;
        }

        bool popupPinnedOrHovered = false;
        IntPtr popupHwnd = IntPtr.Zero;
        try
        {
            _uiDispatcher.Invoke(() =>
            {
                popupPinnedOrHovered = _isPopupHoveredOrPinned();
                popupHwnd = _getPopupHwnd();
            });
        }
        catch
        {
            return;
        }

        IntPtr fgHwnd = GetForegroundWindow();
        if (fgHwnd == IntPtr.Zero)
        {
            if (!popupPinnedOrHovered && DateTime.UtcNow >= _manualHoldUntilUtc)
                ClearIfActive();
            return;
        }

        // If user clicked/hovered the popup itself, keep it visible and still track the last Explorer window if open
        if (fgHwnd == popupHwnd || popupPinnedOrHovered)
        {
            if (_activeHwnd != IntPtr.Zero && IsWindow(_activeHwnd) && !IsIconic(_activeHwnd))
            {
                var movedBounds = GetVisibleWindowBounds(_activeHwnd);
                if (movedBounds != _lastBounds && movedBounds.Width > 0 && movedBounds.Height > 0)
                {
                    _lastBounds = movedBounds;
                    RaiseMoved(new OpenFolderState(_activePath, _activeHwnd, movedBounds, IsZoomed(_activeHwnd)));
                }
            }
            return;
        }

        string fgClass = GetWindowClassName(fgHwnd);
        bool isExplorer = fgClass is "CabinetWClass" or "ExploreWClass";

        if (!isExplorer || IsIconic(fgHwnd))
        {
            if (DateTime.UtcNow < _manualHoldUntilUtc)
                return;

            _dismissedKey = string.Empty;
            ClearIfActive();
            return;
        }

        string? openPath = QueryExplorerCurrentPath(fgHwnd);
        if (string.IsNullOrWhiteSpace(openPath) || !Directory.Exists(openPath))
        {
            // e.g. "This PC", "Home", "Recycle Bin", "Control Panel" (not a real filesystem folder)
            if (DateTime.UtcNow < _manualHoldUntilUtc)
                return;

            ClearIfActive();
            return;
        }

        string key = MakeKey(fgHwnd, openPath);
        if (key == _dismissedKey)
            return;

        var bounds = GetVisibleWindowBounds(fgHwnd);
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return;

        bool isMaximized = IsZoomed(fgHwnd);
        var state = new OpenFolderState(openPath, fgHwnd, bounds, isMaximized);

        if (fgHwnd == _activeHwnd && string.Equals(openPath, _activePath, StringComparison.OrdinalIgnoreCase))
        {
            // Same open folder — just follow window move/resize!
            if (bounds != _lastBounds)
            {
                _lastBounds = bounds;
                RaiseMoved(state);
            }
            return;
        }

        // New open folder or switched Explorer window/tab!
        _activeHwnd = fgHwnd;
        _activePath = openPath;
        _lastBounds = bounds;
        _dismissedKey = string.Empty;
        RaiseChanged(state);
    }

    private static string? QueryExplorerCurrentPath(IntPtr explorerHwnd)
    {
        object? shellObj = null;
        object? windowsObj = null;
        try
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType == null) return null;

            shellObj = Activator.CreateInstance(shellType);
            if (shellObj == null) return null;

            dynamic shell = shellObj;
            windowsObj = shell.Windows();
            dynamic windows = windowsObj;

            // Windows 11 tabbed Explorer: find the active ShellTabWindowClass child
            IntPtr activeTabHwnd = FindWindowEx(explorerHwnd, IntPtr.Zero, "ShellTabWindowClass", null);
            int count = windows.Count;
            string? fallbackPath = null;

            for (int i = 0; i < count; i++)
            {
                dynamic? win = null;
                try
                {
                    win = windows.Item(i);
                    if (win == null) continue;

                    long winHwnd = 0;
                    try { winHwnd = (long)win.HWND; } catch { continue; }
                    if ((IntPtr)winHwnd != explorerHwnd) continue;

                    string? path = ExtractFolderPathFromWindow(win);
                    if (activeTabHwnd != IntPtr.Zero)
                    {
                        if (GetTabHwnd(win) == activeTabHwnd)
                            return path;
                        fallbackPath ??= path;
                    }
                    else
                    {
                        return path;
                    }
                }
                catch { }
                finally
                {
                    ReleaseCom(win);
                }
            }

            return fallbackPath;
        }
        catch
        {
            return null;
        }
        finally
        {
            ReleaseCom(windowsObj);
            ReleaseCom(shellObj);
        }
    }

    private static string? ExtractFolderPathFromWindow(dynamic win)
    {
        dynamic? doc = null;
        dynamic? folder = null;
        dynamic? self = null;
        try
        {
            doc = win.Document;
            if (doc == null) return null;
            folder = doc.Folder;
            if (folder == null) return null;
            self = folder.Self;
            return (string?)self?.Path;
        }
        catch
        {
            return null;
        }
        finally
        {
            ReleaseCom(self);
            ReleaseCom(folder);
            ReleaseCom(doc);
        }
    }

    private static IntPtr GetTabHwnd(object shellWindow)
    {
        try
        {
            if (shellWindow is IServiceProvider sp)
            {
                Guid sid = SID_STopLevelBrowser;
                Guid iid = IID_IShellBrowser;
                if (sp.QueryService(ref sid, ref iid, out object? browserObj) == 0 && browserObj != null)
                {
                    try
                    {
                        if (browserObj is IOleWindow oleWin && oleWin.GetWindow(out IntPtr hwnd) == 0)
                            return hwnd;
                    }
                    finally
                    {
                        ReleaseCom(browserObj);
                    }
                }
            }
        }
        catch { }
        return IntPtr.Zero;
    }

    private static System.Drawing.Rectangle GetVisibleWindowBounds(IntPtr hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT dwmRect, Marshal.SizeOf<RECT>()) == 0)
        {
            return System.Drawing.Rectangle.FromLTRB(dwmRect.Left, dwmRect.Top, dwmRect.Right, dwmRect.Bottom);
        }

        if (GetWindowRect(hwnd, out RECT rect))
        {
            return System.Drawing.Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
        }

        return System.Drawing.Rectangle.Empty;
    }

    private static string MakeKey(IntPtr hwnd, string path) => $"{hwnd.ToInt64()}|{path.ToLowerInvariant()}";

    private void ClearIfActive()
    {
        if (!string.IsNullOrEmpty(_activePath))
        {
            _activePath = string.Empty;
            _activeHwnd = IntPtr.Zero;
            _lastBounds = System.Drawing.Rectangle.Empty;
            RaiseCleared();
        }
    }

    private void RaiseChanged(OpenFolderState state) =>
        _uiDispatcher.BeginInvoke(() => FolderChanged?.Invoke(state));

    private void RaiseMoved(OpenFolderState state) =>
        _uiDispatcher.BeginInvoke(() => WindowMoved?.Invoke(state));

    private void RaiseCleared() =>
        _uiDispatcher.BeginInvoke(() => FolderCleared?.Invoke());

    private static string GetWindowClassName(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        int len = GetClassName(hwnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString() : string.Empty;
    }

    private static void ReleaseCom(object? obj)
    {
        if (obj != null && Marshal.IsComObject(obj))
        {
            try { Marshal.FinalReleaseComObject(obj); } catch { }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _workerThread.Join(400); } catch { }
        _cts.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string lpszClass, string? lpszWindow);

    [DllImport("user32.dll")]
    public static extern bool GetCursorPos(out POINT lpPoint);

    [ComImport]
    [Guid("6D5140C1-7436-11CE-8034-00AA004AE837")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        [PreserveSig]
        int QueryService(ref Guid guidService, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object? ppvObject);
    }

    [ComImport]
    [Guid("00000114-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IOleWindow
    {
        [PreserveSig]
        int GetWindow(out IntPtr phwnd);
        [PreserveSig]
        int ContextSensitiveHelp([MarshalAs(UnmanagedType.Bool)] bool fEnterMode);
    }
}
