using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;

namespace ZenGadgets.Gadgets.ColorPicker;

public partial class ColorPickerOverlayWindow : Window
{
    private readonly DispatcherTimer _sampleTimer;
    private byte _r, _g, _b;

    public bool Picked { get; private set; }
    public byte PickedR => _r;
    public byte PickedG => _g;
    public byte PickedB => _b;

    public ColorPickerOverlayWindow()
    {
        InitializeComponent();

        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        _sampleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(35) };
        _sampleTimer.Tick += (_, _) => UpdateSample();

        Loaded += (_, _) =>
        {
            Activate();
            Focus();
            UpdateSample();
            _sampleTimer.Start();
        };
        Closed += (_, _) => _sampleTimer.Stop();
    }

    private void UpdateSample()
    {
        var (r, g, b, loupe) = ZenColorService.SampleAroundCursor(5);
        _r = r; _g = g; _b = b;

        if (loupe != null) ImgLoupe.Source = loupe;
        SwatchBox.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b));
        TxtHex.Text = ZenColorService.FormatHex(r, g, b);
        TxtRgb.Text = $"{r}, {g}, {b}";

        var pos = Mouse.GetPosition(this);
        double cardX = pos.X + 20;
        double cardY = pos.Y + 20;
        if (cardX + 140 > Width) cardX = pos.X - 150;
        if (cardY + 185 > Height) cardY = pos.Y - 195;
        Canvas.SetLeft(LoupeCard, Math.Max(4, cardX));
        Canvas.SetTop(LoupeCard, Math.Max(4, cardY));
    }

    private void Window_MouseMove(object sender, MouseEventArgs e) => UpdateSample();

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        UpdateSample();
        Picked = true;
        Close();
    }

    private void Window_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        Picked = false;
        Close();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Picked = false;
            Close();
        }
    }
}
