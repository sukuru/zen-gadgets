using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ZenGadgets.Gadgets.Rename;

public sealed class RenameRule
{
    public string FindText { get; set; } = "";
    public string ReplaceText { get; set; } = "";
    public bool UseRegex { get; set; }
    public bool IgnoreCase { get; set; } = true;
    public string Prefix { get; set; } = "";
    public string Suffix { get; set; } = "";
    public bool AddDatePrefix { get; set; }
    public bool AddNumbering { get; set; }
    public int NumberStart { get; set; } = 1;
    public int NumberDigits { get; set; } = 3;
    public bool NumberAsPrefix { get; set; }
    public string NewExtension { get; set; } = "";
    public bool LowercaseExtension { get; set; }
}

public sealed class RenamePreviewRow
{
    public string OriginalPath { get; init; } = "";
    public string OriginalName { get; init; } = "";
    public string NewName { get; set; } = "";
    public string NewPath { get; set; } = "";
    public bool WillChange { get; set; }
    public bool HasCollision { get; set; }
    public string Status { get; set; } = "";
}

public sealed class RenamePair
{
    public string FromPath { get; set; } = "";
    public string ToPath { get; set; } = "";
}

public sealed class RenameHistoryBatch
{
    public DateTime ExecutedAt { get; set; } = DateTime.Now;
    public List<RenamePair> Pairs { get; set; } = new();
}

public sealed class RenameExecutionResult
{
    public int RenamedCount { get; init; }
    public int SkippedCount { get; init; }
    public int ErrorCount { get; init; }
    public string Message { get; init; } = "";
    public List<RenamePair> Applied { get; init; } = new();
}

public static class ZenRenameEngine
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private static readonly char[] InvalidChars = Path.GetInvalidFileNameChars();

    public static string HistoryPath
    {
        get
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ZenGadgets");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "zenrename_history.json");
        }
    }

    public static List<RenamePreviewRow> BuildPreview(IEnumerable<string> inputPaths, RenameRule rule)
    {
        var files = inputPaths
            .Where(File.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var rows = new List<RenamePreviewRow>(files.Count);
        int seq = rule.NumberStart;
        int digits = Math.Clamp(rule.NumberDigits, 1, 8);
        string numFmt = "D" + digits;

        Regex? rx = null;
        string? regexError = null;
        if (rule.UseRegex && !string.IsNullOrEmpty(rule.FindText))
        {
            try
            {
                var opts = rule.IgnoreCase ? RegexOptions.IgnoreCase : RegexOptions.None;
                rx = new Regex(rule.FindText, opts, TimeSpan.FromMilliseconds(250));
            }
            catch (Exception ex)
            {
                regexError = $"正規表現エラー: {ex.Message}";
            }
        }

        foreach (var path in files)
        {
            string dir = Path.GetDirectoryName(path) ?? "";
            string origName = Path.GetFileName(path);
            string stem = Path.GetFileNameWithoutExtension(path);
            string ext = Path.GetExtension(path);

            string newStem = stem;
            if (regexError == null && !string.IsNullOrEmpty(rule.FindText))
            {
                if (rx != null)
                {
                    newStem = rx.Replace(newStem, rule.ReplaceText ?? "");
                }
                else
                {
                    newStem = newStem.Replace(
                        rule.FindText,
                        rule.ReplaceText ?? "",
                        rule.IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
                }
            }

            if (rule.AddNumbering)
            {
                string numStr = seq.ToString(numFmt);
                newStem = rule.NumberAsPrefix ? $"{numStr}_{newStem}" : $"{newStem}_{numStr}";
                seq++;
            }

            if (!string.IsNullOrEmpty(rule.Prefix))
                newStem = rule.Prefix + newStem;
            if (!string.IsNullOrEmpty(rule.Suffix))
                newStem += rule.Suffix;

            if (rule.AddDatePrefix)
            {
                DateTime dt = File.GetLastWriteTime(path);
                newStem = $"{dt:yyyyMMdd}_{newStem}";
            }

            string newExt = ext;
            if (!string.IsNullOrWhiteSpace(rule.NewExtension))
            {
                string cleaned = rule.NewExtension.Trim();
                if (!cleaned.StartsWith('.')) cleaned = "." + cleaned;
                newExt = cleaned;
            }
            if (rule.LowercaseExtension)
            {
                newExt = newExt.ToLowerInvariant();
            }

            string newName = newStem + newExt;
            string newPath = Path.Combine(dir, newName);
            bool changed = !string.Equals(origName, newName, StringComparison.Ordinal);

            string status = regexError ?? (changed ? "変更あり" : "変更なし");
            bool invalid = string.IsNullOrWhiteSpace(newStem) || newName.IndexOfAny(InvalidChars) >= 0;
            if (invalid) status = "無効な文字あり";

            rows.Add(new RenamePreviewRow
            {
                OriginalPath = path,
                OriginalName = origName,
                NewName = newName,
                NewPath = newPath,
                WillChange = changed && !invalid && regexError == null,
                HasCollision = invalid || regexError != null,
                Status = status
            });
        }

        // Collision detection (duplicate targets or colliding with unrelated existing file)
        var sourceSet = new HashSet<string>(rows.Select(r => r.OriginalPath), StringComparer.OrdinalIgnoreCase);
        var targetCounts = rows
            .GroupBy(r => r.NewPath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        foreach (var r in rows)
        {
            if (r.HasCollision) continue;

            if (targetCounts.TryGetValue(r.NewPath, out int cnt) && cnt > 1)
            {
                r.HasCollision = true;
                r.WillChange = false;
                r.Status = "重複エラー";
                continue;
            }

            if (r.WillChange &&
                !string.Equals(r.OriginalPath, r.NewPath, StringComparison.OrdinalIgnoreCase) &&
                File.Exists(r.NewPath) &&
                !sourceSet.Contains(r.NewPath))
            {
                r.HasCollision = true;
                r.WillChange = false;
                r.Status = "既存ファイルと衝突";
            }
        }

        return rows;
    }

    public static RenameExecutionResult Execute(List<RenamePreviewRow> preview)
    {
        var actionable = preview.Where(r => r.WillChange && !r.HasCollision).ToList();
        if (actionable.Count == 0)
        {
            return new RenameExecutionResult
            {
                SkippedCount = preview.Count,
                Message = "変更対象のファイルがありません。"
            };
        }

        var pairs = actionable.Select(r => new RenamePair { FromPath = r.OriginalPath, ToPath = r.NewPath }).ToList();
        var (ok, errors, applied) = ApplyTwoPhase(pairs);

        if (applied.Count > 0)
        {
            PushHistory(new RenameHistoryBatch { ExecutedAt = DateTime.Now, Pairs = applied });
        }

        return new RenameExecutionResult
        {
            RenamedCount = ok,
            SkippedCount = preview.Count - actionable.Count,
            ErrorCount = errors,
            Applied = applied,
            Message = $"リネーム完了: {ok} 件変更" + (errors > 0 ? $" / {errors} 件失敗" : "")
        };
    }

    public static RenameExecutionResult UndoLast()
    {
        var history = LoadHistory();
        if (history.Count == 0)
        {
            return new RenameExecutionResult { Message = "元に戻せる履歴がありません。" };
        }

        var last = history[^1];
        var reversed = last.Pairs
            .Select(p => new RenamePair { FromPath = p.ToPath, ToPath = p.FromPath })
            .Reverse()
            .ToList();

        var (ok, errors, applied) = ApplyTwoPhase(reversed);

        history.RemoveAt(history.Count - 1);
        SaveHistory(history);

        return new RenameExecutionResult
        {
            RenamedCount = ok,
            ErrorCount = errors,
            Applied = applied,
            Message = $"元に戻しました: {ok} 件復元" + (errors > 0 ? $" / {errors} 件失敗" : "")
        };
    }

    public static int GetUndoCount() => LoadHistory().Count;

    private static (int ok, int errors, List<RenamePair> applied) ApplyTwoPhase(List<RenamePair> pairs)
    {
        var staged = new List<(string orig, string temp, string dest)>();
        var applied = new List<RenamePair>();
        int errors = 0;

        // Phase 1: move source -> unique temporary name in same folder
        foreach (var p in pairs)
        {
            try
            {
                if (!File.Exists(p.FromPath)) { errors++; continue; }
                string dir = Path.GetDirectoryName(p.FromPath) ?? "";
                string tmp = Path.Combine(dir, $".zenrename_tmp_{Guid.NewGuid():N}");
                File.Move(p.FromPath, tmp);
                staged.Add((p.FromPath, tmp, p.ToPath));
            }
            catch
            {
                errors++;
            }
        }

        // Phase 2: move temp -> destination (rollback to orig if dest fails)
        foreach (var item in staged)
        {
            try
            {
                File.Move(item.temp, item.dest);
                applied.Add(new RenamePair { FromPath = item.orig, ToPath = item.dest });
            }
            catch
            {
                errors++;
                try { File.Move(item.temp, item.orig); } catch { }
            }
        }

        return (applied.Count, errors, applied);
    }

    private static List<RenameHistoryBatch> LoadHistory()
    {
        try
        {
            if (File.Exists(HistoryPath))
            {
                return JsonSerializer.Deserialize<List<RenameHistoryBatch>>(File.ReadAllText(HistoryPath)) ?? new();
            }
        }
        catch { }
        return new();
    }

    private static void PushHistory(RenameHistoryBatch batch)
    {
        var list = LoadHistory();
        list.Add(batch);
        if (list.Count > 20) list.RemoveRange(0, list.Count - 20);
        SaveHistory(list);
    }

    private static void SaveHistory(List<RenameHistoryBatch> list)
    {
        try
        {
            File.WriteAllText(HistoryPath, JsonSerializer.Serialize(list, JsonOpts));
        }
        catch { }
    }
}
