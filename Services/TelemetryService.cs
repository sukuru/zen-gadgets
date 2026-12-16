using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Windows.Forms;
using Microsoft.Win32;
using ZenGadgets.Models;
using ZenGadgets.Native;

namespace ZenGadgets.Services;

public sealed class TelemetryService : IDisposable
{
    private const int HistoryCapacity = 60;

    private readonly NvmlReader _nvml = new();
    private readonly PdhGpuFallback? _pdhGpu;
    private readonly CpuTempReader _cpuTemp = new();

    // PDH
    private IntPtr _pdhQuery;
    private IntPtr _cpuPerfCounter;
    private IntPtr _diskTimeCounter;
    private IntPtr _diskReadCounter;
    private IntPtr _diskWriteCounter;
    private bool _pdhReady;

    // CPU
    private readonly string _cpuName;
    private readonly double _cpuBaseMhz;
    private readonly int _logicalCores = Environment.ProcessorCount;
    private ulong _prevIdle, _prevKernel, _prevUser;
    private bool _hasPrevCpu;

    // Network
    private readonly Dictionary<string, (long Rx, long Tx)> _prevNetBytes = new();
    private List<NetworkInterface> _cachedNics = new();
    private DateTime _lastNicScanUtc = DateTime.MinValue;
    private long _sessionDownBytes;
    private long _sessionUpBytes;
    private DateTime _prevNetTime = DateTime.UtcNow;

    // Drives
    private IReadOnlyList<DriveStatus> _cachedDrives = Array.Empty<DriveStatus>();
    private DateTime _lastDriveScan = DateTime.MinValue;

    // Processes
    private readonly Dictionary<int, (TimeSpan CpuTime, DateTime SampleTime)> _prevProcTimes = new();
    private IReadOnlyList<ProcessStat> _cachedTopCpu = Array.Empty<ProcessStat>();
    private IReadOnlyList<ProcessStat> _cachedTopMem = Array.Empty<ProcessStat>();
    private DateTime _lastProcScan = DateTime.MinValue;
    private int _cachedProcCount;

    // History
    private readonly Queue<double> _cpuHist = new(HistoryCapacity);
    private readonly Queue<double> _memHist = new(HistoryCapacity);
    private readonly Queue<double> _gpuHist = new(HistoryCapacity);
    private readonly Queue<double> _diskHist = new(HistoryCapacity);
    private readonly Queue<double> _netDownHist = new(HistoryCapacity);
    private readonly Queue<double> _netUpHist = new(HistoryCapacity);

    // Cached slow-changing readings (reduces background polling overhead)
    private double? _cachedCpuTempC;
    private string? _cachedCpuTempSource;
    private DateTime _lastCpuTempUtc = DateTime.MinValue;
    private bool _cachedHasBattery;
    private int _cachedBatteryPct;
    private bool _cachedIsCharging;
    private DateTime _lastBatteryUtc = DateTime.MinValue;
    private DateTime _lastFastProcCountUtc = DateTime.MinValue;

    // Loop
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private volatile int _intervalMs = 1000;
    private volatile bool _collectProcesses;
    private volatile bool _includeSparklineArrays;
    private readonly object _sampleLock = new();

    public SystemSnapshot? Latest { get; private set; }
    public event Action<SystemSnapshot>? SnapshotUpdated;

    public bool IncludeSparklineArrays
    {
        get => _includeSparklineArrays;
        set => _includeSparklineArrays = value;
    }

    public bool CollectTopProcesses
    {
        get => _collectProcesses;
        set
        {
            _collectProcesses = value;
            _includeSparklineArrays = value;
            if (value) _lastProcScan = DateTime.MinValue;
        }
    }

    public TelemetryService()
    {
        // Only activate Windows PDH GPU fallback when NVIDIA NVML is unavailable (AMD / Intel GPUs)
        if (!_nvml.IsAvailable)
        {
            _pdhGpu = new PdhGpuFallback();
        }

        (_cpuName, _cpuBaseMhz) = ReadCpuStaticInfo();
        InitializePdh();
        PrimeCpuTimes();
        PrimeNetworkCounters();
    }

    public void SetInterval(int intervalMs) => _intervalMs = Math.Clamp(intervalMs, 500, 5000);

    public void Start(int intervalMs)
    {
        SetInterval(intervalMs);
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        _loopTask = Task.Run(() => PollLoopAsync(_cts.Token));
    }

    public void Stop()
    {
        try
        {
            _cts?.Cancel();
            _loopTask?.Wait(800);
        }
        catch { }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            _loopTask = null;
        }
    }

    private async Task PollLoopAsync(CancellationToken token)
    {
        try { await Task.Delay(300, token); } catch { return; }

        while (!token.IsCancellationRequested)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var snap = SampleOnce();
                Latest = snap;
                SnapshotUpdated?.Invoke(snap);
            }
            catch { }

            int delay = Math.Max(100, _intervalMs - (int)sw.ElapsedMilliseconds);
            try { await Task.Delay(delay, token); }
            catch (OperationCanceledException) { break; }
        }
    }

    public SystemSnapshot SampleOnce()
    {
        lock (_sampleLock)
        {
            DateTime now = DateTime.Now;
            DateTime utcNow = DateTime.UtcNow;

            if (_pdhReady && _pdhQuery != IntPtr.Zero)
                Win32Native.PdhCollectQueryData(_pdhQuery);

            // 1. CPU
            double cpuPct = ReadCpuUsage();
            double cpuPerfPct = ReadPdhDouble(_cpuPerfCounter, Win32Native.PDH_FMT_DOUBLE | Win32Native.PDH_FMT_NOCAP100);
            double cpuGhz = cpuPerfPct > 1.0 && _cpuBaseMhz > 0
                ? (_cpuBaseMhz * (cpuPerfPct / 100.0)) / 1000.0
                : _cpuBaseMhz / 1000.0;

            double tempIntervalSec = _collectProcesses ? 1.0 : 3.0;
            if ((utcNow - _lastCpuTempUtc).TotalSeconds >= tempIntervalSec)
            {
                (_cachedCpuTempC, _cachedCpuTempSource) = _cpuTemp.Read();
                _lastCpuTempUtc = utcNow;
            }
            var (cpuTempC, cpuTempSource) = (_cachedCpuTempC, _cachedCpuTempSource);

            // 2. Memory
            var mem = new Win32Native.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Win32Native.MEMORYSTATUSEX>() };
            double memTotalGb = 0, memUsedGb = 0, memAvailGb = 0, memPct = 0, commitUsedGb = 0, commitLimitGb = 0;
            if (Win32Native.GlobalMemoryStatusEx(ref mem))
            {
                const double gb = 1024.0 * 1024.0 * 1024.0;
                memTotalGb = mem.ullTotalPhys / gb;
                memAvailGb = mem.ullAvailPhys / gb;
                memUsedGb = Math.Max(0, memTotalGb - memAvailGb);
                memPct = memTotalGb > 0 ? Math.Clamp(memUsedGb / memTotalGb * 100.0, 0, 100) : mem.dwMemoryLoad;
                commitLimitGb = mem.ullTotalPageFile / gb;
                commitUsedGb = Math.Max(0, (mem.ullTotalPageFile - mem.ullAvailPageFile) / gb);
            }

            // 3. GPU (NVIDIA NVML -> AMD/Intel Windows PDH fallback)
            GpuReading gpu = _nvml.IsAvailable ? _nvml.Read() : (_pdhGpu?.Read() ?? new GpuReading { Available = false, Name = "GPU", Source = "" });

            // 4. Disk
            double diskActive = Math.Clamp(ReadPdhDouble(_diskTimeCounter, Win32Native.PDH_FMT_DOUBLE), 0, 100);
            double diskReadBps = Math.Max(0, ReadPdhDouble(_diskReadCounter, Win32Native.PDH_FMT_DOUBLE));
            double diskWriteBps = Math.Max(0, ReadPdhDouble(_diskWriteCounter, Win32Native.PDH_FMT_DOUBLE));

            if ((utcNow - _lastDriveScan).TotalSeconds >= 10 || _cachedDrives.Count == 0)
            {
                _cachedDrives = ReadDrives();
                _lastDriveScan = utcNow;
            }

            // 5. Network
            var (adapterName, netDownBps, netUpBps) = ReadNetwork(utcNow);

            // 6. Battery (cached every 15s)
            if ((utcNow - _lastBatteryUtc).TotalSeconds >= 15)
            {
                var pwr = SystemInformation.PowerStatus;
                _cachedHasBattery = (pwr.BatteryChargeStatus & BatteryChargeStatus.NoSystemBattery) == 0
                                    && (pwr.BatteryChargeStatus & BatteryChargeStatus.Unknown) == 0;
                _cachedBatteryPct = _cachedHasBattery ? (int)Math.Round(Math.Clamp(pwr.BatteryLifePercent * 100f, 0, 100)) : 0;
                _cachedIsCharging = _cachedHasBattery && pwr.PowerLineStatus == PowerLineStatus.Online;
                _lastBatteryUtc = utcNow;
            }
            bool hasBattery = _cachedHasBattery;
            int batteryPct = _cachedBatteryPct;
            bool isCharging = _cachedIsCharging;

            // 7. Processes (only enumerate heavy Process[] while Dashboard/Pulse is visible; otherwise 0-alloc Win32 K32GetPerformanceInfo)
            double procInterval = _cachedTopCpu.Count == 0 || _cachedTopCpu.All(p => p.CpuPercent == 0) ? 0.85 : 1.8;
            if (_collectProcesses && (utcNow - _lastProcScan).TotalSeconds >= procInterval)
            {
                UpdateTopProcesses(utcNow);
                _lastProcScan = utcNow;
                _lastFastProcCountUtc = utcNow;
            }
            else if (_cachedProcCount == 0 || (utcNow - _lastFastProcCountUtc).TotalSeconds >= 5)
            {
                int fastCnt = Win32Native.GetSystemProcessCount();
                if (fastCnt > 0) _cachedProcCount = fastCnt;
                _lastFastProcCountUtc = utcNow;
            }

            // 8. History (always record into ring buffer; only allocate double[] copies when sparkline views are open!)
            Enqueue(_cpuHist, cpuPct);
            Enqueue(_memHist, memPct);
            Enqueue(_gpuHist, gpu.Available ? gpu.UtilizationPercent : 0);
            Enqueue(_diskHist, diskActive);
            Enqueue(_netDownHist, netDownBps / 1024.0);
            Enqueue(_netUpHist, netUpBps / 1024.0);

            bool copyArrays = _includeSparklineArrays || _collectProcesses;

            return new SystemSnapshot
            {
                Timestamp = now,
                CpuName = _cpuName,
                LogicalCores = _logicalCores,
                CpuPercent = cpuPct,
                CpuClockGhz = cpuGhz,
                CpuTempC = cpuTempC,
                CpuTempSource = cpuTempSource,

                MemoryPercent = memPct,
                MemoryUsedGb = memUsedGb,
                MemoryTotalGb = memTotalGb,
                MemoryAvailableGb = memAvailGb,
                CommitUsedGb = commitUsedGb,
                CommitLimitGb = commitLimitGb,

                GpuAvailable = gpu.Available,
                GpuName = gpu.Name,
                GpuSource = gpu.Source,
                GpuPercent = gpu.UtilizationPercent,
                GpuTempC = gpu.TemperatureC,
                GpuVramUsedGb = gpu.MemoryUsedGb,
                GpuVramTotalGb = gpu.MemoryTotalGb,
                GpuPowerWatts = gpu.PowerWatts,
                GpuFanPercent = gpu.FanPercent,

                DiskActivePercent = diskActive,
                DiskReadBytesPerSec = diskReadBps,
                DiskWriteBytesPerSec = diskWriteBps,
                Drives = _cachedDrives,

                NetworkAdapterName = adapterName,
                NetDownBytesPerSec = netDownBps,
                NetUpBytesPerSec = netUpBps,
                NetSessionDownBytes = _sessionDownBytes,
                NetSessionUpBytes = _sessionUpBytes,

                Uptime = TimeSpan.FromMilliseconds(Environment.TickCount64),
                ProcessCount = _cachedProcCount,
                HasBattery = hasBattery,
                BatteryPercent = batteryPct,
                IsCharging = isCharging,

                TopCpuProcesses = _cachedTopCpu,
                TopMemoryProcesses = _cachedTopMem,

                CpuHistory = copyArrays ? _cpuHist.ToArray() : Array.Empty<double>(),
                MemoryHistory = copyArrays ? _memHist.ToArray() : Array.Empty<double>(),
                GpuHistory = copyArrays ? _gpuHist.ToArray() : Array.Empty<double>(),
                DiskHistory = copyArrays ? _diskHist.ToArray() : Array.Empty<double>(),
                NetDownHistoryKb = copyArrays ? _netDownHist.ToArray() : Array.Empty<double>(),
                NetUpHistoryKb = copyArrays ? _netUpHist.ToArray() : Array.Empty<double>()
            };
        }
    }

    public SystemSnapshot? GetLatestWithHistory()
    {
        lock (_sampleLock)
        {
            if (Latest == null) return null;
            if (Latest.CpuHistory.Length > 0) return Latest;
            return SampleOnceWithHistoryUnlocked();
        }
    }

    private SystemSnapshot SampleOnceWithHistoryUnlocked()
    {
        bool prev = _includeSparklineArrays;
        _includeSparklineArrays = true;
        try { Latest = SampleOnce(); return Latest; }
        finally { _includeSparklineArrays = prev; }
    }

    private static (string Name, double BaseMhz) ReadCpuStaticInfo()
    {
        string name = "CPU";
        double mhz = 0;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            if (key != null)
            {
                if (key.GetValue("ProcessorNameString") is string raw)
                {
                    name = raw
                        .Replace("8-Core Processor", "").Replace("6-Core Processor", "")
                        .Replace("12-Core Processor", "").Replace("16-Core Processor", "")
                        .Replace("(R)", "").Replace("(TM)", "").Trim();
                    while (name.Contains("  ")) name = name.Replace("  ", " ");
                }
                if (key.GetValue("~MHz") is int m) mhz = m;
            }
        }
        catch { }
        return (name, mhz);
    }

    private void InitializePdh()
    {
        try
        {
            if (Win32Native.PdhOpenQueryW(null, IntPtr.Zero, out _pdhQuery) != 0) return;
            Win32Native.PdhAddEnglishCounterW(_pdhQuery, @"\Processor Information(_Total)\% Processor Performance", IntPtr.Zero, out _cpuPerfCounter);
            Win32Native.PdhAddEnglishCounterW(_pdhQuery, @"\PhysicalDisk(_Total)\% Disk Time", IntPtr.Zero, out _diskTimeCounter);
            Win32Native.PdhAddEnglishCounterW(_pdhQuery, @"\PhysicalDisk(_Total)\Disk Read Bytes/sec", IntPtr.Zero, out _diskReadCounter);
            Win32Native.PdhAddEnglishCounterW(_pdhQuery, @"\PhysicalDisk(_Total)\Disk Write Bytes/sec", IntPtr.Zero, out _diskWriteCounter);
            Win32Native.PdhCollectQueryData(_pdhQuery);
            _pdhReady = true;
        }
        catch { _pdhReady = false; }
    }

    private static double ReadPdhDouble(IntPtr counter, uint format)
    {
        if (counter == IntPtr.Zero) return 0;
        if (Win32Native.PdhGetFormattedCounterValue(counter, format, out _, out var val) == 0)
            return double.IsFinite(val.doubleValue) ? val.doubleValue : 0;
        return 0;
    }

    private void PrimeCpuTimes()
    {
        if (Win32Native.GetSystemTimes(out var idle, out var kernel, out var user))
        {
            _prevIdle = idle.ToUInt64();
            _prevKernel = kernel.ToUInt64();
            _prevUser = user.ToUInt64();
            _hasPrevCpu = true;
        }
    }

    private double ReadCpuUsage()
    {
        if (!Win32Native.GetSystemTimes(out var idle, out var kernel, out var user)) return 0;
        ulong curIdle = idle.ToUInt64(), curKernel = kernel.ToUInt64(), curUser = user.ToUInt64();

        if (!_hasPrevCpu)
        {
            _prevIdle = curIdle; _prevKernel = curKernel; _prevUser = curUser; _hasPrevCpu = true;
            return 0;
        }

        ulong idleDiff = curIdle - _prevIdle;
        ulong total = (curKernel - _prevKernel) + (curUser - _prevUser);
        _prevIdle = curIdle; _prevKernel = curKernel; _prevUser = curUser;

        if (total == 0) return 0;
        return Math.Clamp((double)(total - idleDiff) / total * 100.0, 0, 100);
    }

    private static bool IsPhysicalAdapter(NetworkInterface nic)
    {
        if (nic.OperationalStatus != OperationalStatus.Up) return false;
        if (nic.NetworkInterfaceType is not (
            NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 or
            NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT or
            NetworkInterfaceType.FastEthernetFx))
            return false;

        if (nic.GetPhysicalAddress().GetAddressBytes().Length != 6) return false;

        string combined = $"{nic.Name} {nic.Description}";
        string[] skip =
        {
            "Hyper-V", "vEthernet", "vSwitch", "Virtual", "VMware", "VirtualBox",
            "Tailscale", "WSL", "TAP-Windows", "WireGuard", "ZeroTier",
            "Bluetooth", "Loopback", "Pseudo",
            "WFP", "Npcap", "QoS", "Filter", "Miniport", "Packet Scheduler", "Packet Driver"
        };
        foreach (string kw in skip)
            if (combined.Contains(kw, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    private void PrimeNetworkCounters()
    {
        _prevNetBytes.Clear();
        _prevNetTime = DateTime.UtcNow;
        RefreshCachedNics(DateTime.UtcNow);
        try
        {
            foreach (var nic in _cachedNics)
            {
                var s = nic.GetIPStatistics();
                _prevNetBytes[nic.Id] = (s.BytesReceived, s.BytesSent);
            }
        }
        catch { }
    }

    private void RefreshCachedNics(DateTime utcNow)
    {
        try
        {
            var all = NetworkInterface.GetAllNetworkInterfaces();
            var list = all.Where(IsPhysicalAdapter).ToList();
            if (list.Count == 0)
                list = all.Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback).ToList();
            _cachedNics = list;
            _lastNicScanUtc = utcNow;
        }
        catch { }
    }

    private (string AdapterName, double DownBps, double UpBps) ReadNetwork(DateTime utcNow)
    {
        double elapsedSec = Math.Max(0.1, (utcNow - _prevNetTime).TotalSeconds);
        _prevNetTime = utcNow;

        if (_cachedNics.Count == 0 || (utcNow - _lastNicScanUtc).TotalSeconds >= 15)
            RefreshCachedNics(utcNow);

        long totalDownDelta = 0, totalUpDelta = 0;
        string primaryName = "未接続";
        long primaryTraffic = -1;

        try
        {
            foreach (var nic in _cachedNics)
            {
                var stats = nic.GetIPStatistics();
                long rx = stats.BytesReceived, tx = stats.BytesSent;
                long dRx = 0, dTx = 0;
                if (_prevNetBytes.TryGetValue(nic.Id, out var prev))
                {
                    if (rx >= prev.Rx) dRx = rx - prev.Rx;
                    if (tx >= prev.Tx) dTx = tx - prev.Tx;
                }
                _prevNetBytes[nic.Id] = (rx, tx);
                totalDownDelta += dRx;
                totalUpDelta += dTx;
                if (dRx + dTx > primaryTraffic)
                {
                    primaryTraffic = dRx + dTx;
                    primaryName = nic.Name;
                }
            }
        }
        catch { _lastNicScanUtc = DateTime.MinValue; }

        _sessionDownBytes += totalDownDelta;
        _sessionUpBytes += totalUpDelta;
        return (primaryName, totalDownDelta / elapsedSec, totalUpDelta / elapsedSec);
    }

    private static IReadOnlyList<DriveStatus> ReadDrives()
    {
        var list = new List<DriveStatus>();
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                const double gb = 1024.0 * 1024.0 * 1024.0;
                double total = d.TotalSize / gb, free = d.AvailableFreeSpace / gb;
                list.Add(new DriveStatus
                {
                    Name = d.Name.TrimEnd('\\'),
                    Label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? "ローカル" : d.VolumeLabel,
                    TotalGb = total, FreeGb = free, UsedGb = Math.Max(0, total - free)
                });
            }
        }
        catch { }
        return list;
    }

    private void UpdateTopProcesses(DateTime utcNow)
    {
        var stats = new List<ProcessStat>(128);
        var alivePids = new HashSet<int>();

        try
        {
            var procs = Process.GetProcesses();
            _cachedProcCount = procs.Length;
            foreach (var p in procs)
            {
                try
                {
                    int pid = p.Id;
                    if (pid <= 4) continue;
                    alivePids.Add(pid);
                    double memMb = p.WorkingSet64 / (1024.0 * 1024.0);
                    double cpuPct = 0;

                    try
                    {
                        TimeSpan totalCpu = p.TotalProcessorTime;
                        if (_prevProcTimes.TryGetValue(pid, out var prev))
                        {
                            double elapsedMs = (utcNow - prev.SampleTime).TotalMilliseconds;
                            if (elapsedMs > 50)
                            {
                                double cpuMs = (totalCpu - prev.CpuTime).TotalMilliseconds;
                                cpuPct = Math.Clamp(cpuMs / (elapsedMs * _logicalCores) * 100.0, 0, 100);
                            }
                        }
                        _prevProcTimes[pid] = (totalCpu, utcNow);
                    }
                    catch { }

                    stats.Add(new ProcessStat { Pid = pid, Name = p.ProcessName, CpuPercent = cpuPct, MemoryMb = memMb });
                }
                catch { }
                finally { p.Dispose(); }
            }

            if (_prevProcTimes.Count > alivePids.Count + 32)
            {
                foreach (int oldPid in _prevProcTimes.Keys.Where(k => !alivePids.Contains(k)).ToList())
                    _prevProcTimes.Remove(oldPid);
            }
        }
        catch { }

        _cachedTopCpu = stats.OrderByDescending(s => s.CpuPercent).ThenByDescending(s => s.MemoryMb).Take(5).ToList();
        _cachedTopMem = stats.OrderByDescending(s => s.MemoryMb).Take(5).ToList();
    }

    private static void Enqueue(Queue<double> q, double v)
    {
        if (q.Count >= HistoryCapacity) q.Dequeue();
        q.Enqueue(v);
    }

    public void Dispose()
    {
        Stop();
        if (_pdhQuery != IntPtr.Zero)
        {
            Win32Native.PdhCloseQuery(_pdhQuery);
            _pdhQuery = IntPtr.Zero;
        }
        _nvml.Dispose();
        _pdhGpu?.Dispose();
        _cpuTemp.Dispose();
    }
}
