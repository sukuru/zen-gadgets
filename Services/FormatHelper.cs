namespace ZenGadgets.Services;

public static class FormatHelper
{
    public static string FormatSpeed(double bytesPerSec)
    {
        if (bytesPerSec < 0) bytesPerSec = 0;
        if (bytesPerSec < 1024) return $"{bytesPerSec:0} B/s";
        double kb = bytesPerSec / 1024.0;
        if (kb < 1024) return kb < 10 ? $"{kb:0.0} KB/s" : $"{kb:0} KB/s";
        double mb = kb / 1024.0;
        if (mb < 1024) return mb < 10 ? $"{mb:0.00} MB/s" : $"{mb:0.0} MB/s";
        return $"{mb / 1024.0:0.00} GB/s";
    }

    public static string FormatSpeedCompact(double bytesPerSec)
    {
        if (bytesPerSec < 0) bytesPerSec = 0;
        if (bytesPerSec < 1024) return $"{bytesPerSec:0}B";
        double kb = bytesPerSec / 1024.0;
        if (kb < 1000) return $"{kb:0}K";
        double mb = kb / 1024.0;
        if (mb < 1000) return mb < 10 ? $"{mb:0.0}M" : $"{mb:0}M";
        return $"{mb / 1024.0:0.0}G";
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 0) bytes = 0;
        if (bytes < 1024) return $"{bytes} B";
        double kb = bytes / 1024.0;
        if (kb < 1024) return $"{kb:0.0} KB";
        double mb = kb / 1024.0;
        if (mb < 1024) return $"{mb:0.0} MB";
        return $"{mb / 1024.0:0.00} GB";
    }

    public static string FormatUptime(TimeSpan uptime)
    {
        if (uptime.TotalDays >= 1)
            return $"{(int)uptime.TotalDays}日 {uptime.Hours:00}:{uptime.Minutes:00}";
        return $"{uptime.Hours:00}:{uptime.Minutes:00}:{uptime.Seconds:00}";
    }
}
