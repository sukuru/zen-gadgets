using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;

namespace ZenGadgets.Gadgets.Dim;

public sealed class MonitorBrightnessInfo
{
    public string DeviceName { get; init; } = "";
    public string FriendlyName { get; init; } = "";
    public Rectangle Bounds { get; init; }
    public bool Primary { get; init; }
    public bool DdcSupported { get; init; }
    public int BrightnessPercent { get; set; } = 100;
    public int MinRaw { get; init; }
    public int MaxRaw { get; init; } = 100;
}

public static class ZenDimEngine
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
    private struct POINT { public int X; public int Y; }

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

    public static List<MonitorBrightnessInfo> GetMonitors()
    {
        var list = new List<MonitorBrightnessInfo>();
        var screens = System.Windows.Forms.Screen.AllScreens;
        foreach (var sc in screens)
        {
            var (supported, pct, min, max, desc) = ReadDdcBrightness(sc.Bounds);
            string shortDev = sc.DeviceName.Replace(@"\\.\", "");
            list.Add(new MonitorBrightnessInfo
            {
                DeviceName = sc.DeviceName,
                FriendlyName = string.IsNullOrWhiteSpace(desc) ? shortDev : $"{shortDev} — {desc}",
                Bounds = sc.Bounds,
                Primary = sc.Primary,
                DdcSupported = supported,
                BrightnessPercent = pct,
                MinRaw = min,
                MaxRaw = max
            });
        }
        return list;
    }

    public static bool SetMonitorBrightnessPercent(Rectangle bounds, int percent)
    {
        int clamped = Math.Clamp(percent, 0, 100);
        try
        {
            IntPtr hMon = MonitorFromPoint(new POINT { X = bounds.X + bounds.Width / 2, Y = bounds.Y + bounds.Height / 2 }, MONITOR_DEFAULTTONEAREST);
            if (hMon == IntPtr.Zero) return false;
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out uint count) || count == 0) return false;

            var monitors = new PHYSICAL_MONITOR[count];
            if (!GetPhysicalMonitorsFromHMONITOR(hMon, count, monitors)) return false;

            try
            {
                if (!GetMonitorBrightness(monitors[0].hPhysicalMonitor, out uint minB, out _, out uint maxB) || maxB <= minB)
                    return false;
                uint target = minB + (uint)Math.Round((maxB - minB) * (clamped / 100.0));
                return SetMonitorBrightness(monitors[0].hPhysicalMonitor, target);
            }
            finally
            {
                DestroyPhysicalMonitors(count, monitors);
            }
        }
        catch
        {
            return false;
        }
    }

    public static int SetAllMonitorsBrightnessPercent(int percent)
    {
        int ok = 0;
        foreach (var sc in System.Windows.Forms.Screen.AllScreens)
        {
            if (SetMonitorBrightnessPercent(sc.Bounds, percent)) ok++;
        }
        return ok;
    }

    private static (bool Supported, int Pct, int Min, int Max, string Desc) ReadDdcBrightness(Rectangle bounds)
    {
        try
        {
            IntPtr hMon = MonitorFromPoint(new POINT { X = bounds.X + bounds.Width / 2, Y = bounds.Y + bounds.Height / 2 }, MONITOR_DEFAULTTONEAREST);
            if (hMon == IntPtr.Zero) return (false, 100, 0, 100, "");
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out uint count) || count == 0) return (false, 100, 0, 100, "");

            var monitors = new PHYSICAL_MONITOR[count];
            if (!GetPhysicalMonitorsFromHMONITOR(hMon, count, monitors)) return (false, 100, 0, 100, "");

            try
            {
                string desc = monitors[0].szPhysicalMonitorDescription?.Trim() ?? "";
                if (GetMonitorBrightness(monitors[0].hPhysicalMonitor, out uint minB, out uint curB, out uint maxB) && maxB > minB)
                {
                    int pct = (int)Math.Round((double)(curB - minB) / (maxB - minB) * 100.0);
                    return (true, Math.Clamp(pct, 0, 100), (int)minB, (int)maxB, desc);
                }
                return (false, 100, 0, 100, desc);
            }
            finally
            {
                DestroyPhysicalMonitors(count, monitors);
            }
        }
        catch
        {
            return (false, 100, 0, 100, "");
        }
    }
}
