using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ZenGadgets.Gadgets.Note;

public sealed class NoteItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Title { get; set; } = "無題のメモ";
    public string Content { get; set; } = "";
    public bool Pinned { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}

public sealed class ZenNoteService
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private readonly object _lock = new();
    private List<NoteItem> _notes = new();

    public static string StorePath
    {
        get
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ZenGadgets");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "zennote.json");
        }
    }

    public event Action? ItemsChanged;

    public ZenNoteService()
    {
        Reload();
    }

    public void Reload()
    {
        lock (_lock)
        {
            try
            {
                if (File.Exists(StorePath))
                {
                    var loaded = JsonSerializer.Deserialize<List<NoteItem>>(File.ReadAllText(StorePath));
                    if (loaded != null)
                    {
                        _notes = loaded;
                        return;
                    }
                }
            }
            catch { }

            if (_notes.Count == 0)
            {
                _notes = new List<NoteItem>
                {
                    new NoteItem
                    {
                        Id = "welcome",
                        Title = "クイックメモ",
                        Content = "Zen Note へようこそ！\n\n・入力内容は 0.5 秒後に自動保存されます。\n・複数メモの作成、ピン留め、検索、.txt / .md 書き出しに対応しています。\n・CLI からも ZenGadgets.exe note list / add で操作できます。",
                        Pinned = true,
                        CreatedAt = DateTime.Now,
                        UpdatedAt = DateTime.Now
                    }
                };
                SaveUnlocked();
            }
        }
    }

    public List<NoteItem> GetAll(string? query = null)
    {
        lock (_lock)
        {
            IEnumerable<NoteItem> seq = _notes;
            if (!string.IsNullOrWhiteSpace(query))
            {
                string q = query.Trim();
                seq = seq.Where(n =>
                    n.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    n.Content.Contains(q, StringComparison.OrdinalIgnoreCase));
            }
            return seq
                .OrderByDescending(n => n.Pinned)
                .ThenByDescending(n => n.UpdatedAt)
                .Select(Clone)
                .ToList();
        }
    }

    public NoteItem? Get(string idOrTitle)
    {
        if (string.IsNullOrWhiteSpace(idOrTitle)) return null;
        lock (_lock)
        {
            var found = _notes.FirstOrDefault(n => string.Equals(n.Id, idOrTitle, StringComparison.OrdinalIgnoreCase))
                ?? _notes.FirstOrDefault(n => string.Equals(n.Title, idOrTitle, StringComparison.OrdinalIgnoreCase))
                ?? _notes.FirstOrDefault(n => n.Title.Contains(idOrTitle, StringComparison.OrdinalIgnoreCase));
            return found == null ? null : Clone(found);
        }
    }

    public NoteItem Create(string title, string content = "", bool pinned = false)
    {
        NoteItem created;
        lock (_lock)
        {
            created = new NoteItem
            {
                Id = Guid.NewGuid().ToString("N")[..8],
                Title = string.IsNullOrWhiteSpace(title) ? $"メモ {_notes.Count + 1}" : title.Trim(),
                Content = content ?? "",
                Pinned = pinned,
                CreatedAt = DateTime.Now,
                UpdatedAt = DateTime.Now
            };
            _notes.Insert(0, created);
            SaveUnlocked();
            created = Clone(created);
        }
        ItemsChanged?.Invoke();
        return created;
    }

    public NoteItem? Update(string id, string? title = null, string? content = null, bool? pinned = null)
    {
        NoteItem? updated = null;
        lock (_lock)
        {
            var item = _notes.FirstOrDefault(n => string.Equals(n.Id, id, StringComparison.OrdinalIgnoreCase));
            if (item == null) return null;

            bool changed = false;
            if (title != null && item.Title != title) { item.Title = title; changed = true; }
            if (content != null && item.Content != content) { item.Content = content; changed = true; }
            if (pinned.HasValue && item.Pinned != pinned.Value) { item.Pinned = pinned.Value; changed = true; }

            if (changed)
            {
                item.UpdatedAt = DateTime.Now;
                SaveUnlocked();
            }
            updated = Clone(item);
        }
        ItemsChanged?.Invoke();
        return updated;
    }

    public bool Delete(string idOrTitle)
    {
        bool removed;
        lock (_lock)
        {
            var item = _notes.FirstOrDefault(n => string.Equals(n.Id, idOrTitle, StringComparison.OrdinalIgnoreCase))
                ?? _notes.FirstOrDefault(n => string.Equals(n.Title, idOrTitle, StringComparison.OrdinalIgnoreCase));
            if (item == null) return false;
            removed = _notes.Remove(item);
            if (removed) SaveUnlocked();
        }
        if (removed) ItemsChanged?.Invoke();
        return removed;
    }

    private void SaveUnlocked()
    {
        try
        {
            File.WriteAllText(StorePath, JsonSerializer.Serialize(_notes, JsonOpts));
        }
        catch { }
    }

    private static NoteItem Clone(NoteItem n) => new()
    {
        Id = n.Id,
        Title = n.Title,
        Content = n.Content,
        Pinned = n.Pinned,
        CreatedAt = n.CreatedAt,
        UpdatedAt = n.UpdatedAt
    };
}
