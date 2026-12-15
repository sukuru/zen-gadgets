using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using ZenGadgets.Services;
using MessageBox = System.Windows.MessageBox;
using UserControl = System.Windows.Controls.UserControl;

namespace ZenGadgets.FileTidy;

public partial class FileTidyView : UserControl
{
    private readonly RuleStore _store;
    private readonly FileTidyEngine _engine;
    private readonly ZenSettingsService _settingsService;

    private readonly ObservableCollection<PlannedAction> _planItems = new();
    private readonly ObservableCollection<DuplicateRow> _dupItems = new();
    private readonly ObservableCollection<CleanupRow> _cleanItems = new();

    private string? _editingRuleId;
    private CancellationTokenSource? _opCts;

    public FileTidyView(ZenSettingsService settingsService)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _store = new RuleStore(settingsService.DataDirectory);
        _engine = new FileTidyEngine(_store);

        GridPlan.ItemsSource = _planItems;
        GridDup.ItemsSource = _dupItems;
        GridClean.ItemsSource = _cleanItems;

        string initialDir = settingsService.Current.LastTidyFolder;
        if (string.IsNullOrWhiteSpace(initialDir) || !Directory.Exists(initialDir))
            initialDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        TxtSourceDir.Text = initialDir;

        RefreshRulesGrid();
        RefreshHistoryGrid();
    }

    private void SetBusy(bool busy, string status)
    {
        TxtStatus.Text = status;
        PrgBusy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        BtnBuildPlan.IsEnabled = !busy;
        BtnScanDup.IsEnabled = !busy;
        BtnScanClean.IsEnabled = !busy;
    }

    private string? ValidateSourceDir()
    {
        string dir = TxtSourceDir.Text.Trim();
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            MessageBox.Show("存在する対象フォルダを指定してください。", "FileTidy", MessageBoxButton.OK, MessageBoxImage.Information);
            return null;
        }
        _settingsService.Current.LastTidyFolder = dir;
        _settingsService.Save();
        return dir;
    }

    private void BtnBrowseSource_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "整理するフォルダを選択" };
        if (Directory.Exists(TxtSourceDir.Text))
            dlg.InitialDirectory = TxtSourceDir.Text;
        if (dlg.ShowDialog() == true)
        {
            TxtSourceDir.Text = dlg.FolderName;
            _settingsService.Current.LastTidyFolder = dlg.FolderName;
            _settingsService.Save();
        }
    }

    private void BtnQuickFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button b) return;
        string target = b.Tag?.ToString() switch
        {
            "Downloads" => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            "Desktop" => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            "Documents" => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            _ => ""
        };
        if (Directory.Exists(target))
            TxtSourceDir.Text = target;
    }

    // ==================== TAB 1: Auto Organize ====================
    private async void BtnBuildPlan_Click(object sender, RoutedEventArgs e)
    {
        string? dir = ValidateSourceDir();
        if (dir == null) return;

        _opCts?.Cancel();
        _opCts = new CancellationTokenSource();
        var config = new SortConfig
        {
            SourceDir = dir,
            Mode = (SortMode)Math.Max(0, CmbSortMode.SelectedIndex),
            DateFormat = (DateFormat)Math.Max(0, CmbDateFormat.SelectedIndex),
            CollisionPolicy = (CollisionPolicy)Math.Max(0, CmbCollision.SelectedIndex),
            Recursive = ChkRecursive.IsChecked == true,
            IncludeHidden = ChkIncludeHidden.IsChecked == true,
            FallbackToCategory = ChkFallbackCat.IsChecked == true,
            RemoveEmptyDirs = ChkRemoveEmpty.IsChecked == true
        };

        SetBusy(true, "フォルダをスキャンして仕分けプレビューを作成中...");
        try
        {
            var plan = await _engine.BuildOrganizePlanAsync(config, _opCts.Token);
            _planItems.Clear();
            foreach (var item in plan) _planItems.Add(item);

            long totalBytes = plan.Sum(p => p.SizeBytes);
            TxtPlanSummary.Text = plan.Count > 0
                ? $"対象 {plan.Count} 件（計 {FormatHelper.FormatBytes(totalBytes)}）"
                : "移動が必要なファイルはありませんでした";
            BtnExecutePlan.IsEnabled = plan.Count > 0;
            SetBusy(false, $"プレビュー完了: {plan.Count} 件");
        }
        catch (OperationCanceledException) { SetBusy(false, "キャンセルされました"); }
        catch (Exception ex) { SetBusy(false, $"エラー: {ex.Message}"); }
    }

    private async void BtnExecutePlan_Click(object sender, RoutedEventArgs e)
    {
        var selected = _planItems.Where(p => p.Selected).ToList();
        if (selected.Count == 0)
        {
            MessageBox.Show("実行対象が選択されていません。", "FileTidy", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (MessageBox.Show($"{selected.Count} 件のファイルを整理します。よろしいですか？\n（実行後は「履歴 / Undo」から元に戻せます）",
            "FileTidy 実行確認", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        _opCts?.Cancel();
        _opCts = new CancellationTokenSource();
        SetBusy(true, $"整理を実行中 ({selected.Count} 件)...");

        try
        {
            var policy = (CollisionPolicy)Math.Max(0, CmbCollision.SelectedIndex);
            bool removeEmpty = ChkRemoveEmpty.IsChecked == true;
            string modeName = (CmbSortMode.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "自動仕分け";

            var res = await _engine.ExecutePlanAsync(selected, policy, removeEmpty, TxtSourceDir.Text.Trim(),
                $"{modeName}: {Path.GetFileName(TxtSourceDir.Text.Trim())}", _opCts.Token);

            _planItems.Clear();
            BtnExecutePlan.IsEnabled = false;
            RefreshHistoryGrid();
            TxtPlanSummary.Text = $"完了: 成功 {res.Succeeded} 件 / スキップ {res.Skipped} 件 / 失敗 {res.Failed} 件";
            SetBusy(false, TxtPlanSummary.Text);
        }
        catch (Exception ex) { SetBusy(false, $"エラー: {ex.Message}"); }
    }

    private void BtnPlanSelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var p in _planItems) p.Selected = true;
    }

    private void BtnPlanDeselectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var p in _planItems) p.Selected = false;
    }

    // ==================== TAB 2: Custom Rules ====================
    private void RefreshRulesGrid()
    {
        GridRules.ItemsSource = null;
        GridRules.ItemsSource = _store.Rules;
    }

    private void GridRules_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GridRules.SelectedItem is not OrganizeRule r) return;
        _editingRuleId = r.Id;
        TxtRuleName.Text = r.Name;
        TxtRuleExts.Text = string.Join(", ", r.Extensions);
        TxtRuleKeywords.Text = string.Join(", ", r.Keywords);
        TxtRuleRegex.Text = r.Regex;
        TxtRuleMinMb.Text = r.MinSizeMb?.ToString() ?? "";
        TxtRuleMinDays.Text = r.MinAgeDays?.ToString() ?? "";
        CmbRuleMatch.SelectedIndex = r.MatchAll ? 0 : 1;
        CmbRuleAction.SelectedIndex = (int)r.Action;
        TxtRuleDest.Text = r.Destination;
    }

    private void BtnRuleClear_Click(object sender, RoutedEventArgs e)
    {
        _editingRuleId = null;
        GridRules.SelectedItem = null;
        TxtRuleName.Text = "";
        TxtRuleExts.Text = "";
        TxtRuleKeywords.Text = "";
        TxtRuleRegex.Text = "";
        TxtRuleMinMb.Text = "";
        TxtRuleMinDays.Text = "";
        CmbRuleMatch.SelectedIndex = 0;
        CmbRuleAction.SelectedIndex = 0;
        TxtRuleDest.Text = "";
    }

    private void BtnRuleSave_Click(object sender, RoutedEventArgs e)
    {
        string name = string.IsNullOrWhiteSpace(TxtRuleName.Text) ? "無名ルール" : TxtRuleName.Text.Trim();
        var exts = TxtRuleExts.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => x.TrimStart('.').ToLowerInvariant()).Where(x => x.Length > 0).ToList();
        var kws = TxtRuleKeywords.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

        double? minMb = double.TryParse(TxtRuleMinMb.Text.Trim(), out double mb) ? mb : null;
        int? minDays = int.TryParse(TxtRuleMinDays.Text.Trim(), out int d) ? d : null;

        var existing = _editingRuleId != null ? _store.Rules.FirstOrDefault(r => r.Id == _editingRuleId) : null;
        if (existing == null)
        {
            existing = new OrganizeRule();
            _store.Rules.Add(existing);
        }

        existing.Name = name;
        existing.Extensions = exts;
        existing.Keywords = kws;
        existing.Regex = TxtRuleRegex.Text.Trim();
        existing.MinSizeMb = minMb;
        existing.MinAgeDays = minDays;
        existing.MatchAll = CmbRuleMatch.SelectedIndex == 0;
        existing.Action = (FileActionType)Math.Max(0, CmbRuleAction.SelectedIndex);
        existing.Destination = TxtRuleDest.Text.Trim();

        _store.SaveRules();
        RefreshRulesGrid();
        TxtStatus.Text = $"ルール「{name}」を保存しました";
    }

    private void BtnRuleUp_Click(object sender, RoutedEventArgs e)
    {
        int idx = GridRules.SelectedIndex;
        if (idx <= 0) return;
        (_store.Rules[idx - 1], _store.Rules[idx]) = (_store.Rules[idx], _store.Rules[idx - 1]);
        _store.SaveRules();
        RefreshRulesGrid();
        GridRules.SelectedIndex = idx - 1;
    }

    private void BtnRuleDown_Click(object sender, RoutedEventArgs e)
    {
        int idx = GridRules.SelectedIndex;
        if (idx < 0 || idx >= _store.Rules.Count - 1) return;
        (_store.Rules[idx + 1], _store.Rules[idx]) = (_store.Rules[idx], _store.Rules[idx + 1]);
        _store.SaveRules();
        RefreshRulesGrid();
        GridRules.SelectedIndex = idx + 1;
    }

    private void BtnRuleDelete_Click(object sender, RoutedEventArgs e)
    {
        if (GridRules.SelectedItem is not OrganizeRule r) return;
        _store.Rules.Remove(r);
        _store.SaveRules();
        RefreshRulesGrid();
        BtnRuleClear_Click(sender, e);
        TxtStatus.Text = $"ルール「{r.Name}」を削除しました";
    }

    private void BtnRuleImport_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "JSON Files (*.json)|*.json" };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                int n = _store.ImportRules(dlg.FileName);
                RefreshRulesGrid();
                TxtStatus.Text = $"{n} 件のルールを読み込みました";
            }
            catch (Exception ex) { MessageBox.Show($"読み込みエラー: {ex.Message}", "FileTidy"); }
        }
    }

    private void BtnRuleExport_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "JSON Files (*.json)|*.json", FileName = "filetidy_rules.json" };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                _store.ExportRules(dlg.FileName);
                TxtStatus.Text = "ルールを JSON エクスポートしました";
            }
            catch (Exception ex) { MessageBox.Show($"出力エラー: {ex.Message}", "FileTidy"); }
        }
    }

    // ==================== TAB 3: Duplicates ====================
    private async void BtnScanDup_Click(object sender, RoutedEventArgs e)
    {
        string? dir = ValidateSourceDir();
        if (dir == null) return;

        _opCts?.Cancel();
        _opCts = new CancellationTokenSource();
        var prog = new Progress<string>(msg => TxtStatus.Text = msg);
        SetBusy(true, "重複ファイルをスキャン中...");

        try
        {
            var rows = await _engine.FindDuplicatesAsync(dir, ChkRecursive.IsChecked == true, ChkIncludeHidden.IsChecked == true,
                DuplicateKeepPolicy.Newest, prog, _opCts.Token);

            _dupItems.Clear();
            foreach (var r in rows) _dupItems.Add(r);

            int groups = rows.Select(r => r.GroupIndex).Distinct().Count();
            long reclaim = rows.Where(r => r.Selected).Sum(r => r.SizeBytes);
            TxtDupSummary.Text = groups > 0
                ? $"重複 {groups} グループ / 削減可能見込み {FormatHelper.FormatBytes(reclaim)}"
                : "重複ファイルは見つかりませんでした";
            BtnDupQuarantine.IsEnabled = rows.Count > 0;
            BtnDupTrash.IsEnabled = rows.Count > 0;
            SetBusy(false, TxtDupSummary.Text);
        }
        catch (OperationCanceledException) { SetBusy(false, "キャンセルされました"); }
        catch (Exception ex) { SetBusy(false, $"エラー: {ex.Message}"); }
    }

    private void BtnDupPolicy_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button b && int.TryParse(b.Tag?.ToString(), out int p))
            FileTidyEngine.ApplyKeepPolicy(_dupItems, (DuplicateKeepPolicy)p);
    }

    private Task HandleDuplicateActionAsync(bool toTrash) => ExecuteDuplicateCleanupAsync(toTrash);

    private async void BtnDupQuarantine_Click(object sender, RoutedEventArgs e) => await HandleDuplicateActionAsync(false);
    private async void BtnDupTrash_Click(object sender, RoutedEventArgs e) => await HandleDuplicateActionAsync(true);

    private async Task ExecuteDuplicateCleanupAsync(bool toTrash)
    {
        // Safety check: never allow deleting every file in any duplicate group!
        foreach (var grp in _dupItems.GroupBy(r => r.GroupIndex))
        {
            if (grp.All(r => r.Selected))
            {
                MessageBox.Show($"グループ #{grp.Key} のすべてのファイルが選択されています。安全のため各グループ最低 1 つは残してください。",
                    "FileTidy 安全チェック", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        var targets = _dupItems.Where(r => r.Selected).ToList();
        if (targets.Count == 0) return;

        string actionName = toTrash ? "ゴミ箱へ移動" : "隔離フォルダへ移動（Undo可能）";
        if (MessageBox.Show($"{targets.Count} 件（{FormatHelper.FormatBytes(targets.Sum(t => t.SizeBytes))}）を{actionName}しますか？",
            "重複ファイル整理", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        _opCts?.Cancel();
        _opCts = new CancellationTokenSource();
        SetBusy(true, $"{actionName}を実行中...");

        var res = await _engine.QuarantineOrTrashFilesAsync(
            targets.Select(t => t.FullPath), TxtSourceDir.Text.Trim(), toTrash,
            "_ZenDuplicates", $"重複整理({targets.Count}件)", _opCts.Token);

        foreach (var t in targets) _dupItems.Remove(t);
        RefreshHistoryGrid();
        SetBusy(false, $"完了: 成功 {res.Succeeded} 件（{FormatHelper.FormatBytes(res.ProcessedBytes)} 解放）");
    }

    // ==================== TAB 4: Cleanup ====================
    private async void BtnScanClean_Click(object sender, RoutedEventArgs e)
    {
        string? dir = ValidateSourceDir();
        if (dir == null) return;

        double? minMb = double.TryParse(TxtCleanMb.Text.Trim(), out double mb) ? mb : null;
        int? minDays = int.TryParse(TxtCleanDays.Text.Trim(), out int d) ? d : null;
        bool matchAll = CmbCleanLogic.SelectedIndex == 1;

        _opCts?.Cancel();
        _opCts = new CancellationTokenSource();
        SetBusy(true, "大容量・古いファイルを検索中...");

        try
        {
            var rows = await _engine.FindCleanupCandidatesAsync(dir, ChkRecursive.IsChecked == true, ChkIncludeHidden.IsChecked == true,
                minMb, minDays, matchAll, _opCts.Token);

            _cleanItems.Clear();
            foreach (var r in rows) _cleanItems.Add(r);

            TxtCleanSummary.Text = rows.Count > 0
                ? $"候補 {rows.Count} 件（計 {FormatHelper.FormatBytes(rows.Sum(r => r.SizeBytes))}）"
                : "条件に合うファイルは見つかりませんでした";
            BtnCleanArchive.IsEnabled = rows.Count > 0;
            BtnCleanTrash.IsEnabled = rows.Count > 0;
            SetBusy(false, TxtCleanSummary.Text);
        }
        catch (Exception ex) { SetBusy(false, $"エラー: {ex.Message}"); }
    }

    private async void BtnCleanArchive_Click(object sender, RoutedEventArgs e) => await ExecuteCleanupAsync(false);
    private async void BtnCleanTrash_Click(object sender, RoutedEventArgs e) => await ExecuteCleanupAsync(true);

    private async Task ExecuteCleanupAsync(bool toTrash)
    {
        var targets = _cleanItems.Where(r => r.Selected).ToList();
        if (targets.Count == 0)
        {
            MessageBox.Show("対象ファイルにチェックを入れてください。", "FileTidy", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string actionName = toTrash ? "ゴミ箱へ移動" : "アーカイブへ移動（Undo可能）";
        if (MessageBox.Show($"{targets.Count} 件（{FormatHelper.FormatBytes(targets.Sum(t => t.SizeBytes))}）を{actionName}しますか？",
            "ファイル掃除", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        _opCts?.Cancel();
        _opCts = new CancellationTokenSource();
        SetBusy(true, $"{actionName}を実行中...");

        var res = await _engine.QuarantineOrTrashFilesAsync(
            targets.Select(t => t.FullPath), TxtSourceDir.Text.Trim(), toTrash,
            "_ZenArchive", $"大容量・古いファイル掃除({targets.Count}件)", _opCts.Token);

        foreach (var t in targets) _cleanItems.Remove(t);
        RefreshHistoryGrid();
        SetBusy(false, $"完了: 成功 {res.Succeeded} 件（{FormatHelper.FormatBytes(res.ProcessedBytes)}）");
    }

    // ==================== TAB 5: Undo ====================
    private void RefreshHistoryGrid()
    {
        GridHistory.ItemsSource = null;
        GridHistory.ItemsSource = _store.History;
    }

    private async void BtnUndoSelected_Click(object sender, RoutedEventArgs e)
    {
        if (GridHistory.SelectedItem is not UndoBatch batch)
        {
            MessageBox.Show("元に戻す履歴を選択してください。", "FileTidy", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (batch.Undone)
        {
            MessageBox.Show("このバッチはすでに復元済みです。", "FileTidy", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (MessageBox.Show($"「{batch.Description}」（{batch.Records.Count} 件）を元の場所へ復元しますか？",
            "Undo 確認", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        _opCts?.Cancel();
        _opCts = new CancellationTokenSource();
        SetBusy(true, "ファイルを元の場所へ復元中...");

        var res = await _engine.UndoBatchAsync(batch, _opCts.Token);
        RefreshHistoryGrid();
        SetBusy(false, $"復元完了: 成功 {res.Succeeded} 件 / スキップ {res.Skipped} 件 / 失敗 {res.Failed} 件");
    }
}
