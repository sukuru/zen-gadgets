namespace ZenGadgets.Models;

public sealed class DriveStatus
{
    public string Name { get; init; } = "";
    public string Label { get; init; } = "";
    public double TotalGb { get; init; }
    public double UsedGb { get; init; }
    public double FreeGb { get; init; }
    public double UsagePercent => TotalGb > 0 ? Math.Clamp(UsedGb / TotalGb * 100.0, 0, 100) : 0;
}

public sealed class ProcessStat
{
    public int Pid { get; init; }
    public string Name { get; init; } = "";
    public double CpuPercent { get; init; }
    public double MemoryMb { get; init; }
}

public sealed class SystemSnapshot
{
    public DateTime Timestamp { get; init; } = DateTime.Now;

    // CPU
    public string CpuName { get; init; } = "CPU";
    public int LogicalCores { get; init; }
    public double CpuPercent { get; init; }
    public double CpuClockGhz { get; init; }
    public double? CpuTempC { get; init; }
    public string? CpuTempSource { get; init; }

    // Memory
    public double MemoryPercent { get; init; }
    public double MemoryUsedGb { get; init; }
    public double MemoryTotalGb { get; init; }
    public double MemoryAvailableGb { get; init; }
    public double CommitUsedGb { get; init; }
    public double CommitLimitGb { get; init; }

    // GPU
    public bool GpuAvailable { get; init; }
    public string GpuName { get; init; } = "GPU";
    public string GpuSource { get; init; } = "";
    public double GpuPercent { get; init; }
    public double? GpuTempC { get; init; }
    public double GpuVramUsedGb { get; init; }
    public double GpuVramTotalGb { get; init; }
    public double? GpuPowerWatts { get; init; }
    public int? GpuFanPercent { get; init; }

    // Disk
    public double DiskActivePercent { get; init; }
    public double DiskReadBytesPerSec { get; init; }
    public double DiskWriteBytesPerSec { get; init; }
    public IReadOnlyList<DriveStatus> Drives { get; init; } = Array.Empty<DriveStatus>();

    // Network
    public string NetworkAdapterName { get; init; } = "Network";
    public double NetDownBytesPerSec { get; init; }
    public double NetUpBytesPerSec { get; init; }
    public long NetSessionDownBytes { get; init; }
    public long NetSessionUpBytes { get; init; }

    // System / Misc
    public TimeSpan Uptime { get; init; }
    public int ProcessCount { get; init; }
    public bool HasBattery { get; init; }
    public int BatteryPercent { get; init; }
    public bool IsCharging { get; init; }

    // Top Processes
    public IReadOnlyList<ProcessStat> TopCpuProcesses { get; init; } = Array.Empty<ProcessStat>();
    public IReadOnlyList<ProcessStat> TopMemoryProcesses { get; init; } = Array.Empty<ProcessStat>();

    // History (60 samples)
    public double[] CpuHistory { get; init; } = Array.Empty<double>();
    public double[] MemoryHistory { get; init; } = Array.Empty<double>();
    public double[] GpuHistory { get; init; } = Array.Empty<double>();
    public double[] DiskHistory { get; init; } = Array.Empty<double>();
    public double[] NetDownHistoryKb { get; init; } = Array.Empty<double>();
    public double[] NetUpHistoryKb { get; init; } = Array.Empty<double>();

    public double OverallLoad => Math.Max(CpuPercent, Math.Max(MemoryPercent * 0.9, GpuAvailable ? GpuPercent : 0));

    public string HealthLabel
    {
        get
        {
            if (CpuPercent >= 88 || MemoryPercent >= 90 || (GpuTempC.HasValue && GpuTempC >= 85) || (CpuTempC.HasValue && CpuTempC >= 88))
                return "高負荷";
            if (CpuPercent >= 60 || MemoryPercent >= 78 || (GpuAvailable && GpuPercent >= 75) || (GpuTempC.HasValue && GpuTempC >= 75))
                return "やや高負荷";
            return "快適";
        }
    }
}
