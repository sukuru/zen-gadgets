using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace ZenGadgets.Gadgets.Dim;

public partial class DimOverlayWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TRANSPARENT = 0x00000020;
    private const long WS_EX_TOOLWINDOW = 0x00000080;
    private const long WS_EX_NOACTIVATE = 0x08000000;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")] private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")] private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    public DimOverlayWindow()
    {
        InitializeComponent();
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        SourceInitialized += (_, _) =>
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
        };
    }

    public void UpdateTint(int dimPercent, int warmPercent)
    {
        int dimClamped = Math.Clamp(dimPercent, 0, 80);
        int warmClamped = Math.Clamp(warmPercent, 0, 70);

        // Combine dark dimming alpha + amber night-light tint cleanly in one click-through layer
        byte alpha = (byte)Math.Clamp((int)Math.Round(Math.Max(dimClamped, warmClamped * 0.6) / 100.0 * 215.0), 0, 215);
        byte r = (byte)Math.Round(warmClamped / 70.0 * 255.0);
        byte g = (byte)Math.Round(warmClamped / 70.0 * 140.0);
        byte b = 0;

        TintRect.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(alpha, r, g, b));
    }
}
