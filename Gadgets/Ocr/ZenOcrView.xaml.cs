using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Clipboard = System.Windows.Clipboard;
using DataFormats = System.Windows.DataFormats;
using DragDropEffects = System.Windows.DragDropEffects;
using DragEventArgs = System.Windows.DragEventArgs;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using UserControl = System.Windows.Controls.UserControl;

namespace ZenGadgets.Gadgets.Ocr;

public partial class ZenOcrView : UserControl
{
    public ZenOcrView()
    {
        InitializeComponent();
    }

    private string SelectedLang => (CmbLang.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "auto";

    public async Task TriggerCaptureAsync()
    {
        var hostWin = Window.GetWindow(this);
        bool wasVisible = hostWin != null && hostWin.IsVisible;
        if (wasVisible && hostWin != null) hostWin.Opacity = 0;

        await Task.Delay(120);
        var overlay = new ScreenRegionOverlayWindow();
        overlay.ShowDialog();

        if (wasVisible && hostWin != null) hostWin.Opacity = 1;
        if (!overlay.HasSelection) return;

        await RunOcrAsync(() => ZenOcrEngine.RecognizeScreenRectAsync(overlay.SelectedPhysicalRect, SelectedLang));
    }

    private async Task RunOcrAsync(Func<Task<OcrResult>> work)
    {
        BtnCapture.IsEnabled = false;
        TxtStatus.Text = "Windows オフライン OCR で文字を解析中…";
        var res = await work();
        BtnCapture.IsEnabled = true;

        if (!res.Success)
        {
            TxtStatus.Text = $"OCR 失敗: {res.Error}";
            return;
        }

        TxtOutput.Text = res.Text;
        if (string.IsNullOrWhiteSpace(res.Text))
        {
            TxtStatus.Text = $"文字が検出されませんでした（言語: {res.Language}）";
            return;
        }

        if (ChkAutoCopy.IsChecked == true)
        {
            try { Clipboard.SetText(res.Text); } catch { }
            TxtStatus.Text = $"抽出完了（{res.Text.Length} 文字 / 言語: {res.Language}）— クリップボードにコピーしました。";
        }
        else
        {
            TxtStatus.Text = $"抽出完了（{res.Text.Length} 文字 / 言語: {res.Language}）";
        }
    }

    private async void BtnCapture_Click(object sender, RoutedEventArgs e) => await TriggerCaptureAsync();

    private async void BtnFromFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = "画像ファイル|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff;*.webp|すべてのファイル|*.*"
        };
        if (dlg.ShowDialog() == true)
        {
            await RunOcrAsync(() => ZenOcrEngine.RecognizeImageFileAsync(dlg.FileName, SelectedLang));
        }
    }

    private async void BtnFromClipboard_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!Clipboard.ContainsImage())
            {
                TxtStatus.Text = "クリップボードに画像が入っていません。";
                return;
            }
            var bmpSrc = Clipboard.GetImage();
            if (bmpSrc == null) return;

            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmpSrc));
            using var ms = new MemoryStream();
            enc.Save(ms);
            ms.Position = 0;
            using var bmp = new Bitmap(ms);
            await RunOcrAsync(() => ZenOcrEngine.RecognizeBitmapAsync(bmp, SelectedLang));
        }
        catch (Exception ex)
        {
            TxtStatus.Text = $"クリップボード読取エラー: {ex.Message}";
        }
    }

    private void Root_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Root_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0 && File.Exists(files[0]))
        {
            await RunOcrAsync(() => ZenOcrEngine.RecognizeImageFileAsync(files[0], SelectedLang));
        }
    }

    private void BtnCopy_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(TxtOutput.Text))
        {
            try
            {
                Clipboard.SetText(TxtOutput.Text);
                TxtStatus.Text = "テキストをクリップボードにコピーしました。";
            }
            catch { }
        }
    }

    private void BtnClear_Click(object sender, RoutedEventArgs e)
    {
        TxtOutput.Text = "";
        TxtStatus.Text = "クリアしました。";
    }
}
