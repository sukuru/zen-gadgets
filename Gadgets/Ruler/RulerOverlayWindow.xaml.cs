using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;

namespace ZenGadgets.Gadgets.Ruler;

public sealed class RulerMeasurement
{
    public int WidthPx { get; init; }
    public int HeightPx { get; init; }
    public double DiagonalPx => Math.Round(Math.Sqrt(WidthPx * WidthPx + HeightPx * HeightPx), 1);
    public string AspectRatio { get; init; } = "";
    public DateTime MeasuredAt { get; init; } = DateTime.Now;
}

public partial class RulerOverlayWindow : Window
{
    private bool _dragging;
    private Point _startDip;

    public RulerMeasurement? LastMeasurement { get; private set; }

    public RulerOverlayWindow()
    {
        InitializeComponent();
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        Loaded += (_, _) =>
        {
            double cx = (SystemParameters.PrimaryScreenWidth / 2.0) - Left - 210;
            double cy = 28 - Top;
            Canvas.SetLeft(Banner, Math.Max(20, cx));
            Canvas.SetTop(Banner, Math.Max(20, cy));
            Activate();
            Focus();
        };
    }

    private void Window_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragging = true;
        _startDip = e.GetPosition(RootCanvas);
        MeasureBox.Visibility = Visibility.Visible;
        ReadoutBadge.Visibility = Visibility.Visible;
        UpdateBox(_startDip);
        CaptureMouse();
    }

    private void Window_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragging) UpdateBox(e.GetPosition(RootCanvas));
    }

    private void Window_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        ReleaseMouseCapture();

        var cur = e.GetPosition(RootCanvas);
        var (wPx, hPx) = ComputePhysicalSize(_startDip, cur);
        if (wPx >= 2 && hPx >= 2)
        {
            LastMeasurement = new RulerMeasurement
            {
                WidthPx = wPx,
                HeightPx = hPx,
                AspectRatio = ComputeAspect(wPx, hPx)
            };
        }
        Close();
    }

    private (int W, int H) ComputePhysicalSize(Point a, Point b)
    {
        var p1 = PointToScreen(new Point(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y)));
        var p2 = PointToScreen(new Point(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)));
        return (Math.Max(1, (int)Math.Round(p2.X - p1.X)), Math.Max(1, (int)Math.Round(p2.Y - p1.Y)));
    }

    private void UpdateBox(Point cur)
    {
        double x = Math.Min(_startDip.X, cur.X);
        double y = Math.Min(_startDip.Y, cur.Y);
        double w = Math.Max(1, Math.Abs(cur.X - _startDip.X));
        double h = Math.Max(1, Math.Abs(cur.Y - _startDip.Y));

        Canvas.SetLeft(MeasureBox, x);
        Canvas.SetTop(MeasureBox, y);
        MeasureBox.Width = w;
        MeasureBox.Height = h;

        var (wPx, hPx) = ComputePhysicalSize(_startDip, cur);
        double diag = Math.Round(Math.Sqrt(wPx * wPx + hPx * hPx), 1);
        TxtReadout.Text = $"{wPx} × {hPx} px  (対角 {diag}px / {ComputeAspect(wPx, hPx)})";
        Canvas.SetLeft(ReadoutBadge, x);
        Canvas.SetTop(ReadoutBadge, Math.Max(4, y - 30));
    }

    private static string ComputeAspect(int w, int h)
    {
        if (w <= 0 || h <= 0) return "—";
        int a = w, b = h;
        while (b != 0) (a, b) = (b, a % b);
        int rw = w / a, rh = h / a;
        if (rw > 40 || rh > 40) return $"{(double)w / h:0.00}:1";
        return $"{rw}:{rh}";
    }

    private void Window_RightClick(object sender, MouseButtonEventArgs e) => Close();

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }
}
