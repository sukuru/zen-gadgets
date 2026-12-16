using System.IO.MemoryMappedFiles;
using System.Text;

namespace ZenGadgets.Native;

/// <summary>
/// Zero-admin, zero-driver CPU temperature reader supporting multiple user-mode bridges:
/// 1) HWiNFO64 shared memory (Global\HWiNFO_SENS_SM2)
/// 2) Core Temp shared memory (CoreTempMappingObject)
/// 3) MSI Afterburner shared memory (MAHMSharedMemory)
/// 4) Windows ACPI / PDH Thermal Zone counters
/// Returns (null, null) cleanly if no user-mode CPU thermal provider is active.
/// </summary>
internal sealed class CpuTempReader : IDisposable
{
    private IntPtr _pdhQuery;
    private readonly List<IntPtr> _thermalCounters = new();
    private readonly byte[] _hwLabelBuf = new byte[128];
    private readonly byte[] _abNameBuf = new byte[260];
    private bool _pdhInitialized;
    private DateTime _nextSharedMemProbeUtc = DateTime.MinValue;
    private string? _detectedSharedMemKind;

    public CpuTempReader() => InitThermalZonePdh();

    private void InitThermalZonePdh()
    {
        try
        {
            uint len = 0;
            const string pattern = @"\Thermal Zone Information(*)\Temperature";
            Win32Native.PdhExpandWildCardPathW(null, pattern, null, ref len, 0);
            if (len == 0) return;

            char[] buffer = new char[len];
            if (Win32Native.PdhExpandWildCardPathW(null, pattern, buffer, ref len, 0) != 0)
                return;

            string[] paths = new string(buffer, 0, (int)len).Split('\0', StringSplitOptions.RemoveEmptyEntries);
            if (paths.Length == 0) return;

            if (Win32Native.PdhOpenQueryW(null, IntPtr.Zero, out _pdhQuery) != 0)
                return;

            foreach (string path in paths)
            {
                if (Win32Native.PdhAddEnglishCounterW(_pdhQuery, path, IntPtr.Zero, out IntPtr counter) == 0)
                    _thermalCounters.Add(counter);
            }

            if (_thermalCounters.Count > 0)
            {
                Win32Native.PdhCollectQueryData(_pdhQuery);
                _pdhInitialized = true;
            }
        }
        catch { _pdhInitialized = false; }
    }

    public (double? TempC, string? Source) Read()
    {
        DateTime utcNow = DateTime.UtcNow;

        if (_detectedSharedMemKind != null || utcNow >= _nextSharedMemProbeUtc)
        {
            if (_detectedSharedMemKind is null or "HWiNFO")
            {
                var hw = TryReadHwInfoSharedMemory();
                if (hw.HasValue) { _detectedSharedMemKind = "HWiNFO"; return (Math.Round(hw.Value, 1), "HWiNFO"); }
            }
            if (_detectedSharedMemKind is null or "CoreTemp")
            {
                var ct = TryReadCoreTempSharedMemory();
                if (ct.HasValue) { _detectedSharedMemKind = "CoreTemp"; return (Math.Round(ct.Value, 1), "CoreTemp"); }
            }
            if (_detectedSharedMemKind is null or "Afterburner")
            {
                var ab = TryReadAfterburnerSharedMemory();
                if (ab.HasValue) { _detectedSharedMemKind = "Afterburner"; return (Math.Round(ab.Value, 1), "Afterburner"); }
            }

            _detectedSharedMemKind = null;
            _nextSharedMemProbeUtc = utcNow.AddSeconds(30);
        }

        var tz = TryReadThermalZone();
        if (tz.HasValue)
            return (Math.Round(tz.Value, 1), "ACPI");

        return (null, null);
    }

    private double? TryReadThermalZone()
    {
        if (!_pdhInitialized || _pdhQuery == IntPtr.Zero) return null;
        try
        {
            if (Win32Native.PdhCollectQueryData(_pdhQuery) != 0) return null;
            double maxC = double.MinValue;
            foreach (IntPtr counter in _thermalCounters)
            {
                if (Win32Native.PdhGetFormattedCounterValue(counter, Win32Native.PDH_FMT_DOUBLE, out _, out var val) == 0)
                {
                    double c = val.doubleValue - 273.15;
                    if (c > 15.0 && c < 120.0 && c > maxC) maxC = c;
                }
            }
            return maxC > double.MinValue ? maxC : null;
        }
        catch { return null; }
    }

    private double? TryReadHwInfoSharedMemory()
    {
        if (!Win32Native.SharedMemoryExists(@"Global\HWiNFO_SENS_SM2") &&
            !Win32Native.SharedMemoryExists("HWiNFO_SENS_SM2"))
            return null;

        try
        {
            string mapName = Win32Native.SharedMemoryExists(@"Global\HWiNFO_SENS_SM2") ? @"Global\HWiNFO_SENS_SM2" : "HWiNFO_SENS_SM2";
            using var mmf = MemoryMappedFile.OpenExisting(mapName, MemoryMappedFileRights.Read);
            using var accessor = mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);

            if (accessor.ReadUInt32(0) != 0x53695748) return null;

            uint readingOffset = accessor.ReadUInt32(28);
            uint readingElementSize = accessor.ReadUInt32(32);
            uint numReadingElements = accessor.ReadUInt32(36);
            if (readingElementSize < 300 || numReadingElements == 0 || numReadingElements > 4096) return null;

            double? fallbackCpuTemp = null;

            for (uint i = 0; i < numReadingElements; i++)
            {
                long offset = readingOffset + (long)i * readingElementSize;
                if (accessor.ReadInt32(offset) != 1) continue;

                accessor.ReadArray(offset + 12, _hwLabelBuf, 0, 128);
                int z = Array.IndexOf(_hwLabelBuf, (byte)0);
                string label = Encoding.ASCII.GetString(_hwLabelBuf, 0, z >= 0 ? z : 128);

                double value = accessor.ReadDouble(offset + 12 + 128 + 128 + 16);
                if (value < 15.0 || value > 120.0) continue;

                if (label.Contains("Tctl/Tdie", StringComparison.OrdinalIgnoreCase)
                    || label.Contains("CPU Package", StringComparison.OrdinalIgnoreCase)
                    || label.Contains("CPU (Tctl", StringComparison.OrdinalIgnoreCase))
                    return value;

                if (fallbackCpuTemp == null && label.Contains("CPU", StringComparison.OrdinalIgnoreCase))
                    fallbackCpuTemp = value;
            }
            return fallbackCpuTemp;
        }
        catch { return null; }
    }

    private static double? TryReadCoreTempSharedMemory()
    {
        if (!Win32Native.SharedMemoryExists("CoreTempMappingObject")) return null;

        try
        {
            using var mmf = MemoryMappedFile.OpenExisting("CoreTempMappingObject", MemoryMappedFileRights.Read);
            using var accessor = mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);

            // CORE_TEMP_SHARED_DATA:
            // uiLoad[256] (1024) + uiTjMax[128] (512) + uiCoreCnt (4) + uiCPUCnt (4) + fTemp[256] (1024)
            uint coreCnt = accessor.ReadUInt32(1024 + 512);
            if (coreCnt == 0 || coreCnt > 256) return null;

            int tempOffset = 1024 + 512 + 8;
            int fahrenheitOffset = tempOffset + 1024 + 4 + 4 + 4 + 4 + 100; // ucFahrenheit at end of basic struct
            bool isFahrenheit = false;
            try { isFahrenheit = accessor.ReadByte(fahrenheitOffset) != 0; } catch { }

            double maxC = double.MinValue;
            for (int i = 0; i < Math.Min((int)coreCnt, 64); i++)
            {
                float t = accessor.ReadSingle(tempOffset + i * 4);
                double c = isFahrenheit ? (t - 32.0) * 5.0 / 9.0 : t;
                if (c > 15.0 && c < 120.0 && c > maxC)
                    maxC = c;
            }
            return maxC > double.MinValue ? maxC : null;
        }
        catch { return null; }
    }

    private double? TryReadAfterburnerSharedMemory()
    {
        if (!Win32Native.SharedMemoryExists("MAHMSharedMemory")) return null;

        try
        {
            using var mmf = MemoryMappedFile.OpenExisting("MAHMSharedMemory", MemoryMappedFileRights.Read);
            using var accessor = mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);

            uint sig = accessor.ReadUInt32(0);
            if (sig != 0x4D41484D) return null; // "MAHM"

            uint headerSize = accessor.ReadUInt32(8);
            uint numEntries = accessor.ReadUInt32(12);
            uint entrySize = accessor.ReadUInt32(16);
            if (entrySize < 520 || numEntries == 0 || numEntries > 1024) return null;

            for (uint i = 0; i < numEntries; i++)
            {
                long off = headerSize + (long)i * entrySize;
                accessor.ReadArray(off, _abNameBuf, 0, 260);
                int z = Array.IndexOf(_abNameBuf, (byte)0);
                string name = Encoding.ASCII.GetString(_abNameBuf, 0, z >= 0 ? z : 260);
                if (!name.Contains("CPU temperature", StringComparison.OrdinalIgnoreCase)) continue;

                // szSrcName(260) + szSrcUnits(260) + szLocalizedName(260) + szLocalizedUnits(260) + szRecommendedFormat(260) = 1300
                float val = accessor.ReadSingle(off + 1300);
                if (val > 15.0f && val < 120.0f)
                    return val;
            }
            return null;
        }
        catch { return null; }
    }

    public void Dispose()
    {
        if (_pdhQuery != IntPtr.Zero)
        {
            Win32Native.PdhCloseQuery(_pdhQuery);
            _pdhQuery = IntPtr.Zero;
        }
    }
}
