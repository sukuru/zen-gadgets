using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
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

        _iconCache.Remove(item.TargetPath);
        Save();
        ItemsChanged?.Invoke();
    }

    public LaunchItem? AddFromDroppedPath(string path, string? categoryOverride = null)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string trimmed = path.Trim();

        // Prevent exact duplicate path registration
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

        var item = new LaunchItem
        {
            Name = name,
            TargetPath = trimmed,
            Category = category
        };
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

            if (asAdmin)
                psi.Verb = "runas";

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

    public ImageSource? GetIcon(string targetPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath)) return null;
        if (_iconCache.TryGetValue(targetPath, out var cached))
            return cached;

        ImageSource? result = null;
        try
        {
            string path = Environment.ExpandEnvironmentVariables(targetPath.Trim());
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
            else if (!File.Exists(path) && !Directory.Exists(path))
            {
                if (!path.Contains('\\') && !path.Contains('/'))
                {
                    // Resolve well-known executables in System32 / PATH (e.g., notepad.exe, wt.exe)
                    string sysCandidate = Path.Combine(Environment.SystemDirectory, path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? path : path + ".exe");
                    if (File.Exists(sysCandidate)) queryPath = sysCandidate;
                    else flags |= SHGFI_USEFILEATTRIBUTES;
                }
                else
                {
                    flags |= SHGFI_USEFILEATTRIBUTES;
                }
            }
            else if (Directory.Exists(path))
            {
                attrs = FILE_ATTRIBUTE_DIRECTORY;
            }

            if (SHGetFileInfoW(queryPath, attrs, out var shfi, (uint)Marshal.SizeOf<SHFILEINFO>(), flags) != IntPtr.Zero && shfi.hIcon != IntPtr.Zero)
            {
                try
                {
                    var bmp = Imaging.CreateBitmapSourceFromHIcon(shfi.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    bmp.Freeze();
                    result = bmp;
                }
                finally
                {
                    Win32Native.DestroyIcon(shfi.hIcon);
                }
            }
        }
        catch { }

        _iconCache[targetPath] = result;
        return result;
    }

    public void Reload()
    {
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
