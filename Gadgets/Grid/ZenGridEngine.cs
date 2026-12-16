using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ZenGadgets.Gadgets.Grid;

public sealed class GridWindowInfo
{
    [JsonIgnore] public IntPtr Handle { get; init; }
    public long Hwnd => Handle.ToInt64();
    public int Pid { get; init; }
    public string ProcessName { get; init; } = "";
    public string Title { get; init; } = "";
    public int X { get; init; }
    public int Y { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public string MonitorName { get; init; } = "";
}

public sealed class GridWindowPlacementRule
{
    public string ProcessName { get; set; } = "";
    public string TitleHint { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
}

public sealed class GridLayoutPreset
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    public DateTime SavedAt { get; set; } = DateTime.Now;
    public List<GridWindowPlacementRule> Windows { get; set; } = new();
}

public static class ZenGridEngine
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x00000080;
    private const int DWMWA_CLOAKED = 14;
    private const int SW_RESTORE = 9;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static string StorePath
    {
        get
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZenGadgets");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "zengrid.json");
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);
    [DllImport("user32.dll")] private static extern int GetWindowTextLengthW(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")] private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    public static List<GridWindowInfo> ListWindows()
    {
        var list = new List<GridWindowInfo>();
        IntPtr shell = GetShellWindow();
        int myPid = Environment.ProcessId;

        EnumWindows((hwnd, _) =>
        {
            if (hwnd == shell || !IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;
            int len = GetWindowTextLengthW(hwnd);
            if (len <= 0) return true;

            long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            if ((ex & WS_EX_TOOLWINDOW) != 0) return true;
            if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;

            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == myPid) return true;

            var sb = new StringBuilder(len + 1);
            GetWindowTextW(hwnd, sb, sb.Capacity);
            string title = sb.ToString().Trim();
            if (string.IsNullOrEmpty(title)) return true;

            if (!GetWindowRect(hwnd, out RECT r)) return true;
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            if (w < 80 || h < 60) return true;

            string procName = "";
            try { using var p = Process.GetProcessById((int)pid); procName = p.ProcessName; } catch { }

            var sc = System.Windows.Forms.Screen.FromRectangle(new Rectangle(r.Left, r.Top, w, h));
            list.Add(new GridWindowInfo
            {
                Handle = hwnd,
                Pid = (int)pid,
                ProcessName = procName,
                Title = title,
                X = r.Left,
                Y = r.Top,
                Width = w,
                Height = h,
                MonitorName = sc.DeviceName.Replace(@"\\.\", "")
            });
            return true;
        }, IntPtr.Zero);

        return list.OrderBy(w => w.ProcessName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static bool SnapWindow(IntPtr hwnd, string zone, string? monitorDevice = null)
    {
        if (!IsWindow(hwnd)) return false;

        System.Windows.Forms.Screen targetScreen;
        if (!string.IsNullOrWhiteSpace(monitorDevice))
        {
            targetScreen = System.Windows.Forms.Screen.AllScreens.FirstOrDefault(s =>
                s.DeviceName.Equals(monitorDevice, StringComparison.OrdinalIgnoreCase) ||
                s.DeviceName.EndsWith(monitorDevice, StringComparison.OrdinalIgnoreCase))
                ?? System.Windows.Forms.Screen.PrimaryScreen!;
        }
        else
        {
            GetWindowRect(hwnd, out RECT cur);
            targetScreen = System.Windows.Forms.Screen.FromRectangle(
                new Rectangle(cur.Left, cur.Top, Math.Max(1, cur.Right - cur.Left), Math.Max(1, cur.Bottom - cur.Top)));
        }

        Rectangle wa = targetScreen.WorkingArea;
        int hw = wa.Width / 2, hh = wa.Height / 2;

        Rectangle dest = zone.ToLowerInvariant() switch
        {
            "left" => new Rectangle(wa.Left, wa.Top, hw, wa.Height),
            "right" => new Rectangle(wa.Left + hw, wa.Top, wa.Width - hw, wa.Height),
            "top" => new Rectangle(wa.Left, wa.Top, wa.Width, hh),
            "bottom" => new Rectangle(wa.Left, wa.Top + hh, wa.Width, wa.Height - hh),
            "topleft" => new Rectangle(wa.Left, wa.Top, hw, hh),
            "topright" => new Rectangle(wa.Left + hw, wa.Top, wa.Width - hw, hh),
            "bottomleft" => new Rectangle(wa.Left, wa.Top + hh, hw, wa.Height - hh),
            "bottomright" => new Rectangle(wa.Left + hw, wa.Top + hh, wa.Width - hw, wa.Height - hh),
            "center75" => new Rectangle(
                wa.Left + (int)(wa.Width * 0.125),
                wa.Top + (int)(wa.Height * 0.08),
                (int)(wa.Width * 0.75),
                (int)(wa.Height * 0.84)),
            "full" or "max" => wa,
            _ => wa
        };

        if (IsIconic(hwnd) || IsZoomed(hwnd))
            ShowWindow(hwnd, SW_RESTORE);

        return SetWindowPos(hwnd, IntPtr.Zero, dest.X, dest.Y, dest.Width, dest.Height, SWP_NOZORDER | SWP_NOACTIVATE);
    }

    public static List<GridLayoutPreset> LoadPresets()
    {
        try
        {
            if (File.Exists(StorePath))
                return JsonSerializer.Deserialize<List<GridLayoutPreset>>(File.ReadAllText(StorePath)) ?? new();
        }
        catch { }
        return new();
    }

    public static void SavePresets(List<GridLayoutPreset> presets)
    {
        try { File.WriteAllText(StorePath, JsonSerializer.Serialize(presets, JsonOpts)); } catch { }
    }

    public static GridLayoutPreset CaptureCurrentPreset(string name)
    {
        var wins = ListWindows();
        var rules = wins.Select(w => new GridWindowPlacementRule
        {
            ProcessName = w.ProcessName,
            TitleHint = w.Title.Length > 30 ? w.Title[..30] : w.Title,
            X = w.X,
            Y = w.Y,
            Width = w.Width,
            Height = w.Height
        }).ToList();

        var preset = new GridLayoutPreset
        {
            Name = string.IsNullOrWhiteSpace(name) ? $"レイアウト {DateTime.Now:HH:mm}" : name.Trim(),
            SavedAt = DateTime.Now,
            Windows = rules
        };
        var all = LoadPresets();
        all.Insert(0, preset);
        SavePresets(all);
        return preset;
    }

    public static int ApplyPreset(GridLayoutPreset preset)
    {
        var live = ListWindows();
        var usedHandles = new HashSet<IntPtr>();
        int moved = 0;

        foreach (var rule in preset.Windows)
        {
            var match = live.FirstOrDefault(w =>
                !usedHandles.Contains(w.Handle) &&
                w.ProcessName.Equals(rule.ProcessName, StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrEmpty(rule.TitleHint) || w.Title.Contains(rule.TitleHint, StringComparison.OrdinalIgnoreCase)))
                ?? live.FirstOrDefault(w =>
                    !usedHandles.Contains(w.Handle) &&
                    w.ProcessName.Equals(rule.ProcessName, StringComparison.OrdinalIgnoreCase));

            if (match == null) continue;
            usedHandles.Add(match.Handle);

            if (IsIconic(match.Handle) || IsZoomed(match.Handle))
                ShowWindow(match.Handle, SW_RESTORE);

            if (SetWindowPos(match.Handle, IntPtr.Zero, rule.X, rule.Y, rule.Width, rule.Height, SWP_NOZORDER | SWP_NOACTIVATE))
                moved++;
        }
        return moved;
    }
}
