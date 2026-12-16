using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

namespace ZenGadgets.Gadgets.Audio;

public sealed class AudioDeviceInfo
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public bool IsDefault { get; init; }
    public int VolumePercent { get; set; } = 100;
    public bool Muted { get; set; }
}

public sealed class AudioAppSessionInfo
{
    public int Pid { get; init; }
    public List<int> Pids { get; init; } = new();
    public string ProcessName { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string? ExecutablePath { get; init; }
    public bool IsSystemSounds { get; init; }
    public bool IsActive { get; init; } // AudioSessionStateActive == 1 (currently outputting audio)
    public int SessionCount { get; init; } = 1;
    public int VolumePercent { get; set; } = 100;
    public bool Muted { get; set; }
}

/// <summary>
/// Pure Win32/COM Core Audio controller:
/// - Playback device enumeration, default switching (IPolicyConfig), and per-device volume/mute (IAudioEndpointVolume)
/// - Per-application audio session mixer (IAudioSessionManager2 / IAudioSessionControl2 / ISimpleAudioVolume)
/// Zero external NuGet dependencies, zero admin required.
/// </summary>
public static class ZenAudioEngine
{
    private const int eRender = 0;
    private const int eConsole = 0;
    private const int eMultimedia = 1;
    private const int eCommunications = 2;
    private const uint DEVICE_STATE_ACTIVE = 0x00000001;
    private const uint STGM_READ = 0;
    private const uint CLSCTX_ALL = 23;

    private const int AudioSessionStateInactive = 0;
    private const int AudioSessionStateActive = 1;
    private const int AudioSessionStateExpired = 2;

    private static readonly PROPERTYKEY PKEY_Device_FriendlyName = new()
    {
        fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"),
        pid = 14
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPERTYKEY { public Guid fmtid; public uint pid; }

    [StructLayout(LayoutKind.Explicit)]
    private struct PROPVARIANT
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public IntPtr pwszVal;
        [FieldOffset(16)] private long _pad;
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PROPVARIANT pvar);

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorComObject { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint dwStateMask, out IMMDeviceCollection ppDevices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr pClient);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr pClient);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint pcDevices);
        [PreserveSig] int Item(uint nDevice, out IMMDevice ppDevice);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        [PreserveSig] int OpenPropertyStore(uint stgmAccess, out IPropertyStore ppProperties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint cProps);
        [PreserveSig] int GetAt(uint iProp, out PROPERTYKEY pkey);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr pNotify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr pNotify);
        [PreserveSig] int GetChannelCount(out uint pnChannelCount);
        [PreserveSig] int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
        [PreserveSig] int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
        [PreserveSig] int GetMasterVolumeLevel(out float pfLevelDB);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float pfLevel);
        [PreserveSig] int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
        [PreserveSig] int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
    }

    // IAudioSessionManager2 inherits IAudioSessionManager (2 base methods MUST precede GetSessionEnumerator!)
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        // IAudioSessionManager base methods
        [PreserveSig] int GetAudioSessionControl(IntPtr AudioSessionGuid, uint StreamFlags, out IntPtr SessionControl);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr AudioSessionGuid, uint StreamFlags, out ISimpleAudioVolume AudioVolume);
        // IAudioSessionManager2 methods
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator SessionEnum);
        [PreserveSig] int RegisterSessionNotification(IntPtr SessionNotification);
        [PreserveSig] int UnregisterSessionNotification(IntPtr SessionNotification);
        [PreserveSig] int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string sessionID, IntPtr duckNotification);
        [PreserveSig] int UnregisterDuckNotification(IntPtr duckNotification);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int SessionCount);
        [PreserveSig] int GetSession(int SessionCount, [MarshalAs(UnmanagedType.IUnknown)] out object Session);
    }

    // IAudioSessionControl2 inherits IAudioSessionControl (9 base methods MUST precede GetSessionIdentifier!)
    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        // IAudioSessionControl base methods (1..9)
        [PreserveSig] int GetState(out int pRetVal);
        [PreserveSig] int GetDisplayName(out IntPtr pRetVal);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string Value, ref Guid EventContext);
        [PreserveSig] int GetIconPath(out IntPtr pRetVal);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string Value, ref Guid EventContext);
        [PreserveSig] int GetGroupingParam(out Guid pRetVal);
        [PreserveSig] int SetGroupingParam(ref Guid Override, ref Guid EventContext);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr NewNotifications);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr NewNotifications);
        // IAudioSessionControl2 methods (10..14)
        [PreserveSig] int GetSessionIdentifier(out IntPtr pRetVal);
        [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr pRetVal);
        [PreserveSig] int GetProcessId(out uint pRetVal);
        [PreserveSig] int IsSystemSoundsSession();
        [PreserveSig] int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float fLevel, ref Guid EventContext);
        [PreserveSig] int GetMasterVolume(out float pfLevel);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid EventContext);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
    }

    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfigClientComObject { }

    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, out IntPtr ppFormat);
        [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, out IntPtr ppFormat);
        [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName);
        [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pEndpointFormat, IntPtr mixFormat);
        [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, out long pmftDefaultPeriod, out long pmftMinimumPeriod);
        [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, ref long pmftPeriod);
        [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pMode);
        [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr mode);
        [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bFxStore, ref PROPERTYKEY key, out PROPVARIANT pv);
        [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bFxStore, ref PROPERTYKEY key, ref PROPVARIANT pv);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int role);
    }

    // ==================== Playback Devices & Per-Device Volume ====================

    public static List<AudioDeviceInfo> GetPlaybackDevices()
    {
        var list = new List<AudioDeviceInfo>();
        IMMDeviceEnumerator? enumerator = null;
        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            string defaultId = "";
            if (enumerator.GetDefaultAudioEndpoint(eRender, eMultimedia, out var defDev) == 0 && defDev != null)
            {
                try { defDev.GetId(out defaultId); }
                finally { Marshal.ReleaseComObject(defDev); }
            }

            if (enumerator.EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE, out var col) == 0 && col != null)
            {
                try
                {
                    col.GetCount(out uint count);
                    for (uint i = 0; i < count; i++)
                    {
                        if (col.Item(i, out var dev) != 0 || dev == null) continue;
                        try
                        {
                            dev.GetId(out string id);
                            string name = ReadFriendlyName(dev);
                            var (vol, muted) = ReadDeviceVolume(dev);
                            list.Add(new AudioDeviceInfo
                            {
                                Id = id ?? "",
                                Name = string.IsNullOrWhiteSpace(name) ? (id ?? "Audio Device") : name,
                                IsDefault = string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase),
                                VolumePercent = vol,
                                Muted = muted
                            });
                        }
                        finally { Marshal.ReleaseComObject(dev); }
                    }
                }
                finally { Marshal.ReleaseComObject(col); }
            }
        }
        catch { }
        finally
        {
            if (enumerator != null) Marshal.ReleaseComObject(enumerator);
        }
        return list.OrderByDescending(d => d.IsDefault).ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static bool SetDefaultPlaybackDevice(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return false;
        object? policyObj = null;
        try
        {
            policyObj = new PolicyConfigClientComObject();
            var pc = (IPolicyConfig)policyObj;
            int r0 = pc.SetDefaultEndpoint(deviceId, eConsole);
            int r1 = pc.SetDefaultEndpoint(deviceId, eMultimedia);
            int r2 = pc.SetDefaultEndpoint(deviceId, eCommunications);
            return r0 == 0 || r1 == 0 || r2 == 0;
        }
        catch { return false; }
        finally
        {
            if (policyObj != null) Marshal.ReleaseComObject(policyObj);
        }
    }

    public static bool SetDeviceVolume(string deviceId, int percent)
    {
        float scalar = Math.Clamp(percent, 0, 100) / 100f;
        return WithDeviceEndpointVolume(deviceId, vol =>
        {
            Guid ctx = Guid.Empty;
            return vol.SetMasterVolumeLevelScalar(scalar, ref ctx) == 0;
        }, false);
    }

    public static bool SetDeviceMute(string deviceId, bool muted)
    {
        return WithDeviceEndpointVolume(deviceId, vol =>
        {
            Guid ctx = Guid.Empty;
            return vol.SetMute(muted, ref ctx) == 0;
        }, false);
    }

    public static (int VolumePercent, bool Muted) GetMasterVolume()
    {
        return WithDeviceEndpointVolume(null, vol =>
        {
            vol.GetMasterVolumeLevelScalar(out float scalar);
            vol.GetMute(out bool muted);
            return ((int)Math.Round(Math.Clamp(scalar * 100f, 0, 100)), muted);
        }, (0, false));
    }

    public static bool SetMasterVolume(int percent) => SetDeviceVolume("", percent);

    public static bool SetMasterMute(bool muted) => SetDeviceMute("", muted);

    // ==================== Per-Application Audio Mixer ====================

    public static List<AudioAppSessionInfo> GetAppSessions(string? deviceId = null)
    {
        var grouped = new Dictionary<string, (int PrimaryPid, HashSet<int> Pids, string ProcName, string DisplayName, string? ExePath, bool IsSys, bool Active, int Count, float MaxVol, bool AllMuted)>(StringComparer.OrdinalIgnoreCase);

        ForEachSession(deviceId, (ctl2, simpleVol) =>
        {
            if (ctl2.GetState(out int state) != 0 || state == AudioSessionStateExpired)
                return;

            ctl2.GetProcessId(out uint rawPid);
            bool isSys = ctl2.IsSystemSoundsSession() == 0 || rawPid == 0;
            int keyPid = isSys ? 0 : (int)rawPid;

            string rawDisp = ReadCoTaskString(() => { ctl2.GetDisplayName(out IntPtr p); return p; });
            simpleVol.GetMasterVolume(out float level);
            simpleVol.GetMute(out bool muted);
            bool active = state == AudioSessionStateActive;

            string procName = "SystemSounds";
            string dispName = "システム音";
            string? exePath = null;

            if (!isSys)
            {
                try
                {
                    using var p = Process.GetProcessById(keyPid);
                    procName = p.ProcessName;
                    string winTitle = "";
                    try { winTitle = p.MainWindowTitle; } catch { }
                    try { exePath = p.MainModule?.FileName; } catch { }

                    if (!string.IsNullOrWhiteSpace(rawDisp) && !rawDisp.StartsWith("@", StringComparison.Ordinal))
                        dispName = rawDisp;
                    else if (!string.IsNullOrWhiteSpace(winTitle))
                        dispName = $"{procName} — {winTitle}";
                    else
                        dispName = procName;
                }
                catch
                {
                    return;
                }
            }

            string groupKey = isSys ? "__SYSTEM_SOUNDS__" : procName;
            if (grouped.TryGetValue(groupKey, out var existing))
            {
                existing.Pids.Add(keyPid);
                // Prefer display name with window title over bare process name
                string bestDisp = dispName.Length > existing.DisplayName.Length ? dispName : existing.DisplayName;
                grouped[groupKey] = (
                    active && !existing.Active ? keyPid : existing.PrimaryPid,
                    existing.Pids,
                    existing.ProcName,
                    bestDisp,
                    existing.ExePath ?? exePath,
                    existing.IsSys || isSys,
                    existing.Active || active,
                    existing.Count + 1,
                    active && !existing.Active ? level : Math.Max(existing.MaxVol, level),
                    existing.AllMuted && muted);
            }
            else
            {
                grouped[groupKey] = (keyPid, new HashSet<int> { keyPid }, procName, dispName, exePath, isSys, active, 1, level, muted);
            }
        });

        return grouped.Values.Select(v => new AudioAppSessionInfo
        {
            Pid = v.PrimaryPid,
            Pids = v.Pids.OrderBy(x => x).ToList(),
            ProcessName = v.ProcName,
            DisplayName = v.DisplayName,
            ExecutablePath = v.ExePath,
            IsSystemSounds = v.IsSys,
            IsActive = v.Active,
            SessionCount = v.Count,
            VolumePercent = (int)Math.Round(Math.Clamp(v.MaxVol * 100f, 0, 100)),
            Muted = v.AllMuted
        })
        .OrderByDescending(s => s.IsActive)
        .ThenBy(s => s.IsSystemSounds)
        .ThenBy(s => s.ProcessName, StringComparer.OrdinalIgnoreCase)
        .ToList();
    }

    public static bool SetAppVolume(AudioAppSessionInfo app, int percent, string? deviceId = null)
        => SetAppVolumeForPids(app.Pids.Count > 0 ? app.Pids : new[] { app.Pid }, percent, deviceId);

    public static bool SetAppVolume(int pid, int percent, string? deviceId = null)
        => SetAppVolumeForPids(new[] { pid }, percent, deviceId);

    public static bool SetAppVolumeForPids(IEnumerable<int> pids, int percent, string? deviceId = null)
    {
        var pidSet = new HashSet<int>(pids);
        float scalar = Math.Clamp(percent, 0, 100) / 100f;
        bool any = false;
        ForEachSession(deviceId, (ctl2, simpleVol) =>
        {
            if (ctl2.GetState(out int state) != 0 || state == AudioSessionStateExpired) return;
            ctl2.GetProcessId(out uint sPid);
            bool isSys = ctl2.IsSystemSoundsSession() == 0 || sPid == 0;
            int keyPid = isSys ? 0 : (int)sPid;
            if (!pidSet.Contains(keyPid)) return;

            Guid ctx = Guid.Empty;
            if (simpleVol.SetMasterVolume(scalar, ref ctx) == 0)
                any = true;
        });
        return any;
    }

    public static bool SetAppMute(AudioAppSessionInfo app, bool muted, string? deviceId = null)
        => SetAppMuteForPids(app.Pids.Count > 0 ? app.Pids : new[] { app.Pid }, muted, deviceId);

    public static bool SetAppMute(int pid, bool muted, string? deviceId = null)
        => SetAppMuteForPids(new[] { pid }, muted, deviceId);

    public static bool SetAppMuteForPids(IEnumerable<int> pids, bool muted, string? deviceId = null)
    {
        var pidSet = new HashSet<int>(pids);
        bool any = false;
        ForEachSession(deviceId, (ctl2, simpleVol) =>
        {
            if (ctl2.GetState(out int state) != 0 || state == AudioSessionStateExpired) return;
            ctl2.GetProcessId(out uint sPid);
            bool isSys = ctl2.IsSystemSoundsSession() == 0 || sPid == 0;
            int keyPid = isSys ? 0 : (int)sPid;
            if (!pidSet.Contains(keyPid)) return;

            Guid ctx = Guid.Empty;
            if (simpleVol.SetMute(muted, ref ctx) == 0)
                any = true;
        });
        return any;
    }

    public static AudioAppSessionInfo? FindAppSession(IReadOnlyList<AudioAppSessionInfo> sessions, string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return null;
        if (int.TryParse(query, out int pid))
        {
            var byPid = sessions.FirstOrDefault(s => s.Pid == pid);
            if (byPid != null) return byPid;
        }
        return sessions.FirstOrDefault(s => s.ProcessName.Equals(query, StringComparison.OrdinalIgnoreCase))
            ?? sessions.FirstOrDefault(s => s.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) || s.ProcessName.Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    // ==================== Internal COM Helpers ====================

    private static void ForEachSession(string? deviceId, Action<IAudioSessionControl2, ISimpleAudioVolume> visitor)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? dev = null;
        object? mgrObj = null;
        IAudioSessionEnumerator? sessionEnum = null;
        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            int hr = string.IsNullOrWhiteSpace(deviceId)
                ? enumerator.GetDefaultAudioEndpoint(eRender, eMultimedia, out dev)
                : enumerator.GetDevice(deviceId, out dev);
            if (hr != 0 || dev == null) return;

            Guid iidMgr = typeof(IAudioSessionManager2).GUID;
            if (dev.Activate(ref iidMgr, CLSCTX_ALL, IntPtr.Zero, out mgrObj) != 0 || mgrObj == null) return;

            var mgr = (IAudioSessionManager2)mgrObj;
            if (mgr.GetSessionEnumerator(out sessionEnum) != 0 || sessionEnum == null) return;

            if (sessionEnum.GetCount(out int count) != 0 || count <= 0) return;
            for (int i = 0; i < count; i++)
            {
                if (sessionEnum.GetSession(i, out object? rawSession) != 0 || rawSession == null) continue;
                try
                {
                    if (rawSession is IAudioSessionControl2 ctl2 && rawSession is ISimpleAudioVolume simpleVol)
                    {
                        visitor(ctl2, simpleVol);
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(rawSession);
                }
            }
        }
        catch { }
        finally
        {
            if (sessionEnum != null) Marshal.ReleaseComObject(sessionEnum);
            if (mgrObj != null) Marshal.ReleaseComObject(mgrObj);
            if (dev != null) Marshal.ReleaseComObject(dev);
            if (enumerator != null) Marshal.ReleaseComObject(enumerator);
        }
    }

    private static (int Vol, bool Muted) ReadDeviceVolume(IMMDevice dev)
    {
        object? volObj = null;
        try
        {
            Guid iid = typeof(IAudioEndpointVolume).GUID;
            if (dev.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out volObj) == 0 && volObj != null)
            {
                var vol = (IAudioEndpointVolume)volObj;
                vol.GetMasterVolumeLevelScalar(out float scalar);
                vol.GetMute(out bool muted);
                return ((int)Math.Round(Math.Clamp(scalar * 100f, 0, 100)), muted);
            }
        }
        catch { }
        finally
        {
            if (volObj != null) Marshal.ReleaseComObject(volObj);
        }
        return (100, false);
    }

    private static T WithDeviceEndpointVolume<T>(string? deviceId, Func<IAudioEndpointVolume, T> action, T fallback)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? dev = null;
        object? volObj = null;
        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            int hr = string.IsNullOrWhiteSpace(deviceId)
                ? enumerator.GetDefaultAudioEndpoint(eRender, eMultimedia, out dev)
                : enumerator.GetDevice(deviceId, out dev);
            if (hr != 0 || dev == null)
                return fallback;

            Guid iid = typeof(IAudioEndpointVolume).GUID;
            if (dev.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out volObj) != 0 || volObj == null)
                return fallback;

            return action((IAudioEndpointVolume)volObj);
        }
        catch { return fallback; }
        finally
        {
            if (volObj != null) Marshal.ReleaseComObject(volObj);
            if (dev != null) Marshal.ReleaseComObject(dev);
            if (enumerator != null) Marshal.ReleaseComObject(enumerator);
        }
    }

    private static string ReadCoTaskString(Func<IntPtr> getter)
    {
        IntPtr ptr = IntPtr.Zero;
        try
        {
            ptr = getter();
            return ptr == IntPtr.Zero ? "" : (Marshal.PtrToStringUni(ptr) ?? "");
        }
        catch { return ""; }
        finally
        {
            if (ptr != IntPtr.Zero) Marshal.FreeCoTaskMem(ptr);
        }
    }

    private static string ReadFriendlyName(IMMDevice dev)
    {
        IPropertyStore? store = null;
        try
        {
            if (dev.OpenPropertyStore(STGM_READ, out store) != 0 || store == null) return "";
            var key = PKEY_Device_FriendlyName;
            if (store.GetValue(ref key, out var pv) == 0)
            {
                try
                {
                    if (pv.vt == 31 && pv.pwszVal != IntPtr.Zero) // VT_LPWSTR
                        return Marshal.PtrToStringUni(pv.pwszVal) ?? "";
                }
                finally { PropVariantClear(ref pv); }
            }
        }
        catch { }
        finally
        {
            if (store != null) Marshal.ReleaseComObject(store);
        }
        return "";
    }
}
