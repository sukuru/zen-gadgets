using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Button = System.Windows.Controls.Button;
using UserControl = System.Windows.Controls.UserControl;

namespace ZenGadgets.Gadgets.Profiles;

public partial class ZenProfilesView : UserControl
{
    private sealed class ProfileRowVm
    {
        public ZenProfileItem Raw { get; init; } = null!;
        public string Name => Raw.Name;
        public string SummaryText
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(Raw.Description)) return Raw.Description;
                var parts = new List<string>();
                if (!string.IsNullOrWhiteSpace(Raw.AudioDeviceQuery)) parts.Add($"出力:{Raw.AudioDeviceQuery}");
                if (Raw.AppVolumes.Count > 0) parts.Add($"音量:{string.Join(",", Raw.AppVolumes.Select(a => $"{a.AppQuery}={a.VolumePercent}%"))}");
                if (Raw.AwakeAction != "none") parts.Add($"Awake:{Raw.AwakeAction}");
                if (Raw.ScreenAction != "none") parts.Add($"Screen:{Raw.ScreenAction}");
                if (Raw.TimerAction != "none") parts.Add($"Timer:{Raw.TimerAction}");
                if (Raw.DimBrightnessPercent.HasValue) parts.Add($"輝度:{Raw.DimBrightnessPercent}%");
                return parts.Count > 0 ? string.Join(" / ", parts) : "カスタムプロファイル";
            }
        }
    }

    private readonly ZenProfilesService _service;
    private readonly Func<ZenProfileItem, string> _executor;
    private string _editingId = "";

    public ZenProfilesView(ZenProfilesService service, Func<ZenProfileItem, string> executor)
    {
        InitializeComponent();
        _service = service;
        _executor = executor;
        _service.ItemsChanged += OnItemsChanged;
        Loaded += (_, _) =>
        {
            RefreshList();
            var first = _service.GetAll().FirstOrDefault();
            if (first != null) LoadIntoEditor(first);
        };
        Unloaded += (_, _) => _service.ItemsChanged -= OnItemsChanged;
    }

    private void OnItemsChanged() => Dispatcher.BeginInvoke(RefreshList);

    private void RefreshList()
    {
        ProfileList.ItemsSource = _service.GetAll().Select(p => new ProfileRowVm { Raw = p }).ToList();
    }

    private void LoadIntoEditor(ZenProfileItem item)
    {
        _editingId = item.Id;
        TxtName.Text = item.Name;
        TxtAudioDev.Text = item.AudioDeviceQuery;
        TxtAppVols.Text = string.Join(", ", item.AppVolumes.Select(a => $"{a.AppQuery}={a.VolumePercent}"));
        SelectComboByTag(CmbMute, item.MasterMuteAction);
        SelectComboByTag(CmbAwake, item.AwakeAction);
        SelectComboByTag(CmbScreen, item.ScreenAction);
        SelectComboByTag(CmbTimer, item.TimerAction);
        TxtDim.Text = item.DimBrightnessPercent?.ToString() ?? "";
        TxtLaunch.Text = item.LaunchItemQuery;
    }

    private static void SelectComboByTag(System.Windows.Controls.ComboBox cb, string tag)
    {
        foreach (ComboBoxItem ci in cb.Items)
        {
            if (string.Equals(ci.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                cb.SelectedItem = ci;
                return;
            }
        }
        cb.SelectedIndex = 0;
    }

    private void BtnNew_Click(object sender, RoutedEventArgs e)
    {
        LoadIntoEditor(new ZenProfileItem { Id = Guid.NewGuid().ToString("N")[..8], Name = "新規シーン" });
        TxtName.Focus();
        TxtName.SelectAll();
    }

    private void BtnEdit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is ZenProfileItem item)
            LoadIntoEditor(item);
    }

    private void BtnRun_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is ZenProfileItem item)
        {
            string summary = _executor(item);
            TxtStatus.Text = $"プロファイル「{item.Name}」を実行しました: {summary}";
        }
    }

    private void BtnDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is ZenProfileItem item)
        {
            _service.Delete(item.Id);
            TxtStatus.Text = $"削除しました: {item.Name}";
        }
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        string name = string.IsNullOrWhiteSpace(TxtName.Text) ? "無題プロファイル" : TxtName.Text.Trim();
        var rules = new List<AppVolumeRule>();
        foreach (var token in (TxtAppVols.Text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var kv = token.Split(new[] { '=', ':' }, 2, StringSplitOptions.TrimEntries);
            if (kv.Length == 2 && !string.IsNullOrWhiteSpace(kv[0]) && int.TryParse(kv[1], out int pct))
            {
                rules.Add(new AppVolumeRule { AppQuery = kv[0], VolumePercent = Math.Clamp(pct, 0, 100) });
            }
        }

        int? dim = int.TryParse(TxtDim.Text, out int dVal) ? Math.Clamp(dVal, 0, 100) : null;
        var item = new ZenProfileItem
        {
            Id = string.IsNullOrWhiteSpace(_editingId) ? Guid.NewGuid().ToString("N")[..8] : _editingId,
            Name = name,
            AudioDeviceQuery = (TxtAudioDev.Text ?? "").Trim(),
            MasterMuteAction = (CmbMute.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "none",
            AwakeAction = (CmbAwake.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "none",
            ScreenAction = (CmbScreen.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "none",
            TimerAction = (CmbTimer.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "none",
            AppVolumes = rules,
            DimBrightnessPercent = dim,
            LaunchItemQuery = (TxtLaunch.Text ?? "").Trim()
        };

        _service.AddOrUpdate(item);
        _editingId = item.Id;
        TxtStatus.Text = $"プロファイル「{item.Name}」を保存しました。";
    }
}
