namespace ZenGadgets.Models;

public enum TrayIconMode
{
    TriBar = 0,     // CPU / RAM / GPU 3-bar live meter
    CpuBadge = 1,   // Crisp CPU % badge
    LoadRing = 2    // Overall load ring
}

public enum WidgetLayoutMode
{
    Card = 0,       // Compact floating card
    SlimBar = 1     // Ultra-thin horizontal bar
}

public enum GadgetPresentationMode
{
    UnifiedHub = 0,       // Open gadgets inside the unified Zen Hub window
    StandaloneWindows = 1 // Open each gadget in its own independent window
}

public sealed class ZenSettings
{
    // Suite & Launch options
    public GadgetPresentationMode PresentationMode { get; set; } = GadgetPresentationMode.UnifiedHub;
    public bool AutoStart { get; set; } = false;
    public Dictionary<string, bool> EnabledGadgets { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["pulse"] = true,
        ["tidy"] = true,
        ["eject"] = true,
        ["clean"] = true,
        ["awake"] = true,
        ["clip"] = true,
        ["screen"] = true
    };

    public bool IsGadgetEnabled(string key)
        => !EnabledGadgets.TryGetValue(key, out bool enabled) || enabled;

    public void SetGadgetEnabled(string key, bool enabled)
        => EnabledGadgets[key.ToLowerInvariant()] = enabled;

    // Zen Pulse options
    public int UpdateIntervalMs { get; set; } = 1000;
    public bool ShowMiniWidget { get; set; } = true;
    public bool WidgetTopMost { get; set; } = true;
    public double WidgetOpacity { get; set; } = 0.90;
    public WidgetLayoutMode WidgetLayout { get; set; } = WidgetLayoutMode.Card;
    public double WidgetLeft { get; set; } = double.NaN;
    public double WidgetTop { get; set; } = double.NaN;
    public TrayIconMode TrayIconMode { get; set; } = TrayIconMode.TriBar;
    public bool PopupPinned { get; set; } = false;

    // Zen Tidy options
    public string LastTidyFolder { get; set; } = "";

    // Zen Eject options (hidden drive letters & custom aliases)
    public List<string> EjectHiddenDrives { get; set; } = new();
    public Dictionary<string, string> EjectDriveAliases { get; set; } = new();

    // Zen Awake options
    public bool AwakeKeepDisplayOn { get; set; } = true;

    // Zen Clip options
    public bool ClipMonitorEnabled { get; set; } = true;
    public int ClipMaxHistory { get; set; } = 60;

    // Zen Screen (DP Hot-Plug protection) options
    public bool ScreenKeepDpSignal { get; set; } = true;
    public bool ScreenDimBacklightDdc { get; set; } = true;
    public bool ScreenRequireDoubleClick { get; set; } = true;
    public bool ScreenAutoRestoreLayout { get; set; } = true;
}
