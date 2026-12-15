using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ZenGadgets.Native;

namespace ZenGadgets.Gadgets.Launch;

public sealed class LaunchItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Name { get; set; } = "";
    public string TargetPath { get; set; } = "";
    public string Arguments { get; set; } = "";
    public string WorkingDirectory { get; set; } = "";
    public string IconPath { get; set; } = "";
    public string Category { get; set; } = "アプリ";
    public bool RunAsAdmin { get; set; }
    public int LaunchCount { get; set; }
    public DateTime? LastLaunchedAt { get; set; }
}

public sealed class ZenLaunchService
{
    private const uint SHGFI_ICON = 0x000000100;
    private const uint SHGFI_LARGEICON = 0x000000000;
    private const uint SHGFI_USEFILEATTRIBUTES = 0x000000010;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;
    private const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfoW(string pszPath, uint dwFileAttributes, out SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconExW(string lpszFile, int nIconIndex, IntPtr[]? phiconLarge, IntPtr[]? phiconSmall, uint nIcons);

    // Pure COM IShellLinkW + IPersistFile for zero-dependency .lnk IconLocation & Target resolution
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("0000010b-0000-0000-C000-000000000046")]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }

    private readonly string _storePath;
    private readonly Dictionary<string, ImageSource?> _iconCache = new(StringComparer.OrdinalIgnoreCase);

    public List<LaunchItem> Items { get; private set; } = new();
    public event Action? ItemsChanged;

    public ZenLaunchService(string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        _storePath = Path.Combine(dataDirectory, "zenlaunch.json");
        Load();
    }

    public void AddOrUpdate(LaunchItem item)
    {
        int idx = Items.FindIndex(x => x.Id == item.Id);
        if (idx >= 0) Items[idx] = item;
        else Items.Add(item);

        _iconCache.Clear();
        Save();
        ItemsChanged?.Invoke();
    }

    public LaunchItem? AddFromDroppedPath(string path, string? categoryOverride = null)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string trimmed = path.Trim();

        if (Items.Any(i => i.TargetPath.Equals(trimmed, StringComparison.OrdinalIgnoreCase)))
            return null;

        bool isDir = Directory.Exists(trimmed);
        bool isUrl = trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                     || trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

        string name;
        string category;
        if (isUrl)
        {
            name = Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ? uri.Host : trimmed;
            category = categoryOverride ?? "Web";
        }
        else if (isDir)
        {
            name = Path.GetFileName(trimmed.TrimEnd('\\'));
            if (string.IsNullOrWhiteSpace(name)) name = trimmed;
            category = categoryOverride ?? "フォルダ";
        }
        else
        {
            name = Path.GetFileNameWithoutExtension(trimmed);
            if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileName(trimmed);
            category = categoryOverride ?? "アプリ";
        }

        var item = new LaunchItem { Name = name, TargetPath = trimmed, Category = category };
        Items.Add(item);
        Save();
        ItemsChanged?.Invoke();
        return item;
    }

    public void MoveItem(LaunchItem item, int delta)
    {
        int idx = Items.IndexOf(item);
        int next = idx + delta;
        if (idx < 0 || next < 0 || next >= Items.Count) return;
        (Items[idx], Items[next]) = (Items[next], Items[idx]);
        Save();
        ItemsChanged?.Invoke();
    }

    public bool MoveItemTo(string sourceId, string targetId)
    {
        if (sourceId == targetId) return false;
        int srcIdx = Items.FindIndex(x => x.Id == sourceId);
        int dstIdx = Items.FindIndex(x => x.Id == targetId);
        if (srcIdx < 0 || dstIdx < 0) return false;

        var moving = Items[srcIdx];
        Items.RemoveAt(srcIdx);
        Items.Insert(dstIdx, moving);
        Save();
        ItemsChanged?.Invoke();
        return true;
    }

    public bool MoveItemToIndex(LaunchItem item, int targetIndex)
    {
        int srcIdx = Items.IndexOf(item);
        if (srcIdx < 0) return false;
        int clamped = Math.Clamp(targetIndex, 0, Items.Count - 1);
        if (srcIdx == clamped) return false;
        Items.RemoveAt(srcIdx);
        Items.Insert(clamped, item);
        Save();
        ItemsChanged?.Invoke();
        return true;
    }

    public void Remove(LaunchItem item)
    {
        if (Items.Remove(item))
        {
            Save();
            ItemsChanged?.Invoke();
        }
    }

    public (bool Success, string Message) Launch(LaunchItem item, bool? forceAdmin = null)
    {
        try
        {
            string target = Environment.ExpandEnvironmentVariables(item.TargetPath.Trim());
            if (string.IsNullOrWhiteSpace(target))
                return (false, "起動先パスが空です");

            bool asAdmin = forceAdmin ?? item.RunAsAdmin;
            var psi = new ProcessStartInfo
            {
                FileName = target,
                Arguments = item.Arguments ?? "",
                UseShellExecute = true
            };

            if (!string.IsNullOrWhiteSpace(item.WorkingDirectory) && Directory.Exists(item.WorkingDirectory))
            {
                psi.WorkingDirectory = item.WorkingDirectory;
            }
            else if (File.Exists(target))
            {
                string? dir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(dir)) psi.WorkingDirectory = dir;
            }

            if (asAdmin) psi.Verb = "runas";
            Process.Start(psi);

            item.LaunchCount++;
            item.LastLaunchedAt = DateTime.Now;
            Save();
            ItemsChanged?.Invoke();
            return (true, $"「{item.Name}」を起動しました");
        }
        catch (Exception ex)
        {
            return (false, $"起動失敗 ({item.Name}): {ex.Message}");
        }
    }

    public ImageSource? GetIcon(LaunchItem item)
    {
        string cacheKey = $"{item.IconPath}|{item.TargetPath}";
        if (_iconCache.TryGetValue(cacheKey, out var cached))
            return cached;

        ImageSource? icon = null;

        // Tier 1: Explicit custom IconPath (.ico / .png / .jpg / .exe / .dll)
        if (!string.IsNullOrWhiteSpace(item.IconPath))
        {
            icon = LoadIconFromAnySource(item.IconPath, 0);
        }

        // Tier 2: Resolve TargetPath (.ico, .lnk, .url, .exe, folder, PATH command)
        if (icon == null && !string.IsNullOrWhiteSpace(item.TargetPath))
        {
            icon = ResolveTargetIcon(item.TargetPath);
        }

        _iconCache[cacheKey] = icon;
        return icon;
    }

    public ImageSource? GetIcon(string targetPath)
        => GetIcon(new LaunchItem { TargetPath = targetPath });

    private static ImageSource? ResolveTargetIcon(string rawTarget)
    {
        string path = Environment.ExpandEnvironmentVariables(rawTarget.Trim().Trim('"'));
        if (string.IsNullOrEmpty(path)) return null;

        string ext = Path.GetExtension(path).ToLowerInvariant();

        // Direct image / .ico file
        if (ext is ".ico" or ".png" or ".jpg" or ".jpeg" or ".bmp" or ".webp")
            return LoadImageOrIcoFile(path);

        // Windows .url shortcut (Steam games, web shortcuts with IconFile=)
        if (ext == ".url" && File.Exists(path))
        {
            var (iconFile, iconIdx) = ParseUrlShortcutIcon(path);
            if (!string.IsNullOrWhiteSpace(iconFile))
            {
                var urlIcon = LoadIconFromAnySource(iconFile, iconIdx);
                if (urlIcon != null) return urlIcon;
            }
        }

        // Windows .lnk shortcut -> inspect IconLocation & Target via IShellLinkW
        if (ext == ".lnk" && File.Exists(path))
        {
            var (iconFile, iconIdx, resolvedTarget) = ParseLnkShortcut(path);
            if (!string.IsNullOrWhiteSpace(iconFile))
            {
                var lnkIcon = LoadIconFromAnySource(iconFile, iconIdx);
                if (lnkIcon != null) return lnkIcon;
            }
            if (!string.IsNullOrWhiteSpace(resolvedTarget))
            {
                var tgtIcon = LoadIconFromAnySource(resolvedTarget, 0);
                if (tgtIcon != null) return tgtIcon;
            }
        }

        return LoadIconFromAnySource(path, 0);
    }

    private static ImageSource? LoadIconFromAnySource(string rawPath, int iconIndex)
    {
        string path = Environment.ExpandEnvironmentVariables(rawPath.Trim().Trim('"'));
        if (string.IsNullOrEmpty(path)) return null;

        // Support "C:\foo\bar.dll,3" syntax
        int comma = path.LastIndexOf(',');
        if (comma > 2 && int.TryParse(path[(comma + 1)..].Trim(), out int parsedIdx))
        {
            path = path[..comma].Trim().Trim('"');
            iconIndex = parsedIdx;
        }

        // Resolve bare command names like notepad.exe / calc.exe / wt.exe
        if (!File.Exists(path) && !Directory.Exists(path) && !path.Contains('\\') && !path.Contains('/'))
        {
            string? resolved = FindExecutableInPath(path);
            if (!string.IsNullOrEmpty(resolved))
                path = resolved;
        }

        string ext = Path.GetExtension(path).ToLowerInvariant();

        // 1. Direct .ico / .png / .jpg / .bmp via WPF native decoder (handles modern PNG-compressed .ico frames cleanly!)
        if (File.Exists(path) && ext is ".ico" or ".png" or ".jpg" or ".jpeg" or ".bmp" or ".webp")
        {
            var img = LoadImageOrIcoFile(path);
            if (img != null) return img;
        }

        // 2. Native ExtractIconExW for .exe / .dll / .ico (clean large icon without shortcut arrow)
        if (File.Exists(path) && ext is ".exe" or ".dll" or ".ico" or ".icl" or ".cpl")
        {
            var extracted = ExtractIconNative(path, iconIndex);
            if (extracted != null) return extracted;
        }

        // 3. Fallback to SHGetFileInfoW (handles folders, associated document icons, URLs, etc.)
        return ExtractViaShGetFileInfo(path);
    }

    private static ImageSource? LoadImageOrIcoFile(string filePath)
    {
        if (!File.Exists(filePath)) return null;
        try
        {
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

            if (ext == ".ico")
            {
                var decoder = new IconBitmapDecoder(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var best = decoder.Frames
                    .OrderByDescending(f => f.PixelWidth)
                    .FirstOrDefault(f => f.PixelWidth <= 64)
                    ?? decoder.Frames.OrderByDescending(f => f.PixelWidth).FirstOrDefault();

                if (best != null)
                {
                    // Copy to WriteableBitmap/Frozen frame decoupled from stream
                    var frozen = BitmapFrame.Create(best);
                    frozen.Freeze();
                    return frozen;
                }
            }
            else
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 64;
                bmp.StreamSource = fs;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
        }
        catch { }
        return null;
    }

    private static ImageSource? ExtractIconNative(string filePath, int iconIndex)
    {
        try
        {
            var large = new IntPtr[1];
            uint count = ExtractIconExW(filePath, iconIndex, large, null, 1);
            if (count > 0 && large[0] != IntPtr.Zero)
            {
                try
                {
                    var bmp = Imaging.CreateBitmapSourceFromHIcon(large[0], Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    bmp.Freeze();
                    return bmp;
                }
                finally
                {
                    Win32Native.DestroyIcon(large[0]);
                }
            }
        }
        catch { }
        return null;
    }

    private static ImageSource? ExtractViaShGetFileInfo(string path)
    {
        try
        {
            bool isUrl = path.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                         || path.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

            uint flags = SHGFI_ICON | SHGFI_LARGEICON;
            uint attrs = FILE_ATTRIBUTE_NORMAL;
            string queryPath = path;

            if (isUrl)
            {
                queryPath = "dummy.url";
                flags |= SHGFI_USEFILEATTRIBUTES;
            }
            else if (Directory.Exists(path))
            {
                attrs = FILE_ATTRIBUTE_DIRECTORY;
            }
            else if (!File.Exists(path))
            {
                flags |= SHGFI_USEFILEATTRIBUTES;
            }

            if (SHGetFileInfoW(queryPath, attrs, out var shfi, (uint)Marshal.SizeOf<SHFILEINFO>(), flags) != IntPtr.Zero && shfi.hIcon != IntPtr.Zero)
            {
                try
                {
                    var bmp = Imaging.CreateBitmapSourceFromHIcon(shfi.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    bmp.Freeze();
                    return bmp;
                }
                finally
                {
                    Win32Native.DestroyIcon(shfi.hIcon);
                }
            }
        }
        catch { }
        return null;
    }

    private static (string IconPath, int IconIndex, string ResolvedTarget) ParseLnkShortcut(string lnkPath)
    {
        try
        {
            var link = (IShellLinkW)new ShellLink();
            try
            {
                ((IPersistFile)link).Load(lnkPath, 0);
                var iconSb = new StringBuilder(520);
                link.GetIconLocation(iconSb, iconSb.Capacity, out int iconIdx);
                var targetSb = new StringBuilder(520);
                link.GetPath(targetSb, targetSb.Capacity, IntPtr.Zero, 0);
                return (iconSb.ToString().Trim(), iconIdx, targetSb.ToString().Trim());
            }
            finally
            {
                Marshal.ReleaseComObject(link);
            }
        }
        catch
        {
            return ("", 0, "");
        }
    }

    private static (string IconFile, int IconIndex) ParseUrlShortcutIcon(string urlFilePath)
    {
        string iconFile = "";
        int iconIndex = 0;
        try
        {
            foreach (string raw in File.ReadLines(urlFilePath))
            {
                string line = raw.Trim();
                if (line.StartsWith("IconFile=", StringComparison.OrdinalIgnoreCase))
                    iconFile = line["IconFile=".Length..].Trim();
                else if (line.StartsWith("IconIndex=", StringComparison.OrdinalIgnoreCase))
                    int.TryParse(line["IconIndex=".Length..].Trim(), out iconIndex);
            }
        }
        catch { }
        return (iconFile, iconIndex);
    }

    private static string? FindExecutableInPath(string fileName)
    {
        string exeName = Path.HasExtension(fileName) ? fileName : fileName + ".exe";
        string sys32 = Path.Combine(Environment.SystemDirectory, exeName);
        if (File.Exists(sys32)) return sys32;

        string winDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), exeName);
        if (File.Exists(winDir)) return winDir;

        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(pathEnv))
        {
            foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    string candidate = Path.Combine(dir.Trim(), exeName);
                    if (File.Exists(candidate)) return candidate;
                }
                catch { }
            }
        }
        return null;
    }

    public void Reload()
    {
        _iconCache.Clear();
        Load();
        ItemsChanged?.Invoke();
    }

    private void Load()
    {
        try
        {
            if (File.Exists(_storePath))
                Items = JsonSerializer.Deserialize<List<LaunchItem>>(File.ReadAllText(_storePath)) ?? new();
        }
        catch { Items = new(); }

        if (Items.Count == 0)
        {
            Items = CreateDefaultItems();
            Save();
        }
    }

    private void Save()
    {
        try
        {
            File.WriteAllText(_storePath, JsonSerializer.Serialize(Items, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    private static List<LaunchItem> CreateDefaultItems() => new()
    {
        new LaunchItem { Name = "メモ帳", TargetPath = "notepad.exe", Category = "標準ツール" },
        new LaunchItem { Name = "電卓", TargetPath = "calc.exe", Category = "標準ツール" },
        new LaunchItem { Name = "エクスプローラー", TargetPath = "explorer.exe", Category = "標準ツール" },
        new LaunchItem { Name = "PowerShell", TargetPath = "powershell.exe", Category = "開発" }
    };
}
