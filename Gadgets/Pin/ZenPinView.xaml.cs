using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using UserControl = System.Windows.Controls.UserControl;

namespace ZenGadgets.Gadgets.Pin;

public partial class ZenPinView : UserControl
{
    private List<PinWindowItem> _all = new();
    private bool _suppressSlider;

    private static readonly SolidColorBrush BorderPinned = Freeze(Color.FromArgb(125, 56, 189, 248));
    private static readonly SolidColorBrush BorderNormal = Freeze(Color.FromArgb(51, 148, 163, 184));

    private sealed class PinRowVm : INotifyPropertyChanged
    {
        public PinWindowItem Raw { get; init; } = null!;
        public string Title => Raw.Title;
        public string MetaText => $"{Raw.ProcessName} (PID {Raw.Pid})";
        public bool IsTopMost => Raw.IsTopMost;
        public int OpacityPercent
        {
            get => Raw.OpacityPercent;
            set
            {
                if (Raw.OpacityPercent != value)
                {
                    Raw.OpacityPercent = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(OpacityPercent)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(OpacityText)));
                }
            }
        }
        public string OpacityText => $"{Raw.OpacityPercent}%";
        public string PinLabel => Raw.IsTopMost ? "固定解除" : "最前面";
        public Visibility TopBadgeVisibility => Raw.IsTopMost ? Visibility.Visible : Visibility.Collapsed;
        public Brush CardBorder => Raw.IsTopMost ? BorderPinned : BorderNormal;
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public ZenPinView()
    {
        InitializeComponent();
        RefreshList();
    }

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public void RefreshList()
    {
        _all = ZenPinEngine.ListWindows();
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        string q = TxtFilter.Text.Trim();
        var filtered = string.IsNullOrEmpty(q)
            ? _all
            : _all.Where(w => w.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || w.ProcessName.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();

        _suppressSlider = true;
        WindowList.ItemsSource = filtered.Select(w => new PinRowVm { Raw = w }).ToList();
        _suppressSlider = false;
        TxtStatus.Text = $"{filtered.Count} 個のウィンドウを表示中（最前面固定中: {filtered.Count(w => w.IsTopMost)} 件）";
    }

    private void TxtFilter_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => ApplyFilter();
    private void BtnRefresh_Click(object sender, RoutedEventArgs e) => RefreshList();

    private void BtnTogglePin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button b || b.Tag is not PinRowVm vm) return;
        bool next = !vm.Raw.IsTopMost;
        if (ZenPinEngine.SetTopMost(vm.Raw.Handle, next))
        {
            TxtStatus.Text = next ? $"「{vm.Title}」を最前面に固定しました" : $"「{vm.Title}」の最前面固定を解除しました";
            RefreshList();
        }
    }

    private void SldOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressSlider) return;
        if (sender is System.Windows.Controls.Slider s && s.Tag is PinRowVm vm)
        {
            int pct = (int)Math.Round(e.NewValue);
            ZenPinEngine.SetOpacity(vm.Raw.Handle, pct);
            TxtStatus.Text = $"「{vm.Title}」の透過度を {pct}% に変更しました";
        }
    }

    private void BtnResetAll_Click(object sender, RoutedEventArgs e)
    {
        int n = ZenPinEngine.ResetAllModified();
        RefreshList();
        TxtStatus.Text = n > 0 ? $"{n} 個のウィンドウを通常状態に戻しました" : "変更済みのウィンドウはありません";
    }
}
