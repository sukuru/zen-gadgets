using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using DataFormats = System.Windows.DataFormats;
using DragDropEffects = System.Windows.DragDropEffects;
using DragEventArgs = System.Windows.DragEventArgs;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using UserControl = System.Windows.Controls.UserControl;

namespace ZenGadgets.Gadgets.Snap;

public partial class ZenSnapView : UserControl
{
    private sealed class SnapQueueRow
    {
        public string SourcePath { get; init; } = "";
        public string FileName { get; init; } = "";
        public string OriginalInfo { get; set; } = "";
        public string OutputInfo { get; set; } = "—";
        public string StatusText { get; set; } = "待機中";
    }

    private readonly ObservableCollection<SnapQueueRow> _rows = new();
    private string? _lastOutputDir;

    public ZenSnapView()
    {
        InitializeComponent();
        GridFiles.ItemsSource = _rows;
    }

    private void AddPaths(IEnumerable<string> paths)
    {
        var existing = new HashSet<string>(_rows.Select(r => r.SourcePath), StringComparer.OrdinalIgnoreCase);
        int added = 0;

        foreach (var raw in paths)
        {
            IEnumerable<string> files = Directory.Exists(raw)
                ? Directory.EnumerateFiles(raw).Where(ZenSnapEngine.IsSupportedImage)
                : (File.Exists(raw) && ZenSnapEngine.IsSupportedImage(raw) ? new[] { raw } : Array.Empty<string>());

            foreach (var f in files)
            {
                if (!existing.Add(f)) continue;
                var fi = new FileInfo(f);
                var (w, h) = ZenSnapEngine.ProbeDimensions(f);
                string dim = (w > 0 && h > 0) ? $"{w}×{h} / " : "";
                _rows.Add(new SnapQueueRow
                {
                    SourcePath = f,
                    FileName = fi.Name,
                    OriginalInfo = $"{dim}{ZenSnapEngine.FormatBytes(fi.Length)}"
                });
                added++;
            }
        }

        DropHint.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TxtStatus.Text = added > 0
            ? $"{added} 件追加しました（合計 {_rows.Count} 件）。設定を選んで「一括変換を実行」を押してください。"
            : $"待機中: {_rows.Count} 件";
    }

    private void Root_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Root_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            AddPaths(files);
        }
    }

    private void BtnAddFiles_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Multiselect = true,
            Filter = "画像ファイル|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.tif;*.tiff;*.gif|すべてのファイル|*.*"
        };
        if (dlg.ShowDialog() == true)
        {
            AddPaths(dlg.FileNames);
        }
    }

    private void BtnClear_Click(object sender, RoutedEventArgs e)
    {
        _rows.Clear();
        DropHint.Visibility = Visibility.Visible;
        BtnOpenOut.Visibility = Visibility.Collapsed;
        TxtStatus.Text = "一覧をクリアしました。";
    }

    private void BtnPickOutDir_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "変換後の画像を保存するフォルダを選択（空欄なら _ZenSnap に保存）"
        };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            TxtOutDir.Text = dlg.SelectedPath;
        }
    }

    private void CmbFormat_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PanelQuality == null) return;
        string fmt = (CmbFormat.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "jpg";
        PanelQuality.Visibility = fmt == "jpg" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SldQuality_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtQuality != null)
            TxtQuality.Text = $"{(int)Math.Round(SldQuality.Value)}%";
    }

    private async void BtnRun_Click(object sender, RoutedEventArgs e)
    {
        if (_rows.Count == 0)
        {
            TxtStatus.Text = "変換する画像を先に追加してください。";
            return;
        }

        string fmt = (CmbFormat.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "jpg";
        int maxEdge = int.TryParse((CmbMaxEdge.SelectedItem as ComboBoxItem)?.Tag?.ToString(), out var m) ? m : 1920;
        var opts = new SnapOptions
        {
            Format = fmt,
            JpegQuality = (int)Math.Round(SldQuality.Value),
            MaxEdge = maxEdge,
            StripMetadata = ChkStripExif.IsChecked == true,
            OutputDirectory = string.IsNullOrWhiteSpace(TxtOutDir.Text) ? null : TxtOutDir.Text.Trim()
        };

        BtnRun.IsEnabled = false;
        TxtStatus.Text = $"{_rows.Count} 件の画像を変換中…";

        var targets = _rows.Select(r => r.SourcePath).ToList();
        var batch = await Task.Run(() => ZenSnapEngine.ConvertBatch(targets, opts));

        for (int i = 0; i < Math.Min(_rows.Count, batch.Items.Count); i++)
        {
            var res = batch.Items[i];
            if (res.Success)
            {
                double pct = res.OriginalBytes > 0
                    ? (1.0 - (double)res.OutputBytes / res.OriginalBytes) * 100.0
                    : 0;
                _rows[i].OutputInfo = $"{res.OutputWidth}×{res.OutputHeight} / {ZenSnapEngine.FormatBytes(res.OutputBytes)}";
                _rows[i].StatusText = pct >= 0 ? $"完了 (-{pct:0.#}%)" : $"完了 (+{-pct:0.#}%)";
                _lastOutputDir = Path.GetDirectoryName(res.OutputPath);
            }
            else
            {
                _rows[i].StatusText = $"失敗: {res.Error}";
            }
        }
        GridFiles.Items.Refresh();
        BtnRun.IsEnabled = true;

        if (!string.IsNullOrEmpty(_lastOutputDir) && Directory.Exists(_lastOutputDir))
            BtnOpenOut.Visibility = Visibility.Visible;

        double totalPct = batch.TotalOriginalBytes > 0
            ? (1.0 - (double)batch.TotalOutputBytes / batch.TotalOriginalBytes) * 100.0
            : 0;
        TxtStatus.Text = $"変換完了: 成功 {batch.SucceededCount} 件 / 失敗 {batch.FailedCount} 件"
            + $"（{ZenSnapEngine.FormatBytes(batch.TotalOriginalBytes)} → {ZenSnapEngine.FormatBytes(batch.TotalOutputBytes)} / {totalPct:0.#}% 削減）";
    }

    private void BtnOpenOut_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_lastOutputDir) && Directory.Exists(_lastOutputDir))
        {
            Process.Start(new ProcessStartInfo { FileName = _lastOutputDir, UseShellExecute = true });
        }
    }
}
