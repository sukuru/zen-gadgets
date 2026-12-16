using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using ZenGadgets.Models;

namespace ZenGadgets.Services;

/// <summary>
/// Piggybacks on existing TelemetryService snapshots (zero extra polling overhead)
/// and fires desktop notifications with cooldown when GPU/CPU temp or Disk free % crosses thresholds.
/// </summary>
public sealed class WatchdogMonitor
{
    private readonly Dictionary<string, DateTime> _lastAlertUtc = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeSpan _cooldown = TimeSpan.FromMinutes(30);

    public event Action<string, string, bool>? AlertTriggered;

    public void Evaluate(SystemSnapshot snap, ZenSettings settings)
    {
        if (!settings.WatchdogEnabled) return;

        DateTime now = DateTime.UtcNow;

        // 1. GPU Temperature
        if (settings.AlertGpuTempC > 0 && snap.GpuAvailable && snap.GpuTempC.HasValue && snap.GpuTempC.Value > 0)
        {
            double g = snap.GpuTempC.Value;
            if (g >= settings.AlertGpuTempC)
            {
                TryAlert("gpu_temp", now,
                    "Zen Pulse 警告: GPU 温度上昇",
                    $"GPU 温度が {g:0.0}℃ に達しました（しきい値: {settings.AlertGpuTempC}℃）",
                    isWarning: true);
            }
            else if (g <= settings.AlertGpuTempC - 4)
            {
                _lastAlertUtc.Remove("gpu_temp");
            }
        }

        // 2. CPU Temperature
        if (settings.AlertCpuTempC > 0 && snap.CpuTempC.HasValue && snap.CpuTempC.Value > 0)
        {
            double c = snap.CpuTempC.Value;
            if (c >= settings.AlertCpuTempC)
            {
                TryAlert("cpu_temp", now,
                    "Zen Pulse 警告: CPU 温度上昇",
                    $"CPU 温度が {c:0.0}℃ に達しました（しきい値: {settings.AlertCpuTempC}℃）",
                    isWarning: true);
            }
            else if (c <= settings.AlertCpuTempC - 4)
            {
                _lastAlertUtc.Remove("cpu_temp");
            }
        }

        // 3. Drive Free Space %
        if (settings.AlertDiskFreePercent > 0 && snap.Drives != null)
        {
            foreach (var d in snap.Drives)
            {
                if (d.TotalGb <= 0) continue;
                double freePct = (d.FreeGb / d.TotalGb) * 100.0;
                string key = $"disk_{d.Name}";
                if (freePct <= settings.AlertDiskFreePercent)
                {
                    TryAlert(key, now,
                        $"Zen Pulse 警告: ドライブ {d.Name} 空き容量低下",
                        $"{d.Name} の空き容量が {d.FreeGb:0.0} GB（残り {freePct:0.1}%）になりました。",
                        isWarning: true);
                }
                else if (freePct >= settings.AlertDiskFreePercent + 2.0)
                {
                    _lastAlertUtc.Remove(key);
                }
            }
        }
    }

    private void TryAlert(string key, DateTime now, string title, string body, bool isWarning)
    {
        if (_lastAlertUtc.TryGetValue(key, out var prev) && (now - prev) < _cooldown)
            return;

        _lastAlertUtc[key] = now;
        AlertTriggered?.Invoke(title, body, isWarning);
    }
}

public sealed class UpdateCheckResult
{
    public bool Success { get; init; }
    public bool HasUpdate { get; init; }
    public string CurrentVersion { get; init; } = "";
    public string LatestTag { get; init; } = "";
    public string ReleaseUrl { get; init; } = "https://github.com/sukuru/zen-gadgets/releases";
    public string Message { get; init; } = "";
}

/// <summary>
/// Strictly user-initiated manual update check against GitHub Releases API (never auto-phones home).
/// </summary>
public static class GitHubUpdateChecker
{
    public const string RepoApiUrl = "https://api.github.com/repos/sukuru/zen-gadgets/releases/latest";
    public const string ReleasesWebUrl = "https://github.com/sukuru/zen-gadgets/releases";

    public static async Task<UpdateCheckResult> CheckLatestAsync(string currentVersion)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"ZenGadgets/{currentVersion}");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

            using var resp = await http.GetAsync(RepoApiUrl).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return new UpdateCheckResult
                {
                    Success = false,
                    CurrentVersion = currentVersion,
                    ReleaseUrl = ReleasesWebUrl,
                    Message = $"確認に失敗しました (HTTP {(int)resp.StatusCode})"
                };
            }

            string json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            string tag = doc.RootElement.TryGetProperty("tag_name", out var tProp) ? (tProp.GetString() ?? "") : "";
            string url = doc.RootElement.TryGetProperty("html_url", out var uProp) ? (uProp.GetString() ?? ReleasesWebUrl) : ReleasesWebUrl;

            Version curVer = ParseSemVer(currentVersion);
            Version latVer = ParseSemVer(tag);
            bool hasUpdate = latVer > curVer;

            return new UpdateCheckResult
            {
                Success = true,
                HasUpdate = hasUpdate,
                CurrentVersion = currentVersion,
                LatestTag = tag,
                ReleaseUrl = url,
                Message = hasUpdate
                    ? $"新しいバージョン {tag} が公開されています！（現在: v{currentVersion}）"
                    : $"最新版を使用中です（現在: v{currentVersion} / 最新: {tag}）"
            };
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult
            {
                Success = false,
                CurrentVersion = currentVersion,
                ReleaseUrl = ReleasesWebUrl,
                Message = $"通信エラー: {ex.Message}"
            };
        }
    }

    private static Version ParseSemVer(string raw)
    {
        string cleaned = (raw ?? "").Trim().TrimStart('v', 'V');
        int dash = cleaned.IndexOf('-');
        if (dash >= 0) cleaned = cleaned[..dash];
        return Version.TryParse(cleaned, out var v) ? v : new Version(0, 0, 0);
    }
}
