using System.Windows;
using System.Windows.Media;
using ZenGadgets.Services;
using Color = System.Windows.Media.Color;
using UserControl = System.Windows.Controls.UserControl;

namespace ZenGadgets.Gadgets.Awake;

public partial class ZenAwakeView : UserControl
{
    private readonly ZenAwakeService _awake;
    private readonly ZenSettingsService _settings;

    private static readonly SolidColorBrush BrushOn = Freeze(Color.FromRgb(52, 211, 153));
    private static readonly SolidColorBrush BrushOff = Freeze(Color.FromRgb(100, 116, 139));
    private static readonly SolidColorBrush BorderOn = Freeze(Color.FromArgb(140, 52, 211, 153));
    private static readonly SolidColorBrush BorderOff = Freeze(Color.FromArgb(51, 148, 163, 184));

    public ZenAwakeView(ZenAwakeService awake, ZenSettingsService settings)
    {
        InitializeComponent();
        _awake = awake;
        _settings = settings;
        ChkKeepDisplay.IsChecked = _awake.KeepDisplayOn;
        _awake.StateChanged += OnStateChanged;
        Unloaded += (_, _) => _awake.StateChanged -= OnStateChanged;
        RefreshUi();
    }

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private void OnStateChanged() => Dispatcher.BeginInvoke(RefreshUi);

    private void RefreshUi()
    {
        ChkKeepDisplay.IsChecked = _awake.KeepDisplayOn;
        if (_awake.IsActive)
        {
            StatusDot.Fill = BrushOn;
            StatusCard.BorderBrush = BorderOn;
            TxtStateTitle.Text = "スリープ防止: ON";
            TxtCountdown.Text = _awake.StatusSummary;
            BtnMainToggle.Content = "スリープ防止を解除";
        }
        else
        {
            StatusDot.Fill = BrushOff;
            StatusCard.BorderBrush = BorderOff;
            TxtStateTitle.Text = "スリープ防止: OFF";
            TxtCountdown.Text = "Windows の通常電源設定で動作しています";
            BtnMainToggle.Content = "今すぐ ON（無期限）";
        }
    }

    private void BtnMainToggle_Click(object sender, RoutedEventArgs e) => _awake.ToggleQuick();

    private void BtnPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button b || !int.TryParse(b.Tag?.ToString(), out int mins)) return;
        if (mins < 0) _awake.Disable();
        else if (mins == 0) _awake.Enable(null);
        else _awake.Enable(TimeSpan.FromMinutes(mins));
    }

    private void ChkKeepDisplay_Click(object sender, RoutedEventArgs e)
    {
        bool keep = ChkKeepDisplay.IsChecked == true;
        _awake.KeepDisplayOn = keep;
        _settings.Current.AwakeKeepDisplayOn = keep;
        _settings.Save();
    }
}
