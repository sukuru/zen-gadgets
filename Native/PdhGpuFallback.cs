using Microsoft.Win32;

namespace ZenGadgets.Native;

/// <summary>
/// Zero-dependency Windows PDH + Registry GPU reader for AMD Radeon / Intel UHD / Iris / Arc GPUs
/// (automatically activated when NVIDIA NVML is not available).
/// </summary>
internal sealed class PdhGpuFallback : IDisposable
{
    private IntPtr _query;
    private readonly List<IntPtr> _utilCounters = new();
    private readonly List<IntPtr> _vramCounters = new();
    private DateTime _lastRebuildUtc = DateTime.MinValue;
    private bool _primed;

    public string AdapterName { get; private set; } = "GPU";
    public double TotalVramGb { get; private set; }
    public bool IsAvailable { get; private set; }

    public PdhGpuFallback()
    {
        ReadAdapterRegistryInfo();
        RebuildQuery();
    }

    private void ReadAdapterRegistryInfo()
    {
        try
        {
            const string classPath = @"SYSTEM\ControlSet001\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
            using var root = Registry.LocalMachine.OpenSubKey(classPath);
            if (root == null) return;

            double bestVram = 0;
            string bestName = "";

            foreach (string sub in root.GetSubKeyNames())
            {
                if (!sub.StartsWith("0")) continue;
                using var key = root.OpenSubKey(sub);
                if (key == null) continue;

                string? desc = key.GetValue("DriverDesc") as string;
                if (string.IsNullOrWhiteSpace(desc)) continue;
                if (desc.Contains("Basic Display", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("Parsec", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("Virtual", StringComparison.OrdinalIgnoreCase))
                    continue;

                double vramGb = 0;
                object? qw = key.GetValue("HardwareInformation.qwMemorySize");
                if (qw is long l && l > 0) vramGb = l / (1024.0 * 1024.0 * 1024.0);
                else if (qw is byte[] b8 && b8.Length >= 8)
                {
                    ulong u = BitConverter.ToUInt64(b8, 0);
                    vramGb = u / (1024.0 * 1024.0 * 1024.0);
                }
                else if (key.GetValue("HardwareInformation.MemorySize") is int i32 && i32 > 0)
                {
                    vramGb = (uint)i32 / (1024.0 * 1024.0 * 1024.0);
                }
                else if (key.GetValue("HardwareInformation.MemorySize") is byte[] b4 && b4.Length >= 4)
                {
                    uint u = BitConverter.ToUInt32(b4, 0);
                    vramGb = u / (1024.0 * 1024.0 * 1024.0);
                }

                if (string.IsNullOrEmpty(bestName) || vramGb > bestVram)
                {
                    bestName = desc.Replace("(TM)", "").Replace("(R)", "").Trim();
                    bestVram = vramGb;
                }
            }

            if (!string.IsNullOrEmpty(bestName))
            {
                AdapterName = bestName;
                TotalVramGb = bestVram;
            }
        }
        catch { }
    }

    private void RebuildQuery()
    {
        CloseQuery();
        _lastRebuildUtc = DateTime.UtcNow;

        try
        {
            if (Win32Native.PdhOpenQueryW(null, IntPtr.Zero, out _query) != 0)
                return;

            foreach (string p in ExpandWildcard(@"\GPU Engine(*engtype_3D)\Utilization Percentage"))
            {
                if (Win32Native.PdhAddEnglishCounterW(_query, p, IntPtr.Zero, out IntPtr c) == 0)
                    _utilCounters.Add(c);
            }

            foreach (string p in ExpandWildcard(@"\GPU Adapter Memory(*)\Dedicated Usage"))
            {
                if (Win32Native.PdhAddEnglishCounterW(_query, p, IntPtr.Zero, out IntPtr c) == 0)
                    _vramCounters.Add(c);
            }

            if (_utilCounters.Count > 0 || _vramCounters.Count > 0)
            {
                Win32Native.PdhCollectQueryData(_query);
                _primed = true;
                IsAvailable = true;
            }
        }
        catch
        {
            IsAvailable = false;
        }
    }

    private static string[] ExpandWildcard(string pattern)
    {
        uint len = 0;
        Win32Native.PdhExpandWildCardPathW(null, pattern, null, ref len, 0);
        if (len == 0) return Array.Empty<string>();
        char[] buf = new char[len];
        if (Win32Native.PdhExpandWildCardPathW(null, pattern, buf, ref len, 0) != 0)
            return Array.Empty<string>();
        return new string(buf, 0, (int)len).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    public GpuReading Read()
    {
        if ((DateTime.UtcNow - _lastRebuildUtc).TotalSeconds >= 18)
        {
            RebuildQuery();
        }

        if (!IsAvailable || _query == IntPtr.Zero)
            return new GpuReading { Available = false, Name = AdapterName, Source = "PDH" };

        double utilSum = 0;
        double vramUsedBytes = 0;

        try
        {
            if (Win32Native.PdhCollectQueryData(_query) == 0 && _primed)
            {
                foreach (IntPtr c in _utilCounters)
                {
                    if (Win32Native.PdhGetFormattedCounterValue(c, Win32Native.PDH_FMT_DOUBLE, out _, out var v) == 0
                        && double.IsFinite(v.doubleValue) && v.doubleValue > 0)
                    {
                        utilSum += v.doubleValue;
                    }
                }

                foreach (IntPtr c in _vramCounters)
                {
                    if (Win32Native.PdhGetFormattedCounterValue(c, Win32Native.PDH_FMT_DOUBLE, out _, out var v) == 0
                        && double.IsFinite(v.doubleValue) && v.doubleValue > vramUsedBytes)
                    {
                        vramUsedBytes = v.doubleValue;
                    }
                }
            }
        }
        catch { }

        double usedGb = vramUsedBytes / (1024.0 * 1024.0 * 1024.0);
        return new GpuReading
        {
            Available = true,
            Name = AdapterName,
            Source = "Windows PDH",
            UtilizationPercent = Math.Clamp(utilSum, 0, 100),
            TemperatureC = null,
            MemoryUsedGb = usedGb,
            MemoryTotalGb = TotalVramGb > 0 ? TotalVramGb : Math.Max(usedGb, 0),
            PowerWatts = null,
            FanPercent = null
        };
    }

    private void CloseQuery()
    {
        _utilCounters.Clear();
        _vramCounters.Clear();
        _primed = false;
        if (_query != IntPtr.Zero)
        {
            Win32Native.PdhCloseQuery(_query);
            _query = IntPtr.Zero;
        }
    }

    public void Dispose() => CloseQuery();
}
