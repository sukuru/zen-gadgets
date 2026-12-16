using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Clipboard = System.Windows.Clipboard;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;
using UserControl = System.Windows.Controls.UserControl;

namespace ZenGadgets.Gadgets.Qr;

public partial class ZenQrView : UserControl
{
    private QrMatrixResult? _lastQr;
    private BitmapSource? _lastBitmap;
    private bool _ready;

    public ZenQrView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            _ready = true;
            Regenerate();
        };
    }

    private string CurrentPayload()
    {
        if (TabQrMode.SelectedIndex == 1)
        {
            string ssid = TxtWifiSsid.Text ?? "";
            if (string.IsNullOrWhiteSpace(ssid)) return "";
            string auth = (CmbWifiAuth.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "WPA";
            return ZenQrEngine.BuildWifiPayload(ssid, TxtWifiPass.Text ?? "", auth, ChkWifiHidden.IsChecked == true);
        }
        return TxtPayload.Text ?? "";
    }

    private void Regenerate()
    {
        if (!_ready) return;
        string data = CurrentPayload();
        var qr = ZenQrEngine.Encode(data);
        _lastQr = qr;

        if (!qr.Success)
        {
            ImgQr.Source = null;
            _lastBitmap = null;
            TxtQrMeta.Text = "—";
            TxtStatus.Text = qr.Error ?? "生成できませんでした。";
            return;
        }

        _lastBitmap = ZenQrEngine.RenderBitmap(qr, pixelsPerModule: 8);
        ImgQr.Source = _lastBitmap;
        TxtQrMeta.Text = $"Version {qr.Version} · {qr.Size}×{qr.Size} · {qr.PayloadBytes} bytes (EC-M)";
        TxtStatus.Text = "完全オフラインで QR コードを生成しました。";
    }

    private void Input_TextChanged(object sender, TextChangedEventArgs e) => Regenerate();
    private void Mode_Changed(object sender, SelectionChangedEventArgs e) => Regenerate();
    private void Input_Click(object sender, RoutedEventArgs e) => Regenerate();

    private void BtnSavePng_Click(object sender, RoutedEventArgs e)
    {
        if (_lastQr == null || !_lastQr.Success) return;
        var dlg = new SaveFileDialog
        {
            FileName = $"ZenQR_{DateTime.Now:yyyyMMdd_HHmmss}.png",
            Filter = "PNG 画像 (*.png)|*.png",
            DefaultExt = ".png"
        };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                ZenQrEngine.SavePng(_lastQr, dlg.FileName, pixelsPerModule: 10);
                TxtStatus.Text = $"保存しました: {dlg.FileName}";
            }
            catch (Exception ex)
            {
                TxtStatus.Text = $"保存失敗: {ex.Message}";
            }
        }
    }

    private void BtnCopyImg_Click(object sender, RoutedEventArgs e)
    {
        if (_lastBitmap == null) return;
        try
        {
            Clipboard.SetImage(_lastBitmap);
            TxtStatus.Text = "QR コード画像をクリップボードにコピーしました。";
        }
        catch (Exception ex)
        {
            TxtStatus.Text = $"コピー失敗: {ex.Message}";
        }
    }
}
