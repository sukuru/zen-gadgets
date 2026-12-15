using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using ZenGadgets.Native;
using ZenGadgets.Services;

namespace ZenGadgets.Gadgets.Screen;

public sealed class MonitorItemInfo
{
    public string DeviceName { get; init; } = "";
    public string FriendlyLabel { get; init; } = "";
    public bool IsPrimary { get; init; }
    public Rectangle Bounds { get; init; }
    public bool IsBlackedOut { get; init; }
    public string OrientationText => Bounds.Height > Bounds.Width ? "縦" : "横";
    public string ResolutionText => $"{Bounds.Width} × {Bounds.Height}（{OrientationText}）";
}

public sealed class ZenScreenService : IDisposable
{
    private const int HWND_BROADCAST = 0xFFFF;
    private const uint WM_SYSCOMMAND = 0x0112;
    private const int SC_MONITORPOWER = 0xF170;

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    private readonly ZenSettingsService _settingsService;
    private readonly Dictionary<string, BlackoutOverlayWindow> _overlays = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (Rectangle Bounds, uint OriginalBrightness)> _dimmedMonitors = new(StringComparer.OrdinalIgnoreCase);
    private bool _holdingDisplaySignal;

    public WindowLayoutGuard LayoutGuard { get; }
    public bool IsAnyBlackedOut => _overlays.Count > 0;
    public IReadOnlyList<string> GetBlackedOutDevices() => _overlays.Keys.ToList();

    public event Action? StateChanged;
    public event Action<string>? StatusChanged;

    public ZenScreenService(ZenSettingsService settingsService)
    {
        _settingsService = settingsService;
        LayoutGuard = new WindowLayoutGuard(settingsService.Current.ScreenAutoRestoreLayout);
        LayoutGuard.StateChanged += () => StateChanged?.Invoke();
        LayoutGuard.StatusMessage += msg => StatusChanged?.Invoke(msg);
    }

    public List<MonitorItemInfo> GetMonitors()
    {
        var screens = System.Windows.Forms.Screen.AllScreens;
        var list = new List<MonitorItemInfo>(screens.Length);
        int idx = 1;
        foreach (var sc in screens.OrderByDescending(s => s.Primary).ThenBy(s => s.Bounds.X))
        {
            string role = sc.Primary ? "メインモニター" : $"サブモニター {idx}";
            list.Add(new MonitorItemInfo
            {
                DeviceName = sc.DeviceName,
                FriendlyLabel = $"{role} ({sc.DeviceName.Replace(@"\\.\", "")})",
                IsPrimary = sc.Primary,
                Bounds = sc.Bounds,
                IsBlackedOut = _overlays.ContainsKey(sc.DeviceName)
            });
            idx++;
        }
        return list;
    }

    public void BlackoutAll()
    {
        var screens = System.Windows.Forms.Screen.AllScreens;
        foreach (var sc in screens)
            BlackoutMonitor(sc.DeviceName, sc.Bounds);
        StatusChanged?.Invoke($"全 {screens.Length} 画面を DP 安全ブラックアウトしました");
    }

    public void ToggleMonitorBlackout(string deviceName)
    {
        if (_overlays.ContainsKey(deviceName))
        {
            WakeMonitor(deviceName);
            return;
        }

        var sc = System.Windows.Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName.Equals(deviceName, StringComparison.OrdinalIgnoreCase));
        if (sc != null)
            BlackoutMonitor(sc.DeviceName, sc.Bounds);
    }

    public void BlackoutMonitor(string deviceName, Rectangle bounds)
    {
        if (_overlays.ContainsKey(deviceName)) return;

        var s = _settingsService.Current;
        var overlay = new BlackoutOverlayWindow(deviceName, bounds, s.ScreenRequireDoubleClick);
        overlay.WakeRequested += WakeMonitor;
        overlay.WakeAllRequested += WakeAll;
        overlay.Closed += (_, _) =>
        {
            if (_overlays.Remove(deviceName))
            {
                RestoreBrightnessFor(deviceName);
                UpdateSignalHold();
                StateChanged?.Invoke();
            }
        };

        _overlays[deviceName] = overlay;
        overlay.Show();

        UpdateSignalHold();

        if (s.ScreenDimBacklightDdc)
        {
            _ = Task.Run(() =>
            {
                uint? orig = MonitorBrightnessHelper.DimMonitorToMinimum(bounds);
                if (orig.HasValue)
                {
                    lock (_dimmedMonitors)
                    {
                        if (_overlays.ContainsKey(deviceName))
                            _dimmedMonitors[deviceName] = (bounds, orig.Value);
                        else
                            MonitorBrightnessHelper.RestoreMonitorBrightness(bounds, orig.Value);
                    }
                }
            });
        }

        StateChanged?.Invoke();
    }

    public void WakeMonitor(string deviceName)
    {
        if (_overlays.TryGetValue(deviceName, out var win))
        {
            _overlays.Remove(deviceName);
            try { win.Close(); } catch { }
            RestoreBrightnessFor(deviceName);
            UpdateSignalHold();
            StateChanged?.Invoke();
            StatusChanged?.Invoke("画面を復帰しました");
        }
    }

    public void WakeAll()
    {
        var keys = _overlays.Keys.ToList();
        foreach (string k in keys)
            WakeMonitor(k);
    }

    public void TriggerOsMonitorPowerOff()
    {
        int saved = LayoutGuard.CaptureSnapshot();
        StatusChanged?.Invoke($"{saved} 個のウィンドウ配置を記憶して OS 省電力オフを送信します...");
        _ = Task.Delay(500).ContinueWith(_ =>
        {
            SendMessage(new IntPtr(HWND_BROADCAST), WM_SYSCOMMAND, new IntPtr(SC_MONITORPOWER), new IntPtr(2));
        });
    }

    private void RestoreBrightnessFor(string deviceName)
    {
        (Rectangle Bounds, uint OriginalBrightness) saved;
        bool has;
        lock (_dimmedMonitors)
        {
            has = _dimmedMonitors.Remove(deviceName, out saved);
        }
        if (has)
        {
            _ = Task.Run(() => MonitorBrightnessHelper.RestoreMonitorBrightness(saved.Bounds, saved.OriginalBrightness));
        }
    }

    private void UpdateSignalHold()
    {
        bool shouldHold = _overlays.Count > 0 && _settingsService.Current.ScreenKeepDpSignal;
        if (shouldHold && !_holdingDisplaySignal)
        {
            Win32Native.SetThreadExecutionState(Win32Native.ES_CONTINUOUS | Win32Native.ES_SYSTEM_REQUIRED | Win32Native.ES_DISPLAY_REQUIRED);
            _holdingDisplaySignal = true;
        }
        else if (!shouldHold && _holdingDisplaySignal)
        {
            Win32Native.SetThreadExecutionState(Win32Native.ES_CONTINUOUS);
            _holdingDisplaySignal = false;
        }
    }

    public void Dispose()
    {
        // Restore any dimmed monitor brightness synchronously before exit!
        List<(Rectangle Bounds, uint Orig)> toRestore;
        lock (_dimmedMonitors)
        {
            toRestore = _dimmedMonitors.Values.ToList();
            _dimmedMonitors.Clear();
        }
        foreach (var item in toRestore)
            MonitorBrightnessHelper.RestoreMonitorBrightness(item.Bounds, item.Orig);

        foreach (var win in _overlays.Values.ToList())
        {
            try { win.Close(); } catch { }
        }
        _overlays.Clear();

        if (_holdingDisplaySignal)
        {
            Win32Native.SetThreadExecutionState(Win32Native.ES_CONTINUOUS);
            _holdingDisplaySignal = false;
        }

        LayoutGuard.Dispose();
    }
}
