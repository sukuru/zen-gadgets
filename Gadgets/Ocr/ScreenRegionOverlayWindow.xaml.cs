using System;
using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;

namespace ZenGadgets.Gadgets.Ocr;

public partial class ScreenRegionOverlayWindow : Window
{
    private bool _dragging;
    private Point _startDip;

    public bool HasSelection { get; private set; }
    public Rectangle SelectedPhysicalRect { get; private set; }

    public ScreenRegionOverlayWindow()
    {
        InitializeComponent();

        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        Loaded += (_, _) =>
        {
            // Place banner near top center of primary monitor relative to virtual origin
            double primaryCenterX = (SystemParameters.PrimaryScreenWidth / 2.0) - Left - 230;
            double primaryTopY = 28 - Top;
            Canvas.SetLeft(Banner, Math.Max(20, primaryCenterX));
            Canvas.SetTop(Banner, Math.Max(20, primaryTopY));
            Activate();
            Focus();
        };
    }

    private void Window_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragging = true;
        _startDip = e.GetPosition(OverlayCanvas);
        SelBox.Visibility = Visibility.Visible;
        SizeBadge.Visibility = Visibility.Visible;
        UpdateSelection(_startDip);
        CaptureMouse();
    }

    private void Window_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        UpdateSelection(e.GetPosition(OverlayCanvas));
    }

    private void Window_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        ReleaseMouseCapture();

        var endDip = e.GetPosition(OverlayCanvas);
        double x = Math.Min(_startDip.X, endDip.X);
        double y = Math.Min(_startDip.Y, endDip.Y);
        double w = Math.Abs(endDip.X - _startDip.X);
        double h = Math.Abs(endDip.Y - _startDip.Y);

        if (w >= 6 && h >= 6)
        {
            var p1 = PointToScreen(new Point(x, y));
            var p2 = PointToScreen(new Point(x + w, y + h));
            SelectedPhysicalRect = new Rectangle(
                (int)Math.Round(p1.X),
                (int)Math.Round(p1.Y),
                Math.Max(1, (int)Math.Round(p2.X - p1.X)),
                Math.Max(1, (int)Math.Round(p2.Y - p1.Y)));
            HasSelection = true;
        }
        Close();
    }

    private void UpdateSelection(Point cur)
    {
        double x = Math.Min(_startDip.X, cur.X);
        double y = Math.Min(_startDip.Y, cur.Y);
        double w = Math.Max(1, Math.Abs(cur.X - _startDip.X));
        double h = Math.Max(1, Math.Abs(cur.Y - _startDip.Y));

        Canvas.SetLeft(SelBox, x);
        Canvas.SetTop(SelBox, y);
        SelBox.Width = w;
        SelBox.Height = h;

        TxtDim.Text = $"{(int)Math.Round(w)} × {(int)Math.Round(h)}";
        Canvas.SetLeft(SizeBadge, x);
        Canvas.SetTop(SizeBadge, Math.Max(4, y - 26));
    }

    private void Window_RightClick(object sender, MouseButtonEventArgs e)
    {
        HasSelection = false;
        Close();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            HasSelection = false;
            Close();
        }
    }
}
