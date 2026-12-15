using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ZenGadgets.Native;

public sealed class SessionLockInfo
{
    public bool? Locked { get; init; }
    public bool? Interactive { get; init; }
    public string State { get; init; } = "unknown"; // unlocked | locked | disconnected | unknown
    public int ConsoleSessionId { get; init; }
    public string Source { get; init; } = "";
}

/// <summary>
/// Zero-admin desktop session lock state detector.
/// Uses WTSGetActiveConsoleSessionId + WTSQuerySessionInformationW(WTSSessionInfoEx) + LogonUI cross-check,
/// so it works accurately both locally and when invoked remotely over SSH.
/// </summary>
public static class SessionStateReader
{
    private const int WTSSessionInfoEx = 25;
    private const int WTS_SESSIONSTATE_LOCK = 0;
    private const int WTS_SESSIONSTATE_UNLOCK = 1;
    private const int WTSActive = 0;
    private const int WTSDisconnected = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct WTSINFOEXW
    {
        public uint Level;
        public WTSINFOEX_LEVEL1_W Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WTSINFOEX_LEVEL1_W
    {
        public uint SessionId;
        public uint SessionState;
        public int SessionFlags;
        // Remaining fields not needed for lock state; marshal safely via pointer offset
    }

    [DllImport("kernel32.dll")]
    private static extern uint WTSGetActiveConsoleSessionId();

    [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSQuerySessionInformationW(
        IntPtr hServer,
        int sessionId,
        int wtsInfoClass,
        out IntPtr ppBuffer,
        out int pBytesReturned);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr pMemory);

    public static SessionLockInfo Read()
    {
        try
        {
            uint activeConsole = WTSGetActiveConsoleSessionId();
            if (activeConsole == 0xFFFFFFFF)
            {
                return new SessionLockInfo
                {
                    Locked = true,
                    Interactive = false,
                    State = "disconnected",
                    ConsoleSessionId = -1,
                    Source = "WTS"
                };
            }

            int consoleSid = (int)activeConsole;

            // Cross-check LogonUI.exe in the active console session (definitive on Windows 10/11 lock screen)
            bool logonUiRunning = false;
            try
            {
                foreach (var p in Process.GetProcessesByName("LogonUI"))
                {
                    try
                    {
                        if (p.SessionId == consoleSid)
                            logonUiRunning = true;
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            catch { }

            if (logonUiRunning)
            {
                return new SessionLockInfo
                {
                    Locked = true,
                    Interactive = false,
                    State = "locked",
                    ConsoleSessionId = consoleSid,
                    Source = "LogonUI"
                };
            }

            // Query WTS SessionInfoEx for active console session
            // Note: On x64 Windows, WTSINFOEX_LEVEL union is 8-byte aligned (contains LARGE_INTEGER),
            // so Level=0, SessionId=8, SessionState=12, SessionFlags=16.
            if (WTSQuerySessionInformationW(IntPtr.Zero, consoleSid, WTSSessionInfoEx, out IntPtr ptr, out int bytes) && ptr != IntPtr.Zero)
            {
                try
                {
                    int baseOff = IntPtr.Size == 8 ? 8 : 4;
                    if (bytes >= baseOff + 12)
                    {
                        uint level = (uint)Marshal.ReadInt32(ptr, 0);
                        uint sessionState = (uint)Marshal.ReadInt32(ptr, baseOff + 4);
                        int sessionFlags = Marshal.ReadInt32(ptr, baseOff + 8);

                        if (level == 1)
                        {
                            if (sessionState == WTSDisconnected)
                            {
                                return new SessionLockInfo
                                {
                                    Locked = true,
                                    Interactive = false,
                                    State = "disconnected",
                                    ConsoleSessionId = consoleSid,
                                    Source = "WTS"
                                };
                            }

                            if (sessionFlags == WTS_SESSIONSTATE_LOCK)
                            {
                                return new SessionLockInfo
                                {
                                    Locked = true,
                                    Interactive = false,
                                    State = "locked",
                                    ConsoleSessionId = consoleSid,
                                    Source = "WTS"
                                };
                            }

                            if (sessionFlags == WTS_SESSIONSTATE_UNLOCK || sessionState == WTSActive)
                            {
                                return new SessionLockInfo
                                {
                                    Locked = false,
                                    Interactive = true,
                                    State = "unlocked",
                                    ConsoleSessionId = consoleSid,
                                    Source = "WTS"
                                };
                            }
                        }
                    }
                }
                finally { WTSFreeMemory(ptr); }
            }

            return new SessionLockInfo
            {
                Locked = false,
                Interactive = true,
                State = "unlocked",
                ConsoleSessionId = consoleSid,
                Source = "LogonUI"
            };
        }
        catch
        {
            return new SessionLockInfo
            {
                Locked = null,
                Interactive = null,
                State = "unknown",
                ConsoleSessionId = -1,
                Source = ""
            };
        }
    }
}
