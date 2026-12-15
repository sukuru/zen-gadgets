using System.ComponentModel;
using System.IO;
using ZenGadgets.Native;
using ZenGadgets.Services;

namespace ZenGadgets.Gadgets.Clean;

public enum CleanCategoryKind
{
    UserTemp,
    RecycleBin,
    CrashDumps,
    DirectXCache,
    ThumbCache,
    BrowserCache
}

public sealed class CleanTargetItem : INotifyPropertyChanged
{
    private bool _selected;
    public bool Selected
    {
        get => _selected;
        set { if (_selected != value) { _selected = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Selected))); } }
    }

    public CleanCategoryKind Kind { get; init; }
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public List<string> Paths { get; init; } = new();
    public string? FilePattern { get; init; }
    public long SizeBytes { get; set; }
    public long FileCount { get; set; }

    public string SizeText => FormatHelper.FormatBytes(SizeBytes);
    public string CountText => $"{FileCount:N0} 件";

    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class CleanSummary
{
    public long FreedBytes { get; set; }
    public int DeletedFiles { get; set; }
    public int SkippedLocked { get; set; }
}

public static class ZenCleanEngine
{
    public static List<CleanTargetItem> CreateDefaultTargets()
    {
        string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string tempDir = Path.GetTempPath();

        return new List<CleanTargetItem>
        {
            new()
            {
                Kind = CleanCategoryKind.UserTemp,
                Selected = true,
                Name = "ユーザー一時ファイル (%TEMP%)",
                Description = "アプリが作成した一時ファイル（直近10分以内と使用中は自動除外）",
                Paths = new() { tempDir }
            },
            new()
            {
                Kind = CleanCategoryKind.RecycleBin,
                Selected = true,
                Name = "Windows ゴミ箱",
                Description = "ゴミ箱に入っている削除済みファイルを完全に空にします"
            },
            new()
            {
                Kind = CleanCategoryKind.CrashDumps,
                Selected = true,
                Name = "クラッシュダンプ",
                Description = "アプリの異常終了時に残された診断ダンプファイル",
                Paths = new() { Path.Combine(localApp, "CrashDumps") }
            },
            new()
            {
                Kind = CleanCategoryKind.DirectXCache,
                Selected = true,
                Name = "DirectX シェーダーキャッシュ",
                Description = "ゲームや描画用の一時キャッシュ（必要時に自動再生成されます）",
                Paths = new() { Path.Combine(localApp, "D3DSCache") }
            },
            new()
            {
                Kind = CleanCategoryKind.ThumbCache,
                Selected = false,
                Name = "エクスプローラー縮小版キャッシュ",
                Description = "フォルダ内の画像プレビュー用キャッシュ（ログイン情報等には影響なし）",
                Paths = new() { Path.Combine(localApp, "Microsoft", "Windows", "Explorer") },
                FilePattern = "thumbcache_*.db"
            },
            new()
            {
                Kind = CleanCategoryKind.BrowserCache,
                Selected = false,
                Name = "Chrome / Edge Webキャッシュ",
                Description = "画像やスクリプトの一時キャッシュのみ削除（Cookie・ログイン・履歴は保持）",
                Paths = new()
                {
                    Path.Combine(localApp, @"Google\Chrome\User Data\Default\Cache\Cache_Data"),
                    Path.Combine(localApp, @"Google\Chrome\User Data\Default\Code Cache"),
                    Path.Combine(localApp, @"Microsoft\Edge\User Data\Default\Cache\Cache_Data"),
                    Path.Combine(localApp, @"Microsoft\Edge\User Data\Default\Code Cache")
                }
            }
        };
    }

    public static Task<List<CleanTargetItem>> ScanAsync(CancellationToken ct)
    {
        return Task.Run(() =>
        {
            var targets = CreateDefaultTargets();
            DateTime tempCutoff = DateTime.Now.AddMinutes(-10);

            foreach (var t in targets)
            {
                ct.ThrowIfCancellationRequested();
                if (t.Kind == CleanCategoryKind.RecycleBin)
                {
                    var (bytes, items) = Win32Native.QueryRecycleBin();
                    t.SizeBytes = bytes;
                    t.FileCount = items;
                    continue;
                }

                long bytesSum = 0;
                long countSum = 0;
                foreach (string root in t.Paths)
                {
                    if (!Directory.Exists(root)) continue;
                    foreach (var fi in EnumerateTargetFiles(root, t.FilePattern, t.Kind == CleanCategoryKind.UserTemp ? tempCutoff : null, ct))
                    {
                        bytesSum += fi.Length;
                        countSum++;
                    }
                }
                t.SizeBytes = bytesSum;
                t.FileCount = countSum;
            }

            return targets;
        }, ct);
    }

    public static Task<CleanSummary> CleanAsync(IEnumerable<CleanTargetItem> selectedTargets, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            var summary = new CleanSummary();
            DateTime tempCutoff = DateTime.Now.AddMinutes(-10);

            foreach (var t in selectedTargets.Where(x => x.Selected))
            {
                ct.ThrowIfCancellationRequested();

                if (t.Kind == CleanCategoryKind.RecycleBin)
                {
                    var (bytes, items) = Win32Native.QueryRecycleBin();
                    if (items > 0 && Win32Native.EmptyRecycleBin())
                    {
                        summary.FreedBytes += bytes;
                        summary.DeletedFiles += (int)Math.Min(items, int.MaxValue);
                    }
                    continue;
                }

                foreach (string root in t.Paths)
                {
                    if (!Directory.Exists(root)) continue;
                    foreach (var fi in EnumerateTargetFiles(root, t.FilePattern, t.Kind == CleanCategoryKind.UserTemp ? tempCutoff : null, ct))
                    {
                        ct.ThrowIfCancellationRequested();
                        try
                        {
                            long sz = fi.Length;
                            fi.Attributes = FileAttributes.Normal;
                            fi.Delete();
                            summary.FreedBytes += sz;
                            summary.DeletedFiles++;
                        }
                        catch
                        {
                            summary.SkippedLocked++;
                        }
                    }

                    if (t.FilePattern == null)
                        RemoveEmptySubDirsSafe(root);
                }
            }

            return summary;
        }, ct);
    }

    private static IEnumerable<FileInfo> EnumerateTargetFiles(string root, string? pattern, DateTime? skipNewerThan, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(pattern))
        {
            IEnumerable<string> matches;
            try { matches = Directory.EnumerateFiles(root, pattern, SearchOption.TopDirectoryOnly); }
            catch { yield break; }

            foreach (string f in matches)
            {
                ct.ThrowIfCancellationRequested();
                FileInfo? fi = null;
                try { fi = new FileInfo(f); } catch { continue; }
                yield return fi;
            }
            yield break;
        }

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
                if (skipNewerThan.HasValue && fi.LastWriteTime > skipNewerThan.Value)
                    continue;
                yield return fi;
            }

            IEnumerable<string> subs;
            try { subs = Directory.EnumerateDirectories(dir); }
            catch { continue; }

            foreach (string s in subs)
            {
                try
                {
                    if ((new DirectoryInfo(s).Attributes & FileAttributes.ReparsePoint) == 0)
                        stack.Push(s);
                }
                catch { }
            }
        }
    }

    private static void RemoveEmptySubDirsSafe(string root)
    {
        try
        {
            foreach (string sub in Directory.EnumerateDirectories(root))
            {
                RemoveEmptySubDirsSafe(sub);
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
}
