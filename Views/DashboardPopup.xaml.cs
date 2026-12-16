using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using ZenGadgets.Models;
using ZenGadgets.Native;
using ZenGadgets.Services;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;

namespace ZenGadgets.Views;

public partial class DashboardPopup : Window
{
    private readonly ZenSettings _settings;
    private bool _sortProcByMemory;
    private bool _suppressSlider;
    private DateTime _lastDeactivatedUtc = DateTime.MinValue;
    private SystemSnapshot? _lastSnapshot;

    public event Action? OpenHubRequested;
    public event Action? OpenFileTidyRequested;
    public event Action<bool>? ToggleWidgetRequested;
    public event Action<bool>? PinChanged;
    public event Action<int>? UpdateIntervalChanged;
    public event Action<TrayIconMode>? TrayIconModeChanged;
    public event Action<WidgetLayoutMode>? WidgetLayoutChanged;
    public event Action<double>? WidgetOpacityChanged;
    public event Action<bool>? AutoStartChanged;
    public event Action? ExitRequested;
    public event Action<bool>? VisibilityStateChanged;

    private static readonly SolidColorBrush BrushActiveBg = Freeze(Color.FromRgb(29, 78, 120));
    private static readonly SolidColorBrush BrushActiveBorder = Freeze(Color.FromRgb(56, 189, 248));
    private static readonly SolidColorBrush BrushInactiveBg = Freeze(Color.FromRgb(30, 41, 59));
    private static readonly SolidColorBrush BrushInactiveBorder = Freeze(Color.FromRgb(51, 65, 85));
    private static readonly SolidColorBrush BrushTextActive = Freeze(Color.FromRgb(248, 250, 252));
    private static readonly SolidColorBrush BrushTextInactive = Freeze(Color.FromRgb(148, 163, 184));
    private static readonly SolidColorBrush BrushGreen = Freeze(Color.FromRgb(52, 211, 153));
    private static readonly SolidColorBrush BrushAmber = Freeze(Color.FromRgb(251, 191, 36));
    private static readonly SolidColorBrush BrushRed = Freeze(Color.FromRgb(248, 113, 113));
    private static readonly SolidColorBrush BrushCpu = Freeze(Color.FromRgb(56, 189, 248));
    private static readonly SolidColorBrush BrushMem = Freeze(Color.FromRgb(167, 139, 250));
    private static readonly SolidColorBrush HealthHighBg = Freeze(Color.FromArgb(40, 248, 113, 113));
    private static readonly SolidColorBrush HealthHighBorder = Freeze(Color.FromArgb(120, 248, 113, 113));
    private static readonly SolidColorBrush HealthWarnBg = Freeze(Color.FromArgb(40, 251, 191, 36));
    private static readonly SolidColorBrush HealthWarnBorder = Freeze(Color.FromArgb(120, 251, 191, 36));
    private static readonly SolidColorBrush HealthOkBg = Freeze(Color.FromArgb(36, 52, 211, 153));
    private static readonly SolidColorBrush HealthOkBorder = Freeze(Color.FromArgb(110, 52, 211, 153));

    private sealed class DriveRowVm
    {
        public string HeaderText { get; init; } = "";
        public string PercentText { get; init; } = "";
        public string DetailText { get; init; } = "";
        public double BarWidth { get; init; }
        public Brush BarBrush { get; init; } = BrushGreen;
    }

    private sealed class ProcessRowVm
    {
        public string Name { get; init; } = "";
        public string CpuText { get; init; } = "";
        public string MemText { get; init; } = "";
        public double BarWidth { get; init; }
        public Brush BarBrush { get; init; } = BrushCpu;
    }

    public DashboardPopup(ZenSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            Win32Native.HideFromAltTab(hwnd);
        };
        SyncSettingsUi(settings);
        UpdateProcSortButtons();
    }

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public void ToggleFlyout()
    {
        if (IsVisible) { HidePopup(); return; }
        if ((DateTime.UtcNow - _lastDeactivatedUtc).TotalMilliseconds < 250) return;
        ShowAnchoredNearTray();
    }

    public void ShowAnchoredNearTray()
    {
        if (!IsVisible)
        {
            Show();
            VisibilityStateChanged?.Invoke(true);
        }
        UpdateLayout();
        PositionNearTaskbar();
        Activate();
    }

    public void HidePopup()
    {
        if (IsVisible)
        {
            Hide();
            VisibilityStateChanged?.Invoke(false);
        }
    }

    private void PositionNearTaskbar()
    {
        var wa = SystemParameters.WorkArea;
        double w = ActualWidth > 0 ? ActualWidth : Width;
        double h = ActualHeight > 0 ? ActualHeight : 620;
        Left = Math.Max(wa.Left + 8, wa.Right - w - 8);
        Top = Math.Max(wa.Top + 8, wa.Bottom - h - 8);
    }

    public void SyncSettingsUi(ZenSettings s)
    {
        BtnOpenTidyQuick.Visibility = s.IsGadgetEnabled("tidy") ? Visibility.Visible : Visibility.Collapsed;
        SetToggleStyle(BtnWidgetToggle, s.ShowMiniWidget);
        BtnPin.Foreground = s.PopupPinned ? BrushCpu : BrushTextInactive;
        BtnPin.ToolTip = s.PopupPinned ? "ピン留め中（クリックで解除）" : "ピン留め（外をクリックしても閉じない）";

        SetToggleStyle(BtnInt500, s.UpdateIntervalMs == 500);
        SetToggleStyle(BtnInt1000, s.UpdateIntervalMs == 1000);
        SetToggleStyle(BtnInt2000, s.UpdateIntervalMs == 2000);
        SetToggleStyle(BtnInt3000, s.UpdateIntervalMs == 3000);

        SetToggleStyle(BtnIconBar, s.TrayIconMode == TrayIconMode.TriBar);
        SetToggleStyle(BtnIconCpu, s.TrayIconMode == TrayIconMode.CpuBadge);
        SetToggleStyle(BtnIconRing, s.TrayIconMode == TrayIconMode.LoadRing);

        SetToggleStyle(BtnLayoutCard, s.WidgetLayout == WidgetLayoutMode.Card);
        SetToggleStyle(BtnLayoutSlim, s.WidgetLayout == WidgetLayoutMode.SlimBar);

        _suppressSlider = true;
        SldOpacity.Value = Math.Clamp(s.WidgetOpacity, 0.40, 1.0);
        _suppressSlider = false;
        ChkAutoStart.IsChecked = s.AutoStart;
    }

    private static void SetToggleStyle(System.Windows.Controls.Button btn, bool active)
    {
        btn.Background = active ? BrushActiveBg : BrushInactiveBg;
        btn.BorderBrush = active ? BrushActiveBorder : BrushInactiveBorder;
        btn.Foreground = active ? BrushTextActive : BrushTextInactive;
    }

    private void UpdateProcSortButtons()
    {
        SetToggleStyle(BtnProcCpu, !_sortProcByMemory);
        SetToggleStyle(BtnProcMem, _sortProcByMemory);
    }

    public void UpdateSnapshot(SystemSnapshot snap)
    {
        _lastSnapshot = snap;

        TxtHealth.Text = snap.HealthLabel;
        if (snap.HealthLabel == "高負荷")
        {
            TxtHealth.Foreground = BrushRed;
            HealthBadge.Background = HealthHighBg;
            HealthBadge.BorderBrush = HealthHighBorder;
            PulseDot.Fill = BrushRed;
        }
        else if (snap.HealthLabel == "やや高負荷")
        {
            TxtHealth.Foreground = BrushAmber;
            HealthBadge.Background = HealthWarnBg;
            HealthBadge.BorderBrush = HealthWarnBorder;
            PulseDot.Fill = BrushAmber;
        }
        else
        {
            TxtHealth.Foreground = BrushGreen;
            HealthBadge.Background = HealthOkBg;
            HealthBadge.BorderBrush = HealthOkBorder;
            PulseDot.Fill = BrushCpu;
        }

        if (snap.HasBattery)
        {
            BatteryBadge.Visibility = Visibility.Visible;
            TxtBattery.Text = snap.IsCharging ? $"充電 {snap.BatteryPercent}%" : $"残 {snap.BatteryPercent}%";
        }
        else
        {
            BatteryBadge.Visibility = Visibility.Collapsed;
        }

        TxtSubHeader.Text = $"稼働 {FormatHelper.FormatUptime(snap.Uptime)} · プロセス {snap.ProcessCount}";

        // CPU
        TxtCpuName.Text = snap.CpuName;
        GaugeCpu.Value = snap.CpuPercent;
        TxtCpuClock.Text = snap.CpuClockGhz > 0 ? $"{snap.CpuClockGhz:0.00} GHz" : "— GHz";
        TxtCpuCores.Text = $"{snap.LogicalCores} スレッド";
        ChartCpu.Values = snap.CpuHistory;

        if (snap.CpuTempC.HasValue)
        {
            TxtCpuTemp.Text = $"{snap.CpuTempC:0}°C";
            TxtCpuTemp.Foreground = TempBrush(snap.CpuTempC.Value);
            CpuTempPill.ToolTip = $"CPU温度 ({snap.CpuTempSource})";
        }
        else
        {
            TxtCpuTemp.Text = "—";
            TxtCpuTemp.Foreground = BrushTextInactive;
        }

        // Memory
        GaugeMem.Value = snap.MemoryPercent;
        TxtMemTotal.Text = $"{snap.MemoryTotalGb:0.0} GB 実装";
        TxtMemAvail.Text = $"空き {snap.MemoryAvailableGb:0.1} GB";
        TxtMemUsed.Text = $"{snap.MemoryUsedGb:0.1} / {snap.MemoryTotalGb:0.0} GB";
        TxtMemCommit.Text = $"コミット {snap.CommitUsedGb:0.1} / {snap.CommitLimitGb:0.0} GB";
        ChartMem.Values = snap.MemoryHistory;

        // GPU (NVML + AMD/Intel PDH fallback)
        if (snap.GpuAvailable)
        {
            TxtGpuName.Text = snap.GpuName;
            GaugeGpu.Value = snap.GpuPercent;
            TxtGpuVram.Text = snap.GpuVramTotalGb > 0
                ? $"VRAM {snap.GpuVramUsedGb:0.1} / {snap.GpuVramTotalGb:0.0} GB"
                : $"VRAM {snap.GpuVramUsedGb:0.1} GB 使用";

            if (snap.GpuPowerWatts.HasValue || snap.GpuFanPercent.HasValue)
            {
                string p = snap.GpuPowerWatts.HasValue ? $"{snap.GpuPowerWatts:0}W" : "—";
                string f = snap.GpuFanPercent.HasValue ? $" · Fan {snap.GpuFanPercent}%" : "";
                TxtGpuPower.Text = $"{p}{f}";
            }
            else
            {
                TxtGpuPower.Text = string.IsNullOrEmpty(snap.GpuSource) ? "—" : $"{snap.GpuSource} 計測";
            }

            if (snap.GpuTempC.HasValue)
            {
                TxtGpuTemp.Text = $"{snap.GpuTempC:0}°C";
                TxtGpuTemp.Foreground = TempBrush(snap.GpuTempC.Value);
            }
            else
            {
                TxtGpuTemp.Text = "—";
                TxtGpuTemp.Foreground = BrushTextInactive;
            }
            ChartGpu.Values = snap.GpuHistory;
        }
        else
        {
            TxtGpuName.Text = "GPU未検出";
            GaugeGpu.Value = 0;
            TxtGpuTemp.Text = "—";
            TxtGpuVram.Text = "VRAM —";
            TxtGpuPower.Text = "—";
            ChartGpu.Values = null;
        }

        // Network
        TxtNetAdapter.Text = snap.NetworkAdapterName;
        TxtNetDown.Text = FormatHelper.FormatSpeed(snap.NetDownBytesPerSec);
        TxtNetUp.Text = FormatHelper.FormatSpeed(snap.NetUpBytesPerSec);
        TxtNetSessionDown.Text = $"累計 {FormatHelper.FormatBytes(snap.NetSessionDownBytes)}";
        TxtNetSessionUp.Text = $"累計 {FormatHelper.FormatBytes(snap.NetSessionUpBytes)}";
        ChartNet.Values = snap.NetDownHistoryKb;
        ChartNet.SecondaryValues = snap.NetUpHistoryKb;

        // Disk
        TxtDiskActive.Text = $"稼働 {snap.DiskActivePercent:0}%";
        TxtDiskRead.Text = FormatHelper.FormatSpeed(snap.DiskReadBytesPerSec);
        TxtDiskWrite.Text = FormatHelper.FormatSpeed(snap.DiskWriteBytesPerSec);
        ChartDisk.Values = snap.DiskHistory;

        var driveRows = new List<DriveRowVm>(snap.Drives.Count);
        foreach (var d in snap.Drives)
        {
            double pct = d.UsagePercent;
            driveRows.Add(new DriveRowVm
            {
                HeaderText = $"{d.Name} ({d.Label})",
                PercentText = $"{pct:0}%",
                DetailText = $"空き {d.FreeGb:0.0} GB / 全 {d.TotalGb:0.0} GB",
                BarWidth = Math.Clamp(pct / 100.0, 0, 1) * 184.0,
                BarBrush = pct >= 92 ? BrushRed : (pct >= 80 ? BrushAmber : BrushGreen)
            });
        }
        DriveList.ItemsSource = driveRows;

        RenderProcesses(snap);
    }

    private void RenderProcesses(SystemSnapshot snap)
    {
        var list = _sortProcByMemory ? snap.TopMemoryProcesses : snap.TopCpuProcesses;
        double maxMem = Math.Max(256.0, list.Count > 0 ? list.Max(p => p.MemoryMb) : 256.0);

        var rows = new List<ProcessRowVm>(list.Count);
        foreach (var p in list)
        {
            double ratio = _sortProcByMemory ? Math.Clamp(p.MemoryMb / maxMem, 0, 1) : Math.Clamp(p.CpuPercent / 100.0, 0, 1);
            rows.Add(new ProcessRowVm
            {
                Name = p.Name,
                CpuText = $"{p.CpuPercent:0.0}%",
                MemText = p.MemoryMb >= 1024 ? $"{p.MemoryMb / 1024.0:0.00} GB" : $"{p.MemoryMb:0} MB",
                BarWidth = Math.Max(3, ratio * 145.0),
                BarBrush = _sortProcByMemory ? BrushMem : (p.CpuPercent >= 50 ? BrushAmber : BrushCpu)
            });
        }
        ProcessList.ItemsSource = rows;
    }

    private static Brush TempBrush(double c) => c >= 82 ? BrushRed : (c >= 70 ? BrushAmber : BrushGreen);

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (!_settings.PopupPinned && IsVisible)
        {
            _lastDeactivatedUtc = DateTime.UtcNow;
            HidePopup();
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && _settings.PopupPinned) { try { DragMove(); } catch { } }
    }

    private void BtnOpenFileTidy_Click(object sender, RoutedEventArgs e) { HidePopup(); OpenFileTidyRequested?.Invoke(); }
    private void BtnOpenHub_Click(object sender, RoutedEventArgs e) { HidePopup(); OpenHubRequested?.Invoke(); }
    private void BtnWidgetToggle_Click(object sender, RoutedEventArgs e) => ToggleWidgetRequested?.Invoke(!_settings.ShowMiniWidget);
    private void BtnPin_Click(object sender, RoutedEventArgs e) => PinChanged?.Invoke(!_settings.PopupPinned);
    private void BtnClose_Click(object sender, RoutedEventArgs e) => HidePopup();

    private void BtnSettings_Click(object sender, RoutedEventArgs e)
    {
        bool open = SettingsDrawer.Visibility != Visibility.Visible;
        SettingsDrawer.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        BtnSettings.Foreground = open ? BrushCpu : BrushTextInactive;
        UpdateLayout();
        if (!_settings.PopupPinned) PositionNearTaskbar();
    }

    private void BtnInterval_Click(object sender, RoutedEventArgs e) { if (sender is System.Windows.Controls.Button b && int.TryParse(b.Tag?.ToString(), out int ms)) UpdateIntervalChanged?.Invoke(ms); }
    private void BtnIconMode_Click(object sender, RoutedEventArgs e) { if (sender is System.Windows.Controls.Button b && int.TryParse(b.Tag?.ToString(), out int m)) TrayIconModeChanged?.Invoke((TrayIconMode)m); }
    private void BtnWidgetLayout_Click(object sender, RoutedEventArgs e) { if (sender is System.Windows.Controls.Button b && int.TryParse(b.Tag?.ToString(), out int l)) WidgetLayoutChanged?.Invoke((WidgetLayoutMode)l); }
    private void SldOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) { if (!_suppressSlider) WidgetOpacityChanged?.Invoke(Math.Round(e.NewValue, 2)); }
    private void ChkAutoStart_Click(object sender, RoutedEventArgs e) => AutoStartChanged?.Invoke(ChkAutoStart.IsChecked == true);
    private void BtnProcSort_Click(object sender, RoutedEventArgs e) { _sortProcByMemory = ReferenceEquals(sender, BtnProcMem); UpdateProcSortButtons(); if (_lastSnapshot != null) RenderProcesses(_lastSnapshot); }
    private void BtnOpenTaskMgr_Click(object sender, RoutedEventArgs e) { try { Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true }); } catch { } }
    private void BtnExitApp_Click(object sender, RoutedEventArgs e) => ExitRequested?.Invoke();
}
