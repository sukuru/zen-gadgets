using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using ZenGadgets.Models;
using ZenGadgets.Native;
using ZenGadgets.Services;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;

namespace ZenGadgets.Views;

public partial class MiniWidgetWindow : Window
{
    private const double MeterTrackWidth = 132.0;
    private readonly ZenSettings _settings;

    public event Action? OpenDashboardRequested;
    public event Action? OpenHubRequested;
    public event Action? OpenFileTidyRequested;
    public event Action? HideRequested;
    public event Action<WidgetLayoutMode>? LayoutChanged;
    public event Action<bool>? TopMostChanged;
    public event Action<double>? OpacityChanged;
    public event Action<double, double>? PositionChanged;

    private static readonly SolidColorBrush BrushOk = Freeze(Color.FromRgb(52, 211, 153));
    private static readonly SolidColorBrush BrushWarn = Freeze(Color.FromRgb(251, 191, 36));
    private static readonly SolidColorBrush BrushHot = Freeze(Color.FromRgb(248, 113, 113));
    private static readonly SolidColorBrush BrushCpu = Freeze(Color.FromRgb(56, 189, 248));
    private static readonly SolidColorBrush BrushMem = Freeze(Color.FromRgb(167, 139, 250));
    private static readonly SolidColorBrush BrushGpu = Freeze(Color.FromRgb(52, 211, 153));
    private static readonly SolidColorBrush BrushMuted = Freeze(Color.FromRgb(148, 163, 184));
    private static readonly SolidColorBrush BrushDim = Freeze(Color.FromRgb(100, 116, 139));

    public MiniWidgetWindow(ZenSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            Win32Native.HideFromAltTab(hwnd);
        };
        ApplySettings(settings);
        RestorePosition(settings);
    }

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public void ApplySettings(ZenSettings s)
    {
        Topmost = s.WidgetTopMost;
        Opacity = Math.Clamp(s.WidgetOpacity, 0.35, 1.0);
        BtnCardPin.Foreground = s.WidgetTopMost ? BrushCpu : BrushDim;
        BtnCardPin.ToolTip = s.WidgetTopMost ? "最前面固定中（クリックで解除）" : "常に最前面に固定";

        bool isSlim = s.WidgetLayout == WidgetLayoutMode.SlimBar;
        CardRoot.Visibility = isSlim ? Visibility.Collapsed : Visibility.Visible;
        SlimBarRoot.Visibility = isSlim ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RestorePosition(ZenSettings s)
    {
        var wa = SystemParameters.WorkArea;
        if (!double.IsNaN(s.WidgetLeft) && !double.IsNaN(s.WidgetTop)
            && s.WidgetLeft >= SystemParameters.VirtualScreenLeft - 50
            && s.WidgetLeft <= SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 60
            && s.WidgetTop >= SystemParameters.VirtualScreenTop - 20
            && s.WidgetTop <= SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 40)
        {
            Left = s.WidgetLeft;
            Top = s.WidgetTop;
        }
        else
        {
            Left = wa.Right - 262;
            Top = wa.Bottom - 160;
        }
    }

    public void UpdateSnapshot(SystemSnapshot snap)
    {
        Brush healthBrush = snap.HealthLabel switch { "高負荷" => BrushHot, "やや高負荷" => BrushWarn, _ => BrushOk };
        CardHealthDot.Fill = healthBrush;
        BarHealthDot.Fill = healthBrush;

        TxtCpu.Text = $"{snap.CpuPercent:0}%";
        BarCpu.Width = Math.Clamp(snap.CpuPercent / 100.0, 0, 1) * MeterTrackWidth;
        BarCpu.Background = SeverityBrush(snap.CpuPercent, BrushCpu);

        TxtMem.Text = $"{snap.MemoryPercent:0}%";
        BarMem.Width = Math.Clamp(snap.MemoryPercent / 100.0, 0, 1) * MeterTrackWidth;
        BarMem.Background = SeverityBrush(snap.MemoryPercent, BrushMem);

        if (snap.GpuAvailable)
        {
            RowGpu.Visibility = Visibility.Visible;
            SlimGpuPanel.Visibility = Visibility.Visible;
            TxtGpu.Text = $"{snap.GpuPercent:0}%";
            BarGpu.Width = Math.Clamp(snap.GpuPercent / 100.0, 0, 1) * MeterTrackWidth;
            BarGpu.Background = SeverityBrush(snap.GpuPercent, BrushGpu);

            string tempStr = snap.GpuTempC.HasValue ? $"{snap.GpuTempC:0}°C" : "";
            CardTempBadge.Text = tempStr;
            CardTempBadge.Foreground = snap.GpuTempC.HasValue && snap.GpuTempC >= 80 ? BrushHot
                : (snap.GpuTempC.HasValue && snap.GpuTempC >= 70 ? BrushWarn : BrushMuted);

            SlimGpu.Text = $"{snap.GpuPercent:0}%";
            SlimGpuTemp.Text = tempStr;
        }
        else
        {
            RowGpu.Visibility = Visibility.Collapsed;
            SlimGpuPanel.Visibility = Visibility.Collapsed;
            CardTempBadge.Text = snap.CpuTempC.HasValue ? $"{snap.CpuTempC:0}°C" : "";
        }

        string down = FormatHelper.FormatSpeedCompact(snap.NetDownBytesPerSec);
        string up = FormatHelper.FormatSpeedCompact(snap.NetUpBytesPerSec);
        TxtNetDown.Text = down;
        TxtNetUp.Text = up;
        TxtDisk.Text = $"{snap.DiskActivePercent:0}%";

        SlimCpu.Text = $"{snap.CpuPercent:0}%";
        SlimCpu.Foreground = SeverityBrush(snap.CpuPercent, BrushCpu);
        SlimMem.Text = $"{snap.MemoryPercent:0}%";
        SlimMem.Foreground = SeverityBrush(snap.MemoryPercent, BrushMem);
        SlimDown.Text = down;
        SlimUp.Text = up;
    }

    private static Brush SeverityBrush(double pct, Brush normal) => pct >= 88 ? BrushHot : (pct >= 72 ? BrushWarn : normal);

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 1)
        {
            try { DragMove(); PositionChanged?.Invoke(Left, Top); } catch { }
        }
    }

    private void Window_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left) OpenDashboardRequested?.Invoke();
    }

    private void Window_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        var menu = new ContextMenu();

        var mDash = new MenuItem { Header = "Zen Pulse モニター" };
        mDash.Click += (_, _) => OpenDashboardRequested?.Invoke();
        menu.Items.Add(mDash);

        var mHub = new MenuItem { Header = "Zen Gadgets ハブを開く" };
        mHub.Click += (_, _) => OpenHubRequested?.Invoke();
        menu.Items.Add(mHub);

        var mTidy = new MenuItem { Header = "Zen Tidy（ファイル整理）を開く" };
        mTidy.Click += (_, _) => OpenFileTidyRequested?.Invoke();
        menu.Items.Add(mTidy);

        menu.Items.Add(new Separator());

        var mLayout = new MenuItem { Header = _settings.WidgetLayout == WidgetLayoutMode.Card ? "スリムバー表示に切替" : "コンパクトカードに切替" };
        mLayout.Click += (_, _) => LayoutChanged?.Invoke(_settings.WidgetLayout == WidgetLayoutMode.Card ? WidgetLayoutMode.SlimBar : WidgetLayoutMode.Card);
        menu.Items.Add(mLayout);

        var mTop = new MenuItem { Header = "常に最前面に表示", IsChecked = _settings.WidgetTopMost };
        mTop.Click += (_, _) => TopMostChanged?.Invoke(!_settings.WidgetTopMost);
        menu.Items.Add(mTop);

        var mOpacity = new MenuItem { Header = "透過度" };
        foreach (double op in new[] { 1.0, 0.90, 0.75, 0.55 })
        {
            double val = op;
            var sub = new MenuItem { Header = $"{(int)(op * 100)}%", IsChecked = Math.Abs(_settings.WidgetOpacity - op) < 0.06 };
            sub.Click += (_, _) => OpacityChanged?.Invoke(val);
            mOpacity.Items.Add(sub);
        }
        menu.Items.Add(mOpacity);

        menu.Items.Add(new Separator());

        var mHide = new MenuItem { Header = "トレイに格納する" };
        mHide.Click += (_, _) => HideRequested?.Invoke();
        menu.Items.Add(mHide);

        menu.IsOpen = true;
    }

    private void BtnSwitchLayout_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        LayoutChanged?.Invoke(_settings.WidgetLayout == WidgetLayoutMode.Card ? WidgetLayoutMode.SlimBar : WidgetLayoutMode.Card);
    }

    private void BtnTogglePin_Click(object sender, RoutedEventArgs e) { e.Handled = true; TopMostChanged?.Invoke(!_settings.WidgetTopMost); }
    private void BtnHide_Click(object sender, RoutedEventArgs e) { e.Handled = true; HideRequested?.Invoke(); }
}
