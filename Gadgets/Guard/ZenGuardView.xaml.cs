using System.Windows;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using UserControl = System.Windows.Controls.UserControl;

namespace ZenGadgets.Gadgets.Guard;

public partial class ZenGuardView : UserControl
{
    private static readonly SolidColorBrush BrushLocked = Freeze(Color.FromRgb(251, 191, 36));
    private static readonly SolidColorBrush BrushFree = Freeze(Color.FromRgb(148, 163, 184));
    private static readonly SolidColorBrush BgLocked = Freeze(Color.FromArgb(40, 251, 191, 36));
    private static readonly SolidColorBrush BgFree = Freeze(Color.FromRgb(30, 41, 59));

    private readonly ZenGuardService _service;

    public ZenGuardView(ZenGuardService service)
    {
        InitializeComponent();
        _service = service;
        _service.StateChanged += OnStateChanged;
        Loaded += (_, _) => SyncUi();
        Unloaded += (_, _) => _service.StateChanged -= OnStateChanged;
    }

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private void OnStateChanged() => Dispatcher.BeginInvoke(SyncUi);

    private void SyncUi()
    {
        bool locked = _service.IsLocked;
        TxtState.Text = $"現在: {_service.StatusSummary}";
        TxtState.Foreground = locked ? BrushLocked : BrushFree;
        StateBadge.Background = locked ? BgLocked : BgFree;
        TxtBlocked.Text = $"ブロックしたキー入力: {_service.BlockedKeyCount} 回";
        BtnLock60.IsEnabled = !locked;
        BtnLockInf.IsEnabled = !locked;
        BtnUnlock.IsEnabled = locked;
        TxtStatus.Text = locked ? "キーボード入力をブロック中（マウスまたは Ctrl+Alt+U で解除）" : "待機中（フック未登録・負荷ゼロ）";
    }

    private void BtnLock60_Click(object sender, RoutedEventArgs e) => _service.Lock(60);
    private void BtnLockInf_Click(object sender, RoutedEventArgs e) => _service.Lock(0);
    private void BtnUnlock_Click(object sender, RoutedEventArgs e) => _service.Unlock();
}
