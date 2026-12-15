using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using ZenGadgets.Native;

namespace ZenGadgets.Gadgets.Screen;

public partial class BlackoutOverlayWindow : Window
{
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_SHOWWINDOW = 0x0040;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    private readonly Rectangle _physicalBounds;
    private readonly bool _requireDoubleClickOrEsc;
    private readonly DispatcherTimer _hintTimer;

    public string DeviceName { get; }
    public event Action<string>? WakeRequested;
    public event Action? WakeAllRequested;

    public BlackoutOverlayWindow(string deviceName, Rectangle physicalBounds, bool requireDoubleClickOrEsc)
    {
        InitializeComponent();
        DeviceName = deviceName;
        _physicalBounds = physicalBounds;
        _requireDoubleClickOrEsc = requireDoubleClickOrEsc;

        TxtHint.Text = requireDoubleClickOrEsc
            ? "Zen Screen — DP安全画面オフ中（Esc またはダブルクリックで復帰）"
            : "Zen Screen — DP安全画面オフ中（キー入力またはクリックで復帰）";

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            Win32Native.HideFromAltTab(hwnd);
            PositionExactPhysical(hwnd);
        };

        Loaded += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            PositionExactPhysical(hwnd);
            Activate();
        };

        // Hide subtle hint after 1.6s so display becomes 100% pure #000000 black (OLED safe!)
        _hintTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1600) };
        _hintTimer.Tick += (_, _) =>
        {
            _hintTimer.Stop();
            TxtHint.Visibility = Visibility.Collapsed;
        };
        _hintTimer.Start();
    }

    private void PositionExactPhysical(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        SetWindowPos(hwnd, HWND_TOPMOST, _physicalBounds.X, _physicalBounds.Y, _physicalBounds.Width, _physicalBounds.Height, SWP_SHOWWINDOW);
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            WakeAllRequested?.Invoke();
        }
        else if (!_requireDoubleClickOrEsc)
        {
            WakeRequested?.Invoke(DeviceName);
        }
    }

    private void Window_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_requireDoubleClickOrEsc)
        {
            WakeRequested?.Invoke(DeviceName);
        }
    }

    private void Window_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        WakeRequested?.Invoke(DeviceName);
    }

    protected override void OnClosed(EventArgs e)
    {
        _hintTimer.Stop();
        base.OnClosed(e);
    }
}
