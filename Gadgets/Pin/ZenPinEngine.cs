using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace ZenGadgets.Gadgets.Pin;

public sealed class PinWindowItem
{
    public IntPtr Handle { get; init; }
    public int Pid { get; init; }
    public string ProcessName { get; init; } = "";
    public string Title { get; init; } = "";
    public bool IsTopMost { get; set; }
    public int OpacityPercent { get; set; } = 100;
}

public static class ZenPinEngine
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOPMOST = 0x00000008;
    private const long WS_EX_TOOLWINDOW = 0x00000080;
    private const long WS_EX_LAYERED = 0x00080000;
    private const int DWMWA_CLOAKED = 14;

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new(-2);
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint LWA_ALPHA = 0x00000002;

    private static readonly HashSet<IntPtr> ModifiedHandles = new();

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);
    [DllImport("user32.dll")] private static extern int GetWindowTextLengthW(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")] private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")] private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);
    [DllImport("user32.dll")] private static extern bool GetLayeredWindowAttributes(IntPtr hwnd, out uint pcrKey, out byte pbAlpha, out uint pdwFlags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    public static List<PinWindowItem> ListWindows()
    {
        var list = new List<PinWindowItem>();
        IntPtr shell = GetShellWindow();
        int myPid = Environment.ProcessId;

        EnumWindows((hwnd, _) =>
        {
            if (hwnd == shell || !IsWindowVisible(hwnd)) return true;
            int len = GetWindowTextLengthW(hwnd);
            if (len <= 0) return true;

            long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            if ((ex & WS_EX_TOOLWINDOW) != 0) return true;

            if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                return true;

            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == myPid) return true;

            var sb = new StringBuilder(len + 1);
            GetWindowTextW(hwnd, sb, sb.Capacity);
            string title = sb.ToString().Trim();
            if (string.IsNullOrEmpty(title)) return true;

            string procName = "";
            try
            {
                using var p = Process.GetProcessById((int)pid);
                procName = p.ProcessName;
            }
            catch { }

            int opacityPct = 100;
            if ((ex & WS_EX_LAYERED) != 0 && GetLayeredWindowAttributes(hwnd, out uint _, out byte alpha, out uint flags) && (flags & LWA_ALPHA) != 0)
            {
                opacityPct = Math.Clamp((int)Math.Round(alpha / 255.0 * 100.0), 20, 100);
            }

            list.Add(new PinWindowItem
            {
                Handle = hwnd,
                Pid = (int)pid,
                ProcessName = procName,
                Title = title,
                IsTopMost = (ex & WS_EX_TOPMOST) != 0,
                OpacityPercent = opacityPct
            });
            return true;
        }, IntPtr.Zero);

        return list.OrderByDescending(w => w.IsTopMost).ThenBy(w => w.ProcessName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static bool SetTopMost(IntPtr hwnd, bool topMost)
    {
        if (!IsWindow(hwnd)) return false;
        bool ok = SetWindowPos(hwnd, topMost ? HWND_TOPMOST : HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        if (ok) ModifiedHandles.Add(hwnd);
        return ok;
    }

    public static bool SetOpacity(IntPtr hwnd, int percent)
    {
        if (!IsWindow(hwnd)) return false;
        int clamped = Math.Clamp(percent, 30, 100);
        long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();

        if (clamped >= 100)
        {
            if ((ex & WS_EX_LAYERED) != 0)
            {
                SetLayeredWindowAttributes(hwnd, 0, 255, LWA_ALPHA);
                SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex & ~WS_EX_LAYERED));
            }
            return true;
        }

        if ((ex & WS_EX_LAYERED) == 0)
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex | WS_EX_LAYERED));

        byte alpha = (byte)Math.Clamp((int)Math.Round(clamped / 100.0 * 255.0), 76, 255);
        bool ok = SetLayeredWindowAttributes(hwnd, 0, alpha, LWA_ALPHA);
        if (ok) ModifiedHandles.Add(hwnd);
        return ok;
    }

    public static int ResetAllModified()
    {
        int count = 0;
        foreach (IntPtr hwnd in ModifiedHandles.ToList())
        {
            if (!IsWindow(hwnd)) continue;
            SetTopMost(hwnd, false);
            SetOpacity(hwnd, 100);
            count++;
        }
        ModifiedHandles.Clear();
        return count;
    }
}
