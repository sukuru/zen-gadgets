using System.Windows;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using UserControl = System.Windows.Controls.UserControl;

namespace ZenGadgets.Gadgets.Audio;

public partial class ZenAudioView : UserControl
{
    private bool _suppressVol;
    private bool _muted;

    public event Action? DevicesUpdated;

    private static readonly SolidColorBrush BrushActive = Freeze(Color.FromRgb(52, 211, 153));
    private static readonly SolidColorBrush BrushMuted = Freeze(Color.FromRgb(100, 116, 139));
    private static readonly SolidColorBrush BorderActive = Freeze(Color.FromArgb(135, 52, 211, 153));
    private static readonly SolidColorBrush BorderNormal = Freeze(Color.FromArgb(51, 148, 163, 184));

    private sealed class DeviceRowVm
    {
        public AudioDeviceInfo Raw { get; init; } = null!;
        public string Name => Raw.Name;
        public string StateLabel => Raw.IsDefault ? "現在の既定出力デバイス" : "待機中";
        public Brush StateColor => Raw.IsDefault ? BrushActive : BrushMuted;
        public Brush StatusDot => Raw.IsDefault ? BrushActive : BrushMuted;
        public Brush CardBorder => Raw.IsDefault ? BorderActive : BorderNormal;
        public string ButtonLabel => Raw.IsDefault ? "使用中" : "この出力に切替";
        public bool CanSwitch => !Raw.IsDefault;
    }

    public ZenAudioView()
    {
        _suppressVol = true;
        InitializeComponent();
        _suppressVol = false;
        RefreshAll();
    }

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public void RefreshAll()
    {
        var devices = ZenAudioEngine.GetPlaybackDevices();
        DeviceList.ItemsSource = devices.Select(d => new DeviceRowVm { Raw = d }).ToList();

        var (vol, muted) = ZenAudioEngine.GetMasterVolume();
        _muted = muted;
        _suppressVol = true;
        SldVolume.Value = vol;
        _suppressVol = false;
        TxtVolPct.Text = muted ? "ミュート" : $"{vol}%";
        BtnMute.Content = muted ? "ミュート解除" : "ミュート";
        TxtStatus.Text = $"{devices.Count} 台の再生デバイスを検出しました";
        DevicesUpdated?.Invoke();
    }

    private void BtnRefresh_Click(object sender, RoutedEventArgs e) => RefreshAll();

    private void BtnSwitch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button b || b.Tag is not AudioDeviceInfo dev) return;
        bool ok = ZenAudioEngine.SetDefaultPlaybackDevice(dev.Id);
        RefreshAll();
        TxtStatus.Text = ok ? $"出力を「{dev.Name}」に切り替えました" : "切り替えに失敗しました";
    }

    private void SldVolume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressVol) return;
        int pct = (int)Math.Round(e.NewValue);
        ZenAudioEngine.SetMasterVolume(pct);
        if (_muted && pct > 0) { ZenAudioEngine.SetMasterMute(false); _muted = false; BtnMute.Content = "ミュート"; }
        TxtVolPct.Text = $"{pct}%";
    }

    private void BtnMute_Click(object sender, RoutedEventArgs e)
    {
        _muted = !_muted;
        ZenAudioEngine.SetMasterMute(_muted);
        RefreshAll();
    }
}
