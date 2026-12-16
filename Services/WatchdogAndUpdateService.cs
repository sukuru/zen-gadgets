using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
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
    public string? LiteAssetUrl { get; init; }
    public string? LiteAssetName { get; init; }
    public string? ZipAssetUrl { get; init; }
    public string? ZipAssetName { get; init; }
    public string? Sha256AssetUrl { get; init; }
}

public sealed class StagedUpdateResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = "";
    public string StagedExePath { get; init; } = "";
    public string? StagedGuidePath { get; init; }
    public string StagingDir { get; init; } = "";
    public bool VerifiedSha256 { get; init; }
}

/// <summary>
/// Strictly user-initiated manual update check &amp; SHA-256 verified seamless self-updater.
/// Never phones home automatically.
/// </summary>
public static class GitHubUpdateChecker
{
    public const string RepoApiUrl = "https://api.github.com/repos/sukuru/zen-gadgets/releases/latest";
    public const string ReleasesWebUrl = "https://github.com/sukuru/zen-gadgets/releases";

    public static bool IsStandalonePackage()
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
                return new FileInfo(exe).Length >= 20L * 1024 * 1024;
        }
        catch { }
        return false;
    }

    public static async Task<UpdateCheckResult> CheckLatestAsync(string currentVersion)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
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
            var root = doc.RootElement;
            string tag = root.TryGetProperty("tag_name", out var tProp) ? (tProp.GetString() ?? "") : "";
            string url = root.TryGetProperty("html_url", out var uProp) ? (uProp.GetString() ?? ReleasesWebUrl) : ReleasesWebUrl;

            string? liteUrl = null, liteName = null, zipUrl = null, zipName = null, shaUrl = null;
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in assets.EnumerateArray())
                {
                    string name = a.TryGetProperty("name", out var np) ? (np.GetString() ?? "") : "";
                    string dl = a.TryGetProperty("browser_download_url", out var dp) ? (dp.GetString() ?? "") : "";
                    if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(dl)) continue;

                    if (name.EndsWith("-lite.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        liteName = name;
                        liteUrl = dl;
                    }
                    else if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && name.Contains("win-x64", StringComparison.OrdinalIgnoreCase))
                    {
                        zipName = name;
                        zipUrl = dl;
                    }
                    else if (name.Equals("SHA256.txt", StringComparison.OrdinalIgnoreCase))
                    {
                        shaUrl = dl;
                    }
                }
            }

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
                LiteAssetUrl = liteUrl,
                LiteAssetName = liteName,
                ZipAssetUrl = zipUrl,
                ZipAssetName = zipName,
                Sha256AssetUrl = shaUrl,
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

    public static async Task<StagedUpdateResult> DownloadAndStageUpdateAsync(
        UpdateCheckResult check,
        IProgress<(int Percent, string Status)>? progress = null)
    {
        bool useStandalone = IsStandalonePackage();
        string? assetUrl = useStandalone ? check.ZipAssetUrl : check.LiteAssetUrl;
        string? assetName = useStandalone ? check.ZipAssetName : check.LiteAssetName;

        // Fallback if matching edition asset isn't found
        if (string.IsNullOrWhiteSpace(assetUrl))
        {
            assetUrl = check.LiteAssetUrl ?? check.ZipAssetUrl;
            assetName = check.LiteAssetName ?? check.ZipAssetName;
            useStandalone = assetUrl == check.ZipAssetUrl;
        }

        if (string.IsNullOrWhiteSpace(assetUrl) || string.IsNullOrWhiteSpace(assetName))
        {
            return new StagedUpdateResult { Success = false, Message = "更新用アセットが見つかりませんでした。" };
        }

        string stagingDir = Path.Combine(Path.GetTempPath(), $"ZenGadgets_Update_{Guid.NewGuid():N}"[..28]);
        Directory.CreateDirectory(stagingDir);
        string dlPath = Path.Combine(stagingDir, assetName);

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"ZenGadgets/{check.CurrentVersion}");

            progress?.Report((0, $"{assetName} をダウンロード中…"));
            using (var resp = await http.GetAsync(assetUrl, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
            {
                if (!resp.IsSuccessStatusCode)
                    return new StagedUpdateResult { Success = false, Message = $"ダウンロード失敗 (HTTP {(int)resp.StatusCode})" };

                long total = resp.Content.Headers.ContentLength ?? -1;
                await using var netStream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false);
                await using var fileStream = new FileStream(dlPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

                byte[] buf = new byte[81920];
                long readTotal = 0;
                int lastPct = -1;
                int n;
                while ((n = await netStream.ReadAsync(buf).ConfigureAwait(false)) > 0)
                {
                    await fileStream.WriteAsync(buf.AsMemory(0, n)).ConfigureAwait(false);
                    readTotal += n;
                    if (total > 0)
                    {
                        int pct = (int)Math.Clamp(readTotal * 100L / total, 0, 100);
                        if (pct != lastPct)
                        {
                            lastPct = pct;
                            progress?.Report((pct, $"ダウンロード中… {pct}% ({readTotal / (1024.0 * 1024.0):0.0} / {total / (1024.0 * 1024.0):0.0} MB)"));
                        }
                    }
                    else
                    {
                        progress?.Report((50, $"ダウンロード中… ({readTotal / 1024.0:0} KB)"));
                    }
                }
            }

            // Verify SHA-256 against SHA256.txt if available
            bool verifiedSha = false;
            if (!string.IsNullOrWhiteSpace(check.Sha256AssetUrl))
            {
                progress?.Report((99, "SHA-256 ハッシュを検証中…"));
                string shaTxt = await http.GetStringAsync(check.Sha256AssetUrl).ConfigureAwait(false);
                string? expected = FindExpectedSha256(shaTxt, assetName);
                if (!string.IsNullOrWhiteSpace(expected))
                {
                    await using var fs = new FileStream(dlPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    string actual = Convert.ToHexString(await SHA256.HashDataAsync(fs).ConfigureAwait(false));
                    if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
                    {
                        try { Directory.Delete(stagingDir, true); } catch { }
                        return new StagedUpdateResult
                        {
                            Success = false,
                            Message = "SHA-256 ハッシュ検証に失敗しました（ファイルが破損している可能性があります）。"
                        };
                    }
                    verifiedSha = true;
                }
            }

            string stagedExe;
            string? stagedGuide = null;
            if (useStandalone)
            {
                progress?.Report((99, "パッケージを展開中…"));
                string extractDir = Path.Combine(stagingDir, "extracted");
                ZipFile.ExtractToDirectory(dlPath, extractDir, overwriteFiles: true);
                stagedExe = Path.Combine(extractDir, "ZenGadgets.exe");
                if (!File.Exists(stagedExe))
                    stagedExe = Directory.GetFiles(extractDir, "*.exe", SearchOption.AllDirectories)[0];
                string guideCandidate = Path.Combine(extractDir, "はじめに.txt");
                if (File.Exists(guideCandidate)) stagedGuide = guideCandidate;
            }
            else
            {
                stagedExe = dlPath;
            }

            if (!File.Exists(stagedExe))
                return new StagedUpdateResult { Success = false, Message = "展開された実行ファイルが見つかりません。" };

            return new StagedUpdateResult
            {
                Success = true,
                Message = verifiedSha ? "ダウンロード＆SHA-256検証完了" : "ダウンロード完了",
                StagedExePath = stagedExe,
                StagedGuidePath = stagedGuide,
                StagingDir = stagingDir,
                VerifiedSha256 = verifiedSha
            };
        }
        catch (Exception ex)
        {
            try { Directory.Delete(stagingDir, true); } catch { }
            return new StagedUpdateResult { Success = false, Message = $"更新準備エラー: {ex.Message}" };
        }
    }

    public static bool LaunchStagedReplacer(StagedUpdateResult staged, int waitPid, string relaunchArgs = "--hub")
    {
        string? targetExe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(targetExe) || !File.Exists(staged.StagedExePath))
            return false;

        string targetDir = Path.GetDirectoryName(targetExe) ?? ".";
        string escTargetExe = targetExe.Replace("'", "''");
        string escStagedExe = staged.StagedExePath.Replace("'", "''");
        string escStagingDir = staged.StagingDir.Replace("'", "''");
        string guideCopyCmd = "";
        if (!string.IsNullOrWhiteSpace(staged.StagedGuidePath) && File.Exists(staged.StagedGuidePath))
        {
            string destGuide = Path.Combine(targetDir, "はじめに.txt").Replace("'", "''");
            string srcGuide = staged.StagedGuidePath.Replace("'", "''");
            guideCopyCmd = $"Copy-Item -LiteralPath '{srcGuide}' -Destination '{destGuide}' -Force -ErrorAction SilentlyContinue";
        }

        string ps = $@"
$ErrorActionPreference = 'SilentlyContinue'
for ($i = 0; $i -lt 60; $i++) {{
    if (-not (Get-Process -Id {waitPid} -ErrorAction SilentlyContinue)) {{ break }}
    Start-Sleep -Milliseconds 200
}}
Start-Sleep -Milliseconds 250
for ($r = 0; $r -lt 10; $r++) {{
    try {{
        Copy-Item -LiteralPath '{escStagedExe}' -Destination '{escTargetExe}' -Force -ErrorAction Stop
        {guideCopyCmd}
        break
    }} catch {{
        Start-Sleep -Milliseconds 300
    }}
}}
Start-Process -FilePath '{escTargetExe}' -ArgumentList '{relaunchArgs}'
Start-Sleep -Seconds 2
Remove-Item -LiteralPath '{escStagingDir}' -Recurse -Force -ErrorAction SilentlyContinue
";
        string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(ps));
        Process.Start(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -EncodedCommand {encoded}",
            UseShellExecute = false,
            CreateNoWindow = true
        });
        return true;
    }

    private static string? FindExpectedSha256(string shaTxt, string fileName)
    {
        foreach (string line in shaTxt.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && parts[1].Equals(fileName, StringComparison.OrdinalIgnoreCase))
                return parts[0].Trim();
        }
        return null;
    }

    private static Version ParseSemVer(string raw)
    {
        string cleaned = (raw ?? "").Trim().TrimStart('v', 'V');
        int dash = cleaned.IndexOf('-');
        if (dash >= 0) cleaned = cleaned[..dash];
        return Version.TryParse(cleaned, out var v) ? v : new Version(0, 0, 0);
    }
}
