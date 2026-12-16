using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using Slider = System.Windows.Controls.Slider;
using UserControl = System.Windows.Controls.UserControl;

namespace ZenGadgets.Gadgets.Audio;

public partial class ZenAudioView : UserControl
{
    private static readonly SolidColorBrush BrushActive = Freeze(Color.FromRgb(52, 211, 153));
    private static readonly SolidColorBrush BrushCyan = Freeze(Color.FromRgb(56, 189, 248));
    private static readonly SolidColorBrush BrushMuted = Freeze(Color.FromRgb(100, 116, 139));
    private static readonly SolidColorBrush BrushWarn = Freeze(Color.FromRgb(248, 113, 113));
    private static readonly SolidColorBrush BorderActive = Freeze(Color.FromArgb(135, 52, 211, 153));
    private static readonly SolidColorBrush BorderPlaying = Freeze(Color.FromArgb(115, 56, 189, 248));
    private static readonly SolidColorBrush BorderNormal = Freeze(Color.FromArgb(51, 148, 163, 184));

    private static readonly Dictionary<string, ImageSource?> IconCache = new(StringComparer.OrdinalIgnoreCase);

    private sealed class AppRowVm : INotifyPropertyChanged
    {
        public AudioAppSessionInfo Raw { get; init; } = null!;
        public ImageSource? Icon { get; init; }
        public Visibility FallbackVisibility => Icon == null ? Visibility.Visible : Visibility.Collapsed;
        public string Initial => string.IsNullOrEmpty(Raw.ProcessName) ? "♪" : Raw.ProcessName[..1].ToUpperInvariant();
        public string Title => Raw.DisplayName;
        public string Subtitle => Raw.IsSystemSounds
            ? "Windows システムサウンド"
            : $"{Raw.ProcessName} (PID {Raw.Pid})" + (Raw.SessionCount > 1 ? $" · {Raw.SessionCount} ストリーム" : "");
        public Visibility ActiveBadgeVisibility => Raw.IsActive ? Visibility.Visible : Visibility.Collapsed;
        public Brush CardBorder => Raw.IsActive ? BorderPlaying : BorderNormal;

        public int VolumePercent
        {
            get => Raw.VolumePercent;
            set
            {
                if (Raw.VolumePercent != value)
                {
                    Raw.VolumePercent = value;
                    Notify(nameof(VolumePercent));
                    Notify(nameof(VolumeText));
                    Notify(nameof(VolumeColor));
                }
            }
        }

        public bool Muted
        {
            get => Raw.Muted;
            set
            {
                if (Raw.Muted != value)
                {
                    Raw.Muted = value;
                    Notify(nameof(Muted));
                    Notify(nameof(MuteLabel));
                    Notify(nameof(VolumeText));
                    Notify(nameof(VolumeColor));
                }
            }
        }

        public string VolumeText => Raw.Muted ? "ミュート" : $"{Raw.VolumePercent}%";
        public Brush VolumeColor => Raw.Muted ? BrushWarn : BrushCyan;
        public string MuteLabel => Raw.Muted ? "解除" : "ミュート";

        public event PropertyChangedEventHandler? PropertyChanged;
        private void Notify(string prop) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
    }

    private sealed class DeviceRowVm : INotifyPropertyChanged
    {
        public AudioDeviceInfo Raw { get; init; } = null!;
        public string Name => Raw.Name;
        public string StateLabel => Raw.IsDefault ? "現在の既定出力デバイス" : "待機中（個別に音量調整可能）";
        public Brush StateColor => Raw.IsDefault ? BrushActive : BrushMuted;
        public Brush StatusDot => Raw.IsDefault ? BrushActive : BrushMuted;
        public Brush CardBorder => Raw.IsDefault ? BorderActive : BorderNormal;
        public string SwitchLabel => Raw.IsDefault ? "使用中" : "出力先に切替";
        public bool CanSwitch => !Raw.IsDefault;

        public int VolumePercent
        {
            get => Raw.VolumePercent;
            set
            {
                if (Raw.VolumePercent != value)
                {
                    Raw.VolumePercent = value;
                    Notify(nameof(VolumePercent));
                    Notify(nameof(VolumeText));
                    Notify(nameof(VolumeColor));
                }
            }
        }

        public bool Muted
        {
            get => Raw.Muted;
            set
            {
                if (Raw.Muted != value)
                {
                    Raw.Muted = value;
                    Notify(nameof(Muted));
                    Notify(nameof(MuteLabel));
                    Notify(nameof(VolumeText));
                    Notify(nameof(VolumeColor));
                }
            }
        }

        public string VolumeText => Raw.Muted ? "ミュート" : $"{Raw.VolumePercent}%";
        public Brush VolumeColor => Raw.Muted ? BrushWarn : (Raw.IsDefault ? BrushActive : BrushCyan);
        public string MuteLabel => Raw.Muted ? "解除" : "ミュート";

        public event PropertyChangedEventHandler? PropertyChanged;
        private void Notify(string prop) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
    }

    private readonly DispatcherTimer _pollTimer;
    private bool _suppressEvents;

    public event Action? DevicesUpdated;

    public ZenAudioView()
    {
        _suppressEvents = true;
        InitializeComponent();
        _suppressEvents = false;

        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _pollTimer.Tick += (_, _) =>
        {
            // Never interrupt while user is dragging a volume slider
            if (IsVisible && Mouse.LeftButton != MouseButtonState.Pressed)
                RefreshAll(quietStatus: true);
        };

        Loaded += (_, _) =>
        {
            RefreshAll(quietStatus: false);
            _pollTimer.Start();
        };
        Unloaded += (_, _) => _pollTimer.Stop();
    }

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public void RefreshAll(bool quietStatus = false)
    {
        if (DeviceList == null || AppSessionList == null) return;

        var devices = ZenAudioEngine.GetPlaybackDevices();
        var apps = ZenAudioEngine.GetAppSessions();

        _suppressEvents = true;
        DeviceList.ItemsSource = devices.Select(d => new DeviceRowVm { Raw = d }).ToList();
        AppSessionList.ItemsSource = apps.Select(a => new AppRowVm
        {
            Raw = a,
            Icon = TryGetExeIcon(a.ExecutablePath)
        }).ToList();
        _suppressEvents = false;

        TxtAppCount.Text = $"{apps.Count} アプリ";
        EmptyAppsCard.Visibility = apps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        if (!quietStatus)
        {
            int playing = apps.Count(a => a.IsActive);
            TxtStatus.Text = $"出力デバイス {devices.Count} 台 / アプリ音量セッション {apps.Count} 件（再生中: {playing} 件）";
        }
        DevicesUpdated?.Invoke();
    }

    private static ImageSource? TryGetExeIcon(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return null;
        if (IconCache.TryGetValue(exePath, out var cached)) return cached;

        ImageSource? result = null;
        try
        {
            if (File.Exists(exePath))
            {
                using var ico = System.Drawing.Icon.ExtractAssociatedIcon(exePath);
                if (ico != null)
                {
                    var bmp = Imaging.CreateBitmapSourceFromHIcon(
                        ico.Handle,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromWidthAndHeight(32, 32));
                    bmp.Freeze();
                    result = bmp;
                }
            }
        }
        catch { }

        if (IconCache.Count > 64) IconCache.Clear();
        IconCache[exePath] = result;
        return result;
    }

    private void BtnRefresh_Click(object sender, RoutedEventArgs e) => RefreshAll(quietStatus: false);

    private void BtnResetApps_Click(object sender, RoutedEventArgs e)
    {
        var apps = ZenAudioEngine.GetAppSessions();
        foreach (var a in apps)
        {
            ZenAudioEngine.SetAppVolume(a, 100);
            if (a.Muted) ZenAudioEngine.SetAppMute(a, false);
        }
        RefreshAll(quietStatus: true);
        TxtStatus.Text = $"すべてのアプリ音量（{apps.Count} 件）を 100%・ミュート解除に戻しました。";
    }

    private void SldAppVolume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressEvents) return;
        if (sender is not Slider s || s.Tag is not AppRowVm vm) return;

        int pct = (int)Math.Round(e.NewValue);
        vm.VolumePercent = pct;
        ZenAudioEngine.SetAppVolume(vm.Raw, pct);
        if (vm.Muted && pct > 0)
        {
            ZenAudioEngine.SetAppMute(vm.Raw, false);
            vm.Muted = false;
        }
        TxtStatus.Text = $"アプリ音量: {vm.Raw.ProcessName} → {pct}%";
    }

    private void BtnAppMute_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not AppRowVm vm) return;
        bool next = !vm.Muted;
        if (ZenAudioEngine.SetAppMute(vm.Raw, next))
        {
            vm.Muted = next;
            TxtStatus.Text = $"アプリ {vm.Raw.ProcessName}: {(next ? "ミュート" : "ミュート解除")}";
        }
    }

    private void SldDeviceVolume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressEvents) return;
        if (sender is not Slider s || s.Tag is not DeviceRowVm vm) return;

        int pct = (int)Math.Round(e.NewValue);
        vm.VolumePercent = pct;
        ZenAudioEngine.SetDeviceVolume(vm.Raw.Id, pct);
        if (vm.Muted && pct > 0)
        {
            ZenAudioEngine.SetDeviceMute(vm.Raw.Id, false);
            vm.Muted = false;
        }
        TxtStatus.Text = $"デバイス音量: {vm.Name} → {pct}%";
    }

    private void BtnDeviceMute_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not DeviceRowVm vm) return;
        bool next = !vm.Muted;
        if (ZenAudioEngine.SetDeviceMute(vm.Raw.Id, next))
        {
            vm.Muted = next;
            TxtStatus.Text = $"デバイス {vm.Name}: {(next ? "ミュート" : "ミュート解除")}";
        }
    }

    private void BtnSwitch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not DeviceRowVm vm) return;
        bool ok = ZenAudioEngine.SetDefaultPlaybackDevice(vm.Raw.Id);
        RefreshAll(quietStatus: true);
        TxtStatus.Text = ok ? $"既定の出力を「{vm.Name}」に切り替えました" : "切り替えに失敗しました";
    }
}
