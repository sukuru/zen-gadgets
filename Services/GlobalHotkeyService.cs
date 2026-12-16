using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace ZenGadgets.Services;

public sealed class HotkeyRegistrationResult
{
    public string ActionId { get; init; } = "";
    public string Shortcut { get; init; } = "";
    public bool Registered { get; init; }
}

/// <summary>
/// Pure Win32 RegisterHotKey listener using a message-only HwndSource (0% idle CPU).
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint MOD_WIN = 0x0008;
    private const uint MOD_NOREPEAT = 0x4000;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private HwndSource? _hwndSource;
    private readonly Dictionary<int, string> _idToAction = new();
    private int _nextId = 9001;
    private bool _disposed;

    public event Action<string>? HotkeyPressed;
    public List<HotkeyRegistrationResult> LastResults { get; private set; } = new();

    public GlobalHotkeyService()
    {
        var p = new HwndSourceParameters("ZenGadgetsHotkeySink")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0,
            ParentWindow = new IntPtr(-3) // HWND_MESSAGE
        };
        _hwndSource = new HwndSource(p);
        _hwndSource.AddHook(WndProc);
    }

    public List<HotkeyRegistrationResult> ApplyBindings(bool enabled, Dictionary<string, string> bindings)
    {
        UnregisterAll();
        var results = new List<HotkeyRegistrationResult>();
        if (!enabled || _hwndSource == null)
        {
            LastResults = results;
            return results;
        }

        foreach (var kv in bindings)
        {
            if (string.IsNullOrWhiteSpace(kv.Value)) continue;
            if (!TryParseShortcut(kv.Value, out uint mods, out uint vk))
            {
                results.Add(new HotkeyRegistrationResult { ActionId = kv.Key, Shortcut = kv.Value, Registered = false });
                continue;
            }

            int id = _nextId++;
            bool ok = RegisterHotKey(_hwndSource.Handle, id, mods | MOD_NOREPEAT, vk);
            if (ok) _idToAction[id] = kv.Key;
            results.Add(new HotkeyRegistrationResult { ActionId = kv.Key, Shortcut = kv.Value, Registered = ok });
        }

        LastResults = results;
        return results;
    }

    public void UnregisterAll()
    {
        if (_hwndSource == null) return;
        foreach (int id in _idToAction.Keys)
        {
            try { UnregisterHotKey(_hwndSource.Handle, id); } catch { }
        }
        _idToAction.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            if (_idToAction.TryGetValue(id, out string? actionId))
            {
                handled = true;
                HotkeyPressed?.Invoke(actionId);
            }
        }
        return IntPtr.Zero;
    }

    public static bool TryParseShortcut(string shortcut, out uint modifiers, out uint vk)
    {
        modifiers = 0;
        vk = 0;
        if (string.IsNullOrWhiteSpace(shortcut)) return false;

        var parts = shortcut.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string raw in parts)
        {
            string p = raw.ToUpperInvariant();
            switch (p)
            {
                case "CTRL":
                case "CONTROL":
                    modifiers |= MOD_CONTROL;
                    break;
                case "ALT":
                    modifiers |= MOD_ALT;
                    break;
                case "SHIFT":
                    modifiers |= MOD_SHIFT;
                    break;
                case "WIN":
                case "WINDOWS":
                    modifiers |= MOD_WIN;
                    break;
                case "SPACE":
                    vk = 0x20;
                    break;
                case "ENTER":
                case "RETURN":
                    vk = 0x0D;
                    break;
                case "TAB":
                    vk = 0x09;
                    break;
                case "ESC":
                case "ESCAPE":
                    vk = 0x1B;
                    break;
                default:
                    if (p.Length == 1 && ((p[0] >= 'A' && p[0] <= 'Z') || (p[0] >= '0' && p[0] <= '9')))
                    {
                        vk = p[0];
                    }
                    else if (p.StartsWith("F") && int.TryParse(p[1..], out int fn) && fn >= 1 && fn <= 12)
                    {
                        vk = (uint)(0x70 + (fn - 1));
                    }
                    else
                    {
                        return false;
                    }
                    break;
            }
        }

        return modifiers != 0 && vk != 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        UnregisterAll();
        if (_hwndSource != null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource.Dispose();
            _hwndSource = null;
        }
    }
}
