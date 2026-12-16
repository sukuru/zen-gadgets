using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Timers;
using Timer = System.Timers.Timer;

namespace ZenGadgets.Gadgets.Guard;

/// <summary>
/// Safe temporary keyboard input blocker for keyboard cleaning / pet-proofing.
/// Uses Win32 WH_KEYBOARD_LL while locked; supports auto-unlock timeout and instant Ctrl+Alt+U emergency unlock.
/// Zero overhead when unlocked (hook is unhooked completely).
/// </summary>
public sealed class ZenGuardService : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int VK_U = 0x55;
    private const int VK_CONTROL = 0x11;
    private const int VK_MENU = 0x12;

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookExW(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);

    private IntPtr _hookId = IntPtr.Zero;
    private LowLevelKeyboardProc? _procDelegate;
    private Timer? _autoUnlockTimer;
    private DateTime? _unlockAtUtc;

    public bool IsLocked => _hookId != IntPtr.Zero;
    public long BlockedKeyCount { get; private set; }

    public string StatusSummary
    {
        get
        {
            if (!IsLocked) return "解除中";
            if (_unlockAtUtc.HasValue)
            {
                var rem = _unlockAtUtc.Value - DateTime.UtcNow;
                if (rem < TimeSpan.Zero) rem = TimeSpan.Zero;
                return $"ロック中 (残 {(int)Math.Ceiling(rem.TotalSeconds)}秒)";
            }
            return "ロック中 (無期限)";
        }
    }

    public event Action? StateChanged;

    public bool Lock(int autoUnlockSeconds = 60)
    {
        if (IsLocked) return true;
        BlockedKeyCount = 0;

        _procDelegate = HookCallback;
        using var curProc = Process.GetCurrentProcess();
        using var curMod = curProc.MainModule;
        IntPtr hMod = GetModuleHandleW(curMod?.ModuleName);
        _hookId = SetWindowsHookExW(WH_KEYBOARD_LL, _procDelegate, hMod, 0);
        if (_hookId == IntPtr.Zero) return false;

        if (autoUnlockSeconds > 0)
        {
            _unlockAtUtc = DateTime.UtcNow.AddSeconds(autoUnlockSeconds);
            _autoUnlockTimer = new Timer(1000) { AutoReset = true };
            _autoUnlockTimer.Elapsed += (_, _) =>
            {
                if (_unlockAtUtc.HasValue && DateTime.UtcNow >= _unlockAtUtc.Value)
                {
                    Unlock();
                }
                else
                {
                    StateChanged?.Invoke();
                }
            };
            _autoUnlockTimer.Start();
        }
        else
        {
            _unlockAtUtc = null;
        }

        StateChanged?.Invoke();
        return true;
    }

    public void Unlock()
    {
        _autoUnlockTimer?.Stop();
        _autoUnlockTimer?.Dispose();
        _autoUnlockTimer = null;
        _unlockAtUtc = null;

        if (_hookId != IntPtr.Zero)
        {
            try { UnhookWindowsHookEx(_hookId); } catch { }
            _hookId = IntPtr.Zero;
            _procDelegate = null;
        }

        StateChanged?.Invoke();
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            int vkCode = Marshal.ReadInt32(lParam);

            // Always allow Ctrl + Alt + U as keyboard emergency unlock
            if ((msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN) && vkCode == VK_U)
            {
                bool ctrl = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
                bool alt = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;
                if (ctrl && alt)
                {
                    Unlock();
                    return CallNextHookEx(_hookId, nCode, wParam, lParam);
                }
            }

            if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
            {
                BlockedKeyCount++;
                StateChanged?.Invoke();
            }
            return new IntPtr(1);
        }
        return CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    public void Dispose() => Unlock();
}
