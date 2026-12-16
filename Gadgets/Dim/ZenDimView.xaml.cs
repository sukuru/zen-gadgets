using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Slider = System.Windows.Controls.Slider;
using UserControl = System.Windows.Controls.UserControl;

namespace ZenGadgets.Gadgets.Dim;

public partial class ZenDimView : UserControl
{
    private sealed class MonitorVm : INotifyPropertyChanged
    {
        public MonitorBrightnessInfo Raw { get; init; } = null!;
        public string Title => (Raw.Primary ? "★ " : "") + Raw.FriendlyName;
        public string MetaText => $"{Raw.Bounds.Width}×{Raw.Bounds.Height} · " + (Raw.DdcSupported ? "DDC/CI 対応" : "DDC/CI 非対応（ソフト減光をご利用ください）");
        public bool DdcSupported => Raw.DdcSupported;

        public int BrightnessPercent
        {
            get => Raw.BrightnessPercent;
            set
            {
                if (Raw.BrightnessPercent != value)
                {
                    Raw.BrightnessPercent = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BrightnessPercent)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PctText)));
                }
            }
        }
        public string PctText => Raw.DdcSupported ? $"{Raw.BrightnessPercent}%" : "—";
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private readonly ZenDimService _dimService;
    private bool _suppress;

    public ZenDimView(ZenDimService dimService)
    {
        _suppress = true;
        InitializeComponent();
        _suppress = false;
        _dimService = dimService;

        Loaded += (_, _) =>
        {
            RefreshMonitors();
            SyncOverlaySliders();
        };
    }

    private void RefreshMonitors()
    {
        var mons = ZenDimEngine.GetMonitors();
        _suppress = true;
        MonitorList.ItemsSource = mons.Select(m => new MonitorVm { Raw = m }).ToList();
        _suppress = false;
        TxtStatus.Text = $"{mons.Count} 台のモニターを検出しました（DDC/CI 対応: {mons.Count(m => m.DdcSupported)} 台）";
    }

    private void SyncOverlaySliders()
    {
        _suppress = true;
        SldSoftDim.Value = _dimService.SoftwareDimPercent;
        SldWarm.Value = _dimService.WarmFilterPercent;
        TxtSoftDim.Text = $"{_dimService.SoftwareDimPercent}%";
        TxtWarm.Text = $"{_dimService.WarmFilterPercent}%";
        _suppress = false;
    }

    private void BtnRefresh_Click(object sender, RoutedEventArgs e) => RefreshMonitors();

    private void SldMonitor_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppress || sender is not Slider s || s.Tag is not MonitorVm vm) return;
        int pct = (int)Math.Round(e.NewValue);
        vm.BrightnessPercent = pct;
        bool ok = ZenDimEngine.SetMonitorBrightnessPercent(vm.Raw.Bounds, pct);
        TxtStatus.Text = ok ? $"{vm.Raw.FriendlyName} の輝度を {pct}% に変更しました。" : "輝度変更に失敗しました。";
    }

    private void SldOverlay_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppress || SldSoftDim == null || SldWarm == null) return;
        int dim = (int)Math.Round(SldSoftDim.Value);
        int warm = (int)Math.Round(SldWarm.Value);
        TxtSoftDim.Text = $"{dim}%";
        TxtWarm.Text = $"{warm}%";
        _dimService.SetOverlay(dim, warm);
        TxtStatus.Text = _dimService.IsOverlayActive ? $"ソフト減光 {dim}% / 暖色 {warm}% を適用中" : "ソフト減光フィルター OFF";
    }

    private void BtnPresetNight_Click(object sender, RoutedEventArgs e)
    {
        _dimService.SetOverlay(25, 25);
        SyncOverlaySliders();
    }

    private void BtnPresetDeepNight_Click(object sender, RoutedEventArgs e)
    {
        _dimService.SetOverlay(50, 35);
        SyncOverlaySliders();
    }

    private void BtnResetOverlay_Click(object sender, RoutedEventArgs e)
    {
        _dimService.ResetOverlay();
        SyncOverlaySliders();
        TxtStatus.Text = "ソフト減光フィルターを解除しました。";
    }
}
