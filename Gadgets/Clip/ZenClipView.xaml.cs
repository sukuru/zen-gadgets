using System.Windows;
using System.Windows.Media;
using ZenGadgets.Services;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using MessageBox = System.Windows.MessageBox;
using UserControl = System.Windows.Controls.UserControl;

namespace ZenGadgets.Gadgets.Clip;

public partial class ZenClipView : UserControl
{
    private readonly ZenClipService _clip;
    private readonly ZenSettingsService _settings;
    private string _filter = "All";

    private static readonly SolidColorBrush BorderPinned = Freeze(Color.FromArgb(115, 56, 189, 248));
    private static readonly SolidColorBrush BorderNormal = Freeze(Color.FromArgb(51, 148, 163, 184));
    private static readonly SolidColorBrush ActiveBg = Freeze(Color.FromRgb(29, 78, 120));
    private static readonly SolidColorBrush ActiveBorder = Freeze(Color.FromRgb(56, 189, 248));
    private static readonly SolidColorBrush InactiveBg = Freeze(Color.FromRgb(30, 41, 59));
    private static readonly SolidColorBrush InactiveBorder = Freeze(Color.FromRgb(51, 65, 85));
    private static readonly SolidColorBrush TextWhite = Freeze(Color.FromRgb(248, 250, 252));
    private static readonly SolidColorBrush TextMuted = Freeze(Color.FromRgb(148, 163, 184));

    private sealed class ClipRowVm
    {
        public ClipEntry Entry { get; init; } = null!;
        public string Title => Entry.DisplayTitle;
        public string Meta => Entry.MetaText;
        public string Preview => Entry.Preview;
        public string PinLabel => Entry.PinButtonText;
        public Visibility PinBadgeVisibility => Entry.Pinned ? Visibility.Visible : Visibility.Collapsed;
        public Brush CardBorder => Entry.Pinned ? BorderPinned : BorderNormal;
    }

    public ZenClipView(ZenClipService clip, ZenSettingsService settings)
    {
        InitializeComponent();
        _clip = clip;
        _settings = settings;
        ChkMonitor.IsChecked = _clip.Enabled;
        _clip.ItemsChanged += OnItemsChanged;
        Unloaded += (_, _) => _clip.ItemsChanged -= OnItemsChanged;
        UpdateFilterButtons();
        RefreshList();
    }

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private void OnItemsChanged() => Dispatcher.BeginInvoke(RefreshList);

    private void RefreshList()
    {
        ChkMonitor.IsChecked = _clip.Enabled;
        string q = TxtSearch.Text.Trim();

        IEnumerable<ClipEntry> items = _clip.Items
            .OrderByDescending(x => x.Pinned)
            .ThenByDescending(x => x.CapturedAt);

        if (_filter == "Pinned") items = items.Where(x => x.Pinned);
        else if (_filter == "History") items = items.Where(x => !x.Pinned);

        if (!string.IsNullOrEmpty(q))
        {
            items = items.Where(x =>
                x.Text.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                x.Title.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        var list = items.Select(e => new ClipRowVm { Entry = e }).ToList();
        ClipItemsList.ItemsSource = list;
        EmptyState.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        int pinCount = _clip.Items.Count(x => x.Pinned);
        int histCount = _clip.Items.Count(x => !x.Pinned);
        TxtStatus.Text = $"ピン留め {pinCount} 件 / コピー履歴 {histCount} 件（監視: {(_clip.Enabled ? "ON" : "一時停止")}）";
    }

    private void UpdateFilterButtons()
    {
        SetPill(BtnFilterAll, _filter == "All");
        SetPill(BtnFilterPin, _filter == "Pinned");
        SetPill(BtnFilterHist, _filter == "History");
    }

    private static void SetPill(System.Windows.Controls.Button b, bool active)
    {
        b.Background = active ? ActiveBg : InactiveBg;
        b.BorderBrush = active ? ActiveBorder : InactiveBorder;
        b.Foreground = active ? TextWhite : TextMuted;
    }

    private void TxtSearch_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => RefreshList();

    private void BtnFilter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button b && b.Tag is string f)
        {
            _filter = f;
            UpdateFilterButtons();
            RefreshList();
        }
    }

    private void ChkMonitor_Click(object sender, RoutedEventArgs e)
    {
        bool on = ChkMonitor.IsChecked == true;
        _clip.SetEnabled(on);
        _settings.Current.ClipMonitorEnabled = on;
        _settings.Save();
    }

    private void BtnToggleAddSnippet_Click(object sender, RoutedEventArgs e)
    {
        SnippetDrawer.Visibility = SnippetDrawer.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (SnippetDrawer.Visibility == Visibility.Visible) TxtNewTitle.Focus();
    }

    private void BtnSaveSnippet_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TxtNewText.Text))
        {
            MessageBox.Show("登録するテキストを入力してください。", "Zen Clip", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        _clip.AddSnippet(TxtNewTitle.Text, TxtNewText.Text);
        TxtNewTitle.Text = "";
        TxtNewText.Text = "";
        SnippetDrawer.Visibility = Visibility.Collapsed;
        TxtStatus.Text = "定型文をピン留め登録しました";
    }

    private void BtnCopyItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button b && b.Tag is ClipEntry entry)
        {
            bool ok = _clip.CopyToClipboard(entry.Text);
            TxtStatus.Text = ok ? $"クリップボードにコピーしました（{entry.DisplayTitle}）" : "コピーに失敗しました（他のアプリが使用中）";
        }
    }

    private void BtnPinItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button b && b.Tag is ClipEntry entry)
            _clip.TogglePin(entry);
    }

    private void BtnDeleteItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button b && b.Tag is ClipEntry entry)
            _clip.DeleteItem(entry);
    }

    private void BtnClearHistory_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show("ピン留めされていないコピー履歴をすべて削除しますか？\n（ピン留め・定型文は残ります）",
            "Zen Clip", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        _clip.ClearUnpinnedHistory();
    }
}
