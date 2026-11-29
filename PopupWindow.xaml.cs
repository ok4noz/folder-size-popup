using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using FolderSizePopup.Services;

namespace FolderSizePopup;

public partial class PopupWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TOOLWINDOW = 0x00000080;

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    private const int DWMWCP_ROUND = 2;
    private const int DWMSBT_TRANSIENTWINDOW = 3; // Windows 11 Acrylic Frosted Glass

    private static readonly SolidColorBrush FolderBarBrush = new(System.Windows.Media.Color.FromArgb(0xDC, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush FileBarBrush = new(System.Windows.Media.Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF));

    private static readonly SolidColorBrush ScanningBg = new(System.Windows.Media.Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush ScanningDot = new(System.Windows.Media.Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush ScanningFg = new(System.Windows.Media.Color.FromArgb(0xF0, 0xFF, 0xFF, 0xFF));

    private static readonly SolidColorBrush DoneBg = new(System.Windows.Media.Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush DoneDot = new(System.Windows.Media.Color.FromRgb(0x6E, 0xE7, 0xB7));
    private static readonly SolidColorBrush DoneFg = new(System.Windows.Media.Color.FromArgb(0xF0, 0xFF, 0xFF, 0xFF));

    private static readonly SolidColorBrush PinnedFg = new(System.Windows.Media.Color.FromRgb(0xFC, 0xD3, 0x4D));
    private static readonly SolidColorBrush UnpinnedFg = new(System.Windows.Media.Color.FromArgb(0xD8, 0xFF, 0xFF, 0xFF));

    private IntPtr _hwnd = IntPtr.Zero;
    private string _latestFormattedSize = "0 B";
    private bool _isPinned;

    public bool IsPinned => _isPinned;
    public IntPtr Hwnd => _hwnd;
    public bool IsHoveredOrPinned => _isPinned || IsMouseOver;

    public event Action? RefreshRequested;
    public event Action? DismissRequested;

    public PopupWindow()
    {
        InitializeComponent();
        CardRoot.Opacity = 0;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;

        // Never steal focus from Explorer and hide from Alt+Tab
        int exStyle = GetWindowLong(_hwnd, GWL_EXSTYLE);
        SetWindowLong(_hwnd, GWL_EXSTYLE, exStyle | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);

        EnableFrostyGlassBackdrop(_hwnd);
    }

    private void EnableFrostyGlassBackdrop(IntPtr hwnd)
    {
        try
        {
            if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is HwndTarget target)
            {
                target.BackgroundColor = Colors.Transparent;
            }

            // Extend glass across entire window
            var margins = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            DwmExtendFrameIntoClientArea(hwnd, ref margins);

            // Dark mode frosted tint
            int darkMode = 1;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));

            // Native Windows 11 rounded corners + native drop shadow
            int cornerPref = DWMWCP_ROUND;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

            // Real Windows 11 Acrylic Frosted Glass backdrop
            int backdropType = DWMSBT_TRANSIENTWINDOW;
            DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdropType, sizeof(int));
        }
        catch
        {
            // Fallback cleanly on older Windows builds
        }
    }

    public void PositionBesideExplorer(System.Drawing.Rectangle explorerBoundsPx, bool isMaximized)
    {
        UpdateLayout();

        var centerPt = new System.Drawing.Point(
            explorerBoundsPx.Left + explorerBoundsPx.Width / 2,
            explorerBoundsPx.Top + explorerBoundsPx.Height / 2);
        var screen = System.Windows.Forms.Screen.FromPoint(centerPt);
        var workAreaPx = screen.WorkingArea;

        double dpiScaleX = 1.0;
        double dpiScaleY = 1.0;
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget != null)
        {
            dpiScaleX = source.CompositionTarget.TransformToDevice.M11;
            dpiScaleY = source.CompositionTarget.TransformToDevice.M22;
        }
        else
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            dpiScaleX = dpi.DpiScaleX;
            dpiScaleY = dpi.DpiScaleY;
        }

        double winW = ActualWidth > 0 ? ActualWidth : Width;
        double winH = ActualHeight > 0 ? ActualHeight : 220;

        double workLeft = workAreaPx.Left / dpiScaleX;
        double workTop = workAreaPx.Top / dpiScaleY;
        double workRight = workAreaPx.Right / dpiScaleX;
        double workBottom = workAreaPx.Bottom / dpiScaleY;

        double expLeft = explorerBoundsPx.Left / dpiScaleX;
        double expTop = explorerBoundsPx.Top / dpiScaleY;
        double expRight = explorerBoundsPx.Right / dpiScaleX;

        double x;
        double y;

        if (isMaximized)
        {
            x = workRight - winW - 14;
            y = workBottom - winH - 18;
        }
        else if (expRight + 8 + winW <= workRight)
        {
            x = expRight + 8;
            y = expTop + 42;
        }
        else if (expLeft - 8 - winW >= workLeft)
        {
            x = expLeft - winW - 8;
            y = expTop + 42;
        }
        else
        {
            x = Math.Min(expRight - winW - 14, workRight - winW - 14);
            y = Math.Min(explorerBoundsPx.Bottom / dpiScaleY - winH - 22, workBottom - winH - 14);
        }

        Left = Math.Max(workLeft + 6, Math.Min(x, workRight - winW - 6));
        Top = Math.Max(workTop + 6, Math.Min(y, workBottom - winH - 6));
    }

    public void PositionNear(System.Drawing.Point anchorPx, System.Drawing.Rectangle? itemBoundsPx)
    {
        UpdateLayout();

        var screen = System.Windows.Forms.Screen.FromPoint(anchorPx);
        var workAreaPx = screen.WorkingArea;

        double dpiScaleX = 1.0;
        double dpiScaleY = 1.0;
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget != null)
        {
            dpiScaleX = source.CompositionTarget.TransformToDevice.M11;
            dpiScaleY = source.CompositionTarget.TransformToDevice.M22;
        }
        else
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            dpiScaleX = dpi.DpiScaleX;
            dpiScaleY = dpi.DpiScaleY;
        }

        double winW = ActualWidth > 0 ? ActualWidth : Width;
        double winH = ActualHeight > 0 ? ActualHeight : 220;

        double workLeft = workAreaPx.Left / dpiScaleX;
        double workTop = workAreaPx.Top / dpiScaleY;
        double workRight = workAreaPx.Right / dpiScaleX;
        double workBottom = workAreaPx.Bottom / dpiScaleY;

        double x = anchorPx.X / dpiScaleX;
        double y = anchorPx.Y / dpiScaleY;

        if (x + winW > workRight - 8)
        {
            if (itemBoundsPx.HasValue)
            {
                double itemLeft = itemBoundsPx.Value.Left / dpiScaleX;
                x = itemLeft - winW - 8;
            }
            else
            {
                x = x - winW - 36;
            }
        }

        Left = Math.Max(workLeft + 6, Math.Min(x, workRight - winW - 6));
        Top = Math.Max(workTop + 6, Math.Min(y, workBottom - winH - 6));
    }

    public void ShowSmooth()
    {
        if (!IsVisible)
        {
            CardRoot.Opacity = 0;
            CardSlide.Y = 6;
            Show();
        }

        var fadeAnim = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(150))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        var slideAnim = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(150))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        CardRoot.BeginAnimation(OpacityProperty, fadeAnim);
        CardSlide.BeginAnimation(TranslateTransform.YProperty, slideAnim);
    }

    public void HideSmooth()
    {
        if (!IsVisible) return;
        _isPinned = false;
        PinBtn.Foreground = UnpinnedFg;
        Hide();
        CardRoot.Opacity = 0;
    }

    public void UpdateSnapshot(FolderScanSnapshot snap)
    {
        TitleText.Text = snap.DisplayTitle;
        PathText.Text = snap.PathSubtitle;
        PathText.ToolTip = snap.PathSubtitle;

        _latestFormattedSize = FolderSizeScanner.FormatBytes(snap.TotalBytes);
        SizeText.Text = _latestFormattedSize;

        var en = CultureInfo.InvariantCulture;
        string fileLabel = snap.FileCount == 1 ? "file" : "files";
        string folderLabel = snap.FolderCount == 1 ? "folder" : "folders";
        CountsText.Text = $"{snap.FileCount.ToString("N0", en)} {fileLabel}  •  {snap.FolderCount.ToString("N0", en)} {folderLabel}";

        if (snap.IsComplete)
        {
            StatusBadge.Background = DoneBg;
            StatusDot.Fill = DoneDot;
            StatusText.Foreground = DoneFg;
            StatusText.Text = snap.FromCache
                ? "Cached"
                : snap.Elapsed.TotalSeconds < 1.0
                    ? $"{snap.Elapsed.TotalMilliseconds:0} ms"
                    : $"{snap.Elapsed.TotalSeconds:0.0} s";
        }
        else
        {
            StatusBadge.Background = ScanningBg;
            StatusDot.Fill = ScanningDot;
            StatusText.Foreground = ScanningFg;
            StatusText.Text = "Scanning...";
        }

        if (snap.TopChildren.Count > 0 && snap.TotalBytes > 0)
        {
            const double maxBarWidth = 266.0;
            var viewModels = snap.TopChildren.Select(c =>
            {
                double ratio = snap.TotalBytes > 0 ? (double)c.Bytes / snap.TotalBytes : 0;
                double barWidth = Math.Max(4.0, Math.Min(maxBarWidth, ratio * maxBarWidth));
                int pct = (int)Math.Round(ratio * 100);
                return new ChildRowVm(
                    Icon: c.IsDirectory ? "📁" : "📄",
                    Name: c.Name,
                    SizeDisplay: $"{FolderSizeScanner.FormatBytes(c.Bytes)} ({pct}%)",
                    BarWidth: barWidth,
                    BarBrush: c.IsDirectory ? FolderBarBrush : FileBarBrush);
            }).ToList();

            ChildrenList.ItemsSource = viewModels;
            BreakdownPanel.Visibility = Visibility.Visible;
        }
        else
        {
            ChildrenList.ItemsSource = null;
            BreakdownPanel.Visibility = Visibility.Collapsed;
        }
    }

    private void RefreshBtn_Click(object sender, RoutedEventArgs e)
    {
        RefreshRequested?.Invoke();
    }

    private void PinBtn_Click(object sender, RoutedEventArgs e)
    {
        _isPinned = !_isPinned;
        PinBtn.Foreground = _isPinned ? PinnedFg : UnpinnedFg;
        PinBtn.ToolTip = _isPinned ? "Unpin" : "Pin";
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e)
    {
        _isPinned = false;
        PinBtn.Foreground = UnpinnedFg;
        DismissRequested?.Invoke();
    }

    private async void CopyBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Windows.Clipboard.SetText(_latestFormattedSize);
            CopyBtn.Content = "Copied ✓";
            await Task.Delay(1200);
            CopyBtn.Content = "Copy";
        }
        catch
        {
        }
    }

    private sealed record ChildRowVm(
        string Icon,
        string Name,
        string SizeDisplay,
        double BarWidth,
        System.Windows.Media.Brush BarBrush);

    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hWnd, ref MARGINS pMarInset);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
}
