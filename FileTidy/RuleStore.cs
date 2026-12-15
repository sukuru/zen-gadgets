using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ZenGadgets.FileTidy;

public sealed class RuleStore
{
    private readonly string _rulesPath;
    private readonly string _historyPath;

    public List<OrganizeRule> Rules { get; private set; } = new();
    public List<UndoBatch> History { get; private set; } = new();

    public RuleStore(string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        _rulesPath = Path.Combine(dataDirectory, "filetidy_rules.json");
        _historyPath = Path.Combine(dataDirectory, "filetidy_history.json");
        LoadAll();
    }

    public void LoadAll()
    {
        try
        {
            if (File.Exists(_rulesPath))
                Rules = JsonSerializer.Deserialize<List<OrganizeRule>>(File.ReadAllText(_rulesPath)) ?? new();
        }
        catch { Rules = new(); }

        if (Rules.Count == 0)
        {
            Rules = CreateDefaultSampleRules();
            SaveRules();
        }

        try
        {
            if (File.Exists(_historyPath))
                History = JsonSerializer.Deserialize<List<UndoBatch>>(File.ReadAllText(_historyPath)) ?? new();
        }
        catch { History = new(); }
    }

    public void SaveRules()
    {
        try
        {
            for (int i = 0; i < Rules.Count; i++) Rules[i].Priority = i;
            File.WriteAllText(_rulesPath, JsonSerializer.Serialize(Rules, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    public void SaveHistory()
    {
        try
        {
            if (History.Count > 40)
                History = History.Take(40).ToList();
            File.WriteAllText(_historyPath, JsonSerializer.Serialize(History, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    public void ExportRules(string targetPath)
    {
        File.WriteAllText(targetPath, JsonSerializer.Serialize(Rules, new JsonSerializerOptions { WriteIndented = true }));
    }

    public int ImportRules(string sourcePath)
    {
        var imported = JsonSerializer.Deserialize<List<OrganizeRule>>(File.ReadAllText(sourcePath));
        if (imported == null || imported.Count == 0) return 0;
        Rules.AddRange(imported);
        SaveRules();
        return imported.Count;
    }

    public static bool Matches(OrganizeRule rule, FileInfo fi, DateTime now)
    {
        if (!rule.Enabled) return false;

        var checks = new List<bool>();
        string name = fi.Name;
        string ext = fi.Extension.TrimStart('.').ToLowerInvariant();
        double sizeMb = fi.Length / (1024.0 * 1024.0);
        double ageDays = (now - fi.LastWriteTime).TotalDays;

        if (rule.Extensions.Count > 0)
        {
            bool extMatch = rule.Extensions.Any(e => e.Trim().TrimStart('.').Equals(ext, StringComparison.OrdinalIgnoreCase));
            checks.Add(extMatch);
        }

        if (rule.Keywords.Count > 0)
        {
            bool kwMatch = rule.Keywords.Any(k => !string.IsNullOrWhiteSpace(k) && name.Contains(k.Trim(), StringComparison.OrdinalIgnoreCase));
            checks.Add(kwMatch);
        }

        if (!string.IsNullOrWhiteSpace(rule.Regex))
        {
            try
            {
                checks.Add(Regex.IsMatch(name, rule.Regex, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(200)));
            }
            catch { checks.Add(false); }
        }

        if (rule.MinSizeMb.HasValue) checks.Add(sizeMb >= rule.MinSizeMb.Value);
        if (rule.MaxSizeMb.HasValue) checks.Add(sizeMb <= rule.MaxSizeMb.Value);
        if (rule.MinAgeDays.HasValue) checks.Add(ageDays >= rule.MinAgeDays.Value);
        if (rule.MaxAgeDays.HasValue) checks.Add(ageDays <= rule.MaxAgeDays.Value);

        if (checks.Count == 0) return false;
        return rule.MatchAll ? checks.All(c => c) : checks.Any(c => c);
    }

    public static string ExpandTemplate(string template, FileInfo fi, DateField dateField)
    {
        DateTime dt = dateField == DateField.Created ? fi.CreationTime : fi.LastWriteTime;
        string ext = fi.Extension.TrimStart('.').ToLowerInvariant();
        if (string.IsNullOrEmpty(ext)) ext = "noext";
        string cat = FileCategories.GetCategory(ext);

        string result = template
            .Replace("{year}", dt.ToString("yyyy"), StringComparison.OrdinalIgnoreCase)
            .Replace("{month}", dt.ToString("MM"), StringComparison.OrdinalIgnoreCase)
            .Replace("{day}", dt.ToString("dd"), StringComparison.OrdinalIgnoreCase)
            .Replace("{ext}", ext, StringComparison.OrdinalIgnoreCase)
            .Replace("{category}", cat, StringComparison.OrdinalIgnoreCase);

        return result.Replace('/', Path.DirectorySeparatorChar).Trim(Path.DirectorySeparatorChar);
    }

    private static List<OrganizeRule> CreateDefaultSampleRules() => new()
    {
        new OrganizeRule
        {
            Name = "スクリーンショット整理",
            Enabled = true,
            Priority = 0,
            MatchAll = true,
            Keywords = new() { "screenshot", "スクリーンショット", "Capture" },
            Extensions = new() { "png", "jpg", "webp" },
            Action = FileActionType.Move,
            Destination = "スクリーンショット/{year}-{month}"
        },
        new OrganizeRule
        {
            Name = "インストーラー隔離",
            Enabled = false,
            Priority = 1,
            MatchAll = true,
            Extensions = new() { "exe", "msi" },
            MinAgeDays = 30,
            Action = FileActionType.Move,
            Destination = "古いインストーラー"
        }
    };
}
