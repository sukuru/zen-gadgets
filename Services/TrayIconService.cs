using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using ZenGadgets.Gadgets.Audio;
using ZenGadgets.Gadgets.Launch;
using ZenGadgets.Gadgets.Profiles;
using ZenGadgets.Models;
using ZenGadgets.Native;

namespace ZenGadgets.Services;

public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private Icon? _currentIcon;
    private (TrayIconMode Mode, int A, int B, int C) _lastIconKey = ((TrayIconMode)(-1), -1, -1, -1);

    private ToolStripMenuItem _miPulse = null!;
    private ToolStripMenuItem _miLaunchMenu = null!;
    private ToolStripMenuItem _miTidy = null!;
    private ToolStripMenuItem _miEject = null!;
    private ToolStripMenuItem _miClean = null!;
    private ToolStripMenuItem _miClip = null!;
    private ToolStripMenuItem _miScreenMenu = null!;
    private ToolStripMenuItem _miAwakeMenu = null!;
    private ToolStripMenuItem _miPin = null!;
    private ToolStripMenuItem _miAudioMenu = null!;
    private ToolStripMenuItem _miNote = null!;
    private ToolStripMenuItem _miSnap = null!;
    private ToolStripMenuItem _miRename = null!;
    private ToolStripMenuItem _miColor = null!;
    private ToolStripMenuItem _miOcr = null!;
    private ToolStripMenuItem _miTimerMenu = null!;
    private ToolStripMenuItem _miNet = null!;
    private ToolStripMenuItem _miQr = null!;
    private ToolStripMenuItem _miProfilesMenu = null!;
    private ToolStripMenuItem _miDim = null!;
    private ToolStripMenuItem _miGrid = null!;
    private ToolStripMenuItem _miDev = null!;
    private ToolStripMenuItem _miPass = null!;
    private ToolStripMenuItem _miRuler = null!;
    private ToolStripMenuItem _miGuard = null!;
    private ToolStripSeparator _sepAfterHub = null!;
    private ToolStripSeparator _sepWidget = null!;
    private Dictionary<string, ToolStripMenuItem> _gadgetMenuMap = new();
    private ToolStripMenuItem _miWidgetToggle = null!;
    private ToolStripMenuItem _miWidgetLayout = null!;
    private ToolStripMenuItem _miWidgetCard = null!;
    private ToolStripMenuItem _miWidgetBar = null!;
    private ToolStripMenuItem _miWidgetTopMost = null!;
    private ToolStripMenuItem _miWidgetOpacity = null!;
    private ToolStripMenuItem _miIconMode = null!;
    private ToolStripMenuItem _miInterval = null!;
    private ToolStripMenuItem _miModeHub = null!;
    private ToolStripMenuItem _miModeStandalone = null!;
    private ToolStripMenuItem _miAutoStart = null!;
    private bool _pulseEnabled = true;
    private readonly Dictionary<double, ToolStripMenuItem> _opacityItems = new();
    private readonly Dictionary<int, ToolStripMenuItem> _intervalItems = new();
    private readonly Dictionary<TrayIconMode, ToolStripMenuItem> _iconModeItems = new();

    public event Action? OpenHubRequested;
    public event Action? OpenPaletteRequested;
    public event Action? TogglePulseFlyoutRequested;
    public event Action<string>? OpenGadgetRequested;
    public event Action<LaunchItem>? LaunchFavoriteRequested;
    public event Action? LaunchMenuOpening;
    public event Action<string>? ProfileRunRequested;
    public event Action? ProfilesMenuOpening;
    public event Action<string>? AudioDeviceSwitchRequested;
    public event Action? AudioMenuOpening;
    public event Action<int>? TimerPresetRequested; // -1=Reset, 0=Pomodoro25, >0=Minutes
    public event Action? BlackoutAllRequested;
    public event Action? SaveLayoutRequested;
    public event Action? RestoreLayoutRequested;
    public event Action<int>? AwakePresetRequested; // -1=OFF, 0=Indefinite, >0=Minutes
    public event Action<bool>? ToggleWidgetRequested;
    public event Action<WidgetLayoutMode>? WidgetLayoutChanged;
    public event Action<bool>? WidgetTopMostChanged;
    public event Action<double>? WidgetOpacityChanged;
    public event Action<TrayIconMode>? TrayIconModeChanged;
    public event Action<int>? UpdateIntervalChanged;
    public event Action<GadgetPresentationMode>? PresentationModeChanged;
    public event Action<bool>? AutoStartChanged;
    public event Action? ExitRequested;

    public TrayIconService(ZenSettings settings)
    {
        _menu = BuildMenu(settings);
        _notifyIcon = new NotifyIcon
        {
            Text = "Zen Gadgets — 起動中...",
            ContextMenuStrip = _menu,
            Visible = true
        };

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                TogglePulseFlyoutRequested?.Invoke();
        };

        _notifyIcon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                OpenHubRequested?.Invoke();
        };

        if (settings.IsGadgetEnabled("pulse"))
            RenderIconIfChanged(new SystemSnapshot(), settings.TrayIconMode);
        else
            RenderStaticZenIcon();
        SyncMenuState(settings);
    }

    private ContextMenuStrip BuildMenu(ZenSettings s)
    {
        var menu = new ContextMenuStrip
        {
            Renderer = new DarkMenuRenderer(),
            ShowImageMargin = true,
            BackColor = Color.FromArgb(16, 22, 34),
            ForeColor = Color.FromArgb(236, 242, 248),
            Font = new Font("Yu Gothic UI", 9.2f)
        };

        var miHub = new ToolStripMenuItem("Zen Gadgets ハブを開く") { Font = new Font("Yu Gothic UI", 9.2f, FontStyle.Bold) };
        miHub.Click += (_, _) => OpenHubRequested?.Invoke();
        menu.Items.Add(miHub);

        var miPalette = new ToolStripMenuItem("Zen Palette（コマンド検索）");
        miPalette.Click += (_, _) => OpenPaletteRequested?.Invoke();
        menu.Items.Add(miPalette);

        _sepAfterHub = new ToolStripSeparator();
        menu.Items.Add(_sepAfterHub);

        _miPulse = AddGadgetMenuItem(menu, "Zen Pulse（PCモニター）", () => TogglePulseFlyoutRequested?.Invoke());

        _miLaunchMenu = new ToolStripMenuItem("Zen Launch（お気に入りランチャー）");
        _miLaunchMenu.DropDownOpening += (_, _) => LaunchMenuOpening?.Invoke();
        var miLaunchOpen = new ToolStripMenuItem("Zen Launch 画面を開く");
        miLaunchOpen.Click += (_, _) => OpenGadgetRequested?.Invoke("launch");
        _miLaunchMenu.DropDownItems.Add(miLaunchOpen);
        menu.Items.Add(_miLaunchMenu);

        _miTidy = AddGadgetMenuItem(menu, "Zen Tidy（ファイル整理）", () => OpenGadgetRequested?.Invoke("tidy"));
        _miEject = AddGadgetMenuItem(menu, "Zen Eject（USB安全取り外し）", () => OpenGadgetRequested?.Invoke("eject"));
        _miClean = AddGadgetMenuItem(menu, "Zen Clean（安全ワンクリック掃除）", () => OpenGadgetRequested?.Invoke("clean"));
        _miClip = AddGadgetMenuItem(menu, "Zen Clip（クリップボード履歴）", () => OpenGadgetRequested?.Invoke("clip"));

        _miScreenMenu = new ToolStripMenuItem("Zen Screen（DP対策・画面オフ）");
        var miBlackout = new ToolStripMenuItem("全画面を DP 安全オフ（ブラックアウト）") { Font = new Font("Yu Gothic UI", 9.2f, FontStyle.Bold) };
        miBlackout.Click += (_, _) => BlackoutAllRequested?.Invoke();
        _miScreenMenu.DropDownItems.Add(miBlackout);
        _miScreenMenu.DropDownItems.Add(new ToolStripSeparator());
        var miSaveLay = new ToolStripMenuItem("現在のウィンドウ配置を記憶");
        miSaveLay.Click += (_, _) => SaveLayoutRequested?.Invoke();
        _miScreenMenu.DropDownItems.Add(miSaveLay);
        var miRestLay = new ToolStripMenuItem("記憶したウィンドウ配置へ復元");
        miRestLay.Click += (_, _) => RestoreLayoutRequested?.Invoke();
        _miScreenMenu.DropDownItems.Add(miRestLay);
        _miScreenMenu.DropDownItems.Add(new ToolStripSeparator());
        var miScreenOpen = new ToolStripMenuItem("Zen Screen 画面を開く（個別モニター指定）");
        miScreenOpen.Click += (_, _) => OpenGadgetRequested?.Invoke("screen");
        _miScreenMenu.DropDownItems.Add(miScreenOpen);
        menu.Items.Add(_miScreenMenu);

        _miAwakeMenu = new ToolStripMenuItem("Zen Awake（スリープ防止: OFF）");
        AddAwakeSub(_miAwakeMenu, "無期限で ON", 0);
        AddAwakeSub(_miAwakeMenu, "30 分間 ON", 30);
        AddAwakeSub(_miAwakeMenu, "1 時間 ON", 60);
        AddAwakeSub(_miAwakeMenu, "2 時間 ON", 120);
        _miAwakeMenu.DropDownItems.Add(new ToolStripSeparator());
        AddAwakeSub(_miAwakeMenu, "解除 (OFF)", -1);
        var miAwakeOpen = new ToolStripMenuItem("Zen Awake 画面を開く");
        miAwakeOpen.Click += (_, _) => OpenGadgetRequested?.Invoke("awake");
        _miAwakeMenu.DropDownItems.Add(miAwakeOpen);
        menu.Items.Add(_miAwakeMenu);

        _miPin = AddGadgetMenuItem(menu, "Zen Pin（ウィンドウ最前面・透過）", () => OpenGadgetRequested?.Invoke("pin"));

        _miAudioMenu = new ToolStripMenuItem("Zen Audio（出力デバイス切替）");
        _miAudioMenu.DropDownOpening += (_, _) => AudioMenuOpening?.Invoke();
        var miAudioOpen = new ToolStripMenuItem("Zen Audio 画面を開く");
        miAudioOpen.Click += (_, _) => OpenGadgetRequested?.Invoke("audio");
        _miAudioMenu.DropDownItems.Add(miAudioOpen);
        menu.Items.Add(_miAudioMenu);

        _miNote = AddGadgetMenuItem(menu, "Zen Note（クイックメモ帳）", () => OpenGadgetRequested?.Invoke("note"));
        _miSnap = AddGadgetMenuItem(menu, "Zen Snap（画像リサイズ・EXIF削除）", () => OpenGadgetRequested?.Invoke("snap"));
        _miRename = AddGadgetMenuItem(menu, "Zen Rename（一括リネーム）", () => OpenGadgetRequested?.Invoke("rename"));
        _miColor = AddGadgetMenuItem(menu, "Zen Color（画面スポイト・色変換）", () => OpenGadgetRequested?.Invoke("color"));
        _miOcr = AddGadgetMenuItem(menu, "Zen OCR（画面テキスト文字起こし）", () => OpenGadgetRequested?.Invoke("ocr"));

        _miTimerMenu = new ToolStripMenuItem("Zen Timer（待機中）");
        AddTimerSub(_miTimerMenu, "ポモドーロ 25 分開始", 0);
        AddTimerSub(_miTimerMenu, "3 分タイマー（カップ麺）", 3);
        AddTimerSub(_miTimerMenu, "5 分タイマー", 5);
        AddTimerSub(_miTimerMenu, "15 分タイマー", 15);
        _miTimerMenu.DropDownItems.Add(new ToolStripSeparator());
        AddTimerSub(_miTimerMenu, "リセット / 停止", -1);
        var miTimerOpen = new ToolStripMenuItem("Zen Timer 画面を開く");
        miTimerOpen.Click += (_, _) => OpenGadgetRequested?.Invoke("timer");
        _miTimerMenu.DropDownItems.Add(miTimerOpen);
        menu.Items.Add(_miTimerMenu);

        _miNet = AddGadgetMenuItem(menu, "Zen Net（ポート監視・IP・WoL）", () => OpenGadgetRequested?.Invoke("net"));
        _miQr = AddGadgetMenuItem(menu, "Zen QR（オフライン QR 生成）", () => OpenGadgetRequested?.Invoke("qr"));

        _miProfilesMenu = new ToolStripMenuItem("Zen Profiles（シーン連動マクロ）");
        _miProfilesMenu.DropDownOpening += (_, _) => ProfilesMenuOpening?.Invoke();
        var miProfOpen = new ToolStripMenuItem("Zen Profiles 画面を開く");
        miProfOpen.Click += (_, _) => OpenGadgetRequested?.Invoke("profiles");
        _miProfilesMenu.DropDownItems.Add(miProfOpen);
        menu.Items.Add(_miProfilesMenu);

        _miDim = AddGadgetMenuItem(menu, "Zen Dim（モニター別輝度・減光）", () => OpenGadgetRequested?.Invoke("dim"));
        _miGrid = AddGadgetMenuItem(menu, "Zen Grid（ウィンドウ配置・整列）", () => OpenGadgetRequested?.Invoke("grid"));
        _miDev = AddGadgetMenuItem(menu, "Zen Dev（JSON/Base64/ハッシュ）", () => OpenGadgetRequested?.Invoke("dev"));
        _miPass = AddGadgetMenuItem(menu, "Zen Pass（パスワード生成）", () => OpenGadgetRequested?.Invoke("pass"));
        _miRuler = AddGadgetMenuItem(menu, "Zen Ruler（画面ピクセル定規）", () => OpenGadgetRequested?.Invoke("ruler"));
        _miGuard = AddGadgetMenuItem(menu, "Zen Guard（キーボード掃除ロック）", () => OpenGadgetRequested?.Invoke("guard"));

        _gadgetMenuMap = new Dictionary<string, ToolStripMenuItem>(StringComparer.OrdinalIgnoreCase)
        {
            ["pulse"] = _miPulse,
            ["launch"] = _miLaunchMenu,
            ["profiles"] = _miProfilesMenu,
            ["tidy"] = _miTidy,
            ["eject"] = _miEject,
            ["clean"] = _miClean,
            ["awake"] = _miAwakeMenu,
            ["clip"] = _miClip,
            ["screen"] = _miScreenMenu,
            ["pin"] = _miPin,
            ["audio"] = _miAudioMenu,
            ["dim"] = _miDim,
            ["grid"] = _miGrid,
            ["note"] = _miNote,
            ["snap"] = _miSnap,
            ["rename"] = _miRename,
            ["color"] = _miColor,
            ["ocr"] = _miOcr,
            ["timer"] = _miTimerMenu,
            ["net"] = _miNet,
            ["qr"] = _miQr,
            ["dev"] = _miDev,
            ["pass"] = _miPass,
            ["ruler"] = _miRuler,
            ["guard"] = _miGuard
        };

        _sepWidget = new ToolStripSeparator();
        menu.Items.Add(_sepWidget);

        _miWidgetToggle = new ToolStripMenuItem("ミニウィジェットを表示") { Checked = s.ShowMiniWidget };
        _miWidgetToggle.Click += (_, _) => ToggleWidgetRequested?.Invoke(!_miWidgetToggle.Checked);
        menu.Items.Add(_miWidgetToggle);

        _miWidgetLayout = new ToolStripMenuItem("ウィジェット形状");
        _miWidgetCard = new ToolStripMenuItem("コンパクトカード") { Checked = s.WidgetLayout == WidgetLayoutMode.Card };
        _miWidgetCard.Click += (_, _) => WidgetLayoutChanged?.Invoke(WidgetLayoutMode.Card);
        _miWidgetBar = new ToolStripMenuItem("スリムバー（タスクバー上部向け）") { Checked = s.WidgetLayout == WidgetLayoutMode.SlimBar };
        _miWidgetBar.Click += (_, _) => WidgetLayoutChanged?.Invoke(WidgetLayoutMode.SlimBar);
        _miWidgetLayout.DropDownItems.Add(_miWidgetCard);
        _miWidgetLayout.DropDownItems.Add(_miWidgetBar);
        menu.Items.Add(_miWidgetLayout);

        _miWidgetTopMost = new ToolStripMenuItem("ウィジェットを常に最前面") { Checked = s.WidgetTopMost };
        _miWidgetTopMost.Click += (_, _) => WidgetTopMostChanged?.Invoke(!_miWidgetTopMost.Checked);
        menu.Items.Add(_miWidgetTopMost);

        _miWidgetOpacity = new ToolStripMenuItem("ウィジェット透過度");
        foreach (double op in new[] { 1.0, 0.90, 0.75, 0.55 })
        {
            double val = op;
            var item = new ToolStripMenuItem($"{(int)(op * 100)}%") { Checked = Math.Abs(s.WidgetOpacity - op) < 0.06 };
            item.Click += (_, _) => WidgetOpacityChanged?.Invoke(val);
            _opacityItems[op] = item;
            _miWidgetOpacity.DropDownItems.Add(item);
        }
        menu.Items.Add(_miWidgetOpacity);

        menu.Items.Add(new ToolStripSeparator());

        var miPres = new ToolStripMenuItem("ガジェットの開き方");
        _miModeHub = new ToolStripMenuItem("一体型ハブ内で開く") { Checked = s.PresentationMode == GadgetPresentationMode.UnifiedHub };
        _miModeHub.Click += (_, _) => PresentationModeChanged?.Invoke(GadgetPresentationMode.UnifiedHub);
        _miModeStandalone = new ToolStripMenuItem("各ガジェットを独立ウィンドウで開く") { Checked = s.PresentationMode == GadgetPresentationMode.StandaloneWindows };
        _miModeStandalone.Click += (_, _) => PresentationModeChanged?.Invoke(GadgetPresentationMode.StandaloneWindows);
        miPres.DropDownItems.Add(_miModeHub);
        miPres.DropDownItems.Add(_miModeStandalone);
        menu.Items.Add(miPres);

        _miIconMode = new ToolStripMenuItem("トレイアイコン表示");
        AddIconModeItem(_miIconMode, TrayIconMode.TriBar, "3本バー（CPU / RAM / GPU）", s.TrayIconMode);
        AddIconModeItem(_miIconMode, TrayIconMode.CpuBadge, "CPU使用率 数値バッジ", s.TrayIconMode);
        AddIconModeItem(_miIconMode, TrayIconMode.LoadRing, "総合負荷リング", s.TrayIconMode);
        menu.Items.Add(_miIconMode);

        _miInterval = new ToolStripMenuItem("更新間隔");
        foreach (var (ms, label) in new[] { (500, "0.5秒（高頻度）"), (1000, "1秒（標準）"), (2000, "2秒（省電力）"), (3000, "3秒（超軽量）") })
        {
            int val = ms;
            var item = new ToolStripMenuItem(label) { Checked = s.UpdateIntervalMs == ms };
            item.Click += (_, _) => UpdateIntervalChanged?.Invoke(val);
            _intervalItems[ms] = item;
            _miInterval.DropDownItems.Add(item);
        }
        menu.Items.Add(_miInterval);

        _miAutoStart = new ToolStripMenuItem("Windows起動時に自動開始") { Checked = s.AutoStart };
        _miAutoStart.Click += (_, _) => AutoStartChanged?.Invoke(!_miAutoStart.Checked);
        menu.Items.Add(_miAutoStart);

        menu.Items.Add(new ToolStripSeparator());

        var miTaskMgr = new ToolStripMenuItem("タスク マネージャーを開く");
        miTaskMgr.Click += (_, _) => { try { Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true }); } catch { } };
        menu.Items.Add(miTaskMgr);

        var miExit = new ToolStripMenuItem("Zen Gadgets を終了");
        miExit.Click += (_, _) => ExitRequested?.Invoke();
        menu.Items.Add(miExit);

        return menu;
    }

    private static ToolStripMenuItem AddGadgetMenuItem(ContextMenuStrip menu, string label, Action onClick)
    {
        var item = new ToolStripMenuItem(label);
        item.Click += (_, _) => onClick();
        menu.Items.Add(item);
        return item;
    }

    private void AddAwakeSub(ToolStripMenuItem parent, string label, int mins)
    {
        var item = new ToolStripMenuItem(label);
        item.Click += (_, _) => AwakePresetRequested?.Invoke(mins);
        parent.DropDownItems.Add(item);
    }

    private void AddTimerSub(ToolStripMenuItem parent, string label, int mins)
    {
        var item = new ToolStripMenuItem(label);
        item.Click += (_, _) => TimerPresetRequested?.Invoke(mins);
        parent.DropDownItems.Add(item);
    }

    public void UpdateTimerState(bool running, string summary)
    {
        _miTimerMenu.Checked = running;
        _miTimerMenu.Text = $"Zen Timer（{summary}）";
    }

    private void AddIconModeItem(ToolStripMenuItem parent, TrayIconMode mode, string label, TrayIconMode current)
    {
        var item = new ToolStripMenuItem(label) { Checked = mode == current };
        item.Click += (_, _) => TrayIconModeChanged?.Invoke(mode);
        _iconModeItems[mode] = item;
        parent.DropDownItems.Add(item);
    }

    public void UpdateLaunchItems(IReadOnlyList<LaunchItem> items)
    {
        _miLaunchMenu.DropDownItems.Clear();
        foreach (var item in items.Take(20))
        {
            var captured = item;
            var mi = new ToolStripMenuItem($"{item.Name}  [{item.Category}]");
            mi.Click += (_, _) => LaunchFavoriteRequested?.Invoke(captured);
            _miLaunchMenu.DropDownItems.Add(mi);
        }
        if (items.Count > 0)
            _miLaunchMenu.DropDownItems.Add(new ToolStripSeparator());

        var miOpen = new ToolStripMenuItem("Zen Launch 画面を開く（追加・並び替え）");
        miOpen.Click += (_, _) => OpenGadgetRequested?.Invoke("launch");
        _miLaunchMenu.DropDownItems.Add(miOpen);
    }

    public void UpdateProfiles(IReadOnlyList<ZenProfileItem> profiles)
    {
        _miProfilesMenu.DropDownItems.Clear();
        foreach (var p in profiles.Take(12))
        {
            var captured = p;
            var mi = new ToolStripMenuItem($"▶ {p.Name}");
            mi.Click += (_, _) => ProfileRunRequested?.Invoke(captured.Id);
            _miProfilesMenu.DropDownItems.Add(mi);
        }
        if (profiles.Count > 0)
            _miProfilesMenu.DropDownItems.Add(new ToolStripSeparator());

        var miOpen = new ToolStripMenuItem("Zen Profiles 画面を開く（編集・作成）");
        miOpen.Click += (_, _) => OpenGadgetRequested?.Invoke("profiles");
        _miProfilesMenu.DropDownItems.Add(miOpen);
    }

    public void UpdateAwakeState(bool active, string summary)
    {
        _miAwakeMenu.Checked = active;
        _miAwakeMenu.Text = $"Zen Awake（{summary}）";
    }

    public void UpdateAudioDevices(IReadOnlyList<AudioDeviceInfo> devices)
    {
        _miAudioMenu.DropDownItems.Clear();
        foreach (var dev in devices.Take(12))
        {
            var captured = dev;
            var mi = new ToolStripMenuItem(dev.Name) { Checked = dev.IsDefault };
            mi.Click += (_, _) => AudioDeviceSwitchRequested?.Invoke(captured.Id);
            _miAudioMenu.DropDownItems.Add(mi);
        }
        if (devices.Count > 0)
            _miAudioMenu.DropDownItems.Add(new ToolStripSeparator());

        var miOpen = new ToolStripMenuItem("Zen Audio 画面を開く（音量・ミュート）");
        miOpen.Click += (_, _) => OpenGadgetRequested?.Invoke("audio");
        _miAudioMenu.DropDownItems.Add(miOpen);
    }

    public void ShowNotification(string title, string body, bool isWarning = false)
    {
        try
        {
            _notifyIcon.BalloonTipTitle = title;
            _notifyIcon.BalloonTipText = body;
            _notifyIcon.BalloonTipIcon = isWarning ? ToolTipIcon.Warning : ToolTipIcon.Info;
            _notifyIcon.ShowBalloonTip(5000);
        }
        catch { }
    }

    public void SyncMenuState(ZenSettings s)
    {
        bool pulseOn = s.IsGadgetEnabled("pulse");
        _pulseEnabled = pulseOn;

        // Apply custom gadget order in tray menu right after _sepAfterHub
        var order = s.GetNormalizedGadgetOrder();
        foreach (var mi in _gadgetMenuMap.Values)
            _menu.Items.Remove(mi);

        int insertAt = _menu.Items.IndexOf(_sepAfterHub) + 1;
        foreach (string key in order)
        {
            if (_gadgetMenuMap.TryGetValue(key, out var mi))
            {
                mi.Visible = s.IsGadgetEnabled(key);
                _menu.Items.Insert(insertAt++, mi);
            }
        }

        _sepWidget.Visible = pulseOn;
        _miWidgetToggle.Visible = pulseOn;
        _miWidgetLayout.Visible = pulseOn;
        _miWidgetTopMost.Visible = pulseOn;
        _miWidgetOpacity.Visible = pulseOn;
        _miIconMode.Visible = pulseOn;
        _miInterval.Visible = pulseOn;

        _miWidgetToggle.Checked = s.ShowMiniWidget;
        _miWidgetCard.Checked = s.WidgetLayout == WidgetLayoutMode.Card;
        _miWidgetBar.Checked = s.WidgetLayout == WidgetLayoutMode.SlimBar;
        _miWidgetTopMost.Checked = s.WidgetTopMost;
        _miModeHub.Checked = s.PresentationMode == GadgetPresentationMode.UnifiedHub;
        _miModeStandalone.Checked = s.PresentationMode == GadgetPresentationMode.StandaloneWindows;
        _miAutoStart.Checked = s.AutoStart;

        foreach (var kv in _opacityItems) kv.Value.Checked = Math.Abs(s.WidgetOpacity - kv.Key) < 0.06;
        foreach (var kv in _intervalItems) kv.Value.Checked = s.UpdateIntervalMs == kv.Key;
        foreach (var kv in _iconModeItems) kv.Value.Checked = s.TrayIconMode == kv.Key;

        if (!pulseOn)
        {
            _notifyIcon.Text = "Zen Gadgets（クリックでハブを開く）";
            RenderStaticZenIcon();
        }
    }

    public void Update(SystemSnapshot snap, TrayIconMode mode)
    {
        if (!_pulseEnabled) return;

        string gpuPart = snap.GpuAvailable
            ? (snap.GpuTempC.HasValue ? $"GPU {snap.GpuPercent:0}% {snap.GpuTempC:0}°C" : $"GPU {snap.GpuPercent:0}%")
            : $"Disk {snap.DiskActivePercent:0}%";

        string tooltip = $"Zen | CPU {snap.CpuPercent:0}% RAM {snap.MemoryPercent:0}%\n{gpuPart}\n↓{FormatHelper.FormatSpeedCompact(snap.NetDownBytesPerSec)} ↑{FormatHelper.FormatSpeedCompact(snap.NetUpBytesPerSec)}";
        if (tooltip.Length > 63) tooltip = tooltip[..63];
        if (_notifyIcon.Text != tooltip)
            _notifyIcon.Text = tooltip;

        RenderIconIfChanged(snap, mode);
    }

    private void RenderStaticZenIcon()
    {
        var staticKey = ((TrayIconMode)99, 0, 0, 0);
        if (_lastIconKey == staticKey) return;
        _lastIconKey = staticKey;

        const int sz = 32;
        using var bmp = new Bitmap(sz, sz);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bgBrush = new SolidBrush(Color.FromArgb(250, 14, 21, 35));
            using var borderPen = new Pen(Color.FromArgb(200, 56, 189, 248), 1.6f);
            using var path = CreateRoundedRect(1, 1, sz - 3, sz - 3, 7);
            g.FillPath(bgBrush, path);
            g.DrawPath(borderPen, path);

            using var ringPen = new Pen(Color.FromArgb(255, 56, 189, 248), 3.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawArc(ringPen, 7, 7, sz - 14, sz - 14, -60f, 290f);

            using var dotBrush = new SolidBrush(Color.FromArgb(255, 52, 211, 153));
            g.FillEllipse(dotBrush, 20, 8, 5, 5);
        }

        IntPtr newHIcon = bmp.GetHicon();
        Icon cloned;
        using (var tmp = Icon.FromHandle(newHIcon))
            cloned = (Icon)tmp.Clone();
        Win32Native.DestroyIcon(newHIcon);

        var prev = _currentIcon;
        _currentIcon = cloned;
        _notifyIcon.Icon = cloned;
        prev?.Dispose();
    }

    private void RenderIconIfChanged(SystemSnapshot snap, TrayIconMode mode)
    {
        var key = mode switch
        {
            TrayIconMode.TriBar => (mode,
                QuantizeBar(snap.CpuPercent),
                QuantizeBar(snap.MemoryPercent),
                QuantizeBar(snap.GpuAvailable ? snap.GpuPercent : snap.DiskActivePercent)),
            TrayIconMode.CpuBadge => (mode, (int)Math.Round(Math.Clamp(snap.CpuPercent, 0, 99)), 0, 0),
            _ => (mode, (int)Math.Round(Math.Clamp(snap.OverallLoad, 0, 100) / 4.0), 0, 0)
        };

        if (key == _lastIconKey) return;
        _lastIconKey = key;

        const int sz = 32;
        using var bmp = new Bitmap(sz, sz);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);

            using var bgBrush = new SolidBrush(Color.FromArgb(245, 14, 21, 35));
            using var borderPen = new Pen(Color.FromArgb(145, 71, 85, 105), 1.5f);
            using var path = CreateRoundedRect(1, 1, sz - 3, sz - 3, 6);
            g.FillPath(bgBrush, path);
            g.DrawPath(borderPen, path);

            switch (mode)
            {
                case TrayIconMode.TriBar:
                    DrawBar(g, 5, snap.CpuPercent, Color.FromArgb(56, 189, 248));
                    DrawBar(g, 13, snap.MemoryPercent, Color.FromArgb(167, 139, 250));
                    DrawBar(g, 21, snap.GpuAvailable ? snap.GpuPercent : snap.DiskActivePercent, Color.FromArgb(52, 211, 153));
                    break;

                case TrayIconMode.CpuBadge:
                    Color accent = SeverityColor(snap.CpuPercent, Color.FromArgb(56, 189, 248));
                    string txt = snap.CpuPercent >= 99.5 ? "99" : $"{Math.Round(snap.CpuPercent):0}";
                    using (var font = new Font("Segoe UI", txt.Length > 1 ? 12.5f : 14f, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var brush = new SolidBrush(accent))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString(txt, font, brush, new RectangleF(0, 1, sz, sz - 1), sf);
                    break;

                case TrayIconMode.LoadRing:
                    double load = Math.Clamp(snap.OverallLoad, 0, 100);
                    Color ringCol = SeverityColor(load, Color.FromArgb(56, 189, 248));
                    using (var trackPen = new Pen(Color.FromArgb(65, 148, 163, 184), 4.2f))
                        g.DrawEllipse(trackPen, 6, 6, sz - 12, sz - 12);
                    if (load > 1)
                    {
                        using var arcPen = new Pen(ringCol, 4.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                        g.DrawArc(arcPen, 6, 6, sz - 12, sz - 12, -90f, (float)(load / 100.0 * 360.0));
                    }
                    using (var dotBrush = new SolidBrush(ringCol))
                        g.FillEllipse(dotBrush, 13, 13, 6, 6);
                    break;
            }
        }

        IntPtr newHIcon = bmp.GetHicon();
        Icon cloned;
        using (var tmp = Icon.FromHandle(newHIcon))
            cloned = (Icon)tmp.Clone();
        Win32Native.DestroyIcon(newHIcon);

        var prev = _currentIcon;
        _currentIcon = cloned;
        _notifyIcon.Icon = cloned;
        prev?.Dispose();
    }

    private static int QuantizeBar(double pct) => Math.Max(2, (int)Math.Round(Math.Clamp(pct, 0, 100) / 100.0 * 22));

    private static void DrawBar(Graphics g, int x, double pct, Color baseColor)
    {
        const int barW = 6, topY = 5, maxH = 22;
        using var track = new SolidBrush(Color.FromArgb(48, 148, 163, 184));
        g.FillRectangle(track, x, topY, barW, maxH);
        int fillH = QuantizeBar(pct);
        using var fill = new SolidBrush(SeverityColor(pct, baseColor));
        g.FillRectangle(fill, x, topY + (maxH - fillH), barW, fillH);
    }

    private static Color SeverityColor(double pct, Color normal)
        => pct >= 88 ? Color.FromArgb(248, 113, 113) : (pct >= 72 ? Color.FromArgb(251, 191, 36) : normal);

    private static GraphicsPath CreateRoundedRect(int x, int y, int w, int h, int r)
    {
        var path = new GraphicsPath();
        int d = r * 2;
        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(x + w - d, y, d, d, 270, 90);
        path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        path.AddArc(x, y + h - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _currentIcon?.Dispose();
        _currentIcon = null;
    }

    private sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColorTable()) { }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Color.FromArgb(236, 242, 248) : Color.FromArgb(120, 134, 154);
            base.OnRenderItemText(e);
        }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var r = new Rectangle(e.ImageRectangle.Left + 3, e.ImageRectangle.Top + 3, 12, 12);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(Color.FromArgb(56, 189, 248), 2f);
            e.Graphics.DrawLines(pen, new[] { new Point(r.Left + 1, r.Top + 6), new Point(r.Left + 5, r.Bottom - 2), new Point(r.Right - 1, r.Top + 2) });
        }
    }

    private sealed class DarkColorTable : ProfessionalColorTable
    {
        private static readonly Color Bg = Color.FromArgb(16, 22, 34);
        private static readonly Color Hover = Color.FromArgb(35, 48, 70);
        private static readonly Color Border = Color.FromArgb(51, 65, 85);
        public override Color ToolStripDropDownBackground => Bg;
        public override Color ImageMarginGradientBegin => Bg;
        public override Color ImageMarginGradientMiddle => Bg;
        public override Color ImageMarginGradientEnd => Bg;
        public override Color MenuBorder => Border;
        public override Color MenuItemBorder => Color.FromArgb(71, 95, 130);
        public override Color MenuItemSelected => Hover;
        public override Color MenuItemSelectedGradientBegin => Hover;
        public override Color MenuItemSelectedGradientEnd => Hover;
        public override Color SeparatorDark => Color.FromArgb(45, 56, 76);
        public override Color SeparatorLight => Bg;
    }
}
