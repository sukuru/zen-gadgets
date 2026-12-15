using System.Collections.ObjectModel;
using System.Windows;
using ZenGadgets.Services;
using MessageBox = System.Windows.MessageBox;
using UserControl = System.Windows.Controls.UserControl;

namespace ZenGadgets.Gadgets.Clean;

public partial class ZenCleanView : UserControl
{
    private readonly ObservableCollection<CleanTargetItem> _items = new();
    private CancellationTokenSource? _cts;

    public ZenCleanView()
    {
        InitializeComponent();
        GridTargets.ItemsSource = _items;
        Loaded += (_, _) => { if (_items.Count == 0) _ = RunScanAsync(); };
    }

    private void SetBusy(bool busy, string msg)
    {
        TxtStatus.Text = msg;
        PrgBusy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        BtnScan.IsEnabled = !busy;
        BtnCleanNow.IsEnabled = !busy && _items.Any(i => i.Selected && i.SizeBytes > 0);
    }

    private void UpdateTotals()
    {
        long bytes = _items.Where(i => i.Selected).Sum(i => i.SizeBytes);
        long files = _items.Where(i => i.Selected).Sum(i => i.FileCount);
        TxtReclaimSize.Text = FormatHelper.FormatBytes(bytes);
        TxtReclaimCount.Text = $"({files:N0} 件)";
        BtnCleanNow.IsEnabled = BtnScan.IsEnabled && bytes > 0;
    }

    private async Task RunScanAsync()
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        SetBusy(true, "削除可能な一時ファイル・キャッシュをスキャン中...");
        TxtReclaimSize.Text = "スキャン中...";
        TxtReclaimCount.Text = "";

        try
        {
            var scanned = await ZenCleanEngine.ScanAsync(_cts.Token);
            _items.Clear();
            foreach (var item in scanned)
            {
                item.PropertyChanged += (_, _) => UpdateTotals();
                _items.Add(item);
            }
            UpdateTotals();
            SetBusy(false, "スキャン完了 — 内容を確認してクリーンアップを実行してください");
        }
        catch (OperationCanceledException) { SetBusy(false, "キャンセルされました"); }
        catch (Exception ex) { SetBusy(false, $"エラー: {ex.Message}"); }
    }

    private void BtnScan_Click(object sender, RoutedEventArgs e) => _ = RunScanAsync();

    private async void BtnCleanNow_Click(object sender, RoutedEventArgs e)
    {
        var selected = _items.Where(i => i.Selected && (i.SizeBytes > 0 || i.FileCount > 0)).ToList();
        if (selected.Count == 0) return;

        long totalBytes = selected.Sum(i => i.SizeBytes);
        if (MessageBox.Show($"選択した {selected.Count} カテゴリ（見込み {FormatHelper.FormatBytes(totalBytes)}）をクリーンアップしますか？\n（使用中のファイルは安全にスキップされます）",
            "Zen Clean", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        SetBusy(true, "クリーンアップを実行中...");

        try
        {
            var res = await ZenCleanEngine.CleanAsync(selected, _cts.Token);
            SetBusy(false, $"完了！ {FormatHelper.FormatBytes(res.FreedBytes)} を解放しました（削除 {res.DeletedFiles:N0} 件 / 使用中スキップ {res.SkippedLocked:N0} 件）");
            await RunScanAsync();
            TxtStatus.Text = $"完了！ {FormatHelper.FormatBytes(res.FreedBytes)} を解放しました（削除 {res.DeletedFiles:N0} 件 / 使用中スキップ {res.SkippedLocked:N0} 件）";
        }
        catch (Exception ex) { SetBusy(false, $"エラー: {ex.Message}"); }
    }
}
