using System.Diagnostics.Eventing.Reader;
using System.Xml.Linq;

namespace ZenGadgets.Native;

public sealed class PowerCycleRecord
{
    public string EventType { get; init; } = "";        // sleep_wake_cycle | sleep_enter | wake
    public string? SleepTime { get; init; }             // ISO-8601 local
    public string? WakeTime { get; init; }              // ISO-8601 local
    public int? SleepDurationSec { get; init; }
    public string? WakeSource { get; init; }            // PowerButton | Device | Timer | Unknown | etc.
    public string? WakeSourceDetail { get; init; }      // e.g. NIC name for Wake-on-LAN
    public bool? LikelyWakeOnLan { get; init; }
}

public sealed class PowerHistorySummary
{
    public string? LastSleepAt { get; init; }
    public string? LastWakeAt { get; init; }
    public string? LastWakeSource { get; init; }
    public string? LastWakeSourceDetail { get; init; }
    public bool? LastWakeLikelyWol { get; init; }
    public List<PowerCycleRecord> History { get; init; } = new();
}

/// <summary>
/// Reads recent sleep/wake cycles from Windows System Event Log without admin privileges.
/// Parses Microsoft-Windows-Power-Troubleshooter (Event ID 1) and Microsoft-Windows-Kernel-Power (IDs 42, 107, 506, 507).
/// </summary>
public static class PowerHistoryReader
{
    private const string QueryXPath =
        "*[System[(Provider[@Name='Microsoft-Windows-Power-Troubleshooter'] and EventID=1) or " +
        "(Provider[@Name='Microsoft-Windows-Kernel-Power'] and (EventID=42 or EventID=107 or EventID=506 or EventID=507))]]";

    public static PowerHistorySummary ReadRecent(int maxItems = 5)
    {
        var cycles = new List<PowerCycleRecord>();
        DateTime? lastSleep = null;
        DateTime? lastWake = null;
        string? lastWakeSource = null;
        string? lastWakeDetail = null;
        bool? lastWol = null;

        try
        {
            var query = new EventLogQuery("System", PathType.LogName, QueryXPath)
            {
                ReverseDirection = true
            };

            using var reader = new EventLogReader(query);
            int scanned = 0;

            while (scanned < 40 && cycles.Count < maxItems)
            {
                using var evt = reader.ReadEvent();
                if (evt == null) break;
                scanned++;

                string provider = evt.ProviderName ?? "";
                int id = evt.Id;

                if (provider.Equals("Microsoft-Windows-Power-Troubleshooter", StringComparison.OrdinalIgnoreCase) && id == 1)
                {
                    var rec = ParsePowerTroubleshooter(evt);
                    if (rec != null)
                    {
                        cycles.Add(rec);
                        if (lastSleep == null && DateTime.TryParse(rec.SleepTime, out var st)) lastSleep = st;
                        if (lastWake == null && DateTime.TryParse(rec.WakeTime, out var wt))
                        {
                            lastWake = wt;
                            lastWakeSource = rec.WakeSource;
                            lastWakeDetail = rec.WakeSourceDetail;
                            lastWol = rec.LikelyWakeOnLan;
                        }
                    }
                }
                else if (provider.Equals("Microsoft-Windows-Kernel-Power", StringComparison.OrdinalIgnoreCase))
                {
                    DateTime? ts = evt.TimeCreated;
                    if (ts == null) continue;

                    if (id is 42 or 506)
                    {
                        if (lastSleep == null) lastSleep = ts.Value;
                        // Only add standalone sleep_enter if not already covered by a cycle within 15s
                        bool alreadyInCycle = cycles.Any(c => DateTime.TryParse(c.SleepTime, out var cst) && Math.Abs((cst - ts.Value).TotalSeconds) < 15);
                        if (!alreadyInCycle)
                        {
                            cycles.Add(new PowerCycleRecord
                            {
                                EventType = "sleep_enter",
                                SleepTime = ts.Value.ToString("yyyy-MM-ddTHH:mm:sszzz")
                            });
                        }
                    }
                    else if (id is 107 or 507)
                    {
                        if (lastWake == null) lastWake = ts.Value;
                    }
                }
            }
        }
        catch { }

        return new PowerHistorySummary
        {
            LastSleepAt = lastSleep?.ToString("yyyy-MM-ddTHH:mm:sszzz"),
            LastWakeAt = lastWake?.ToString("yyyy-MM-ddTHH:mm:sszzz"),
            LastWakeSource = lastWakeSource,
            LastWakeSourceDetail = lastWakeDetail,
            LastWakeLikelyWol = lastWol,
            History = cycles
        };
    }

    private static PowerCycleRecord? ParsePowerTroubleshooter(EventRecord evt)
    {
        try
        {
            var doc = XDocument.Parse(evt.ToXml());
            var data = doc.Descendants()
                .Where(e => e.Name.LocalName == "Data" && e.Attribute("Name") != null)
                .ToDictionary(e => e.Attribute("Name")!.Value, e => e.Value, StringComparer.OrdinalIgnoreCase);

            DateTime? sleepLocal = data.TryGetValue("SleepTime", out var stRaw) && DateTime.TryParse(stRaw, out var st)
                ? st.ToLocalTime() : null;
            DateTime? wakeLocal = data.TryGetValue("WakeTime", out var wtRaw) && DateTime.TryParse(wtRaw, out var wt)
                ? wt.ToLocalTime() : evt.TimeCreated;
            int? durSec = data.TryGetValue("SleepDuration", out var durRaw) && int.TryParse(durRaw, out var dur) ? dur : null;

            int sourceType = data.TryGetValue("WakeSourceType", out var wstRaw) && int.TryParse(wstRaw, out var wst) ? wst : -1;
            string sourceText = data.TryGetValue("WakeSourceText", out var textVal) ? textVal.Trim() : "";
            string timerOwner = data.TryGetValue("WakeTimerOwner", out var toVal) ? toVal.Trim() : "";

            string sourceLabel = sourceType switch
            {
                0 => "Unknown",
                1 => "PowerButton",
                2 => "Timer",
                3 => "FixedFeature",
                4 => "Device",
                5 => "S4DozeToHibernate",
                6 => "RTC",
                _ => "Unknown"
            };

            string detail = !string.IsNullOrEmpty(sourceText) ? sourceText : timerOwner;
            bool likelyWol = sourceType == 4 && (
                detail.Contains("Ethernet", StringComparison.OrdinalIgnoreCase) ||
                detail.Contains("Network", StringComparison.OrdinalIgnoreCase) ||
                detail.Contains("NIC", StringComparison.OrdinalIgnoreCase) ||
                detail.Contains("GbE", StringComparison.OrdinalIgnoreCase) ||
                detail.Contains("Realtek", StringComparison.OrdinalIgnoreCase) ||
                detail.Contains("Intel(R) I2", StringComparison.OrdinalIgnoreCase) ||
                detail.Contains("イーサネット", StringComparison.OrdinalIgnoreCase));

            return new PowerCycleRecord
            {
                EventType = "sleep_wake_cycle",
                SleepTime = sleepLocal?.ToString("yyyy-MM-ddTHH:mm:sszzz"),
                WakeTime = wakeLocal?.ToString("yyyy-MM-ddTHH:mm:sszzz"),
                SleepDurationSec = durSec,
                WakeSource = sourceLabel,
                WakeSourceDetail = string.IsNullOrEmpty(detail) ? null : detail,
                LikelyWakeOnLan = likelyWol
            };
        }
        catch { return null; }
    }
}
