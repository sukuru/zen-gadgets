using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using ZenGadgets.FileTidy;
using ZenGadgets.Gadgets.Audio;
using ZenGadgets.Gadgets.Awake;
using ZenGadgets.Gadgets.Clean;
using ZenGadgets.Gadgets.Clip;
using ZenGadgets.Gadgets.ColorPicker;
using ZenGadgets.Gadgets.Dev;
using ZenGadgets.Gadgets.Dim;
using ZenGadgets.Gadgets.Eject;
using ZenGadgets.Gadgets.Grid;
using ZenGadgets.Gadgets.Guard;
using ZenGadgets.Gadgets.Launch;
using ZenGadgets.Gadgets.Net;
using ZenGadgets.Gadgets.Note;
using ZenGadgets.Gadgets.Ocr;
using ZenGadgets.Gadgets.Pass;
using ZenGadgets.Gadgets.Pin;
using ZenGadgets.Gadgets.Profiles;
using ZenGadgets.Gadgets.Qr;
using ZenGadgets.Gadgets.Rename;
using ZenGadgets.Gadgets.Ruler;
using ZenGadgets.Gadgets.Screen;
using ZenGadgets.Gadgets.Snap;
using ZenGadgets.Gadgets.FocusTimer;
using ZenGadgets.Models;
using ZenGadgets.Services;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;

namespace ZenGadgets.Views;

public partial class ZenHubWindow : Window
{
    private readonly ZenSettingsService _settingsService;
    private readonly ZenAwakeService _awakeService;
    private readonly ZenClipService _clipService;
    private readonly ZenScreenService _screenService;
    private readonly Func<ZenLaunchService> _getLaunchService;
    private readonly Func<ZenNoteService> _getNoteService;
    private readonly Func<ZenColorService> _getColorService;
    private readonly Func<ZenTimerService> _getTimerService;
    private readonly Func<ZenProfilesService> _getProfilesService;
    private readonly Func<ZenDimService> _getDimService;
    private readonly Func<ZenGuardService> _getGuardService;
    private readonly Func<ZenProfileItem, string> _executeProfile;
    private readonly Dictionary<string, ContentControl> _gadgetPages;
    private readonly List<string> _recentGadgetTabs = new(3);
    private string _latestReleaseUrl = GitHubUpdateChecker.ReleasesWebUrl;
    private UpdateCheckResult? _lastUpdateCheck;
    private bool _suppressSlider;
    private bool _hubProcSortByMemory;
    private SystemSnapshot? _lastSnapshot;

    public bool IsPulseTabVisible => IsVisible && PagePulse.Visibility == Visibility.Visible;

    private readonly Dictionary<string, System.Windows.Controls.Button> _navButtons;
    private readonly Dictionary<string, Border> _homeCards;
    private readonly Dictionary<string, System.Windows.Controls.Button> _homeFavButtons = new(StringComparer.OrdinalIgnoreCase);
    private readonly TextBlock[] _sidebarSubtitles;
    private bool _homeFavFilterOnly;

    public event Action? OpenPulseFlyoutRequested;
    public event Action<bool>? PulseVisibilityChanged;
    public event Action<string>? OpenGadgetStandaloneRequested;
    public event Action<string, bool>? GadgetEnabledChanged;
    public event Action<string, bool>? GadgetPinnedChanged;
    public event Action<string, int>? GadgetOrderMoveRequested;
    public event Action<bool>? ToggleWidgetRequested;
    public event Action<GadgetPresentationMode>? PresentationModeChanged;
    public event Action<int>? UpdateIntervalChanged;
    public event Action<TrayIconMode>? TrayIconModeChanged;
    public event Action<WidgetLayoutMode>? WidgetLayoutChanged;
    public event Action<double>? WidgetOpacityChanged;
    public event Action<bool>? AutoStartChanged;
    public event Action? HotkeysConfigChanged;
    public event Action? ConfigRestored;
    public event Action? OpenPaletteRequested;
    public event Action? ExitRequested;

    private static readonly SolidColorBrush NavActiveBg = Freeze(Color.FromArgb(40, 56, 189, 248));
    private static readonly SolidColorBrush NavActiveBorder = Freeze(Color.FromArgb(90, 56, 189, 248));
    private static readonly SolidColorBrush NavActiveFg = Freeze(Color.FromRgb(56, 189, 248));
    private static readonly SolidColorBrush NavInactiveFg = Freeze(Color.FromRgb(148, 163, 184));
    private static readonly SolidColorBrush TransparentBrush = Freeze(Colors.Transparent);

    private static readonly SolidColorBrush PillActiveBg = Freeze(Color.FromRgb(29, 78, 120));
    private static readonly SolidColorBrush PillActiveBorder = Freeze(Color.FromRgb(56, 189, 248));
    private static readonly SolidColorBrush PillInactiveBg = Freeze(Color.FromRgb(30, 41, 59));
    private static readonly SolidColorBrush PillInactiveBorder = Freeze(Color.FromRgb(51, 65, 85));
    private static readonly SolidColorBrush TextWhite = Freeze(Color.FromRgb(248, 250, 252));
    private static readonly SolidColorBrush BrushGreen = Freeze(Color.FromRgb(52, 211, 153));
    private static readonly SolidColorBrush BrushAmber = Freeze(Color.FromRgb(251, 191, 36));
    private static readonly SolidColorBrush BrushRed = Freeze(Color.FromRgb(248, 113, 113));
    private static readonly SolidColorBrush BrushCpu = Freeze(Color.FromRgb(56, 189, 248));
    private static readonly SolidColorBrush BrushMem = Freeze(Color.FromRgb(167, 139, 250));
    private static readonly SolidColorBrush AwakeBadgeOnBg = Freeze(Color.FromArgb(40, 52, 211, 153));
    private static readonly SolidColorBrush AwakeBadgeOffBg = Freeze(Color.FromRgb(30, 41, 59));
    private static readonly SolidColorBrush DividerBrush = Freeze(Color.FromRgb(30, 41, 59));
    private static readonly SolidColorBrush HealthHighBg = Freeze(Color.FromArgb(40, 248, 113, 113));
    private static readonly SolidColorBrush HealthHighBorder = Freeze(Color.FromArgb(120, 248, 113, 113));
    private static readonly SolidColorBrush HealthWarnBg = Freeze(Color.FromArgb(40, 251, 191, 36));
    private static readonly SolidColorBrush HealthWarnBorder = Freeze(Color.FromArgb(120, 251, 191, 36));
    private static readonly SolidColorBrush HealthOkBg = Freeze(Color.FromArgb(36, 52, 211, 153));
    private static readonly SolidColorBrush HealthOkBorder = Freeze(Color.FromArgb(110, 52, 211, 153));

    private sealed class HubDriveRowVm
    {
        public string HeaderText { get; init; } = "";
        public string PercentText { get; init; } = "";
        public string DetailText { get; init; } = "";
        public double BarWidth { get; init; }
        public Brush BarBrush { get; init; } = BrushGreen;
    }

    private sealed class HubProcRowVm
    {
        public string Name { get; init; } = "";
        public string CpuText { get; init; } = "";
        public string MemText { get; init; } = "";
        public double BarWidth { get; init; }
        public Brush BarBrush { get; init; } = BrushCpu;
    }

    private static readonly Dictionary<string, (string Title, string TagText, Color TagColor, string Desc)> GadgetMeta = new()
    {
        ["pulse"] = ("Zen Pulse", "常駐", Color.FromRgb(56, 189, 248), "PC ステータス常駐モニター・ミニウィジェット・動的トレイアイコン"),
        ["launch"] = ("Zen Launch", "ランチャー", Color.FromRgb(56, 189, 248), "お気に入りアプリ・フォルダ・URL 起動（D&D 登録＆並び替え対応）"),
        ["tidy"] = ("Zen Tidy", "オンデマンド", Color.FromRgb(148, 163, 184), "ファイル自動仕分け・SHA-256 重複検出・大容量掃除・Undo 復元"),
        ["eject"] = ("Zen Eject", "オンデマンド", Color.FromRgb(148, 163, 184), "USB / 外付けドライブ安全な取り外し・使用中アプリ特定＆終了"),
        ["clean"] = ("Zen Clean", "オンデマンド", Color.FromRgb(148, 163, 184), "%TEMP%・ゴミ箱・クラッシュダンプ・キャッシュの安全掃除"),
        ["awake"] = ("Zen Awake", "待機負荷ゼロ", Color.FromRgb(52, 211, 153), "スリープ・画面消灯防止タイマー（OFF 時は電源設定を即復元）"),
        ["clip"] = ("Zen Clip", "イベント常駐", Color.FromRgb(251, 113, 133), "クリップボード履歴の自動記録（待機 CPU 0%）＆定型文ピン留め"),
        ["screen"] = ("Zen Screen", "DP 対策", Color.FromRgb(56, 189, 248), "DP Hot-Plug 対策の疑似画面オフ（DDC/CI 輝度0%＋配置復元）"),
        ["pin"] = ("Zen Pin", "オンデマンド", Color.FromRgb(56, 189, 248), "任意のウィンドウを最前面固定＆透過度調整"),
        ["audio"] = ("Zen Audio", "ミキサー", Color.FromRgb(52, 211, 153), "再生デバイス1クリック切替・デバイス別音量・アプリ別の個別音量ミキサー＆ミュート"),
        ["note"] = ("Zen Note", "メモ帳", Color.FromRgb(251, 191, 36), "複数タブの軽量自動保存メモ帳（検索・ピン留め・書き出し対応）"),
        ["snap"] = ("Zen Snap", "画像処理", Color.FromRgb(167, 139, 250), "画像の一括リサイズ・圧縮・EXIF/GPS位置情報の完全削除"),
        ["rename"] = ("Zen Rename", "一括処理", Color.FromRgb(251, 113, 133), "置換・正規表現・連番・日付付与による安全な一括リネーム＆Undo"),
        ["color"] = ("Zen Color", "デザイン", Color.FromRgb(56, 189, 248), "画面スポイト拡大ルーペ＆ HEX / RGB / HSL カラー変換"),
        ["ocr"] = ("Zen OCR", "文字認識", Color.FromRgb(52, 211, 153), "画面範囲選択＆ Windows 標準オフライン OCR（日本語/英語対応）"),
        ["timer"] = ("Zen Timer", "時間管理", Color.FromRgb(251, 191, 36), "ポモドーロ 25分/5分・プリセットタイマー・ストップウォッチ"),
        ["net"] = ("Zen Net", "ネットワーク", Color.FromRgb(96, 165, 250), "使用中ポート特定＆終了・IP 情報・Wake-on-LAN 遠隔起動"),
        ["qr"] = ("Zen QR", "ユーティリティ", Color.FromRgb(167, 139, 250), "URL・テキスト・Wi-Fi 接続情報の完全オフライン QR コード生成"),
        ["profiles"] = ("Zen Profiles", "マクロ連動", Color.FromRgb(52, 211, 153), "ゲーム・集中・離席などシーンごとに複数ガジェットを一括切替"),
        ["dim"] = ("Zen Dim", "画面・照明", Color.FromRgb(251, 191, 36), "モニター別の DDC/CI 輝度スライダー＆深夜用減光オーバーレイ"),
        ["grid"] = ("Zen Grid", "ウィンドウ", Color.FromRgb(56, 189, 248), "左右・上下・4隅へのワンクリック整列＆マルチモニター配置プリセット"),
        ["dev"] = ("Zen Dev", "開発ツール", Color.FromRgb(167, 139, 250), "JSON 整形・Base64・URL・Unix秒・ファイル SHA-256 ハッシュ計算"),
        ["pass"] = ("Zen Pass", "セキュリティ", Color.FromRgb(52, 211, 153), "暗号学的乱数で強固パスワード/UUID生成（履歴に残さずコピー）"),
        ["ruler"] = ("Zen Ruler", "計測", Color.FromRgb(96, 165, 250), "画面上の任意範囲をドラッグして幅・高さ(px)・アスペクト比を計測"),
        ["guard"] = ("Zen Guard", "入力ロック", Color.FromRgb(251, 113, 133), "キーボード掃除・猫対策の一時入力ロック（Ctrl+Alt+U / 自動解除）")
    };

    public ZenHubWindow(
        ZenSettingsService settingsService,
        ZenAwakeService awakeService,
        ZenClipService clipService,
        ZenScreenService screenService,
        Func<ZenLaunchService> getLaunchService,
        Func<ZenNoteService> getNoteService,
        Func<ZenColorService> getColorService,
        Func<ZenTimerService> getTimerService,
        Func<ZenProfilesService> getProfilesService,
        Func<ZenDimService> getDimService,
        Func<ZenGuardService> getGuardService,
        Func<ZenProfileItem, string> executeProfile)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _awakeService = awakeService;
        _clipService = clipService;
        _screenService = screenService;
        _getLaunchService = getLaunchService;
        _getNoteService = getNoteService;
        _getColorService = getColorService;
        _getTimerService = getTimerService;
        _getProfilesService = getProfilesService;
        _getDimService = getDimService;
        _getGuardService = getGuardService;
        _executeProfile = executeProfile;

        _gadgetPages = new Dictionary<string, ContentControl>(StringComparer.OrdinalIgnoreCase)
        {
            ["Launch"] = PageLaunch,
            ["Profiles"] = PageProfiles,
            ["Tidy"] = PageTidy,
            ["Eject"] = PageEject,
            ["Clean"] = PageClean,
            ["Awake"] = PageAwake,
            ["Clip"] = PageClip,
            ["Screen"] = PageScreen,
            ["Pin"] = PagePin,
            ["Audio"] = PageAudio,
            ["Dim"] = PageDim,
            ["Grid"] = PageGrid,
            ["Note"] = PageNote,
            ["Snap"] = PageSnap,
            ["Rename"] = PageRename,
            ["Color"] = PageColor,
            ["Ocr"] = PageOcr,
            ["Timer"] = PageTimer,
            ["Net"] = PageNet,
            ["Qr"] = PageQr,
            ["Dev"] = PageDev,
            ["Pass"] = PagePass,
            ["Ruler"] = PageRuler,
            ["Guard"] = PageGuard
        };

        _navButtons = new Dictionary<string, System.Windows.Controls.Button>
        {
            ["pulse"] = NavPulse,
            ["launch"] = NavLaunch,
            ["profiles"] = NavProfiles,
            ["tidy"] = NavTidy,
            ["eject"] = NavEject,
            ["clean"] = NavClean,
            ["awake"] = NavAwake,
            ["clip"] = NavClip,
            ["screen"] = NavScreen,
            ["pin"] = NavPin,
            ["audio"] = NavAudio,
            ["dim"] = NavDim,
            ["grid"] = NavGrid,
            ["note"] = NavNote,
            ["snap"] = NavSnap,
            ["rename"] = NavRename,
            ["color"] = NavColor,
            ["ocr"] = NavOcr,
            ["timer"] = NavTimer,
            ["net"] = NavNet,
            ["qr"] = NavQr,
            ["dev"] = NavDev,
            ["pass"] = NavPass,
            ["ruler"] = NavRuler,
            ["guard"] = NavGuard
        };

        _homeCards = new Dictionary<string, Border>
        {
            ["pulse"] = CardHomePulse,
            ["launch"] = CardHomeLaunch,
            ["profiles"] = CardHomeProfiles,
            ["tidy"] = CardHomeTidy,
            ["eject"] = CardHomeEject,
            ["clean"] = CardHomeClean,
            ["awake"] = CardHomeAwake,
            ["clip"] = CardHomeClip,
            ["screen"] = CardHomeScreen,
            ["pin"] = CardHomePin,
            ["audio"] = CardHomeAudio,
            ["dim"] = CardHomeDim,
            ["grid"] = CardHomeGrid,
            ["note"] = CardHomeNote,
            ["snap"] = CardHomeSnap,
            ["rename"] = CardHomeRename,
            ["color"] = CardHomeColor,
            ["ocr"] = CardHomeOcr,
            ["timer"] = CardHomeTimer,
            ["net"] = CardHomeNet,
            ["qr"] = CardHomeQr,
            ["dev"] = CardHomeDev,
            ["pass"] = CardHomePass,
            ["ruler"] = CardHomeRuler,
            ["guard"] = CardHomeGuard
        };

        _sidebarSubtitles = new[]
        {
            SubNavPulse, SubNavLaunch, SubNavProfiles, SubNavTidy, SubNavEject, SubNavClean, SubNavAwake,
            SubNavClip, SubNavScreen, SubNavPin, SubNavAudio, SubNavDim, SubNavGrid, SubNavNote, SubNavSnap, SubNavRename,
            SubNavColor, SubNavOcr, SubNavTimer, SubNavNet, SubNavQr, SubNavDev, SubNavPass, SubNavRuler, SubNavGuard
        };

        _awakeService.StateChanged += OnAwakeChanged;
        Closed += (_, _) =>
        {
            _awakeService.StateChanged -= OnAwakeChanged;
            foreach (var cc in _gadgetPages.Values) cc.Content = null;
            _recentGadgetTabs.Clear();
        };

        AttachHomeCardFavoriteButtons();
        SyncSettingsUi(settingsService.Current);
        RefreshAwakeBadge();
        UpdateHubProcSortButtons();
        SelectTab("Home");
    }

    private void AttachHomeCardFavoriteButtons()
    {
        var pillStyle = (Style)FindResource("PillToggleButtonStyle");
        foreach (var kv in _homeCards)
        {
            string key = kv.Key;
            Border card = kv.Value;
            if (card.Child is not StackPanel rootStack || rootStack.Children.Count == 0) continue;
            if (rootStack.Children[^1] is not StackPanel btnRow) continue;

            int idx = rootStack.Children.Count - 1;
            rootStack.Children.RemoveAt(idx);

            var rowGrid = new Grid();
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Grid.SetColumn(btnRow, 0);
            rowGrid.Children.Add(btnRow);

            var favBtn = new System.Windows.Controls.Button
            {
                Style = pillStyle,
                Padding = new Thickness(8, 3, 8, 3),
                FontSize = 11.5,
                ToolTip = "サイドバーのお気に入り (★) に追加 / 解除"
            };
            string capturedKey = key;
            favBtn.Click += (_, _) =>
            {
                bool cur = _settingsService.Current.IsGadgetPinned(capturedKey);
                GadgetPinnedChanged?.Invoke(capturedKey, !cur);
            };
            Grid.SetColumn(favBtn, 1);
            rowGrid.Children.Add(favBtn);

            rootStack.Children.Add(rowGrid);
            _homeFavButtons[key] = favBtn;
        }
    }

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private void OnAwakeChanged() => Dispatcher.BeginInvoke(RefreshAwakeBadge);

    private void RefreshAwakeBadge()
    {
        bool on = _awakeService.IsActive;
        SideAwakeDot.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        HomeAwakeBadge.Background = on ? AwakeBadgeOnBg : AwakeBadgeOffBg;
        TxtHomeAwake.Foreground = on ? BrushGreen : NavInactiveFg;
        TxtHomeAwake.Text = on ? (_awakeService.IsIndefinite ? "ON" : "ON ⏱") : "OFF";
    }

    public void SelectTab(string tab)
    {
        PageHome.Visibility = tab == "Home" ? Visibility.Visible : Visibility.Collapsed;
        PagePulse.Visibility = tab == "Pulse" ? Visibility.Visible : Visibility.Collapsed;
        PageLaunch.Visibility = tab == "Launch" ? Visibility.Visible : Visibility.Collapsed;
        PageTidy.Visibility = tab == "Tidy" ? Visibility.Visible : Visibility.Collapsed;
        PageEject.Visibility = tab == "Eject" ? Visibility.Visible : Visibility.Collapsed;
        PageClean.Visibility = tab == "Clean" ? Visibility.Visible : Visibility.Collapsed;
        PageAwake.Visibility = tab == "Awake" ? Visibility.Visible : Visibility.Collapsed;
        PageClip.Visibility = tab == "Clip" ? Visibility.Visible : Visibility.Collapsed;
        PageScreen.Visibility = tab == "Screen" ? Visibility.Visible : Visibility.Collapsed;
        PagePin.Visibility = tab == "Pin" ? Visibility.Visible : Visibility.Collapsed;
        PageAudio.Visibility = tab == "Audio" ? Visibility.Visible : Visibility.Collapsed;
        PageNote.Visibility = tab == "Note" ? Visibility.Visible : Visibility.Collapsed;
        PageSnap.Visibility = tab == "Snap" ? Visibility.Visible : Visibility.Collapsed;
        PageRename.Visibility = tab == "Rename" ? Visibility.Visible : Visibility.Collapsed;
        PageColor.Visibility = tab == "Color" ? Visibility.Visible : Visibility.Collapsed;
        PageOcr.Visibility = tab == "Ocr" ? Visibility.Visible : Visibility.Collapsed;
        PageTimer.Visibility = tab == "Timer" ? Visibility.Visible : Visibility.Collapsed;
        PageNet.Visibility = tab == "Net" ? Visibility.Visible : Visibility.Collapsed;
        PageQr.Visibility = tab == "Qr" ? Visibility.Visible : Visibility.Collapsed;
        PageProfiles.Visibility = tab == "Profiles" ? Visibility.Visible : Visibility.Collapsed;
        PageDim.Visibility = tab == "Dim" ? Visibility.Visible : Visibility.Collapsed;
        PageGrid.Visibility = tab == "Grid" ? Visibility.Visible : Visibility.Collapsed;
        PageDev.Visibility = tab == "Dev" ? Visibility.Visible : Visibility.Collapsed;
        PagePass.Visibility = tab == "Pass" ? Visibility.Visible : Visibility.Collapsed;
        PageRuler.Visibility = tab == "Ruler" ? Visibility.Visible : Visibility.Collapsed;
        PageGuard.Visibility = tab == "Guard" ? Visibility.Visible : Visibility.Collapsed;
        PageSettings.Visibility = tab == "Settings" ? Visibility.Visible : Visibility.Collapsed;

        // Lazy-instantiate each gadget ONLY when opened, and keep at most 2 recent gadget pages mounted (LRU-2)
        if (tab == "Launch" && PageLaunch.Content == null)
            PageLaunch.Content = new ZenLaunchView(_getLaunchService());
        else if (tab == "Profiles" && PageProfiles.Content == null)
            PageProfiles.Content = new ZenProfilesView(_getProfilesService(), _executeProfile);
        else if (tab == "Tidy" && PageTidy.Content == null)
            PageTidy.Content = new FileTidyView(_settingsService);
        else if (tab == "Eject" && PageEject.Content == null)
            PageEject.Content = new ZenEjectView(_settingsService);
        else if (tab == "Clean" && PageClean.Content == null)
            PageClean.Content = new ZenCleanView();
        else if (tab == "Awake" && PageAwake.Content == null)
            PageAwake.Content = new ZenAwakeView(_awakeService, _settingsService);
        else if (tab == "Clip" && PageClip.Content == null)
            PageClip.Content = new ZenClipView(_clipService, _settingsService);
        else if (tab == "Screen" && PageScreen.Content == null)
            PageScreen.Content = new ZenScreenView(_screenService, _settingsService);
        else if (tab == "Pin" && PagePin.Content == null)
            PagePin.Content = new ZenPinView();
        else if (tab == "Audio" && PageAudio.Content == null)
            PageAudio.Content = new ZenAudioView();
        else if (tab == "Dim" && PageDim.Content == null)
            PageDim.Content = new ZenDimView(_getDimService());
        else if (tab == "Grid" && PageGrid.Content == null)
            PageGrid.Content = new ZenGridView();
        else if (tab == "Note" && PageNote.Content == null)
            PageNote.Content = new ZenNoteView(_getNoteService());
        else if (tab == "Snap" && PageSnap.Content == null)
            PageSnap.Content = new ZenSnapView();
        else if (tab == "Rename" && PageRename.Content == null)
            PageRename.Content = new ZenRenameView();
        else if (tab == "Color" && PageColor.Content == null)
            PageColor.Content = new ZenColorView(_getColorService());
        else if (tab == "Ocr" && PageOcr.Content == null)
            PageOcr.Content = new ZenOcrView();
        else if (tab == "Timer" && PageTimer.Content == null)
            PageTimer.Content = new ZenTimerView(_getTimerService());
        else if (tab == "Net" && PageNet.Content == null)
            PageNet.Content = new ZenNetView();
        else if (tab == "Qr" && PageQr.Content == null)
            PageQr.Content = new ZenQrView();
        else if (tab == "Dev" && PageDev.Content == null)
            PageDev.Content = new ZenDevView();
        else if (tab == "Pass" && PagePass.Content == null)
            PagePass.Content = new ZenPassView(_clipService);
        else if (tab == "Ruler" && PageRuler.Content == null)
            PageRuler.Content = new ZenRulerView();
        else if (tab == "Guard" && PageGuard.Content == null)
            PageGuard.Content = new ZenGuardView(_getGuardService());

        if (_gadgetPages.ContainsKey(tab))
        {
            _recentGadgetTabs.RemoveAll(t => t.Equals(tab, StringComparison.OrdinalIgnoreCase));
            _recentGadgetTabs.Add(tab);
            while (_recentGadgetTabs.Count > 2)
            {
                string evicted = _recentGadgetTabs[0];
                _recentGadgetTabs.RemoveAt(0);
                if (_gadgetPages.TryGetValue(evicted, out var oldPage))
                    oldPage.Content = null;
            }
        }

        SetNav(NavHome, tab == "Home");
        SetNav(NavPulse, tab == "Pulse");
        SetNav(NavLaunch, tab == "Launch");
        SetNav(NavTidy, tab == "Tidy");
        SetNav(NavEject, tab == "Eject");
        SetNav(NavClean, tab == "Clean");
        SetNav(NavAwake, tab == "Awake");
        SetNav(NavClip, tab == "Clip");
        SetNav(NavScreen, tab == "Screen");
        SetNav(NavPin, tab == "Pin");
        SetNav(NavAudio, tab == "Audio");
        SetNav(NavNote, tab == "Note");
        SetNav(NavSnap, tab == "Snap");
        SetNav(NavRename, tab == "Rename");
        SetNav(NavColor, tab == "Color");
        SetNav(NavOcr, tab == "Ocr");
        SetNav(NavTimer, tab == "Timer");
        SetNav(NavNet, tab == "Net");
        SetNav(NavQr, tab == "Qr");
        SetNav(NavProfiles, tab == "Profiles");
        SetNav(NavDim, tab == "Dim");
        SetNav(NavGrid, tab == "Grid");
        SetNav(NavDev, tab == "Dev");
        SetNav(NavPass, tab == "Pass");
        SetNav(NavRuler, tab == "Ruler");
        SetNav(NavGuard, tab == "Guard");
        SetNav(NavSettings, tab == "Settings");

        PulseVisibilityChanged?.Invoke(tab == "Pulse");
    }

    private static void SetNav(System.Windows.Controls.Button btn, bool active)
    {
        btn.Background = active ? NavActiveBg : TransparentBrush;
        btn.BorderBrush = active ? NavActiveBorder : TransparentBrush;
        btn.Foreground = active ? NavActiveFg : NavInactiveFg;
    }

    private static void SetPill(System.Windows.Controls.Button btn, bool active)
    {
        btn.Background = active ? PillActiveBg : PillInactiveBg;
        btn.BorderBrush = active ? PillActiveBorder : PillInactiveBorder;
        btn.Foreground = active ? TextWhite : NavInactiveFg;
    }

    public void SyncSettingsUi(ZenSettings s)
    {
        var order = s.GetNormalizedGadgetOrder();

        // 1. Reorder Sidebar gadget buttons (Favorites ★ section + optional regular list) & Home cards
        SidebarFavoritesPanel.Children.Clear();
        SidebarGadgetsPanel.Children.Clear();
        HomeCardsGrid.Children.Clear();
        bool anyEnabled = false;
        int favCount = 0;
        string homeQuery = (TxtHomeSearch?.Text ?? "").Trim();

        foreach (string key in order)
        {
            bool enabled = s.IsGadgetEnabled(key);
            if (enabled) anyEnabled = true;
            bool pinned = s.IsGadgetPinned(key);

            if (_navButtons.TryGetValue(key, out var navBtn))
            {
                navBtn.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
                if (enabled && pinned)
                {
                    SidebarFavoritesPanel.Children.Add(navBtn);
                    favCount++;
                }
                else
                {
                    SidebarGadgetsPanel.Children.Add(navBtn);
                }
            }

            if (_homeFavButtons.TryGetValue(key, out var favBtn))
            {
                favBtn.Content = pinned ? "★" : "☆";
                favBtn.Foreground = pinned ? BrushAmber : NavInactiveFg;
                favBtn.BorderBrush = pinned ? BrushAmber : PillInactiveBorder;
            }

            if (_homeCards.TryGetValue(key, out var card))
            {
                bool matchesFav = !_homeFavFilterOnly || pinned;
                bool matchesQuery = string.IsNullOrEmpty(homeQuery) ||
                    key.Contains(homeQuery, StringComparison.OrdinalIgnoreCase) ||
                    (GadgetMeta.TryGetValue(key, out var gm) &&
                     (gm.Title.Contains(homeQuery, StringComparison.OrdinalIgnoreCase) ||
                      gm.Desc.Contains(homeQuery, StringComparison.OrdinalIgnoreCase) ||
                      gm.TagText.Contains(homeQuery, StringComparison.OrdinalIgnoreCase)));

                card.Visibility = (enabled && matchesFav && matchesQuery) ? Visibility.Visible : Visibility.Collapsed;
                if (card.Visibility == Visibility.Visible)
                    HomeCardsGrid.Children.Add(card);
            }
        }

        SidebarFavEmptyHint.Visibility = favCount == 0 ? Visibility.Visible : Visibility.Collapsed;
        SidebarGadgetsPanel.Visibility = s.SidebarFavoritesOnly ? Visibility.Collapsed : Visibility.Visible;
        SidebarFavDivider.Visibility = s.SidebarFavoritesOnly ? Visibility.Collapsed : Visibility.Visible;
        ChkSidebarFavOnly.IsChecked = s.SidebarFavoritesOnly;
        BtnToggleSidebarFavOnly.Content = s.SidebarFavoritesOnly ? "絞込 ON" : "全表示";
        SetPill(BtnToggleSidebarFavOnly, s.SidebarFavoritesOnly);

        SetPill(BtnHomeFilterAll, !_homeFavFilterOnly);
        SetPill(BtnHomeFilterFav, _homeFavFilterOnly);

        bool pulseOn = s.IsGadgetEnabled("pulse");
        SideLiveStatusBox.Visibility = pulseOn ? Visibility.Visible : Visibility.Collapsed;
        PulseSettingsCard.Visibility = pulseOn ? Visibility.Visible : Visibility.Collapsed;

        HomeEmptyCard.Visibility = anyEnabled ? Visibility.Collapsed : Visibility.Visible;
        HomeCardsGrid.Visibility = anyEnabled ? Visibility.Visible : Visibility.Collapsed;

        // Release lazy UI content for disabled gadgets to free RAM immediately
        if (!s.IsGadgetEnabled("launch")) PageLaunch.Content = null;
        if (!s.IsGadgetEnabled("tidy")) PageTidy.Content = null;
        if (!s.IsGadgetEnabled("eject")) PageEject.Content = null;
        if (!s.IsGadgetEnabled("clean")) PageClean.Content = null;
        if (!s.IsGadgetEnabled("awake")) PageAwake.Content = null;
        if (!s.IsGadgetEnabled("clip")) PageClip.Content = null;
        if (!s.IsGadgetEnabled("screen")) PageScreen.Content = null;
        if (!s.IsGadgetEnabled("pin")) PagePin.Content = null;
        if (!s.IsGadgetEnabled("audio")) PageAudio.Content = null;
        if (!s.IsGadgetEnabled("note")) PageNote.Content = null;
        if (!s.IsGadgetEnabled("snap")) PageSnap.Content = null;
        if (!s.IsGadgetEnabled("rename")) PageRename.Content = null;
        if (!s.IsGadgetEnabled("color")) PageColor.Content = null;
        if (!s.IsGadgetEnabled("ocr")) PageOcr.Content = null;
        if (!s.IsGadgetEnabled("timer")) PageTimer.Content = null;
        if (!s.IsGadgetEnabled("net")) PageNet.Content = null;
        if (!s.IsGadgetEnabled("qr")) PageQr.Content = null;
        if (!s.IsGadgetEnabled("profiles")) PageProfiles.Content = null;
        if (!s.IsGadgetEnabled("dim")) PageDim.Content = null;
        if (!s.IsGadgetEnabled("grid")) PageGrid.Content = null;
        if (!s.IsGadgetEnabled("dev")) PageDev.Content = null;
        if (!s.IsGadgetEnabled("pass")) PagePass.Content = null;
        if (!s.IsGadgetEnabled("ruler")) PageRuler.Content = null;
        if (!s.IsGadgetEnabled("guard")) PageGuard.Content = null;

        // 2. Rebuild Settings Gadget Manager rows in custom order with Up/Down + Toggle
        RebuildGadgetManagerRows(s, order);

        // 3. Sync other settings pills
        bool isHub = s.PresentationMode == GadgetPresentationMode.UnifiedHub;
        SetPill(BtnModeHubQuick, isHub);
        SetPill(BtnModeStandaloneQuick, !isHub);
        SetPill(BtnSetModeHub, isHub);
        SetPill(BtnSetModeStandalone, !isHub);

        SetPill(BtnSetInt500, s.UpdateIntervalMs == 500);
        SetPill(BtnSetInt1000, s.UpdateIntervalMs == 1000);
        SetPill(BtnSetInt2000, s.UpdateIntervalMs == 2000);
        SetPill(BtnSetInt3000, s.UpdateIntervalMs == 3000);

        SetPill(BtnSetIconBar, s.TrayIconMode == TrayIconMode.TriBar);
        SetPill(BtnSetIconCpu, s.TrayIconMode == TrayIconMode.CpuBadge);
        SetPill(BtnSetIconRing, s.TrayIconMode == TrayIconMode.LoadRing);

        SetPill(BtnSetCard, s.WidgetLayout == WidgetLayoutMode.Card);
        SetPill(BtnSetSlim, s.WidgetLayout == WidgetLayoutMode.SlimBar);

        _suppressSlider = true;
        SldSetOpacity.Value = Math.Clamp(s.WidgetOpacity, 0.40, 1.0);
        _suppressSlider = false;
        ChkSetAutoStart.IsChecked = s.AutoStart;

        ChkWatchdog.IsChecked = s.WatchdogEnabled;
        TxtAlertGpu.Text = s.AlertGpuTempC.ToString();
        TxtAlertCpu.Text = s.AlertCpuTempC.ToString();
        TxtAlertDisk.Text = s.AlertDiskFreePercent.ToString();

        ChkHotkeys.IsChecked = s.HotkeysEnabled;
        TxtHkPalette.Text = s.HotkeyPalette;
        TxtHkBlackout.Text = s.HotkeyBlackout;
        TxtHkAudio.Text = s.HotkeyAudioCycle;
        TxtHkClip.Text = s.HotkeyClip;
        TxtHkOcr.Text = s.HotkeyOcr;
        TxtHkColor.Text = s.HotkeyColor;

        ApplySidebarSubtitles(s.ShowSidebarSubtitles);
    }

    private void ApplySidebarSubtitles(bool show)
    {
        var vis = show ? Visibility.Visible : Visibility.Collapsed;
        var pad = show ? new Thickness(11, 6, 11, 6) : new Thickness(12, 8.5, 12, 8.5);
        foreach (var tb in _sidebarSubtitles) tb.Visibility = vis;
        foreach (var btn in _navButtons.Values) btn.Padding = pad;

        ChkSidebarSubtitles.IsChecked = show;
        BtnToggleSidebarSub.Content = show ? "概要 ON" : "概要 OFF";
        SetPill(BtnToggleSidebarSub, show);
    }

    private void BtnToggleSidebarSub_Click(object sender, RoutedEventArgs e)
    {
        _settingsService.Current.ShowSidebarSubtitles = !_settingsService.Current.ShowSidebarSubtitles;
        _settingsService.Save();
        ApplySidebarSubtitles(_settingsService.Current.ShowSidebarSubtitles);
    }

    private void ChkSidebarSubtitles_Click(object sender, RoutedEventArgs e)
    {
        _settingsService.Current.ShowSidebarSubtitles = ChkSidebarSubtitles.IsChecked == true;
        _settingsService.Save();
        ApplySidebarSubtitles(_settingsService.Current.ShowSidebarSubtitles);
    }

    private void BtnToggleSidebarFavOnly_Click(object sender, RoutedEventArgs e)
    {
        _settingsService.Current.SidebarFavoritesOnly = !_settingsService.Current.SidebarFavoritesOnly;
        _settingsService.Save();
        SyncSettingsUi(_settingsService.Current);
    }

    private void ChkSidebarFavOnly_Click(object sender, RoutedEventArgs e)
    {
        _settingsService.Current.SidebarFavoritesOnly = ChkSidebarFavOnly.IsChecked == true;
        _settingsService.Save();
        SyncSettingsUi(_settingsService.Current);
    }

    private void TxtHomeSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded) SyncSettingsUi(_settingsService.Current);
    }

    private void BtnHomeFilter_Click(object sender, RoutedEventArgs e)
    {
        _homeFavFilterOnly = ReferenceEquals(sender, BtnHomeFilterFav);
        SyncSettingsUi(_settingsService.Current);
    }

    private void RebuildGadgetManagerRows(ZenSettings s, List<string> order)
    {
        GadgetManagerRows.Children.Clear();
        var toggleStyle = (Style)FindResource("ZenToggleSwitchStyle");
        var iconBtnStyle = (Style)FindResource("IconButtonStyle");

        for (int i = 0; i < order.Count; i++)
        {
            string key = order[i];
            if (!GadgetMeta.TryGetValue(key, out var meta)) continue;

            var grid = new Grid { Margin = new Thickness(0, 0, 0, i < order.Count - 1 ? 7 : 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var titleRow = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
            titleRow.Children.Add(new TextBlock { Text = meta.Title, Foreground = TextWhite, FontSize = 12.5, FontWeight = FontWeights.SemiBold });

            var badge = new Border
            {
                CornerRadius = new CornerRadius(5),
                Background = Freeze(Color.FromArgb(34, meta.TagColor.R, meta.TagColor.G, meta.TagColor.B)),
                Padding = new Thickness(6, 1, 6, 1),
                Margin = new Thickness(7, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = meta.TagText, Foreground = Freeze(meta.TagColor), FontSize = 9.5, FontWeight = FontWeights.SemiBold }
            };
            titleRow.Children.Add(badge);
            left.Children.Add(titleRow);
            left.Children.Add(new TextBlock { Text = meta.Desc, Foreground = NavInactiveFg, FontSize = 10.5 });
            Grid.SetColumn(left, 0);
            grid.Children.Add(left);

            var right = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            string capturedKey = key;
            bool isPinned = s.IsGadgetPinned(key);
            var btnPinFav = new System.Windows.Controls.Button
            {
                Style = iconBtnStyle,
                Width = 24,
                Height = 24,
                Margin = new Thickness(0, 0, 4, 0),
                ToolTip = isPinned ? "お気に入りピン解除" : "サイドバー最上部に ★ ピン留め",
                Content = new TextBlock
                {
                    Text = isPinned ? "★" : "☆",
                    FontSize = 13,
                    Foreground = isPinned ? BrushAmber : NavInactiveFg,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            btnPinFav.Click += (_, _) => GadgetPinnedChanged?.Invoke(capturedKey, !isPinned);

            var btnUp = new System.Windows.Controls.Button
            {
                Style = iconBtnStyle,
                Width = 24,
                Height = 24,
                Margin = new Thickness(0, 0, 2, 0),
                IsEnabled = i > 0,
                Opacity = i > 0 ? 1.0 : 0.3,
                ToolTip = "上へ移動",
                Content = CreateArrowPath("M 2,7 L 5,3 L 8,7")
            };
            btnUp.Click += (_, _) => GadgetOrderMoveRequested?.Invoke(capturedKey, -1);

            var btnDown = new System.Windows.Controls.Button
            {
                Style = iconBtnStyle,
                Width = 24,
                Height = 24,
                Margin = new Thickness(0, 0, 8, 0),
                IsEnabled = i < order.Count - 1,
                Opacity = i < order.Count - 1 ? 1.0 : 0.3,
                ToolTip = "下へ移動",
                Content = CreateArrowPath("M 2,3 L 5,7 L 8,3")
            };
            btnDown.Click += (_, _) => GadgetOrderMoveRequested?.Invoke(capturedKey, +1);

            var toggle = new System.Windows.Controls.CheckBox
            {
                Style = toggleStyle,
                IsChecked = s.IsGadgetEnabled(key),
                VerticalAlignment = VerticalAlignment.Center
            };
            toggle.Click += (_, _) => GadgetEnabledChanged?.Invoke(capturedKey, toggle.IsChecked == true);

            right.Children.Add(btnPinFav);
            right.Children.Add(btnUp);
            right.Children.Add(btnDown);
            right.Children.Add(toggle);
            Grid.SetColumn(right, 1);
            grid.Children.Add(right);

            GadgetManagerRows.Children.Add(grid);

            if (i < order.Count - 1)
                GadgetManagerRows.Children.Add(new System.Windows.Shapes.Rectangle { Height = 1, Fill = DividerBrush, Margin = new Thickness(0, 0, 0, 7) });
        }
    }

    private static Path CreateArrowPath(string geometry) => new()
    {
        Width = 10,
        Height = 10,
        Stretch = Stretch.Uniform,
        Stroke = NavInactiveFg,
        StrokeThickness = 1.6,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        StrokeLineJoin = PenLineJoin.Round,
        Data = Geometry.Parse(geometry)
    };

    public void UpdateSnapshot(SystemSnapshot snap)
    {
        _lastSnapshot = snap;
        SideCpu.Text = $"{snap.CpuPercent:0}%";
        SideMem.Text = $"{snap.MemoryPercent:0}%";
        SideGpu.Text = snap.GpuAvailable
            ? (snap.GpuTempC.HasValue ? $"{snap.GpuPercent:0}% {snap.GpuTempC:0}°C" : $"{snap.GpuPercent:0}%")
            : "—";
        HomeHealthBadge.Text = snap.HealthLabel;

        if (PagePulse.Visibility != Visibility.Visible) return;

        // Health & Battery
        TxtHubHealth.Text = snap.HealthLabel;
        if (snap.HealthLabel == "高負荷")
        {
            TxtHubHealth.Foreground = BrushRed;
            HubHealthBadge.Background = HealthHighBg;
            HubHealthBadge.BorderBrush = HealthHighBorder;
        }
        else if (snap.HealthLabel == "やや高負荷")
        {
            TxtHubHealth.Foreground = BrushAmber;
            HubHealthBadge.Background = HealthWarnBg;
            HubHealthBadge.BorderBrush = HealthWarnBorder;
        }
        else
        {
            TxtHubHealth.Foreground = BrushGreen;
            HubHealthBadge.Background = HealthOkBg;
            HubHealthBadge.BorderBrush = HealthOkBorder;
        }

        if (snap.HasBattery)
        {
            HubBatteryBadge.Visibility = Visibility.Visible;
            TxtHubBattery.Text = snap.IsCharging ? $"充電 {snap.BatteryPercent}%" : $"残 {snap.BatteryPercent}%";
        }
        else HubBatteryBadge.Visibility = Visibility.Collapsed;

        HubPulseSub.Text = $"{snap.CpuName} · 稼働 {FormatHelper.FormatUptime(snap.Uptime)} · プロセス {snap.ProcessCount}";

        // CPU
        HubCpuName.Text = snap.CpuName;
        HubGaugeCpu.Value = snap.CpuPercent;
        HubCpuClock.Text = snap.CpuClockGhz > 0 ? $"{snap.CpuClockGhz:0.00} GHz" : "— GHz";
        HubCpuCores.Text = $"{snap.LogicalCores} スレッド";
        HubChartCpu.Values = snap.CpuHistory;
        if (snap.CpuTempC.HasValue)
        {
            HubCpuTemp.Text = $"{snap.CpuTempC:0}°C";
            HubCpuTemp.Foreground = TempBrush(snap.CpuTempC.Value);
            HubCpuTempPill.ToolTip = $"CPU温度 ({snap.CpuTempSource})";
        }
        else
        {
            HubCpuTemp.Text = "—";
            HubCpuTemp.Foreground = NavInactiveFg;
        }

        // Memory
        HubGaugeMem.Value = snap.MemoryPercent;
        HubMemTotal.Text = $"{snap.MemoryTotalGb:0.0} GB 実装";
        HubMemAvail.Text = $"空き {snap.MemoryAvailableGb:0.0}G";
        HubMemUsed.Text = $"{snap.MemoryUsedGb:0.1} / {snap.MemoryTotalGb:0.0} GB";
        HubMemCommit.Text = $"コミット {snap.CommitUsedGb:0.1}/{snap.CommitLimitGb:0.0}G";
        HubChartMem.Values = snap.MemoryHistory;

        // GPU
        if (snap.GpuAvailable)
        {
            HubGpuName.Text = snap.GpuName;
            HubGaugeGpu.Value = snap.GpuPercent;
            HubGpuVram.Text = snap.GpuVramTotalGb > 0
                ? $"VRAM {snap.GpuVramUsedGb:0.1}/{snap.GpuVramTotalGb:0.0}G"
                : $"VRAM {snap.GpuVramUsedGb:0.1}G";
            if (snap.GpuPowerWatts.HasValue || snap.GpuFanPercent.HasValue)
            {
                string p = snap.GpuPowerWatts.HasValue ? $"{snap.GpuPowerWatts:0}W" : "—";
                string f = snap.GpuFanPercent.HasValue ? $" · Fan {snap.GpuFanPercent}%" : "";
                HubGpuPower.Text = $"{p}{f}";
            }
            else HubGpuPower.Text = string.IsNullOrEmpty(snap.GpuSource) ? "—" : $"{snap.GpuSource} 計測";

            if (snap.GpuTempC.HasValue)
            {
                HubGpuTemp.Text = $"{snap.GpuTempC:0}°C";
                HubGpuTemp.Foreground = TempBrush(snap.GpuTempC.Value);
            }
            else
            {
                HubGpuTemp.Text = "—";
                HubGpuTemp.Foreground = NavInactiveFg;
            }
            HubChartGpu.Values = snap.GpuHistory;
        }
        else
        {
            HubGpuName.Text = "未検出";
            HubGaugeGpu.Value = 0;
            HubGpuTemp.Text = "—";
            HubGpuVram.Text = "VRAM —";
            HubGpuPower.Text = "—";
            HubChartGpu.Values = null;
        }

        // Network
        HubNetName.Text = snap.NetworkAdapterName;
        HubNetDown.Text = FormatHelper.FormatSpeed(snap.NetDownBytesPerSec);
        HubNetUp.Text = FormatHelper.FormatSpeed(snap.NetUpBytesPerSec);
        HubNetSessionDown.Text = $"計 {FormatHelper.FormatBytes(snap.NetSessionDownBytes)}";
        HubNetSessionUp.Text = $"計 {FormatHelper.FormatBytes(snap.NetSessionUpBytes)}";
        HubChartNet.Values = snap.NetDownHistoryKb;
        HubChartNet.SecondaryValues = snap.NetUpHistoryKb;

        // Disk & Drives
        HubDiskActive.Text = $"稼働 {snap.DiskActivePercent:0}%";
        HubDiskRead.Text = FormatHelper.FormatSpeed(snap.DiskReadBytesPerSec);
        HubDiskWrite.Text = FormatHelper.FormatSpeed(snap.DiskWriteBytesPerSec);
        HubChartDisk.Values = snap.DiskHistory;

        var driveRows = new List<HubDriveRowVm>(snap.Drives.Count);
        foreach (var d in snap.Drives)
        {
            double pct = d.UsagePercent;
            driveRows.Add(new HubDriveRowVm
            {
                HeaderText = $"{d.Name} ({d.Label})",
                PercentText = $"{pct:0}%",
                DetailText = $"空き {d.FreeGb:0.0} GB / 全 {d.TotalGb:0.0} GB",
                BarWidth = Math.Clamp(pct / 100.0, 0, 1) * 185.0,
                BarBrush = pct >= 92 ? BrushRed : (pct >= 80 ? BrushAmber : BrushGreen)
            });
        }
        HubDriveList.ItemsSource = driveRows;

        RenderHubProcesses(snap);
    }

    private void RenderHubProcesses(SystemSnapshot snap)
    {
        var list = _hubProcSortByMemory ? snap.TopMemoryProcesses : snap.TopCpuProcesses;
        double maxMem = Math.Max(256.0, list.Count > 0 ? list.Max(p => p.MemoryMb) : 256.0);
        var rows = new List<HubProcRowVm>(list.Count);
        foreach (var p in list)
        {
            double ratio = _hubProcSortByMemory
                ? Math.Clamp(p.MemoryMb / maxMem, 0, 1)
                : Math.Clamp(p.CpuPercent / 100.0, 0, 1);
            rows.Add(new HubProcRowVm
            {
                Name = p.Name,
                CpuText = $"{p.CpuPercent:0.0}%",
                MemText = p.MemoryMb >= 1024 ? $"{p.MemoryMb / 1024.0:0.00} GB" : $"{p.MemoryMb:0} MB",
                BarWidth = Math.Max(4, ratio * 285.0),
                BarBrush = _hubProcSortByMemory ? BrushMem : (p.CpuPercent >= 50 ? BrushAmber : BrushCpu)
            });
        }
        HubProcessList.ItemsSource = rows;
    }

    private void UpdateHubProcSortButtons()
    {
        SetPill(BtnHubProcCpu, !_hubProcSortByMemory);
        SetPill(BtnHubProcMem, _hubProcSortByMemory);
    }

    private static Brush TempBrush(double c) => c >= 82 ? BrushRed : (c >= 70 ? BrushAmber : BrushGreen);

    private void BtnHubProcSort_Click(object sender, RoutedEventArgs e)
    {
        _hubProcSortByMemory = ReferenceEquals(sender, BtnHubProcMem);
        UpdateHubProcSortButtons();
        if (_lastSnapshot != null) RenderHubProcesses(_lastSnapshot);
    }

    private void BtnHubOpenTaskMgr_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true }); } catch { }
    }

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button b && b.Tag is string tab)
            SelectTab(tab);
    }

    private void BtnOpenStandalone_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button b && b.Tag is string key)
            OpenGadgetStandaloneRequested?.Invoke(key);
    }

    private void BtnHomeToggleWidget_Click(object sender, RoutedEventArgs e) => ToggleWidgetRequested?.Invoke(!_settingsService.Current.ShowMiniWidget);
    private void BtnHomeToggleAwake_Click(object sender, RoutedEventArgs e) => _awakeService.ToggleQuick();
    private void BtnHomeBlackoutAll_Click(object sender, RoutedEventArgs e) => _screenService.BlackoutAll();
    private void BtnOpenFlyout_Click(object sender, RoutedEventArgs e) => OpenPulseFlyoutRequested?.Invoke();

    private void BtnPresMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button b && int.TryParse(b.Tag?.ToString(), out int m))
            PresentationModeChanged?.Invoke((GadgetPresentationMode)m);
    }

    private void BtnInterval_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button b && int.TryParse(b.Tag?.ToString(), out int ms))
            UpdateIntervalChanged?.Invoke(ms);
    }

    private void BtnIconMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button b && int.TryParse(b.Tag?.ToString(), out int m))
            TrayIconModeChanged?.Invoke((TrayIconMode)m);
    }

    private void BtnWidgetLayout_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button b && int.TryParse(b.Tag?.ToString(), out int l))
            WidgetLayoutChanged?.Invoke((WidgetLayoutMode)l);
    }

    private void SldSetOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_suppressSlider) WidgetOpacityChanged?.Invoke(Math.Round(e.NewValue, 2));
    }

    private void ChkSetAutoStart_Click(object sender, RoutedEventArgs e) => AutoStartChanged?.Invoke(ChkSetAutoStart.IsChecked == true);

    private void Watchdog_SaveClick(object sender, RoutedEventArgs e)
    {
        var s = _settingsService.Current;
        s.WatchdogEnabled = ChkWatchdog.IsChecked == true;
        if (int.TryParse(TxtAlertGpu.Text, out int g)) s.AlertGpuTempC = Math.Clamp(g, 40, 115);
        if (int.TryParse(TxtAlertCpu.Text, out int c)) s.AlertCpuTempC = Math.Clamp(c, 40, 115);
        if (int.TryParse(TxtAlertDisk.Text, out int d)) s.AlertDiskFreePercent = Math.Clamp(d, 1, 50);
        _settingsService.Save();
        TxtAlertGpu.Text = s.AlertGpuTempC.ToString();
        TxtAlertCpu.Text = s.AlertCpuTempC.ToString();
        TxtAlertDisk.Text = s.AlertDiskFreePercent.ToString();
        TxtWatchdogSaved.Text = s.WatchdogEnabled
            ? $"保存しました（GPU≥{s.AlertGpuTempC}℃ / CPU≥{s.AlertCpuTempC}℃ / 空き≤{s.AlertDiskFreePercent}%）"
            : "見張りアラートを OFF にして保存しました。";
        TxtWatchdogSaved.Visibility = Visibility.Visible;
    }

    private async void BtnCheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        BtnCheckUpdate.IsEnabled = false;
        UpdateStatusBar.Visibility = Visibility.Visible;
        BtnApplyUpdate.Visibility = Visibility.Collapsed;
        BtnOpenRelease.Visibility = Visibility.Collapsed;
        TxtUpdateStatus.Foreground = NavInactiveFg;
        TxtUpdateStatus.Text = "GitHub Releases を確認中…";

        var res = await GitHubUpdateChecker.CheckLatestAsync("4.1.1");
        _lastUpdateCheck = res;
        _latestReleaseUrl = res.ReleaseUrl;
        TxtUpdateStatus.Text = res.Message;
        TxtUpdateStatus.Foreground = res.HasUpdate ? BrushAmber : (res.Success ? BrushGreen : BrushRed);
        BtnApplyUpdate.Visibility = res.HasUpdate && (!string.IsNullOrEmpty(res.LiteAssetUrl) || !string.IsNullOrEmpty(res.ZipAssetUrl))
            ? Visibility.Visible
            : Visibility.Collapsed;
        BtnOpenRelease.Visibility = res.Success ? Visibility.Visible : Visibility.Collapsed;
        BtnCheckUpdate.IsEnabled = true;
    }

    private async void BtnApplyUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_lastUpdateCheck == null || !_lastUpdateCheck.HasUpdate) return;
        BtnApplyUpdate.IsEnabled = false;
        BtnCheckUpdate.IsEnabled = false;
        TxtUpdateStatus.Foreground = BrushCpu;

        var progress = new Progress<(int Percent, string Status)>(p =>
        {
            TxtUpdateStatus.Text = p.Status;
        });

        var staged = await GitHubUpdateChecker.DownloadAndStageUpdateAsync(_lastUpdateCheck, progress);
        if (!staged.Success)
        {
            TxtUpdateStatus.Foreground = BrushRed;
            TxtUpdateStatus.Text = staged.Message;
            BtnApplyUpdate.IsEnabled = true;
            BtnCheckUpdate.IsEnabled = true;
            return;
        }

        TxtUpdateStatus.Foreground = BrushGreen;
        TxtUpdateStatus.Text = $"{staged.Message} — 入れ替えて再起動しています…";

        if (GitHubUpdateChecker.LaunchStagedReplacer(staged, Environment.ProcessId, "--hub"))
        {
            ExitRequested?.Invoke();
        }
        else
        {
            TxtUpdateStatus.Foreground = BrushRed;
            TxtUpdateStatus.Text = "更新ランチャーの起動に失敗しました。";
            BtnApplyUpdate.IsEnabled = true;
            BtnCheckUpdate.IsEnabled = true;
        }
    }

    private void Hotkeys_SaveClick(object sender, RoutedEventArgs e)
    {
        var s = _settingsService.Current;
        s.HotkeysEnabled = ChkHotkeys.IsChecked == true;
        s.HotkeyPalette = (TxtHkPalette.Text ?? "").Trim();
        s.HotkeyBlackout = (TxtHkBlackout.Text ?? "").Trim();
        s.HotkeyAudioCycle = (TxtHkAudio.Text ?? "").Trim();
        s.HotkeyClip = (TxtHkClip.Text ?? "").Trim();
        s.HotkeyOcr = (TxtHkOcr.Text ?? "").Trim();
        s.HotkeyColor = (TxtHkColor.Text ?? "").Trim();
        _settingsService.Save();
        HotkeysConfigChanged?.Invoke();
        TxtHotkeysSaved.Text = s.HotkeysEnabled ? "ホットキーを適用しました" : "グローバルホットキーを OFF にしました";
    }

    private void BtnExportBackup_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            FileName = $"ZenGadgets_Backup_{DateTime.Now:yyyyMMdd}.json",
            Filter = "Zen Gadgets バックアップ (*.json)|*.json",
            DefaultExt = ".json"
        };
        if (dlg.ShowDialog() == true)
        {
            var (_, _, msg) = ConfigBackupService.ExportToFile(_settingsService.DataDirectory, dlg.FileName);
            TxtBackupStatus.Text = msg;
        }
    }

    private void BtnImportBackup_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = "Zen Gadgets バックアップ (*.json)|*.json|すべてのファイル (*.*)|*.*"
        };
        if (dlg.ShowDialog() == true)
        {
            var (ok, _, msg) = ConfigBackupService.ImportFromFile(_settingsService.DataDirectory, dlg.FileName);
            TxtBackupStatus.Text = msg;
            if (ok) ConfigRestored?.Invoke();
        }
    }

    private void BtnTitlePalette_Click(object sender, RoutedEventArgs e) => OpenPaletteRequested?.Invoke();

    private void BtnOpenRelease_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(_latestReleaseUrl) { UseShellExecute = true }); } catch { }
    }

    private void BtnExit_Click(object sender, RoutedEventArgs e) => ExitRequested?.Invoke();
    private void BtnMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void BtnMaximize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void BtnCloseToTray_Click(object sender, RoutedEventArgs e) => Close();
}
