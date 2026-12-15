using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using ZenGadgets.Services;

namespace ZenGadgets.Gadgets.Eject;

public sealed class UsbDriveInfo
{
    public string DriveLetter { get; init; } = "";   // e.g. "E:"
    public string RootPath { get; init; } = "";      // e.g. "E:\"
    public string VolumeLabel { get; init; } = "";
    public string ModelName { get; init; } = "";
    public string BusName { get; init; } = "USB";
    public bool IsUsb { get; init; }
    public bool IsRemovable { get; init; }
    public int DeviceNumber { get; init; } = -1;
    public uint EjectDevInst { get; init; }
    public double TotalGb { get; init; }
    public double FreeGb { get; init; }
    public double UsedPercent => TotalGb > 0 ? Math.Clamp((TotalGb - FreeGb) / TotalGb * 100.0, 0, 100) : 0;
}

public sealed class EjectResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = "";
    public string VetoName { get; init; } = "";
    public List<LockingProcessInfo> LockingProcesses { get; init; } = new();
}

public sealed class LockingProcessInfo
{
    public int Pid { get; init; }
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
}

public static class UsbEjectEngine
{
    private const uint IOCTL_STORAGE_GET_DEVICE_NUMBER = 0x002D1080;
    private const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x002D1400;
    private const uint FILE_SHARE_READ = 1;
    private const uint FILE_SHARE_WRITE = 2;
    private const uint OPEN_EXISTING = 3;
    private const uint DIGCF_PRESENT = 0x02;
    private const uint DIGCF_DEVICEINTERFACE = 0x10;
    private const uint CR_SUCCESS = 0;
    private const uint CM_DRP_CAPABILITIES = 0x00000010;
    private const uint CM_DEVCAP_REMOVABLE = 0x00000004;
    private const byte BusTypeUsb = 7;

    private static readonly Guid GUID_DEVINTERFACE_DISK = new("53f56307-b6bf-11d0-94f2-00a0c91efb8b");

    [StructLayout(LayoutKind.Sequential)]
    private struct STORAGE_DEVICE_NUMBER
    {
        public uint DeviceType;
        public uint DeviceNumber;
        public uint PartitionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct STORAGE_PROPERTY_QUERY
    {
        public uint PropertyId;
        public uint QueryType;
        public byte AdditionalParameters;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public uint cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA
    {
        public uint cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RM_UNIQUE_PROCESS
    {
        public int dwProcessId;
        public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RM_PROCESS_INFO
    {
        public RM_UNIQUE_PROCESS Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strAppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string strServiceShortName;
        public uint ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;
        [MarshalAs(UnmanagedType.Bool)] public bool bRestartable;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttrs, uint creationDisposition, uint flagsAndAttrs, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(IntPtr hDevice, uint ioControlCode, IntPtr inBuf, uint inBufSize, IntPtr outBuf, uint outBufSize, out uint bytesReturned, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr devInfoSet, IntPtr devInfoData, ref Guid interfaceClassGuid, uint memberIndex, ref SP_DEVICE_INTERFACE_DATA devInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr devInfoSet, ref SP_DEVICE_INTERFACE_DATA devInterfaceData, IntPtr detailData, uint detailDataSize, out uint requiredSize, ref SP_DEVINFO_DATA devInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr devInfoSet);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Parent(out uint pdnDevInst, uint dnDevInst, uint ulFlags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_DevNode_Registry_PropertyW(uint dnDevInst, uint ulProperty, out uint regDataType, IntPtr buffer, ref uint length, uint ulFlags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Request_Device_EjectW(uint dnDevInst, out int pVetoType, StringBuilder pszVetoName, uint ulNameLength, uint ulFlags);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint pSessionHandle, int dwSessionFlags, string strSessionKey);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(uint pSessionHandle, uint nFiles, string[] rgsFileNames, uint nApplications, IntPtr rgApplications, uint nServices, IntPtr rgsServiceNames);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmGetList(uint dwSessionHandle, out uint pnProcInfoNeeded, ref uint pnProcInfo, [In, Out] RM_PROCESS_INFO[]? rgAffectedApps, out uint lpdwRebootReasons);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint pSessionHandle);

    public static List<UsbDriveInfo> GetEjectableDrives()
    {
        var result = new List<UsbDriveInfo>();
        string sysDrive = Path.GetPathRoot(Environment.SystemDirectory)?.TrimEnd('\\') ?? "C:";
        var diskDevInstMap = BuildDiskNumberToDevInstMap();

        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                if (d.DriveType is not (DriveType.Removable or DriveType.Fixed)) continue;
                string letter = d.Name.TrimEnd('\\');
                if (letter.Equals(sysDrive, StringComparison.OrdinalIgnoreCase)) continue;

                var (devNum, busType, model, removableMedia) = QueryDriveProperties(letter);
                bool isUsb = busType == BusTypeUsb;
                bool isRemovable = d.DriveType == DriveType.Removable || removableMedia;

                if (!isUsb && !isRemovable) continue;

                uint ejectInst = 0;
                if (devNum >= 0 && diskDevInstMap.TryGetValue(devNum, out uint diskInst))
                {
                    ejectInst = FindEjectableAncestor(diskInst);
                }

                double totalGb = 0, freeGb = 0;
                string volLabel = "";
                try
                {
                    if (d.IsReady)
                    {
                        const double gb = 1024.0 * 1024.0 * 1024.0;
                        totalGb = d.TotalSize / gb;
                        freeGb = d.AvailableFreeSpace / gb;
                        volLabel = d.VolumeLabel ?? "";
                    }
                }
                catch { }

                result.Add(new UsbDriveInfo
                {
                    DriveLetter = letter,
                    RootPath = d.Name,
                    VolumeLabel = volLabel,
                    ModelName = string.IsNullOrWhiteSpace(model) ? (string.IsNullOrWhiteSpace(volLabel) ? "USB ストレージ" : volLabel) : model,
                    BusName = isUsb ? "USB" : "リムーバブル",
                    IsUsb = isUsb,
                    IsRemovable = isRemovable,
                    DeviceNumber = devNum,
                    EjectDevInst = ejectInst,
                    TotalGb = totalGb,
                    FreeGb = freeGb
                });
            }
        }
        catch { }

        return result;
    }

    public static EjectResult EjectDrive(UsbDriveInfo drive)
    {
        uint targetInst = drive.EjectDevInst;
        if (targetInst == 0)
        {
            var refreshed = GetEjectableDrives().FirstOrDefault(d => d.DriveLetter.Equals(drive.DriveLetter, StringComparison.OrdinalIgnoreCase));
            if (refreshed == null)
                return new EjectResult { Success = true, Message = $"{drive.DriveLetter} はすでに取り外されています。" };
            targetInst = refreshed.EjectDevInst;
        }

        if (targetInst == 0)
            return new EjectResult { Success = false, Message = "このデバイスの取り外しノードを取得できませんでした。" };

        var vetoBuf = new StringBuilder(260);
        uint cr = CM_Request_Device_EjectW(targetInst, out int vetoType, vetoBuf, (uint)vetoBuf.Capacity, 0);
        if (cr == CR_SUCCESS && vetoType == 0)
        {
            return new EjectResult
            {
                Success = true,
                Message = $"{drive.DriveLetter} ({drive.ModelName}) を安全に取り外しました。ケーブルを抜いて問題ありません。"
            };
        }

        var blockers = FindLockingProcesses(drive.RootPath, drive.VolumeLabel);
        string vetoName = vetoBuf.ToString().Trim();
        return new EjectResult
        {
            Success = false,
            VetoName = vetoName,
            LockingProcesses = blockers,
            Message = blockers.Count > 0
                ? $"{drive.DriveLetter} は他のアプリが使用中のため取り外せませんでした（{blockers.Count} 件検出）。"
                : $"{drive.DriveLetter} を取り外せませんでした（使用中のアプリまたはエクスプローラーを閉じて再試行してください）。"
        };
    }

    public static List<LockingProcessInfo> FindLockingProcesses(string rootPath, string volumeLabel)
    {
        var found = new Dictionary<int, LockingProcessInfo>();
        int myPid = Environment.ProcessId;

        // 1. Check files in root / recently modified files via Windows Restart Manager
        try
        {
            var sampleFiles = new List<string>();
            if (Directory.Exists(rootPath))
            {
                try
                {
                    foreach (string f in Directory.EnumerateFiles(rootPath).Take(40))
                        sampleFiles.Add(f);
                    foreach (string sub in Directory.EnumerateDirectories(rootPath).Take(10))
                    {
                        try
                        {
                            foreach (string f in Directory.EnumerateFiles(sub).Take(10))
                                sampleFiles.Add(f);
                        }
                        catch { }
                    }
                }
                catch { }
            }

            if (sampleFiles.Count > 0 && RmStartSession(out uint session, 0, Guid.NewGuid().ToString("N")) == 0)
            {
                try
                {
                    if (RmRegisterResources(session, (uint)sampleFiles.Count, sampleFiles.ToArray(), 0, IntPtr.Zero, 0, IntPtr.Zero) == 0)
                    {
                        uint needed = 0, count = 0;
                        int rc = RmGetList(session, out needed, ref count, null, out _);
                        if (rc == 234 && needed > 0) // ERROR_MORE_DATA
                        {
                            var infos = new RM_PROCESS_INFO[needed];
                            count = needed;
                            if (RmGetList(session, out needed, ref count, infos, out _) == 0)
                            {
                                for (int i = 0; i < count; i++)
                                {
                                    int pid = infos[i].Process.dwProcessId;
                                    if (pid <= 4 || pid == myPid) continue;
                                    found[pid] = new LockingProcessInfo
                                    {
                                        Pid = pid,
                                        Name = string.IsNullOrWhiteSpace(infos[i].strAppName) ? $"PID {pid}" : infos[i].strAppName,
                                        Description = "ファイルを使用中"
                                    };
                                }
                            }
                        }
                    }
                }
                finally { RmEndSession(session); }
            }
        }
        catch { }

        // 2. Check processes running from that drive or having its drive letter/label in window title
        string drivePrefix = rootPath.TrimEnd('\\') + "\\";
        try
        {
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id <= 4 || p.Id == myPid || found.ContainsKey(p.Id)) continue;
                    string? exe = null;
                    try { exe = p.MainModule?.FileName; } catch { }
                    if (!string.IsNullOrEmpty(exe) && exe.StartsWith(drivePrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        found[p.Id] = new LockingProcessInfo { Pid = p.Id, Name = p.ProcessName, Description = "このドライブ上から実行中" };
                        continue;
                    }

                    string title = p.MainWindowTitle;
                    if (!string.IsNullOrWhiteSpace(title) &&
                        (title.Contains(drivePrefix.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ||
                         (!string.IsNullOrWhiteSpace(volumeLabel) && title.Contains(volumeLabel, StringComparison.OrdinalIgnoreCase))))
                    {
                        found[p.Id] = new LockingProcessInfo { Pid = p.Id, Name = p.ProcessName, Description = $"ウィンドウ表示中: {title}" };
                    }
                }
                catch { }
                finally { p.Dispose(); }
            }
        }
        catch { }

        return found.Values.ToList();
    }

    private static (int DeviceNumber, byte BusType, string Model, bool RemovableMedia) QueryDriveProperties(string driveLetter)
    {
        int devNum = -1;
        byte busType = 0;
        string model = "";
        bool removable = false;

        IntPtr h = CreateFileW($@"\\.\{driveLetter}", 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (h == IntPtr.Zero || h == new IntPtr(-1))
            return (devNum, busType, model, removable);

        try
        {
            int sdnSize = Marshal.SizeOf<STORAGE_DEVICE_NUMBER>();
            IntPtr sdnPtr = Marshal.AllocHGlobal(sdnSize);
            try
            {
                if (DeviceIoControl(h, IOCTL_STORAGE_GET_DEVICE_NUMBER, IntPtr.Zero, 0, sdnPtr, (uint)sdnSize, out _, IntPtr.Zero))
                {
                    var sdn = Marshal.PtrToStructure<STORAGE_DEVICE_NUMBER>(sdnPtr);
                    devNum = (int)sdn.DeviceNumber;
                }
            }
            finally { Marshal.FreeHGlobal(sdnPtr); }

            var query = new STORAGE_PROPERTY_QUERY { PropertyId = 0, QueryType = 0 };
            int qSize = Marshal.SizeOf<STORAGE_PROPERTY_QUERY>();
            IntPtr qPtr = Marshal.AllocHGlobal(qSize);
            const int outSize = 1024;
            IntPtr outPtr = Marshal.AllocHGlobal(outSize);
            try
            {
                Marshal.StructureToPtr(query, qPtr, false);
                if (DeviceIoControl(h, IOCTL_STORAGE_QUERY_PROPERTY, qPtr, (uint)qSize, outPtr, outSize, out uint ret, IntPtr.Zero) && ret >= 36)
                {
                    byte[] data = new byte[ret];
                    Marshal.Copy(outPtr, data, 0, (int)ret);
                    removable = data[10] != 0; // STORAGE_DEVICE_DESCRIPTOR.RemovableMedia is at byte offset 10
                    uint vendorOff = BitConverter.ToUInt32(data, 12);
                    uint productOff = BitConverter.ToUInt32(data, 16);
                    busType = data[28];

                    string vendor = ReadCString(data, vendorOff);
                    string product = ReadCString(data, productOff);
                    model = $"{vendor} {product}".Trim();
                    while (model.Contains("  ")) model = model.Replace("  ", " ");
                }
            }
            finally
            {
                Marshal.FreeHGlobal(qPtr);
                Marshal.FreeHGlobal(outPtr);
            }
        }
        finally { CloseHandle(h); }

        return (devNum, busType, model, removable);
    }

    private static string ReadCString(byte[] buf, uint offset)
    {
        if (offset == 0 || offset >= buf.Length) return "";
        int end = (int)offset;
        while (end < buf.Length && buf[end] != 0) end++;
        return Encoding.ASCII.GetString(buf, (int)offset, end - (int)offset).Trim();
    }

    private static Dictionary<int, uint> BuildDiskNumberToDevInstMap()
    {
        var map = new Dictionary<int, uint>();
        Guid diskGuid = GUID_DEVINTERFACE_DISK;
        IntPtr hDevInfo = SetupDiGetClassDevsW(ref diskGuid, null, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (hDevInfo == IntPtr.Zero || hDevInfo == new IntPtr(-1)) return map;

        try
        {
            uint index = 0;
            while (true)
            {
                var iface = new SP_DEVICE_INTERFACE_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
                if (!SetupDiEnumDeviceInterfaces(hDevInfo, IntPtr.Zero, ref diskGuid, index++, ref iface))
                    break;

                var devData = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>() };
                SetupDiGetDeviceInterfaceDetailW(hDevInfo, ref iface, IntPtr.Zero, 0, out uint reqSize, ref devData);
                if (reqSize == 0) continue;

                IntPtr detailBuf = Marshal.AllocHGlobal((int)reqSize);
                try
                {
                    Marshal.WriteInt32(detailBuf, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetailW(hDevInfo, ref iface, detailBuf, reqSize, out _, ref devData))
                        continue;

                    string? devPath = Marshal.PtrToStringUni(detailBuf + 4);
                    if (string.IsNullOrEmpty(devPath)) continue;

                    IntPtr hDisk = CreateFileW(devPath, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
                    if (hDisk == IntPtr.Zero || hDisk == new IntPtr(-1)) continue;
                    try
                    {
                        int sdnSize = Marshal.SizeOf<STORAGE_DEVICE_NUMBER>();
                        IntPtr sdnPtr = Marshal.AllocHGlobal(sdnSize);
                        try
                        {
                            if (DeviceIoControl(hDisk, IOCTL_STORAGE_GET_DEVICE_NUMBER, IntPtr.Zero, 0, sdnPtr, (uint)sdnSize, out _, IntPtr.Zero))
                            {
                                var sdn = Marshal.PtrToStructure<STORAGE_DEVICE_NUMBER>(sdnPtr);
                                map[(int)sdn.DeviceNumber] = devData.DevInst;
                            }
                        }
                        finally { Marshal.FreeHGlobal(sdnPtr); }
                    }
                    finally { CloseHandle(hDisk); }
                }
                finally { Marshal.FreeHGlobal(detailBuf); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(hDevInfo); }

        return map;
    }

    private static uint FindEjectableAncestor(uint devInst)
    {
        uint current = devInst;
        uint best = devInst;
        for (int depth = 0; depth < 6; depth++)
        {
            if (IsRemovableNode(current))
                best = current;

            if (CM_Get_Parent(out uint parent, current, 0) != CR_SUCCESS || parent == 0)
                break;
            current = parent;
        }
        return best;
    }

    private static bool IsRemovableNode(uint devInst)
    {
        uint len = 4;
        IntPtr buf = Marshal.AllocHGlobal(4);
        try
        {
            if (CM_Get_DevNode_Registry_PropertyW(devInst, CM_DRP_CAPABILITIES, out _, buf, ref len, 0) == CR_SUCCESS)
            {
                uint caps = (uint)Marshal.ReadInt32(buf);
                return (caps & CM_DEVCAP_REMOVABLE) != 0;
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
        return false;
    }
}
