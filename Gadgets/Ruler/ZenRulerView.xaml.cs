using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Windows;
using Clipboard = System.Windows.Clipboard;
using UserControl = System.Windows.Controls.UserControl;

namespace ZenGadgets.Gadgets.Ruler;

public partial class ZenRulerView : UserControl
{
    private sealed class RulerRow
    {
        public string TimeText { get; init; } = "";
        public int WidthPx { get; init; }
        public int HeightPx { get; init; }
        public double DiagonalPx { get; init; }
        public string AspectRatio { get; init; } = "";
    }

    private readonly ObservableCollection<RulerRow> _history = new();
    private string _latestCopy = "";

    public ZenRulerView()
    {
        InitializeComponent();
        GridHistory.ItemsSource = _history;
    }

    private async void BtnMeasure_Click(object sender, RoutedEventArgs e)
    {
        var hostWin = Window.GetWindow(this);
        bool wasVisible = hostWin != null && hostWin.IsVisible;
        if (wasVisible && hostWin != null) hostWin.Opacity = 0;

        await Task.Delay(110);
        var overlay = new RulerOverlayWindow();
        overlay.ShowDialog();

        if (wasVisible && hostWin != null) hostWin.Opacity = 1;

        if (overlay.LastMeasurement is { } m)
        {
            _latestCopy = $"{m.WidthPx}x{m.HeightPx}";
            TxtLatest.Text = $"{m.WidthPx} × {m.HeightPx} px";
            TxtLatestSub.Text = $"対角線 {m.DiagonalPx} px · アスペクト比 {m.AspectRatio}";
            _history.Insert(0, new RulerRow
            {
                TimeText = m.MeasuredAt.ToString("HH:mm:ss"),
                WidthPx = m.WidthPx,
                HeightPx = m.HeightPx,
                DiagonalPx = m.DiagonalPx,
                AspectRatio = m.AspectRatio
            });
            try { Clipboard.SetText(_latestCopy); } catch { }
            TxtStatus.Text = $"計測完了: {m.WidthPx}×{m.HeightPx} px（クリップボードへコピー済み）";
        }
    }

    private void BtnCopyLatest_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_latestCopy)) return;
        try
        {
            Clipboard.SetText(_latestCopy);
            TxtStatus.Text = $"コピーしました: {_latestCopy}";
        }
        catch { }
    }
}
