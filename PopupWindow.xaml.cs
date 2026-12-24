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
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_LAYERED = 0x00080000;
    private const uint LWA_ALPHA = 2;
    private const uint NoSizeNoZOrderNoActivate = 0x15;
    private const int CursorGap = 18;

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    private const int DWMWCP_ROUND = 2;
    private const int DWMSBT_TRANSIENTWINDOW = 3; // Windows 11 Acrylic Frosted Glass


    public const double BarWidth = 266;
    public static readonly Rect BarArea = new(0, 0, BarWidth, 10);
    private static readonly string HomeFolder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static readonly SolidColorBrush[] RowColors = [Rgb(0x0A84FF), Rgb(0xFF9F0A), Rgb(0xBF5AF2), Rgb(0x30D158), Rgb(0xFF6482)];

    private static SolidColorBrush Rgb(int value) => new(System.Windows.Media.Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value));

    private IntPtr _hwnd = IntPtr.Zero;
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
        SetWindowLong(_hwnd, GWL_EXSTYLE, exStyle | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT | WS_EX_LAYERED);
        SetLayeredWindowAttributes(_hwnd, 0, 255, LWA_ALPHA);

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

    public void ShowAt(System.Drawing.Point cursor)
    {
        if (!IsVisible)
        {
            CardRoot.BeginAnimation(OpacityProperty, null);
            CardRoot.Opacity = 0;
            new WindowInteropHelper(this).EnsureHandle();
            Place(cursor);
            Show();
            CardRoot.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(120)));
        }
        UpdateLayout();
        Place(cursor);
    }

    public void HideNow() => Hide();

    private void Place(System.Drawing.Point cursor)
    {
        GetWindowRect(_hwnd, out var size);
        int width = size.Right - size.Left, height = size.Bottom - size.Top;
        var area = System.Windows.Forms.Screen.FromPoint(cursor).WorkingArea;
        var x = cursor.X + CursorGap + width <= area.Right ? cursor.X + CursorGap : cursor.X - CursorGap - width;
        var y = cursor.Y - CursorGap - height >= area.Top ? cursor.Y - CursorGap - height : Math.Min(cursor.Y + 2 * CursorGap, area.Bottom - height);
        SetWindowPos(_hwnd, 0, Math.Max(area.Left, x), Math.Max(area.Top, y), 0, 0, NoSizeNoZOrderNoActivate);
    }

    public void UpdateSnapshot(FolderScanSnapshot snap)
    {
        TitleIcon.FileName = snap.DisplayTitle;
        TitleIcon.IsFolder = snap.Note is null;
        TitleText.Text = snap.DisplayTitle;
        SizeText.Text = FolderSizeScanner.FormatBytes(snap.TotalBytes);
        CountsText.Text = snap.Note ?? $"{Count(snap.FileCount, "file")}  •  {Count(snap.FolderCount, "folder")}";
        StatusText.Visibility = snap.IsComplete ? Visibility.Collapsed : Visibility.Visible;
        PathText.Text = snap.PathSubtitle.StartsWith(HomeFolder + "\\", StringComparison.OrdinalIgnoreCase) ? "~" + snap.PathSubtitle[HomeFolder.Length..] : snap.PathSubtitle;

        var total = snap.ChildrenTotal ?? snap.TotalBytes;
        var rows = total <= 0 ? [] : snap.TopChildren.Select((child, index) =>
        {
            var share = Math.Min(1, (double)child.Bytes / total);
            return new ChildRow(child.Name, child.IsDirectory, $"{FolderSizeScanner.FormatBytes(child.Bytes)}  {Math.Round(share * 100)}%", share * BarWidth, RowColors[index % RowColors.Length]);
        }).ToArray();
        ChildrenList.ItemsSource = BarParts.ItemsSource = rows;
        BreakdownPanel.Visibility = rows.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string Count(long count, string unit) => $"{count.ToString("N0", CultureInfo.InvariantCulture)} {unit}{(count == 1 ? "" : "s")}";

    private sealed record ChildRow(string Name, bool IsFolder, string Size, double BarWidth, SolidColorBrush Color);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out RECT area);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr window, uint key, byte alpha, uint flags);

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
