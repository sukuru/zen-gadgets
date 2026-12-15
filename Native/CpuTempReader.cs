using System.IO.MemoryMappedFiles;
using System.Text;

namespace ZenGadgets.Native;

internal sealed class CpuTempReader : IDisposable
{
    private IntPtr _pdhQuery;
    private readonly List<IntPtr> _thermalCounters = new();
    private bool _pdhInitialized;
    private DateTime _nextHwInfoProbeUtc = DateTime.MinValue;
    private bool _hwInfoDetected;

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
        if (_hwInfoDetected || utcNow >= _nextHwInfoProbeUtc)
        {
            var hwinfo = TryReadHwInfoSharedMemory();
            if (hwinfo.HasValue)
            {
                _hwInfoDetected = true;
                return (hwinfo.Value, "HWiNFO");
            }
            _hwInfoDetected = false;
            _nextHwInfoProbeUtc = utcNow.AddSeconds(30);
        }

        var tz = TryReadThermalZone();
        if (tz.HasValue)
            return (tz.Value, "ACPI");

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

    private static double? TryReadHwInfoSharedMemory()
    {
        try
        {
            using var mmf = MemoryMappedFile.OpenExisting(@"Global\HWiNFO_SENS_SM2", MemoryMappedFileRights.Read);
            using var accessor = mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);

            if (accessor.ReadUInt32(0) != 0x53695748) return null;

            uint readingOffset = accessor.ReadUInt32(28);
            uint readingElementSize = accessor.ReadUInt32(32);
            uint numReadingElements = accessor.ReadUInt32(36);
            if (readingElementSize < 300 || numReadingElements == 0 || numReadingElements > 4096) return null;

            double? fallbackCpuTemp = null;
            byte[] labelBuf = new byte[128];

            for (uint i = 0; i < numReadingElements; i++)
            {
                long offset = readingOffset + (long)i * readingElementSize;
                if (accessor.ReadInt32(offset) != 1) continue;

                accessor.ReadArray(offset + 12, labelBuf, 0, 128);
                int z = Array.IndexOf(labelBuf, (byte)0);
                string label = Encoding.ASCII.GetString(labelBuf, 0, z >= 0 ? z : 128);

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

    public void Dispose()
    {
        if (_pdhQuery != IntPtr.Zero)
        {
            Win32Native.PdhCloseQuery(_pdhQuery);
            _pdhQuery = IntPtr.Zero;
        }
    }
}
