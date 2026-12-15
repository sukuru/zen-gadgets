using System.ComponentModel;
using System.IO;
using System.Text.Json.Serialization;
using ZenGadgets.Services;

namespace ZenGadgets.FileTidy;

public enum FileActionType
{
    Move = 0,
    Copy = 1,
    Trash = 2
}

public enum SortMode
{
    Category = 0,
    Date = 1,
    CategoryAndDate = 2,
    CustomRules = 3
}

public enum DateField
{
    Modified = 0,
    Created = 1
}

public enum DateFormat
{
    YearMonthSlash = 0, // YYYY/MM
    YearMonthDash = 1,  // YYYY-MM
    YearOnly = 2,       // YYYY
    YearMonthDay = 3    // YYYY/MM/DD
}

public enum CollisionPolicy
{
    Rename = 0,
    Skip = 1,
    Overwrite = 2
}

public enum DuplicateKeepPolicy
{
    Newest = 0,
    Oldest = 1,
    ShortestPath = 2
}

public sealed class OrganizeRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Name { get; set; } = "新しいルール";
    public bool Enabled { get; set; } = true;
    public int Priority { get; set; }
    public bool MatchAll { get; set; } = true;
    public List<string> Keywords { get; set; } = new();
    public string Regex { get; set; } = "";
    public List<string> Extensions { get; set; } = new();
    public double? MinSizeMb { get; set; }
    public double? MaxSizeMb { get; set; }
    public int? MinAgeDays { get; set; }
    public int? MaxAgeDays { get; set; }
    public FileActionType Action { get; set; } = FileActionType.Move;
    public string Destination { get; set; } = "";

    [JsonIgnore] public string ActionLabel => Action switch
    {
        FileActionType.Move => "移動",
        FileActionType.Copy => "コピー",
        FileActionType.Trash => "ゴミ箱",
        _ => "移動"
    };

    [JsonIgnore] public string Summary
    {
        get
        {
            var parts = new List<string>();
            if (Extensions.Count > 0) parts.Add($"拡張子:{string.Join(",", Extensions)}");
            if (Keywords.Count > 0) parts.Add($"語:{string.Join(",", Keywords)}");
            if (!string.IsNullOrWhiteSpace(Regex)) parts.Add($"正規表現:{Regex}");
            if (MinSizeMb.HasValue) parts.Add($"≧{MinSizeMb:0.#}MB");
            if (MaxSizeMb.HasValue) parts.Add($"≦{MaxSizeMb:0.#}MB");
            if (MinAgeDays.HasValue) parts.Add($"≧{MinAgeDays}日経過");
            if (MaxAgeDays.HasValue) parts.Add($"≦{MaxAgeDays}日以内");
            string cond = parts.Count > 0 ? string.Join(MatchAll ? " AND " : " OR ", parts) : "すべて";
            return $"{cond} → {ActionLabel}" + (Action == FileActionType.Trash ? "" : $" ({Destination})");
        }
    }
}

public sealed class SortConfig
{
    public string SourceDir { get; init; } = "";
    public string? DestinationRoot { get; init; }
    public SortMode Mode { get; init; } = SortMode.Category;
    public DateField DateField { get; init; } = DateField.Modified;
    public DateFormat DateFormat { get; init; } = DateFormat.YearMonthSlash;
    public bool Recursive { get; init; }
    public bool IncludeHidden { get; init; }
    public CollisionPolicy CollisionPolicy { get; init; } = CollisionPolicy.Rename;
    public bool RemoveEmptyDirs { get; init; }
    public bool FallbackToCategory { get; init; }

    public string EffectiveDestination => string.IsNullOrWhiteSpace(DestinationRoot) ? SourceDir : DestinationRoot;
}

public sealed class PlannedAction : INotifyPropertyChanged
{
    private bool _selected = true;
    public bool Selected
    {
        get => _selected;
        set { if (_selected != value) { _selected = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Selected))); } }
    }

    public string SourcePath { get; init; } = "";
    public string DestinationPath { get; init; } = "";
    public FileActionType Action { get; init; } = FileActionType.Move;
    public long SizeBytes { get; init; }
    public string Reason { get; init; } = "";

    public string FileName => Path.GetFileName(SourcePath);
    public string RelativeDest => string.IsNullOrEmpty(DestinationPath) ? "（ゴミ箱）" : DestinationPath;
    public string SizeText => FormatHelper.FormatBytes(SizeBytes);
    public string ActionText => Action switch
    {
        FileActionType.Move => "移動",
        FileActionType.Copy => "コピー",
        FileActionType.Trash => "ゴミ箱",
        _ => "移動"
    };

    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class DuplicateRow : INotifyPropertyChanged
{
    private bool _selected;
    public bool Selected
    {
        get => _selected;
        set { if (_selected != value) { _selected = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Selected))); } }
    }

    public int GroupIndex { get; init; }
    public string HashShort { get; init; } = "";
    public string FullPath { get; init; } = "";
    public long SizeBytes { get; init; }
    public DateTime Modified { get; init; }

    public string GroupLabel => $"#{GroupIndex}";
    public string FileName => Path.GetFileName(FullPath);
    public string Folder => Path.GetDirectoryName(FullPath) ?? "";
    public string SizeText => FormatHelper.FormatBytes(SizeBytes);
    public string ModifiedText => Modified.ToString("yyyy/MM/dd HH:mm");

    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class CleanupRow : INotifyPropertyChanged
{
    private bool _selected;
    public bool Selected
    {
        get => _selected;
        set { if (_selected != value) { _selected = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Selected))); } }
    }

    public string FullPath { get; init; } = "";
    public long SizeBytes { get; init; }
    public DateTime Modified { get; init; }
    public int AgeDays { get; init; }
    public string Reason { get; init; } = "";

    public string FileName => Path.GetFileName(FullPath);
    public string Folder => Path.GetDirectoryName(FullPath) ?? "";
    public string SizeText => FormatHelper.FormatBytes(SizeBytes);
    public string ModifiedText => Modified.ToString("yyyy/MM/dd");
    public string AgeText => $"{AgeDays}日前";

    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class UndoRecord
{
    public FileActionType Action { get; set; }
    public string SourcePath { get; set; } = "";
    public string DestinationPath { get; set; } = "";
}

public sealed class UndoBatch
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public DateTime ExecutedAt { get; set; } = DateTime.Now;
    public string Description { get; set; } = "";
    public bool Undone { get; set; }
    public List<UndoRecord> Records { get; set; } = new();

    [JsonIgnore] public string TimeText => ExecutedAt.ToString("yyyy/MM/dd HH:mm:ss");
    [JsonIgnore] public string StatusText => Undone ? "復元済" : $"{Records.Count} 件";
}

public sealed class ExecutionResult
{
    public int Succeeded { get; set; }
    public int Skipped { get; set; }
    public int Failed { get; set; }
    public long ProcessedBytes { get; set; }
    public List<string> Errors { get; } = new();
}
