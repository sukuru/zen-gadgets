using System.IO;
using System.Security.Cryptography;
using ZenGadgets.Native;

namespace ZenGadgets.FileTidy;

public sealed class FileTidyEngine
{
    private readonly RuleStore _store;

    public FileTidyEngine(RuleStore store)
    {
        _store = store;
    }

    public Task<List<PlannedAction>> BuildOrganizePlanAsync(SortConfig config, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            var actions = new List<PlannedAction>();
            if (!Directory.Exists(config.SourceDir)) return actions;

            string destRoot = Path.GetFullPath(config.EffectiveDestination);
            DateTime now = DateTime.Now;
            var activeRules = _store.Rules.Where(r => r.Enabled).OrderBy(r => r.Priority).ToList();

            foreach (var fi in EnumerateFilesSafe(config.SourceDir, config.Recursive, config.IncludeHidden, ct))
            {
                ct.ThrowIfCancellationRequested();

                FileActionType action = FileActionType.Move;
                string? relFolder = null;
                string reason = "";

                if (config.Mode == SortMode.CustomRules)
                {
                    var matched = activeRules.FirstOrDefault(r => RuleStore.Matches(r, fi, now));
                    if (matched != null)
                    {
                        action = matched.Action;
                        reason = $"ルール: {matched.Name}";
                        if (action != FileActionType.Trash)
                            relFolder = RuleStore.ExpandTemplate(string.IsNullOrWhiteSpace(matched.Destination) ? "{category}" : matched.Destination, fi, config.DateField);
                    }
                    else if (config.FallbackToCategory)
                    {
                        string cat = FileCategories.GetCategory(fi.Extension);
                        relFolder = cat;
                        reason = $"分類: {cat}";
                    }
                    else
                    {
                        continue;
                    }
                }
                else
                {
                    string cat = FileCategories.GetCategory(fi.Extension);
                    string dateFolder = FormatDateFolder(config.DateField == DateField.Created ? fi.CreationTime : fi.LastWriteTime, config.DateFormat);

                    relFolder = config.Mode switch
                    {
                        SortMode.Category => cat,
                        SortMode.Date => dateFolder,
                        SortMode.CategoryAndDate => Path.Combine(cat, dateFolder),
                        _ => cat
                    };
                    reason = config.Mode switch
                    {
                        SortMode.Category => $"種別: {cat}",
                        SortMode.Date => $"日付: {dateFolder}",
                        SortMode.CategoryAndDate => $"{cat} / {dateFolder}",
                        _ => cat
                    };
                }

                string destPath = "";
                if (action != FileActionType.Trash)
                {
                    string targetDir = Path.IsPathRooted(relFolder!) ? relFolder! : Path.Combine(destRoot, relFolder!);
                    destPath = Path.Combine(targetDir, fi.Name);

                    if (string.Equals(Path.GetFullPath(fi.FullName), Path.GetFullPath(destPath), StringComparison.OrdinalIgnoreCase))
                        continue;
                }

                actions.Add(new PlannedAction
                {
                    Selected = true,
                    SourcePath = fi.FullName,
                    DestinationPath = destPath,
                    Action = action,
                    SizeBytes = fi.Length,
                    Reason = reason
                });
            }

            return actions;
        }, ct);
    }

    public Task<ExecutionResult> ExecutePlanAsync(IReadOnlyList<PlannedAction> selectedActions, CollisionPolicy collisionPolicy, bool removeEmptyDirs, string rootDir, string description, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            var result = new ExecutionResult();
            var batch = new UndoBatch { Description = description };

            foreach (var act in selectedActions)
            {
                ct.ThrowIfCancellationRequested();
                if (!act.Selected) continue;

                try
                {
                    if (!File.Exists(act.SourcePath))
                    {
                        result.Skipped++;
                        continue;
                    }

                    if (act.Action == FileActionType.Trash)
                    {
                        if (Win32Native.MoveToRecycleBin(act.SourcePath))
                        {
                            result.Succeeded++;
                            result.ProcessedBytes += act.SizeBytes;
                        }
                        else
                        {
                            result.Failed++;
                            result.Errors.Add($"ゴミ箱移動失敗: {act.FileName}");
                        }
                        continue;
                    }

                    string? dir = Path.GetDirectoryName(act.DestinationPath);
                    if (!string.IsNullOrEmpty(dir))
                        Directory.CreateDirectory(dir);

                    string finalDest = act.DestinationPath;
                    if (File.Exists(finalDest))
                    {
                        if (collisionPolicy == CollisionPolicy.Skip)
                        {
                            result.Skipped++;
                            continue;
                        }
                        if (collisionPolicy == CollisionPolicy.Rename)
                        {
                            finalDest = ResolveUniquePath(finalDest);
                        }
                    }

                    if (act.Action == FileActionType.Move)
                    {
                        File.Move(act.SourcePath, finalDest, overwrite: collisionPolicy == CollisionPolicy.Overwrite);
                    }
                    else if (act.Action == FileActionType.Copy)
                    {
                        File.Copy(act.SourcePath, finalDest, overwrite: collisionPolicy == CollisionPolicy.Overwrite);
                    }

                    batch.Records.Add(new UndoRecord
                    {
                        Action = act.Action,
                        SourcePath = act.SourcePath,
                        DestinationPath = finalDest
                    });

                    result.Succeeded++;
                    result.ProcessedBytes += act.SizeBytes;
                }
                catch (Exception ex)
                {
                    result.Failed++;
                    result.Errors.Add($"{act.FileName}: {ex.Message}");
                }
            }

            if (removeEmptyDirs && Directory.Exists(rootDir))
                RemoveEmptyDirectoriesSafe(rootDir);

            if (batch.Records.Count > 0)
            {
                _store.History.Insert(0, batch);
                _store.SaveHistory();
            }

            return result;
        }, ct);
    }

    public Task<List<DuplicateRow>> FindDuplicatesAsync(string rootDir, bool recursive, bool includeHidden, DuplicateKeepPolicy keepPolicy, IProgress<string>? progress, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            var rows = new List<DuplicateRow>();
            if (!Directory.Exists(rootDir)) return rows;

            // Stage 1: Group by exact file size (>0 bytes)
            progress?.Report("ステップ 1/3: ファイルサイズで候補を抽出中...");
            var bySize = new Dictionary<long, List<FileInfo>>();
            foreach (var fi in EnumerateFilesSafe(rootDir, recursive, includeHidden, ct))
            {
                ct.ThrowIfCancellationRequested();
                if (fi.Length <= 0) continue;
                if (!bySize.TryGetValue(fi.Length, out var list))
                {
                    list = new List<FileInfo>();
                    bySize[fi.Length] = list;
                }
                list.Add(fi);
            }

            var sizeCandidates = bySize.Values.Where(g => g.Count > 1).ToList();
            if (sizeCandidates.Count == 0) return rows;

            // Stage 2: Partial hash (first 64KB + last 64KB)
            progress?.Report($"ステップ 2/3: 高速部分ハッシュ照合中 ({sizeCandidates.Sum(g => g.Count)} 件)...");
            var byPartial = new Dictionary<string, List<FileInfo>>();
            foreach (var group in sizeCandidates)
            {
                foreach (var fi in group)
                {
                    ct.ThrowIfCancellationRequested();
                    string? ph = ComputePartialSha256(fi.FullName, fi.Length);
                    if (ph == null) continue;
                    string key = $"{fi.Length}:{ph}";
                    if (!byPartial.TryGetValue(key, out var list))
                    {
                        list = new List<FileInfo>();
                        byPartial[key] = list;
                    }
                    list.Add(fi);
                }
            }

            var partialCandidates = byPartial.Values.Where(g => g.Count > 1).ToList();
            if (partialCandidates.Count == 0) return rows;

            // Stage 3: Full SHA-256 verification
            progress?.Report($"ステップ 3/3: 完全 SHA-256 検証中 ({partialCandidates.Sum(g => g.Count)} 件)...");
            var byFull = new Dictionary<string, List<FileInfo>>();
            foreach (var group in partialCandidates)
            {
                foreach (var fi in group)
                {
                    ct.ThrowIfCancellationRequested();
                    string? fh = ComputeFullSha256(fi.FullName);
                    if (fh == null) continue;
                    if (!byFull.TryGetValue(fh, out var list))
                    {
                        list = new List<FileInfo>();
                        byFull[fh] = list;
                    }
                    list.Add(fi);
                }
            }

            int groupNum = 1;
            foreach (var kv in byFull.Where(kv => kv.Value.Count > 1).OrderByDescending(kv => kv.Value[0].Length * (kv.Value.Count - 1)))
            {
                var ordered = OrderForKeepPolicy(kv.Value, keepPolicy);
                string shortHash = kv.Key[..8];
                for (int i = 0; i < ordered.Count; i++)
                {
                    var fi = ordered[i];
                    rows.Add(new DuplicateRow
                    {
                        GroupIndex = groupNum,
                        HashShort = shortHash,
                        FullPath = fi.FullName,
                        SizeBytes = fi.Length,
                        Modified = fi.LastWriteTime,
                        Selected = i > 0 // Keep index 0, pre-select duplicates for cleanup
                    });
                }
                groupNum++;
            }

            return rows;
        }, ct);
    }

    public static void ApplyKeepPolicy(IList<DuplicateRow> rows, DuplicateKeepPolicy policy)
    {
        foreach (var group in rows.GroupBy(r => r.GroupIndex))
        {
            var ordered = policy switch
            {
                DuplicateKeepPolicy.Newest => group.OrderByDescending(r => r.Modified).ToList(),
                DuplicateKeepPolicy.Oldest => group.OrderBy(r => r.Modified).ToList(),
                DuplicateKeepPolicy.ShortestPath => group.OrderBy(r => r.FullPath.Length).ThenByDescending(r => r.Modified).ToList(),
                _ => group.ToList()
            };
            for (int i = 0; i < ordered.Count; i++)
                ordered[i].Selected = i > 0;
        }
    }

    public Task<List<CleanupRow>> FindCleanupCandidatesAsync(string rootDir, bool recursive, bool includeHidden, double? minSizeMb, int? minAgeDays, bool matchAll, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            var list = new List<CleanupRow>();
            if (!Directory.Exists(rootDir)) return list;

            DateTime now = DateTime.Now;
            long minBytes = minSizeMb.HasValue ? (long)(minSizeMb.Value * 1024.0 * 1024.0) : -1;

            foreach (var fi in EnumerateFilesSafe(rootDir, recursive, includeHidden, ct))
            {
                ct.ThrowIfCancellationRequested();
                int ageDays = Math.Max(0, (int)(now - fi.LastWriteTime).TotalDays);
                bool sizeHit = minBytes >= 0 && fi.Length >= minBytes;
                bool ageHit = minAgeDays.HasValue && ageDays >= minAgeDays.Value;

                bool matched;
                if (minBytes >= 0 && minAgeDays.HasValue)
                    matched = matchAll ? (sizeHit && ageHit) : (sizeHit || ageHit);
                else if (minBytes >= 0)
                    matched = sizeHit;
                else if (minAgeDays.HasValue)
                    matched = ageHit;
                else
                    matched = true;

                if (!matched) continue;

                var reasons = new List<string>();
                if (sizeHit) reasons.Add("大容量");
                if (ageHit) reasons.Add($"{ageDays}日未更新");

                list.Add(new CleanupRow
                {
                    Selected = false,
                    FullPath = fi.FullName,
                    SizeBytes = fi.Length,
                    Modified = fi.LastWriteTime,
                    AgeDays = ageDays,
                    Reason = string.Join("・", reasons)
                });
            }

            return list.OrderByDescending(x => x.SizeBytes).Take(2000).ToList();
        }, ct);
    }

    public Task<ExecutionResult> QuarantineOrTrashFilesAsync(IEnumerable<string> paths, string rootDir, bool toRecycleBin, string folderPrefix, string description, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            var result = new ExecutionResult();
            var batch = new UndoBatch { Description = description };
            string quarantineDir = Path.Combine(rootDir, $"{folderPrefix}_{DateTime.Now:yyyyMMdd_HHmmss}");

            foreach (string src in paths)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if (!File.Exists(src)) { result.Skipped++; continue; }
                    long sz = new FileInfo(src).Length;

                    if (toRecycleBin)
                    {
                        if (Win32Native.MoveToRecycleBin(src))
                        {
                            result.Succeeded++;
                            result.ProcessedBytes += sz;
                        }
                        else
                        {
                            result.Failed++;
                            result.Errors.Add($"ゴミ箱移動失敗: {Path.GetFileName(src)}");
                        }
                    }
                    else
                    {
                        Directory.CreateDirectory(quarantineDir);
                        string dest = ResolveUniquePath(Path.Combine(quarantineDir, Path.GetFileName(src)));
                        File.Move(src, dest);
                        batch.Records.Add(new UndoRecord { Action = FileActionType.Move, SourcePath = src, DestinationPath = dest });
                        result.Succeeded++;
                        result.ProcessedBytes += sz;
                    }
                }
                catch (Exception ex)
                {
                    result.Failed++;
                    result.Errors.Add($"{Path.GetFileName(src)}: {ex.Message}");
                }
            }

            if (batch.Records.Count > 0)
            {
                _store.History.Insert(0, batch);
                _store.SaveHistory();
            }
            return result;
        }, ct);
    }

    public Task<ExecutionResult> UndoBatchAsync(UndoBatch batch, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            var result = new ExecutionResult();
            if (batch.Undone) return result;

            var touchedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = batch.Records.Count - 1; i >= 0; i--)
            {
                ct.ThrowIfCancellationRequested();
                var rec = batch.Records[i];
                try
                {
                    if (!File.Exists(rec.DestinationPath))
                    {
                        result.Skipped++;
                        continue;
                    }

                    string? destDir = Path.GetDirectoryName(rec.DestinationPath);
                    if (!string.IsNullOrEmpty(destDir)) touchedDirs.Add(destDir);

                    if (rec.Action == FileActionType.Copy)
                    {
                        File.Delete(rec.DestinationPath);
                        result.Succeeded++;
                    }
                    else if (rec.Action == FileActionType.Move)
                    {
                        string? origDir = Path.GetDirectoryName(rec.SourcePath);
                        if (!string.IsNullOrEmpty(origDir)) Directory.CreateDirectory(origDir);
                        string restorePath = File.Exists(rec.SourcePath) ? ResolveUniquePath(rec.SourcePath) : rec.SourcePath;
                        File.Move(rec.DestinationPath, restorePath);
                        result.Succeeded++;
                    }
                }
                catch (Exception ex)
                {
                    result.Failed++;
                    result.Errors.Add($"{Path.GetFileName(rec.DestinationPath)}: {ex.Message}");
                }
            }

            // Clean up now-empty folders created during organize
            foreach (string dir in touchedDirs.OrderByDescending(d => d.Length))
            {
                try
                {
                    if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                        Directory.Delete(dir);
                }
                catch { }
            }

            batch.Undone = true;
            _store.SaveHistory();
            return result;
        }, ct);
    }

    private static IEnumerable<FileInfo> EnumerateFilesSafe(string root, bool recursive, bool includeHidden, CancellationToken ct)
    {
        var stack = new Stack<string>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            string dir = stack.Pop();

            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir); }
            catch { continue; }

            foreach (string f in files)
            {
                FileInfo? fi = null;
                try { fi = new FileInfo(f); } catch { continue; }
                if (!includeHidden && ((fi.Attributes & FileAttributes.Hidden) != 0 || (fi.Attributes & FileAttributes.System) != 0))
                    continue;
                yield return fi;
            }

            if (!recursive) continue;

            IEnumerable<string> subDirs;
            try { subDirs = Directory.EnumerateDirectories(dir); }
            catch { continue; }

            foreach (string sub in subDirs)
            {
                try
                {
                    var di = new DirectoryInfo(sub);
                    if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    if (!includeHidden && ((di.Attributes & FileAttributes.Hidden) != 0 || (di.Attributes & FileAttributes.System) != 0))
                        continue;
                    stack.Push(sub);
                }
                catch { }
            }
        }
    }

    private static string FormatDateFolder(DateTime dt, DateFormat fmt) => fmt switch
    {
        DateFormat.YearMonthSlash => Path.Combine(dt.ToString("yyyy"), dt.ToString("MM")),
        DateFormat.YearMonthDash => dt.ToString("yyyy-MM"),
        DateFormat.YearOnly => dt.ToString("yyyy"),
        DateFormat.YearMonthDay => Path.Combine(dt.ToString("yyyy"), dt.ToString("MM"), dt.ToString("dd")),
        _ => Path.Combine(dt.ToString("yyyy"), dt.ToString("MM"))
    };

    private static string ResolveUniquePath(string path)
    {
        if (!File.Exists(path)) return path;
        string dir = Path.GetDirectoryName(path) ?? "";
        string stem = Path.GetFileNameWithoutExtension(path);
        string ext = Path.GetExtension(path);
        for (int i = 1; i < 10000; i++)
        {
            string candidate = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!File.Exists(candidate)) return candidate;
        }
        return Path.Combine(dir, $"{stem}_{Guid.NewGuid():N}{ext}");
    }

    private static void RemoveEmptyDirectoriesSafe(string root)
    {
        try
        {
            foreach (string sub in Directory.EnumerateDirectories(root))
            {
                RemoveEmptyDirectoriesSafe(sub);
                try
                {
                    if (!Directory.EnumerateFileSystemEntries(sub).Any())
                        Directory.Delete(sub);
                }
                catch { }
            }
        }
        catch { }
    }

    private static List<FileInfo> OrderForKeepPolicy(List<FileInfo> files, DuplicateKeepPolicy policy) => policy switch
    {
        DuplicateKeepPolicy.Newest => files.OrderByDescending(f => f.LastWriteTime).ToList(),
        DuplicateKeepPolicy.Oldest => files.OrderBy(f => f.LastWriteTime).ToList(),
        DuplicateKeepPolicy.ShortestPath => files.OrderBy(f => f.FullName.Length).ThenByDescending(f => f.LastWriteTime).ToList(),
        _ => files
    };

    private static string? ComputePartialSha256(string path, long length)
    {
        try
        {
            const int chunk = 65536;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buf = new byte[chunk];
            int r1 = fs.Read(buf, 0, (int)Math.Min(chunk, length));
            sha.AppendData(buf, 0, r1);
            if (length > chunk)
            {
                fs.Seek(Math.Max(0, length - chunk), SeekOrigin.Begin);
                int r2 = fs.Read(buf, 0, chunk);
                sha.AppendData(buf, 0, r2);
            }
            return Convert.ToHexString(sha.GetHashAndReset());
        }
        catch { return null; }
    }

    private static string? ComputeFullSha256(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 131072);
            using var sha = SHA256.Create();
            return Convert.ToHexString(sha.ComputeHash(fs));
        }
        catch { return null; }
    }
}
