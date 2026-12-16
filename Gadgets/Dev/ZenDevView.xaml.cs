using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Clipboard = System.Windows.Clipboard;
using DataFormats = System.Windows.DataFormats;
using DragDropEffects = System.Windows.DragDropEffects;
using DragEventArgs = System.Windows.DragEventArgs;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using UserControl = System.Windows.Controls.UserControl;

namespace ZenGadgets.Gadgets.Dev;

public partial class ZenDevView : UserControl
{
    public ZenDevView()
    {
        InitializeComponent();
    }

    private void TxtInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        string t = TxtInput.Text ?? "";
        int lines = string.IsNullOrEmpty(t) ? 0 : t.Count(c => c == '\n') + 1;
        TxtInputCount.Text = $"{t.Length:N0} 文字 / {lines:N0} 行";
    }

    private void BtnJsonPretty_Click(object sender, RoutedEventArgs e)
    {
        var (ok, res) = ZenDevEngine.FormatJson(TxtInput.Text, minify: false);
        TxtOutput.Text = res;
        TxtStatus.Text = ok ? "JSON を整形しました。" : res;
    }

    private void BtnJsonMinify_Click(object sender, RoutedEventArgs e)
    {
        var (ok, res) = ZenDevEngine.FormatJson(TxtInput.Text, minify: true);
        TxtOutput.Text = res;
        TxtStatus.Text = ok ? "JSON を圧縮しました。" : res;
    }

    private void BtnB64Enc_Click(object sender, RoutedEventArgs e)
    {
        TxtOutput.Text = ZenDevEngine.EncodeBase64(TxtInput.Text);
        TxtStatus.Text = "Base64 エンコードしました。";
    }

    private void BtnB64Dec_Click(object sender, RoutedEventArgs e)
    {
        var (ok, res) = ZenDevEngine.DecodeBase64(TxtInput.Text);
        TxtOutput.Text = res;
        TxtStatus.Text = ok ? "Base64 デコードしました。" : res;
    }

    private void BtnUrlEnc_Click(object sender, RoutedEventArgs e)
    {
        TxtOutput.Text = ZenDevEngine.EncodeUrl(TxtInput.Text);
        TxtStatus.Text = "URL エンコードしました。";
    }

    private void BtnUrlDec_Click(object sender, RoutedEventArgs e)
    {
        var (ok, res) = ZenDevEngine.DecodeUrl(TxtInput.Text);
        TxtOutput.Text = res;
        TxtStatus.Text = ok ? "URL デコードしました。" : res;
    }

    private void BtnTextHash_Click(object sender, RoutedEventArgs e)
    {
        TxtOutput.Text = ZenDevEngine.ComputeTextHashes(TxtInput.Text);
        TxtStatus.Text = "テキストの SHA-256 / SHA-1 / MD5 を計算しました。";
    }

    private void BtnTimestamp_Click(object sender, RoutedEventArgs e)
    {
        TxtOutput.Text = ZenDevEngine.ConvertTimestamp(TxtInput.Text);
        TxtStatus.Text = "日時 / Unix タイムスタンプを変換しました。";
    }

    private void BtnSortLines_Click(object sender, RoutedEventArgs e)
    {
        TxtOutput.Text = ZenDevEngine.SortLines(TxtInput.Text);
        TxtStatus.Text = "行をソートしました。";
    }

    private void BtnDedupLines_Click(object sender, RoutedEventArgs e)
    {
        TxtOutput.Text = ZenDevEngine.DeduplicateLines(TxtInput.Text);
        TxtStatus.Text = "重複行を削除しました。";
    }

    private void BtnSwap_Click(object sender, RoutedEventArgs e)
    {
        TxtInput.Text = TxtOutput.Text;
        TxtStatus.Text = "出力を入力へ入れ替えました。";
    }

    private void BtnCopyOut_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(TxtOutput.Text))
        {
            try { Clipboard.SetText(TxtOutput.Text); TxtStatus.Text = "出力をクリップボードにコピーしました。"; } catch { }
        }
    }

    private void BtnPickFileHash_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "すべてのファイル|*.*" };
        if (dlg.ShowDialog() == true)
        {
            var (_, _, _, _, _, report) = ZenDevEngine.ComputeFileHashes(dlg.FileName);
            TxtOutput.Text = report;
            TxtStatus.Text = $"ファイルのハッシュを計算しました: {Path.GetFileName(dlg.FileName)}";
        }
    }

    private void Root_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Root_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0 && File.Exists(files[0]))
        {
            var (_, _, _, _, _, report) = ZenDevEngine.ComputeFileHashes(files[0]);
            TxtOutput.Text = report;
            TxtStatus.Text = $"ファイルのハッシュを計算しました: {Path.GetFileName(files[0])}";
        }
    }
}
