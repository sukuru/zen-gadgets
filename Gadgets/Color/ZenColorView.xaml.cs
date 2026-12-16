using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using Clipboard = System.Windows.Clipboard;
using UserControl = System.Windows.Controls.UserControl;

namespace ZenGadgets.Gadgets.ColorPicker;

public partial class ZenColorView : UserControl
{
    private sealed class SwatchVm
    {
        public string Hex { get; init; } = "";
        public byte R { get; init; }
        public byte G { get; init; }
        public byte B { get; init; }
        public Brush SwatchBrush { get; init; } = System.Windows.Media.Brushes.DeepSkyBlue;
    }

    private readonly ZenColorService _service;
    private bool _suppress;
    private byte _r = 56, _g = 189, _b = 248;

    public ZenColorView(ZenColorService service)
    {
        _suppress = true;
        InitializeComponent();
        _suppress = false;
        _service = service;
        _service.HistoryChanged += OnHistoryChanged;
        ApplyRgb(_r, _g, _b, updateHexBox: true);
        Loaded += (_, _) => RefreshHistory();
        Unloaded += (_, _) => _service.HistoryChanged -= OnHistoryChanged;
    }

    private void OnHistoryChanged() => Dispatcher.BeginInvoke(RefreshHistory);

    private void RefreshHistory()
    {
        var items = _service.GetAll().Select(x =>
        {
            var b = new SolidColorBrush(System.Windows.Media.Color.FromRgb(x.R, x.G, x.B));
            b.Freeze();
            return new SwatchVm { Hex = x.Hex, R = x.R, G = x.G, B = x.B, SwatchBrush = b };
        }).ToList();
        HistoryList.ItemsSource = items;
    }

    public void ApplyRgb(byte r, byte g, byte b, bool updateHexBox)
    {
        if (ActiveSwatch == null || SldR == null || SldG == null || SldB == null ||
            TxtR == null || TxtG == null || TxtB == null || BtnCopyHex == null)
            return;

        _r = r; _g = g; _b = b;
        _suppress = true;
        ActiveSwatch.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b));
        SldR.Value = r; SldG.Value = g; SldB.Value = b;
        TxtR.Text = r.ToString(); TxtG.Text = g.ToString(); TxtB.Text = b.ToString();

        string hex = ZenColorService.FormatHex(r, g, b);
        BtnCopyHex.Content = hex;
        BtnCopyRgb.Content = ZenColorService.FormatRgb(r, g, b);
        BtnCopyHsl.Content = ZenColorService.FormatHsl(r, g, b);
        BtnCopyWpf.Content = ZenColorService.FormatWpfHex(r, g, b);
        if (updateHexBox) TxtHexInput.Text = hex;
        _suppress = false;
    }

    public void TriggerScreenPick()
    {
        var overlay = new ColorPickerOverlayWindow();
        overlay.ShowDialog();
        if (overlay.Picked)
        {
            ApplyRgb(overlay.PickedR, overlay.PickedG, overlay.PickedB, updateHexBox: true);
            var saved = _service.Record(overlay.PickedR, overlay.PickedG, overlay.PickedB);
            try { Clipboard.SetText(saved.Hex); } catch { }
            TxtStatus.Text = $"取得しました: {saved.Hex}（クリップボードへコピー済み）";
        }
    }

    private void BtnPickScreen_Click(object sender, RoutedEventArgs e) => TriggerScreenPick();

    private void BtnCopyCode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Content is string text)
        {
            try
            {
                Clipboard.SetText(text);
                TxtStatus.Text = $"コピーしました: {text}";
            }
            catch { }
        }
    }

    private void RgbSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppress || SldR == null || SldG == null || SldB == null) return;
        ApplyRgb((byte)Math.Round(SldR.Value), (byte)Math.Round(SldG.Value), (byte)Math.Round(SldB.Value), updateHexBox: true);
    }

    private void TxtHexInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppress) return;
        if (ZenColorService.TryParseHex(TxtHexInput.Text, out byte r, out byte g, out byte b))
        {
            ApplyRgb(r, g, b, updateHexBox: false);
        }
    }

    private void BtnSaveCurrent_Click(object sender, RoutedEventArgs e)
    {
        var saved = _service.Record(_r, _g, _b);
        TxtStatus.Text = $"履歴に保存しました: {saved.Hex}";
    }

    private void HistorySwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is SwatchVm vm)
        {
            ApplyRgb(vm.R, vm.G, vm.B, updateHexBox: true);
            try { Clipboard.SetText(vm.Hex); } catch { }
            TxtStatus.Text = $"コピーしました: {vm.Hex}";
        }
    }

    private void BtnClearHistory_Click(object sender, RoutedEventArgs e)
    {
        _service.Clear();
        TxtStatus.Text = "カラー履歴をクリアしました。";
    }
}
