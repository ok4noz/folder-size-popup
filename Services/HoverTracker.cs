using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace FolderSizePopup.Services;

public sealed record HoveredFolder(string Path, System.Drawing.Point Cursor);

public sealed class HoverTracker : IDisposable
{
    private const uint RootAncestor = 2;
    private const int LeftButton = 1;
    private const int RightButton = 2;
    private static readonly TimeSpan RestTime = TimeSpan.FromMilliseconds(450);
    private static readonly TimeSpan RecheckTime = TimeSpan.FromMilliseconds(700);

    private readonly CancellationTokenSource _cts = new();
    private readonly Thread _worker;
    private readonly FolderResolver _resolver = new();

    private POINT _lastCursor;
    private DateTime _restingSince = DateTime.UtcNow;
    private DateTime _checkedAt = DateTime.MinValue;
    private bool _checkedHere;
    private string? _shownPath;
    private System.Windows.Rect _shownArea;

    public event Action<HoveredFolder>? Entered;
    public event Action? Left;

    public HoverTracker()
    {
        _worker = new Thread(Run) { IsBackground = true, Name = "FolderHover" };
        _worker.SetApartmentState(ApartmentState.STA);
    }

    public void Start() => _worker.Start();

    public void Dispose()
    {
        _cts.Cancel();
        _worker.Join(400);
        _cts.Dispose();
    }

    private void Run()
    {
        while (!_cts.Token.WaitHandle.WaitOne(80))
        {
            try
            {
                Poll();
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException or TimeoutException or IOException or UnauthorizedAccessException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
            {
                Clear();
            }
        }
    }

    private void Poll()
    {
        if (!GetCursorPos(out var cursor)) return;
        var now = DateTime.UtcNow;
        if (cursor.X != _lastCursor.X || cursor.Y != _lastCursor.Y)
        {
            _lastCursor = cursor;
            _restingSince = now;
            _checkedHere = false;
            if (_shownPath is not null && !_shownArea.Contains(cursor.X, cursor.Y)) Clear();
            return;
        }
        if (GetAsyncKeyState(LeftButton) < 0 || GetAsyncKeyState(RightButton) < 0)
        {
            Clear();
            _restingSince = now;
            return;
        }
        if (now - _restingSince < RestTime) return;
        if (_checkedHere && (_shownPath is null || now - _checkedAt < RecheckTime)) return;
        _checkedHere = true;
        _checkedAt = now;

        var window = GetAncestor(WindowFromPoint(cursor), RootAncestor);
        var found = _resolver.Resolve(window, ClassOf(window), cursor.X, cursor.Y);
        if (found is null)
        {
            Clear();
            return;
        }
        _shownArea = found.Value.Area;
        if (string.Equals(found.Value.Path, _shownPath, StringComparison.OrdinalIgnoreCase)) return;
        _shownPath = found.Value.Path;
        Entered?.Invoke(new HoveredFolder(_shownPath, new System.Drawing.Point(cursor.X, cursor.Y)));
    }

    private void Clear()
    {
        if (_shownPath is null) return;
        _shownPath = null;
        Left?.Invoke();
    }

    private static string ClassOf(nint window)
    {
        var name = new StringBuilder(64);
        GetClassNameW(window, name, name.Capacity);
        return name.ToString();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(POINT point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint window, StringBuilder name, int length);
}
