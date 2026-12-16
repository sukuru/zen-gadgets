using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Button = System.Windows.Controls.Button;
using UserControl = System.Windows.Controls.UserControl;

namespace ZenGadgets.Gadgets.Grid;

public partial class ZenGridView : UserControl
{
    private sealed class PresetVm
    {
        public GridLayoutPreset Raw { get; init; } = null!;
        public string Name => Raw.Name;
        public string MetaText => $"{Raw.Windows.Count} ウィンドウ記憶 · {Raw.SavedAt:MM/dd HH:mm}";
    }

    private sealed class MonitorChoice
    {
        public string? DeviceName { get; init; }
        public string Label { get; init; } = "";
        public override string ToString() => Label;
    }

    public ZenGridView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            LoadMonitorChoices();
            RefreshAll();
        };
    }

    private void LoadMonitorChoices()
    {
        var choices = new List<MonitorChoice> { new() { DeviceName = null, Label = "ウィンドウがある現在のモニター" } };
        foreach (var sc in System.Windows.Forms.Screen.AllScreens)
        {
            string shortName = sc.DeviceName.Replace(@"\\.\", "");
            choices.Add(new MonitorChoice
            {
                DeviceName = sc.DeviceName,
                Label = $"{shortName} ({sc.Bounds.Width}×{sc.Bounds.Height}{(sc.Primary ? " ★" : "")})"
            });
        }
        CmbMonitor.ItemsSource = choices;
        CmbMonitor.SelectedIndex = 0;
    }

    private void RefreshAll()
    {
        var wins = ZenGridEngine.ListWindows();
        GridWindows.ItemsSource = wins;
        if (wins.Count > 0 && GridWindows.SelectedItem == null)
            GridWindows.SelectedIndex = 0;

        var presets = ZenGridEngine.LoadPresets();
        PresetList.ItemsSource = presets.Select(p => new PresetVm { Raw = p }).ToList();
        TxtStatus.Text = $"開いているウィンドウ {wins.Count} 件 / 保存済み配置プリセット {presets.Count} 件";
    }

    private void BtnRefresh_Click(object sender, RoutedEventArgs e) => RefreshAll();

    private void BtnSnap_Click(object sender, RoutedEventArgs e)
    {
        if (GridWindows.SelectedItem is not GridWindowInfo win)
        {
            TxtStatus.Text = "左の一覧から対象ウィンドウを選択してください。";
            return;
        }
        string zone = (sender as Button)?.Tag?.ToString() ?? "left";
        string? dev = (CmbMonitor.SelectedItem as MonitorChoice)?.DeviceName;
        bool ok = ZenGridEngine.SnapWindow(win.Handle, zone, dev);
        TxtStatus.Text = ok ? $"「{win.Title}」を [{zone}] に配置しました。" : "ウィンドウの移動に失敗しました。";
        RefreshAll();
    }

    private void BtnSavePreset_Click(object sender, RoutedEventArgs e)
    {
        var preset = ZenGridEngine.CaptureCurrentPreset(TxtPresetName.Text);
        TxtPresetName.Text = "";
        RefreshAll();
        TxtStatus.Text = $"配置プリセット「{preset.Name}」を保存しました（{preset.Windows.Count} ウィンドウ）。";
    }

    private void BtnApplyPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is GridLayoutPreset preset)
        {
            int moved = ZenGridEngine.ApplyPreset(preset);
            TxtStatus.Text = $"プリセット「{preset.Name}」を復元しました（{moved} ウィンドウ移動）。";
            RefreshAll();
        }
    }

    private void BtnDeletePreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is GridLayoutPreset preset)
        {
            var all = ZenGridEngine.LoadPresets();
            all.RemoveAll(p => p.Id == preset.Id);
            ZenGridEngine.SavePresets(all);
            RefreshAll();
            TxtStatus.Text = $"プリセット「{preset.Name}」を削除しました。";
        }
    }
}
