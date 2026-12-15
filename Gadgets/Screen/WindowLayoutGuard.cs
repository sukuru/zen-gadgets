using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ZenGadgets.Gadgets.Screen;

public sealed class SavedWindowEntry
{
    public IntPtr Handle { get; init; }
    public WindowLayoutGuard.WINDOWPLACEMENT Placement { get; init; }
}

public sealed class WindowLayoutGuard : IDisposable
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int DWMWA_CLOAKED = 14;

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct WINDOWPLACEMENT
    {
        public int length;
        public int flags;
        public int showCmd;
        public POINT ptMinPosition;
        public POINT ptMaxPosition;
        public RECT rcNormalPosition;
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLengthW(IntPtr hWnd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT lpwndpl);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPlacement(IntPtr hWnd, [In] ref WINDOWPLACEMENT lpwndpl);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    private List<SavedWindowEntry> _snapshot = new();
    private int _snapshotMonitorCount;
    private int _lastKnownMonitorCount;
    private bool _autoRestoreEnabled;

    public DateTime? LastSavedAt { get; private set; }
    public int SavedWindowCount => _snapshot.Count;
    public int SavedMonitorCount => _snapshotMonitorCount;

    public bool AutoRestoreEnabled
    {
        get => _autoRestoreEnabled;
        set
        {
            _autoRestoreEnabled = value;
            if (value && _snapshot.Count == 0)
                CaptureSnapshot();
            StateChanged?.Invoke();
        }
    }

    public event Action? StateChanged;
    public event Action<string>? StatusMessage;

    public WindowLayoutGuard(bool autoRestoreEnabled)
    {
        _autoRestoreEnabled = autoRestoreEnabled;
        _lastKnownMonitorCount = System.Windows.Forms.Screen.AllScreens.Length;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    public int CaptureSnapshot()
    {
        var list = new List<SavedWindowEntry>();
        IntPtr shell = GetShellWindow();

        EnumWindows((hwnd, _) =>
        {
            if (hwnd == shell || !IsWindowVisible(hwnd)) return true;
            if (GetWindowTextLengthW(hwnd) == 0) return true;

            long exStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            if ((exStyle & WS_EX_TOOLWINDOW) != 0) return true;

            if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                return true;

            var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
            if (GetWindowPlacement(hwnd, ref wp))
            {
                list.Add(new SavedWindowEntry { Handle = hwnd, Placement = wp });
            }
            return true;
        }, IntPtr.Zero);

        _snapshot = list;
        _snapshotMonitorCount = System.Windows.Forms.Screen.AllScreens.Length;
        LastSavedAt = DateTime.Now;
        StateChanged?.Invoke();
        return list.Count;
    }

    public int RestoreSnapshot()
    {
        if (_snapshot.Count == 0) return 0;

        int restored = 0;
        foreach (var entry in _snapshot)
        {
            if (!IsWindow(entry.Handle) || !IsWindowVisible(entry.Handle))
                continue;

            var wp = entry.Placement;
            wp.length = Marshal.SizeOf<WINDOWPLACEMENT>();
            if (SetWindowPlacement(entry.Handle, ref wp))
                restored++;
        }

        StatusMessage?.Invoke($"{restored} 個のウィンドウ配置を復元しました");
        StateChanged?.Invoke();
        return restored;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        int currentCount = System.Windows.Forms.Screen.AllScreens.Length;
        int prevCount = _lastKnownMonitorCount;
        _lastKnownMonitorCount = currentCount;

        if (!_autoRestoreEnabled || _snapshot.Count == 0) return;

        // When DP monitor reconnects and monitor count returns to saved snapshot count, restore windows after DWM settles
        if (currentCount > prevCount && currentCount >= _snapshotMonitorCount)
        {
            _ = Task.Delay(1400).ContinueWith(_ =>
            {
                RestoreSnapshot();
            });
        }
    }

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
    }
}
