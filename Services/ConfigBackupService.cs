using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace ZenGadgets.Services;

public sealed class ConfigBackupBundle
{
    public string Product { get; set; } = "Zen Gadgets";
    public string FormatVersion { get; set; } = "3.0";
    public DateTime ExportedAt { get; set; } = DateTime.Now;
    public Dictionary<string, string> Files { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public static class ConfigBackupService
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    private static readonly string[] KnownConfigFiles =
    {
        "settings.json",
        "zenlaunch.json",
        "filetidy_rules.json",
        "zennote.json",
        "zenclip.json",
        "zencolor.json",
        "zennet_wol.json",
        "zenprofiles.json",
        "zengrid.json"
    };

    public static (bool Ok, int FileCount, string Message) ExportToFile(string dataDir, string destPath)
    {
        try
        {
            var bundle = new ConfigBackupBundle
            {
                ExportedAt = DateTime.Now
            };

            foreach (string name in KnownConfigFiles)
            {
                string full = Path.Combine(dataDir, name);
                if (File.Exists(full))
                {
                    bundle.Files[name] = File.ReadAllText(full);
                }
            }

            string? parent = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

            File.WriteAllText(destPath, JsonSerializer.Serialize(bundle, JsonOpts));
            return (true, bundle.Files.Count, $"設定バックアップを書き出しました（{bundle.Files.Count} ファイル）");
        }
        catch (Exception ex)
        {
            return (false, 0, $"書き出しに失敗しました: {ex.Message}");
        }
    }

    public static (bool Ok, int FileCount, string Message) ImportFromFile(string dataDir, string sourcePath)
    {
        try
        {
            if (!File.Exists(sourcePath))
                return (false, 0, "バックアップファイルが見つかりません。");

            var bundle = JsonSerializer.Deserialize<ConfigBackupBundle>(File.ReadAllText(sourcePath));
            if (bundle == null || bundle.Files == null || bundle.Files.Count == 0)
                return (false, 0, "有効な Zen Gadgets バックアップ形式ではありません。");

            Directory.CreateDirectory(dataDir);
            var allowed = new HashSet<string>(KnownConfigFiles, StringComparer.OrdinalIgnoreCase);
            int restored = 0;

            foreach (var kv in bundle.Files)
            {
                if (!allowed.Contains(kv.Key)) continue;
                string full = Path.Combine(dataDir, kv.Key);
                File.WriteAllText(full, kv.Value);
                restored++;
            }

            return (true, restored, $"設定を復元しました（{restored} ファイル）");
        }
        catch (Exception ex)
        {
            return (false, 0, $"復元に失敗しました: {ex.Message}");
        }
    }
}
