using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ZenGadgets.Gadgets.Profiles;

public sealed class AppVolumeRule
{
    public string AppQuery { get; set; } = "";
    public int VolumePercent { get; set; } = 100;
}

public sealed class ZenProfileItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "新しいプロファイル";
    public string Description { get; set; } = "";

    // Audio
    public string AudioDeviceQuery { get; set; } = ""; // empty = no change
    public string MasterMuteAction { get; set; } = "none"; // none | mute | unmute
    public List<AppVolumeRule> AppVolumes { get; set; } = new();

    // Awake
    public string AwakeAction { get; set; } = "none"; // none | on | off | 30 | 60 | 120

    // Screen & Dim
    public string ScreenAction { get; set; } = "none"; // none | blackout | wake
    public int? DimBrightnessPercent { get; set; } // null = no change, 0..100

    // Timer
    public string TimerAction { get; set; } = "none"; // none | pomodoro | stop | 3 | 5 | 15 | 25

    // Launch app (name or id)
    public string LaunchItemQuery { get; set; } = "";
}

public sealed class ZenProfilesService
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private readonly object _lock = new();
    private List<ZenProfileItem> _items = new();

    public static string StorePath
    {
        get
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZenGadgets");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "zenprofiles.json");
        }
    }

    public event Action? ItemsChanged;

    public ZenProfilesService()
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
                    var loaded = JsonSerializer.Deserialize<List<ZenProfileItem>>(File.ReadAllText(StorePath));
                    if (loaded != null && loaded.Count > 0)
                    {
                        _items = loaded;
                        return;
                    }
                }
            }
            catch { }

            _items = new List<ZenProfileItem>
            {
                new ZenProfileItem
                {
                    Id = "game",
                    Name = "ゲームモード",
                    Description = "ヘッドセットへ切替 + ミュート解除 + スリープ防止 ON + Discord/ブラウザ音量調整",
                    AudioDeviceQuery = "ヘッド",
                    MasterMuteAction = "unmute",
                    AwakeAction = "on",
                    AppVolumes = new List<AppVolumeRule>
                    {
                        new() { AppQuery = "Discord", VolumePercent = 100 },
                        new() { AppQuery = "chrome", VolumePercent = 35 }
                    }
                },
                new ZenProfileItem
                {
                    Id = "focus",
                    Name = "集中ポモドーロ",
                    Description = "25分ポモドーロ開始 + 画面輝度70% + ミュート解除",
                    MasterMuteAction = "unmute",
                    TimerAction = "pomodoro",
                    DimBrightnessPercent = 70
                },
                new ZenProfileItem
                {
                    Id = "away",
                    Name = "ちょっと離席",
                    Description = "全画面 DP 安全オフ + マスターミュート",
                    MasterMuteAction = "mute",
                    ScreenAction = "blackout"
                },
                new ZenProfileItem
                {
                    Id = "normal",
                    Name = "通常復帰",
                    Description = "全画面復帰 + ミュート解除 + スリープ防止 OFF + 輝度100%",
                    MasterMuteAction = "unmute",
                    ScreenAction = "wake",
                    AwakeAction = "off",
                    DimBrightnessPercent = 100
                }
            };
            SaveUnlocked();
        }
    }

    public List<ZenProfileItem> GetAll()
    {
        lock (_lock) return _items.ToList();
    }

    public ZenProfileItem? Find(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return null;
        lock (_lock)
        {
            return _items.FirstOrDefault(p => p.Id.Equals(query, StringComparison.OrdinalIgnoreCase))
                ?? _items.FirstOrDefault(p => p.Name.Equals(query, StringComparison.OrdinalIgnoreCase))
                ?? _items.FirstOrDefault(p => p.Name.Contains(query, StringComparison.OrdinalIgnoreCase));
        }
    }

    public void AddOrUpdate(ZenProfileItem item)
    {
        lock (_lock)
        {
            int idx = _items.FindIndex(p => p.Id.Equals(item.Id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) _items[idx] = item;
            else _items.Add(item);
            SaveUnlocked();
        }
        ItemsChanged?.Invoke();
    }

    public bool Delete(string id)
    {
        bool ok;
        lock (_lock)
        {
            ok = _items.RemoveAll(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) > 0;
            if (ok) SaveUnlocked();
        }
        if (ok) ItemsChanged?.Invoke();
        return ok;
    }

    private void SaveUnlocked()
    {
        try { File.WriteAllText(StorePath, JsonSerializer.Serialize(_items, JsonOpts)); } catch { }
    }
}
