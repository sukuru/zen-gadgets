using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Interop;
using ZenGadgets.Native;
using Clipboard = System.Windows.Clipboard;

namespace ZenGadgets.Gadgets.Clip;

public sealed class ClipEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public bool Pinned { get; set; }
    public DateTime CapturedAt { get; set; } = DateTime.Now;

    [JsonIgnore]
    public string Preview
    {
        get
        {
            string flat = Text.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Trim();
            return flat.Length > 140 ? flat[..140] + "…" : flat;
        }
    }

    [JsonIgnore] public string TimeText => CapturedAt.ToString("MM/dd HH:mm");
    [JsonIgnore] public string MetaText => $"{Text.Length:N0} 文字 · {TimeText}";
    [JsonIgnore] public string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? (Pinned ? "ピン留めテキスト" : "コピー履歴") : Title;
    [JsonIgnore] public string PinButtonText => Pinned ? "解除" : "ピン留め";
}

public sealed class ZenClipService : IDisposable
{
    private const int MaxTextLength = 65536;
    private readonly string _storePath;
    private readonly int _maxHistory;
    private HwndSource? _hwndSource;
    private bool _enabled;
    private bool _suppressCapture;

    public List<ClipEntry> Items { get; private set; } = new();
    public bool Enabled => _enabled;

    public event Action? ItemsChanged;

    public ZenClipService(string dataDirectory, bool enabled, int maxHistory = 60)
    {
        Directory.CreateDirectory(dataDirectory);
        _storePath = Path.Combine(dataDirectory, "zenclip.json");
        _maxHistory = Math.Clamp(maxHistory, 15, 200);
        _enabled = enabled;

        Load();
        InitMessageWindow();
    }

    private void InitMessageWindow()
    {
        try
        {
            var parameters = new HwndSourceParameters("ZenClipListener")
            {
                Width = 0,
                Height = 0,
                ParentWindow = new IntPtr(-3) // HWND_MESSAGE (zero visible window, zero taskbar)
            };
            _hwndSource = new HwndSource(parameters);
            _hwndSource.AddHook(WndProc);
            Win32Native.AddClipboardFormatListener(_hwndSource.Handle);
        }
        catch { }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32Native.WM_CLIPBOARDUPDATE)
        {
            if (_enabled && !_suppressCapture)
                CaptureCurrentClipboard();
        }
        return IntPtr.Zero;
    }

    private void CaptureCurrentClipboard()
    {
        try
        {
            if (!Clipboard.ContainsText()) return;
            string text = Clipboard.GetText();
            if (string.IsNullOrWhiteSpace(text) || text.Length > MaxTextLength) return;

            var existing = Items.FirstOrDefault(x => x.Text == text);
            if (existing != null)
            {
                existing.CapturedAt = DateTime.Now;
                if (!existing.Pinned)
                {
                    Items.Remove(existing);
                    Items.Insert(0, existing);
                }
            }
            else
            {
                Items.Insert(0, new ClipEntry
                {
                    Text = text,
                    Pinned = false,
                    CapturedAt = DateTime.Now
                });
            }

            TrimHistory();
            Save();
            ItemsChanged?.Invoke();
        }
        catch
        {
            // Clipboard temporarily locked by another app; safely ignore
        }
    }

    public void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        ItemsChanged?.Invoke();
    }

    public bool CopyToClipboard(string text)
    {
        _suppressCapture = true;
        try
        {
            for (int attempt = 0; attempt < 4; attempt++)
            {
                try
                {
                    Clipboard.SetDataObject(text, copy: true);
                    return true;
                }
                catch { Thread.Sleep(30); }
            }
            return false;
        }
        finally
        {
            _suppressCapture = false;
        }
    }

    public void AddSnippet(string title, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        Items.Insert(0, new ClipEntry
        {
            Title = title.Trim(),
            Text = text,
            Pinned = true,
            CapturedAt = DateTime.Now
        });
        Save();
        ItemsChanged?.Invoke();
    }

    public void TogglePin(ClipEntry entry)
    {
        entry.Pinned = !entry.Pinned;
        TrimHistory();
        Save();
        ItemsChanged?.Invoke();
    }

    public void DeleteItem(ClipEntry entry)
    {
        Items.Remove(entry);
        Save();
        ItemsChanged?.Invoke();
    }

    public void ClearUnpinnedHistory()
    {
        Items.RemoveAll(x => !x.Pinned);
        Save();
        ItemsChanged?.Invoke();
    }

    private void TrimHistory()
    {
        int unpinnedCount = 0;
        for (int i = 0; i < Items.Count; i++)
        {
            if (Items[i].Pinned) continue;
            unpinnedCount++;
            if (unpinnedCount > _maxHistory)
            {
                Items.RemoveAt(i);
                i--;
            }
        }
    }

    public bool CopySecretWithoutHistory(string text)
    {
        try
        {
            _suppressCapture = true;
            Clipboard.SetText(text);
            return true;
        }
        catch { return false; }
        finally
        {
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
                System.Windows.Threading.DispatcherPriority.Background,
                new Action(() => _suppressCapture = false));
        }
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
                Items = JsonSerializer.Deserialize<List<ClipEntry>>(File.ReadAllText(_storePath)) ?? new();
        }
        catch { Items = new(); }
    }

    private void Save()
    {
        try
        {
            File.WriteAllText(_storePath, JsonSerializer.Serialize(Items, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    public void Dispose()
    {
        if (_hwndSource != null)
        {
            try
            {
                Win32Native.RemoveClipboardFormatListener(_hwndSource.Handle);
                _hwndSource.RemoveHook(WndProc);
                _hwndSource.Dispose();
            }
            catch { }
            _hwndSource = null;
        }
    }
}
