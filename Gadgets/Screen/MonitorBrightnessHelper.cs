using System.Drawing;
using System.Runtime.InteropServices;

namespace ZenGadgets.Gadgets.Screen;

/// <summary>
/// Safe user-mode DDC/CI monitor brightness controller via dxva2.dll.
/// Saves original backlight level before dimming to minimum during blackout,
/// and guarantees restoring the exact original level on wake or app exit.
/// </summary>
internal static class MonitorBrightnessHelper
{
    private const uint MONITOR_DEFAULTTONEAREST = 2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szPhysicalMonitorDescription;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint pdwNumberOfPhysicalMonitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint dwPhysicalMonitorArraySize, [Out] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyPhysicalMonitors(uint dwPhysicalMonitorArraySize, [In] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorBrightness(IntPtr hMonitor, out uint pdwMinimumBrightness, out uint pdwCurrentBrightness, out uint pdwMaximumBrightness);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetMonitorBrightness(IntPtr hMonitor, uint dwNewBrightness);

    public static uint? DimMonitorToMinimum(Rectangle bounds)
    {
        try
        {
            IntPtr hMon = MonitorFromPoint(new POINT { X = bounds.X + bounds.Width / 2, Y = bounds.Y + bounds.Height / 2 }, MONITOR_DEFAULTTONEAREST);
            if (hMon == IntPtr.Zero) return null;

            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out uint count) || count == 0)
                return null;

            var monitors = new PHYSICAL_MONITOR[count];
            if (!GetPhysicalMonitorsFromHMONITOR(hMon, count, monitors))
                return null;

            uint? original = null;
            try
            {
                if (GetMonitorBrightness(monitors[0].hPhysicalMonitor, out uint minB, out uint curB, out _))
                {
                    original = curB;
                    if (curB > minB)
                        SetMonitorBrightness(monitors[0].hPhysicalMonitor, minB);
                }
            }
            finally
            {
                DestroyPhysicalMonitors(count, monitors);
            }
            return original;
        }
        catch
        {
            return null;
        }
    }

    public static void RestoreMonitorBrightness(Rectangle bounds, uint originalBrightness)
    {
        try
        {
            IntPtr hMon = MonitorFromPoint(new POINT { X = bounds.X + bounds.Width / 2, Y = bounds.Y + bounds.Height / 2 }, MONITOR_DEFAULTTONEAREST);
            if (hMon == IntPtr.Zero) return;

            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out uint count) || count == 0)
                return;

            var monitors = new PHYSICAL_MONITOR[count];
            if (!GetPhysicalMonitorsFromHMONITOR(hMon, count, monitors))
                return;

            try
            {
                SetMonitorBrightness(monitors[0].hPhysicalMonitor, originalBrightness);
            }
            finally
            {
                DestroyPhysicalMonitors(count, monitors);
            }
        }
        catch { }
    }
}
