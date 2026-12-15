using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ZenGadgets.Native;

public sealed class DisplayDetailInfo
{
    public string DeviceName { get; init; } = "";
    public string Name { get; init; } = "";
    public string Connection { get; init; } = "Unknown";
    public int Width { get; init; }
    public int Height { get; init; }
    public double? RefreshRateHz { get; init; }
    public string Orientation { get; init; } = "landscape";
    public bool Primary { get; init; }
    public int X { get; init; }
    public int Y { get; init; }
    public bool? Blackout { get; set; }
}

/// <summary>
/// Pure Win32 CCD API (QueryDisplayConfig / DisplayConfigGetDeviceInfo) display reader.
/// Extracts EDID monitor friendly name, physical connection type (DisplayPort/HDMI/etc.),
/// exact refresh rate (e.g., 240Hz), resolution, and geometry with zero admin or WMI overhead.
/// </summary>
public static class DisplayInfoReader
{
    private const uint QDC_ONLY_ACTIVE_PATHS = 0x00000002;
    private const uint DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE = 1;
    private const uint DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME = 1;
    private const uint DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID { public uint LowPart; public int HighPart; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_RATIONAL { public uint Numerator; public uint Denominator; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_PATH_SOURCE_INFO
    {
        public LUID adapterId;
        public uint id;
        public uint modeInfoIdx;
        public uint statusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_PATH_TARGET_INFO
    {
        public LUID adapterId;
        public uint id;
        public uint modeInfoIdx;
        public uint outputTechnology;
        public uint rotation;
        public uint scaling;
        public DISPLAYCONFIG_RATIONAL refreshRate;
        public uint scanLineOrdering;
        [MarshalAs(UnmanagedType.Bool)] public bool targetAvailable;
        public uint statusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_PATH_INFO
    {
        public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo;
        public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo;
        public uint flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINTL { public int x; public int y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_SOURCE_MODE
    {
        public uint width;
        public uint height;
        public uint pixelFormat;
        public POINTL position;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct DISPLAYCONFIG_MODE_INFO
    {
        [FieldOffset(0)] public uint infoType;
        [FieldOffset(4)] public uint id;
        [FieldOffset(8)] public LUID adapterId;
        [FieldOffset(16)] public DISPLAYCONFIG_SOURCE_MODE sourceMode;
        [FieldOffset(60)] private uint _pad; // Total struct size = 64 bytes
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_DEVICE_INFO_HEADER
    {
        public uint type;
        public uint size;
        public LUID adapterId;
        public uint id;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAYCONFIG_SOURCE_DEVICE_NAME
    {
        public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string viewGdiDeviceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAYCONFIG_TARGET_DEVICE_NAME
    {
        public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
        public uint flags;
        public uint outputTechnology;
        public ushort edidManufactureId;
        public ushort edidProductCodeId;
        public uint connectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string monitorFriendlyDeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string monitorDevicePath;
    }

    [DllImport("user32.dll")]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);

    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(
        uint flags,
        ref uint numPathArrayElements,
        [Out] DISPLAYCONFIG_PATH_INFO[] pathInfoArray,
        ref uint numModeInfoArrayElements,
        [Out] DISPLAYCONFIG_MODE_INFO[] modeInfoArray,
        IntPtr currentTopologyId);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DEVICE_NAME requestPacket);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_TARGET_DEVICE_NAME requestPacket);

    public static List<DisplayDetailInfo> GetActiveDisplays(IReadOnlyCollection<string>? blackedOutDevices = null)
    {
        var results = new List<DisplayDetailInfo>();
        var screensByDev = Screen.AllScreens.ToDictionary(s => s.DeviceName, StringComparer.OrdinalIgnoreCase);

        try
        {
            if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out uint pathCount, out uint modeCount) == 0 && pathCount > 0)
            {
                var paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
                var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];

                if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero) == 0)
                {
                    for (int i = 0; i < pathCount; i++)
                    {
                        var p = paths[i];

                        // Source GDI device name (e.g., \\.\DISPLAY1)
                        var srcReq = new DISPLAYCONFIG_SOURCE_DEVICE_NAME
                        {
                            header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
                            {
                                type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME,
                                size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>(),
                                adapterId = p.sourceInfo.adapterId,
                                id = p.sourceInfo.id
                            }
                        };
                        string gdiName = DisplayConfigGetDeviceInfo(ref srcReq) == 0 ? (srcReq.viewGdiDeviceName ?? "") : "";

                        // Target friendly monitor name (e.g., KG251Q, GD242UD)
                        var tgtReq = new DISPLAYCONFIG_TARGET_DEVICE_NAME
                        {
                            header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
                            {
                                type = DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME,
                                size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>(),
                                adapterId = p.targetInfo.adapterId,
                                id = p.targetInfo.id
                            }
                        };
                        string friendly = DisplayConfigGetDeviceInfo(ref tgtReq) == 0 ? (tgtReq.monitorFriendlyDeviceName ?? "").Trim() : "";

                        double? hz = p.targetInfo.refreshRate.Denominator > 0
                            ? Math.Round((double)p.targetInfo.refreshRate.Numerator / p.targetInfo.refreshRate.Denominator, 1)
                            : null;

                        int w = 0, h = 0, x = 0, y = 0;
                        bool primary = false;
                        if (screensByDev.TryGetValue(gdiName, out var sc))
                        {
                            w = sc.Bounds.Width;
                            h = sc.Bounds.Height;
                            x = sc.Bounds.X;
                            y = sc.Bounds.Y;
                            primary = sc.Primary;
                        }
                        else if (p.sourceInfo.modeInfoIdx < modeCount && modes[p.sourceInfo.modeInfoIdx].infoType == DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE)
                        {
                            var sm = modes[p.sourceInfo.modeInfoIdx].sourceMode;
                            w = (int)sm.width;
                            h = (int)sm.height;
                            x = sm.position.x;
                            y = sm.position.y;
                            primary = x == 0 && y == 0;
                        }

                        bool? isBlackout = blackedOutDevices == null
                            ? null
                            : blackedOutDevices.Any(d => d.Equals(gdiName, StringComparison.OrdinalIgnoreCase));

                        results.Add(new DisplayDetailInfo
                        {
                            DeviceName = gdiName,
                            Name = string.IsNullOrEmpty(friendly) ? gdiName.Replace(@"\\.\", "") : friendly,
                            Connection = FormatOutputTechnology(p.targetInfo.outputTechnology),
                            Width = w,
                            Height = h,
                            RefreshRateHz = hz,
                            Orientation = h > w ? "portrait" : "landscape",
                            Primary = primary,
                            X = x,
                            Y = y,
                            Blackout = isBlackout
                        });
                    }
                }
            }
        }
        catch { }

        // Fallback to Screen.AllScreens if CCD API returned nothing
        if (results.Count == 0)
        {
            foreach (var sc in Screen.AllScreens)
            {
                bool? isBlackout = blackedOutDevices == null
                    ? null
                    : blackedOutDevices.Any(d => d.Equals(sc.DeviceName, StringComparison.OrdinalIgnoreCase));

                results.Add(new DisplayDetailInfo
                {
                    DeviceName = sc.DeviceName,
                    Name = sc.DeviceName.Replace(@"\\.\", ""),
                    Connection = "Unknown",
                    Width = sc.Bounds.Width,
                    Height = sc.Bounds.Height,
                    RefreshRateHz = null,
                    Orientation = sc.Bounds.Height > sc.Bounds.Width ? "portrait" : "landscape",
                    Primary = sc.Primary,
                    X = sc.Bounds.X,
                    Y = sc.Bounds.Y,
                    Blackout = isBlackout
                });
            }
        }

        return results.OrderByDescending(d => d.Primary).ThenBy(d => d.X).ToList();
    }

    private static string FormatOutputTechnology(uint tech)
    {
        // Mask out DISPLAYCONFIG_OUTPUT_TECHNOLOGY_INTERNAL (0x80000000) check first
        if (tech == 0x80000000) return "Internal";
        return tech switch
        {
            0 => "VGA",
            1 => "S-Video",
            2 => "Composite",
            3 => "Component",
            4 => "DVI",
            5 => "HDMI",
            6 => "LVDS",
            8 => "D-Jpn",
            9 => "SDI",
            10 => "DisplayPort",
            11 => "DisplayPort (Embedded)",
            12 => "UDI",
            13 => "UDI (Embedded)",
            14 => "SDTV",
            15 => "Miracast",
            16 => "Indirect Wired",
            17 => "Indirect Virtual",
            _ => $"Other({tech})"
        };
    }
}
