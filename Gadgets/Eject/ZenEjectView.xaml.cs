using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using ZenGadgets.Services;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using MessageBox = System.Windows.MessageBox;
using UserControl = System.Windows.Controls.UserControl;

namespace ZenGadgets.Gadgets.Eject;

public partial class ZenEjectView : UserControl
{
    private readonly ZenSettingsService _settingsService;
    private UsbDriveInfo? _lastFailedDrive;

    private static readonly SolidColorBrush BrushGreen = Freeze(Color.FromRgb(52, 211, 153));
    private static readonly SolidColorBrush BrushAmber = Freeze(Color.FromRgb(251, 191, 36));
    private static readonly SolidColorBrush BrushRed = Freeze(Color.FromRgb(248, 113, 113));

    private sealed class DriveCardVm
    {
        public UsbDriveInfo Raw { get; init; } = null!;
        public string DriveLetter => Raw.DriveLetter;
        public string BusName => Raw.BusName;
        public string DisplayTitle { get; init; } = "";
        public string SubInfo { get; init; } = "";
        public double BarWidth { get; init; }
        public Brush BarBrush { get; init; } = BrushGreen;
        public bool IsHidden { get; init; }
        public double CardOpacity => IsHidden ? 0.55 : 1.0;
        public Visibility HiddenBadgeVisibility => IsHidden ? Visibility.Visible : Visibility.Collapsed;
        public string HideButtonText => IsHidden ? "再表示" : "隠す";
    }

    public ZenEjectView(ZenSettingsService settingsService)
    {
        InitializeComponent();
        _settingsService = settingsService;
        RefreshDrives();
    }

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public async void RefreshDrives()
    {
        TxtStatus.Text = "USB / 外付けドライブをスキャン中...";
        var drives = await Task.Run(UsbEjectEngine.GetEjectableDrives);
        var s = _settingsService.Current;
        bool showHidden = ChkShowHidden.IsChecked == true;

        var cards = new List<DriveCardVm>();
        foreach (var d in drives)
        {
            bool hidden = s.EjectHiddenDrives.Contains(d.DriveLetter, StringComparer.OrdinalIgnoreCase);
            if (hidden && !showHidden) continue;

            string title = s.EjectDriveAliases.TryGetValue(d.DriveLetter, out string? alias) && !string.IsNullOrWhiteSpace(alias)
                ? $"{alias} ({d.ModelName})"
                : (string.IsNullOrWhiteSpace(d.VolumeLabel) ? d.ModelName : $"{d.VolumeLabel} — {d.ModelName}");

            double pct = d.UsedPercent;
            cards.Add(new DriveCardVm
            {
                Raw = d,
                DisplayTitle = title,
                SubInfo = d.TotalGb > 0
                    ? $"空き {d.FreeGb:0.1} GB / 全 {d.TotalGb:0.1} GB（使用率 {pct:0}%）"
                    : "メディア未挿入または容量不明",
                BarWidth = Math.Clamp(pct / 100.0, 0, 1) * 260.0,
                BarBrush = pct >= 90 ? BrushRed : (pct >= 78 ? BrushAmber : BrushGreen),
                IsHidden = hidden
            });
        }

        DriveCards.ItemsSource = cards;
        EmptyState.Visibility = cards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TxtStatus.Text = cards.Count > 0 ? $"{cards.Count} 台のドライブを検出しました" : "取り外し可能な USB ドライブは見つかりませんでした";
    }

    private void BtnRefresh_Click(object sender, RoutedEventArgs e)
    {
        BlockerPanel.Visibility = Visibility.Collapsed;
        RefreshDrives();
    }

    private void ChkShowHidden_Click(object sender, RoutedEventArgs e) => RefreshDrives();

    private void BtnOpenDrive_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button b && b.Tag is DriveCardVm vm)
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", vm.Raw.RootPath) { UseShellExecute = true }); } catch { }
        }
    }

    private void BtnRenameDrive_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button b || b.Tag is not DriveCardVm vm) return;

        _settingsService.Current.EjectDriveAliases.TryGetValue(vm.DriveLetter, out string? current);
        string? input = PromptSimpleInput($"{vm.DriveLetter} の表示名（別名）", "空欄でリセットされます。", current ?? "");
        if (input == null) return;

        if (string.IsNullOrWhiteSpace(input))
            _settingsService.Current.EjectDriveAliases.Remove(vm.DriveLetter);
        else
            _settingsService.Current.EjectDriveAliases[vm.DriveLetter] = input.Trim();

        _settingsService.Save();
        RefreshDrives();
    }

    private void BtnToggleHide_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button b || b.Tag is not DriveCardVm vm) return;
        var list = _settingsService.Current.EjectHiddenDrives;
        if (vm.IsHidden)
            list.RemoveAll(x => x.Equals(vm.DriveLetter, StringComparison.OrdinalIgnoreCase));
        else if (!list.Contains(vm.DriveLetter, StringComparer.OrdinalIgnoreCase))
            list.Add(vm.DriveLetter);

        _settingsService.Save();
        RefreshDrives();
    }

    private async void BtnEjectDrive_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button b || b.Tag is not DriveCardVm vm) return;
        await TryEjectAsync(vm.Raw);
    }

    private async Task TryEjectAsync(UsbDriveInfo drive)
    {
        TxtStatus.Text = $"{drive.DriveLetter} を安全に取り外し中...";
        BlockerPanel.Visibility = Visibility.Collapsed;

        var res = await Task.Run(() => UsbEjectEngine.EjectDrive(drive));
        TxtStatus.Text = res.Message;

        if (res.Success)
        {
            _lastFailedDrive = null;
            RefreshDrives();
        }
        else
        {
            _lastFailedDrive = drive;
            if (res.LockingProcesses.Count > 0)
            {
                TxtBlockerHeader.Text = $"{drive.DriveLetter} を使用中のアプリ（{res.LockingProcesses.Count} 件）";
                BlockerList.ItemsSource = res.LockingProcesses;
                BlockerPanel.Visibility = Visibility.Visible;
            }
        }
    }

    private async void BtnRetryEject_Click(object sender, RoutedEventArgs e)
    {
        if (_lastFailedDrive != null)
            await TryEjectAsync(_lastFailedDrive);
    }

    private void BtnKillBlocker_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button b || b.Tag is not LockingProcessInfo info) return;
        if (MessageBox.Show($"「{info.Name}」(PID: {info.Pid}) を終了しますか？\n未保存のデータがある場合は先に保存してください。",
            "Zen Eject", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        try
        {
            using var p = Process.GetProcessById(info.Pid);
            if (!p.CloseMainWindow() || !p.WaitForExit(1500))
                p.Kill();
            TxtStatus.Text = $"{info.Name} を終了しました。「再試行して取り外す」を押してください。";
        }
        catch (Exception ex)
        {
            TxtStatus.Text = $"終了できませんでした: {ex.Message}";
        }
    }

    private static string? PromptSimpleInput(string title, string hint, string initial)
    {
        var win = new Window
        {
            Title = title,
            Width = 360,
            Height = 165,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush(Color.FromRgb(13, 20, 34)),
            Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249))
        };

        var panel = new System.Windows.Controls.StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new System.Windows.Controls.TextBlock { Text = hint, Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), FontSize = 11.5, Margin = new Thickness(0, 0, 0, 8) });
        var tb = new System.Windows.Controls.TextBox { Text = initial, Padding = new Thickness(6, 4, 6, 4), Background = new SolidColorBrush(Color.FromRgb(15, 23, 38)), Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249)), BorderBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248)) };
        panel.Children.Add(tb);

        var btns = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var ok = new System.Windows.Controls.Button { Content = "保存", Width = 72, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 0, 6, 0), IsDefault = true };
        var cancel = new System.Windows.Controls.Button { Content = "キャンセル", Width = 80, Padding = new Thickness(8, 4, 8, 4), IsCancel = true };
        ok.Click += (_, _) => { win.DialogResult = true; win.Close(); };
        btns.Children.Add(ok);
        btns.Children.Add(cancel);
        panel.Children.Add(btns);
        win.Content = panel;

        return win.ShowDialog() == true ? tb.Text : null;
    }
}
