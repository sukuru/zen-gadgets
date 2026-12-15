using System.Windows;
using ZenGadgets.Services;
using UserControl = System.Windows.Controls.UserControl;

namespace ZenGadgets.Gadgets.Screen;

public partial class ZenScreenView : UserControl
{
    private readonly ZenScreenService _screen;
    private readonly ZenSettingsService _settings;

    private sealed class MonitorRowVm
    {
        public string DeviceName { get; init; } = "";
        public string FriendlyLabel { get; init; } = "";
        public string OrientationText { get; init; } = "";
        public string ResolutionText { get; init; } = "";
        public string ActionLabel { get; init; } = "";
    }

    public ZenScreenView(ZenScreenService screen, ZenSettingsService settings)
    {
        InitializeComponent();
        _screen = screen;
        _settings = settings;

        _screen.StateChanged += OnStateChanged;
        _screen.StatusChanged += OnStatusChanged;
        Unloaded += (_, _) =>
        {
            _screen.StateChanged -= OnStateChanged;
            _screen.StatusChanged -= OnStatusChanged;
        };

        SyncOptions();
        RefreshMonitors();
    }

    private void OnStateChanged() => Dispatcher.BeginInvoke(RefreshMonitors);
    private void OnStatusChanged(string msg) => Dispatcher.BeginInvoke(() => TxtStatus.Text = msg);

    private void SyncOptions()
    {
        var s = _settings.Current;
        ChkKeepSignal.IsChecked = s.ScreenKeepDpSignal;
        ChkDimDdc.IsChecked = s.ScreenDimBacklightDdc;
        ChkDoubleClickWake.IsChecked = s.ScreenRequireDoubleClick;
        ChkAutoRestore.IsChecked = s.ScreenAutoRestoreLayout;
    }

    private void RefreshMonitors()
    {
        var mons = _screen.GetMonitors();
        MonitorList.ItemsSource = mons.Select(m => new MonitorRowVm
        {
            DeviceName = m.DeviceName,
            FriendlyLabel = m.FriendlyLabel,
            OrientationText = m.OrientationText,
            ResolutionText = m.ResolutionText,
            ActionLabel = m.IsBlackedOut ? "この画面を復帰" : "この画面だけオフ"
        }).ToList();

        BtnWakeAll.Visibility = _screen.IsAnyBlackedOut ? Visibility.Visible : Visibility.Collapsed;

        var guard = _screen.LayoutGuard;
        if (guard.LastSavedAt.HasValue)
        {
            TxtSnapshotInfo.Text = $"記憶済み: {guard.SavedWindowCount} ウィンドウ / {guard.SavedMonitorCount} モニター（{guard.LastSavedAt:HH:mm:ss}）";
            BtnRestoreLayout.IsEnabled = true;
        }
        else
        {
            TxtSnapshotInfo.Text = "まだ配置を記憶していません（「現在の配置を記憶」を押すと保存されます）";
            BtnRestoreLayout.IsEnabled = false;
        }
    }

    private void BtnRefreshMonitors_Click(object sender, RoutedEventArgs e)
    {
        RefreshMonitors();
        TxtStatus.Text = "モニター一覧を更新しました";
    }

    private void BtnBlackoutAll_Click(object sender, RoutedEventArgs e) => _screen.BlackoutAll();
    private void BtnWakeAll_Click(object sender, RoutedEventArgs e) => _screen.WakeAll();

    private void BtnToggleMonitor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button b && b.Tag is string dev)
            _screen.ToggleMonitorBlackout(dev);
    }

    private void ChkOption_Click(object sender, RoutedEventArgs e)
    {
        var s = _settings.Current;
        s.ScreenKeepDpSignal = ChkKeepSignal.IsChecked == true;
        s.ScreenDimBacklightDdc = ChkDimDdc.IsChecked == true;
        s.ScreenRequireDoubleClick = ChkDoubleClickWake.IsChecked == true;
        s.ScreenAutoRestoreLayout = ChkAutoRestore.IsChecked == true;
        _screen.LayoutGuard.AutoRestoreEnabled = s.ScreenAutoRestoreLayout;
        _settings.Save();
    }

    private void BtnSaveLayout_Click(object sender, RoutedEventArgs e)
    {
        int n = _screen.LayoutGuard.CaptureSnapshot();
        TxtStatus.Text = $"{n} 個のウィンドウ配置を記憶しました";
    }

    private void BtnRestoreLayout_Click(object sender, RoutedEventArgs e)
    {
        int n = _screen.LayoutGuard.RestoreSnapshot();
        TxtStatus.Text = $"{n} 個のウィンドウ配置を復元しました";
    }

    private void BtnOsPowerOff_Click(object sender, RoutedEventArgs e) => _screen.TriggerOsMonitorPowerOff();
}
