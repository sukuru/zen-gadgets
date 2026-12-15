using System.Windows;
using System.Windows.Media;
using ZenGadgets.FileTidy;
using ZenGadgets.Gadgets.Awake;
using ZenGadgets.Gadgets.Clean;
using ZenGadgets.Gadgets.Clip;
using ZenGadgets.Gadgets.Eject;
using ZenGadgets.Gadgets.Screen;
using ZenGadgets.Models;
using ZenGadgets.Services;
using Color = System.Windows.Media.Color;

namespace ZenGadgets.Views;

public partial class ZenHubWindow : Window
{
    private readonly ZenSettingsService _settingsService;
    private readonly ZenAwakeService _awakeService;
    private readonly ZenClipService _clipService;
    private readonly ZenScreenService _screenService;
    private bool _suppressSlider;

    public event Action? OpenPulseFlyoutRequested;
    public event Action<string>? OpenGadgetStandaloneRequested;
    public event Action<string, bool>? GadgetEnabledChanged;
    public event Action<bool>? ToggleWidgetRequested;
    public event Action<GadgetPresentationMode>? PresentationModeChanged;
    public event Action<int>? UpdateIntervalChanged;
    public event Action<TrayIconMode>? TrayIconModeChanged;
    public event Action<WidgetLayoutMode>? WidgetLayoutChanged;
    public event Action<double>? WidgetOpacityChanged;
    public event Action<bool>? AutoStartChanged;
    public event Action? ExitRequested;

    private static readonly SolidColorBrush NavActiveBg = Freeze(Color.FromArgb(40, 56, 189, 248));
    private static readonly SolidColorBrush NavActiveBorder = Freeze(Color.FromArgb(90, 56, 189, 248));
    private static readonly SolidColorBrush NavActiveFg = Freeze(Color.FromRgb(56, 189, 248));
    private static readonly SolidColorBrush NavInactiveFg = Freeze(Color.FromRgb(148, 163, 184));
    private static readonly SolidColorBrush TransparentBrush = Freeze(Colors.Transparent);

    private static readonly SolidColorBrush PillActiveBg = Freeze(Color.FromRgb(29, 78, 120));
    private static readonly SolidColorBrush PillActiveBorder = Freeze(Color.FromRgb(56, 189, 248));
    private static readonly SolidColorBrush PillInactiveBg = Freeze(Color.FromRgb(30, 41, 59));
    private static readonly SolidColorBrush PillInactiveBorder = Freeze(Color.FromRgb(51, 65, 85));
    private static readonly SolidColorBrush TextWhite = Freeze(Color.FromRgb(248, 250, 252));
    private static readonly SolidColorBrush BrushGreen = Freeze(Color.FromRgb(52, 211, 153));
    private static readonly SolidColorBrush AwakeBadgeOnBg = Freeze(Color.FromArgb(40, 52, 211, 153));
    private static readonly SolidColorBrush AwakeBadgeOffBg = Freeze(Color.FromRgb(30, 41, 59));

    public ZenHubWindow(ZenSettingsService settingsService, ZenAwakeService awakeService, ZenClipService clipService, ZenScreenService screenService)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _awakeService = awakeService;
        _clipService = clipService;
        _screenService = screenService;

        _awakeService.StateChanged += OnAwakeChanged;
        Closed += (_, _) => _awakeService.StateChanged -= OnAwakeChanged;

        SyncSettingsUi(settingsService.Current);
        RefreshAwakeBadge();
        SelectTab("Home");
    }

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private void OnAwakeChanged() => Dispatcher.BeginInvoke(RefreshAwakeBadge);

    private void RefreshAwakeBadge()
    {
        bool on = _awakeService.IsActive;
        SideAwakeDot.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        HomeAwakeBadge.Background = on ? AwakeBadgeOnBg : AwakeBadgeOffBg;
        TxtHomeAwake.Foreground = on ? BrushGreen : NavInactiveFg;
        TxtHomeAwake.Text = on ? (_awakeService.IsIndefinite ? "ON" : "ON ⏱") : "OFF";
    }

    public void SelectTab(string tab)
    {
        PageHome.Visibility = tab == "Home" ? Visibility.Visible : Visibility.Collapsed;
        PagePulse.Visibility = tab == "Pulse" ? Visibility.Visible : Visibility.Collapsed;
        PageTidy.Visibility = tab == "Tidy" ? Visibility.Visible : Visibility.Collapsed;
        PageEject.Visibility = tab == "Eject" ? Visibility.Visible : Visibility.Collapsed;
        PageClean.Visibility = tab == "Clean" ? Visibility.Visible : Visibility.Collapsed;
        PageAwake.Visibility = tab == "Awake" ? Visibility.Visible : Visibility.Collapsed;
        PageClip.Visibility = tab == "Clip" ? Visibility.Visible : Visibility.Collapsed;
        PageScreen.Visibility = tab == "Screen" ? Visibility.Visible : Visibility.Collapsed;
        PageSettings.Visibility = tab == "Settings" ? Visibility.Visible : Visibility.Collapsed;

        // Lazy-instantiate each gadget ONLY when first opened
        if (tab == "Tidy" && PageTidy.Content == null)
            PageTidy.Content = new FileTidyView(_settingsService);
        else if (tab == "Eject" && PageEject.Content == null)
            PageEject.Content = new ZenEjectView(_settingsService);
        else if (tab == "Clean" && PageClean.Content == null)
            PageClean.Content = new ZenCleanView();
        else if (tab == "Awake" && PageAwake.Content == null)
            PageAwake.Content = new ZenAwakeView(_awakeService, _settingsService);
        else if (tab == "Clip" && PageClip.Content == null)
            PageClip.Content = new ZenClipView(_clipService, _settingsService);
        else if (tab == "Screen" && PageScreen.Content == null)
            PageScreen.Content = new ZenScreenView(_screenService, _settingsService);

        SetNav(NavHome, tab == "Home");
        SetNav(NavPulse, tab == "Pulse");
        SetNav(NavTidy, tab == "Tidy");
        SetNav(NavEject, tab == "Eject");
        SetNav(NavClean, tab == "Clean");
        SetNav(NavAwake, tab == "Awake");
        SetNav(NavClip, tab == "Clip");
        SetNav(NavScreen, tab == "Screen");
        SetNav(NavSettings, tab == "Settings");
    }

    private static void SetNav(System.Windows.Controls.Button btn, bool active)
    {
        btn.Background = active ? NavActiveBg : TransparentBrush;
        btn.BorderBrush = active ? NavActiveBorder : TransparentBrush;
        btn.Foreground = active ? NavActiveFg : NavInactiveFg;
    }

    private static void SetPill(System.Windows.Controls.Button btn, bool active)
    {
        btn.Background = active ? PillActiveBg : PillInactiveBg;
        btn.BorderBrush = active ? PillActiveBorder : PillInactiveBorder;
        btn.Foreground = active ? TextWhite : NavInactiveFg;
    }

    public void SyncSettingsUi(ZenSettings s)
    {
        bool pulseOn = s.IsGadgetEnabled("pulse");
        bool tidyOn = s.IsGadgetEnabled("tidy");
        bool ejectOn = s.IsGadgetEnabled("eject");
        bool cleanOn = s.IsGadgetEnabled("clean");
        bool awakeOn = s.IsGadgetEnabled("awake");
        bool clipOn = s.IsGadgetEnabled("clip");
        bool screenOn = s.IsGadgetEnabled("screen");

        TglPulse.IsChecked = pulseOn;
        TglTidy.IsChecked = tidyOn;
        TglEject.IsChecked = ejectOn;
        TglClean.IsChecked = cleanOn;
        TglAwake.IsChecked = awakeOn;
        TglClip.IsChecked = clipOn;
        TglScreen.IsChecked = screenOn;

        NavPulse.Visibility = pulseOn ? Visibility.Visible : Visibility.Collapsed;
        NavTidy.Visibility = tidyOn ? Visibility.Visible : Visibility.Collapsed;
        NavEject.Visibility = ejectOn ? Visibility.Visible : Visibility.Collapsed;
        NavClean.Visibility = cleanOn ? Visibility.Visible : Visibility.Collapsed;
        NavAwake.Visibility = awakeOn ? Visibility.Visible : Visibility.Collapsed;
        NavClip.Visibility = clipOn ? Visibility.Visible : Visibility.Collapsed;
        NavScreen.Visibility = screenOn ? Visibility.Visible : Visibility.Collapsed;

        CardHomePulse.Visibility = pulseOn ? Visibility.Visible : Visibility.Collapsed;
        CardHomeTidy.Visibility = tidyOn ? Visibility.Visible : Visibility.Collapsed;
        CardHomeEject.Visibility = ejectOn ? Visibility.Visible : Visibility.Collapsed;
        CardHomeClean.Visibility = cleanOn ? Visibility.Visible : Visibility.Collapsed;
        CardHomeAwake.Visibility = awakeOn ? Visibility.Visible : Visibility.Collapsed;
        CardHomeClip.Visibility = clipOn ? Visibility.Visible : Visibility.Collapsed;
        CardHomeScreen.Visibility = screenOn ? Visibility.Visible : Visibility.Collapsed;

        SideLiveStatusBox.Visibility = pulseOn ? Visibility.Visible : Visibility.Collapsed;
        PulseSettingsCard.Visibility = pulseOn ? Visibility.Visible : Visibility.Collapsed;

        bool anyEnabled = pulseOn || tidyOn || ejectOn || cleanOn || awakeOn || clipOn || screenOn;
        HomeEmptyCard.Visibility = anyEnabled ? Visibility.Collapsed : Visibility.Visible;
        HomeCardsGrid.Visibility = anyEnabled ? Visibility.Visible : Visibility.Collapsed;

        // Release lazy UI content for disabled gadgets to free RAM immediately
        if (!tidyOn) PageTidy.Content = null;
        if (!ejectOn) PageEject.Content = null;
        if (!cleanOn) PageClean.Content = null;
        if (!awakeOn) PageAwake.Content = null;
        if (!clipOn) PageClip.Content = null;
        if (!screenOn) PageScreen.Content = null;

        bool isHub = s.PresentationMode == GadgetPresentationMode.UnifiedHub;
        SetPill(BtnModeHubQuick, isHub);
        SetPill(BtnModeStandaloneQuick, !isHub);
        SetPill(BtnSetModeHub, isHub);
        SetPill(BtnSetModeStandalone, !isHub);

        SetPill(BtnSetInt500, s.UpdateIntervalMs == 500);
        SetPill(BtnSetInt1000, s.UpdateIntervalMs == 1000);
        SetPill(BtnSetInt2000, s.UpdateIntervalMs == 2000);
        SetPill(BtnSetInt3000, s.UpdateIntervalMs == 3000);

        SetPill(BtnSetIconBar, s.TrayIconMode == TrayIconMode.TriBar);
        SetPill(BtnSetIconCpu, s.TrayIconMode == TrayIconMode.CpuBadge);
        SetPill(BtnSetIconRing, s.TrayIconMode == TrayIconMode.LoadRing);

        SetPill(BtnSetCard, s.WidgetLayout == WidgetLayoutMode.Card);
        SetPill(BtnSetSlim, s.WidgetLayout == WidgetLayoutMode.SlimBar);

        _suppressSlider = true;
        SldSetOpacity.Value = Math.Clamp(s.WidgetOpacity, 0.40, 1.0);
        _suppressSlider = false;
        ChkSetAutoStart.IsChecked = s.AutoStart;
    }

    public void UpdateSnapshot(SystemSnapshot snap)
    {
        SideCpu.Text = $"{snap.CpuPercent:0}%";
        SideMem.Text = $"{snap.MemoryPercent:0}%";
        SideGpu.Text = snap.GpuAvailable
            ? (snap.GpuTempC.HasValue ? $"{snap.GpuPercent:0}% {snap.GpuTempC:0}°C" : $"{snap.GpuPercent:0}%")
            : "—";
        HomeHealthBadge.Text = snap.HealthLabel;

        if (PagePulse.Visibility != Visibility.Visible) return;

        HubPulseSub.Text = $"{snap.CpuName} · 稼働 {FormatHelper.FormatUptime(snap.Uptime)} · プロセス {snap.ProcessCount}";
        HubGaugeCpu.Value = snap.CpuPercent;
        HubCpuMeta.Text = snap.CpuTempC.HasValue ? $"{snap.CpuClockGhz:0.00} GHz · {snap.CpuTempC:0}°C" : $"{snap.CpuClockGhz:0.00} GHz";
        HubChartCpu.Values = snap.CpuHistory;

        HubGaugeMem.Value = snap.MemoryPercent;
        HubMemMeta.Text = $"{snap.MemoryUsedGb:0.1} / {snap.MemoryTotalGb:0.0} GB";
        HubChartMem.Values = snap.MemoryHistory;

        HubGaugeGpu.Value = snap.GpuAvailable ? snap.GpuPercent : 0;
        HubGpuMeta.Text = snap.GpuAvailable
            ? (snap.GpuTempC.HasValue ? $"{snap.GpuName} · {snap.GpuTempC:0}°C" : snap.GpuName)
            : "未検出";
        HubChartGpu.Values = snap.GpuAvailable ? snap.GpuHistory : null;

        HubGaugeDisk.Value = snap.DiskActivePercent;
        HubDiskMeta.Text = $"R {FormatHelper.FormatSpeedCompact(snap.DiskReadBytesPerSec)} / W {FormatHelper.FormatSpeedCompact(snap.DiskWriteBytesPerSec)}";
        HubChartDisk.Values = snap.DiskHistory;

        HubNetName.Text = snap.NetworkAdapterName;
        HubNetSpeed.Text = $"↓ {FormatHelper.FormatSpeed(snap.NetDownBytesPerSec)}   ↑ {FormatHelper.FormatSpeed(snap.NetUpBytesPerSec)}";
        HubChartNet.Values = snap.NetDownHistoryKb;
        HubChartNet.SecondaryValues = snap.NetUpHistoryKb;
    }

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button b && b.Tag is string tab)
            SelectTab(tab);
    }

    private void BtnOpenStandalone_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button b && b.Tag is string key)
            OpenGadgetStandaloneRequested?.Invoke(key);
    }

    private void BtnHomeToggleWidget_Click(object sender, RoutedEventArgs e) => ToggleWidgetRequested?.Invoke(!_settingsService.Current.ShowMiniWidget);
    private void BtnHomeToggleAwake_Click(object sender, RoutedEventArgs e) => _awakeService.ToggleQuick();
    private void BtnHomeBlackoutAll_Click(object sender, RoutedEventArgs e) => _screenService.BlackoutAll();
    private void BtnOpenFlyout_Click(object sender, RoutedEventArgs e) => OpenPulseFlyoutRequested?.Invoke();

    private void TglGadget_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.CheckBox cb && cb.Tag is string key)
            GadgetEnabledChanged?.Invoke(key, cb.IsChecked == true);
    }

    private void BtnPresMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button b && int.TryParse(b.Tag?.ToString(), out int m))
            PresentationModeChanged?.Invoke((GadgetPresentationMode)m);
    }

    private void BtnInterval_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button b && int.TryParse(b.Tag?.ToString(), out int ms))
            UpdateIntervalChanged?.Invoke(ms);
    }

    private void BtnIconMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button b && int.TryParse(b.Tag?.ToString(), out int m))
            TrayIconModeChanged?.Invoke((TrayIconMode)m);
    }

    private void BtnWidgetLayout_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button b && int.TryParse(b.Tag?.ToString(), out int l))
            WidgetLayoutChanged?.Invoke((WidgetLayoutMode)l);
    }

    private void SldSetOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_suppressSlider) WidgetOpacityChanged?.Invoke(Math.Round(e.NewValue, 2));
    }

    private void ChkSetAutoStart_Click(object sender, RoutedEventArgs e) => AutoStartChanged?.Invoke(ChkSetAutoStart.IsChecked == true);
    private void BtnExit_Click(object sender, RoutedEventArgs e) => ExitRequested?.Invoke();
    private void BtnMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void BtnMaximize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void BtnCloseToTray_Click(object sender, RoutedEventArgs e) => Close();
}
