using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Windows;
using ZenGadgets.Cli;
using ZenGadgets.FileTidy;
using ZenGadgets.Gadgets.Audio;
using ZenGadgets.Gadgets.Awake;
using ZenGadgets.Gadgets.Clean;
using ZenGadgets.Gadgets.Clip;
using ZenGadgets.Gadgets.ColorPicker;
using ZenGadgets.Gadgets.Eject;
using ZenGadgets.Gadgets.Launch;
using ZenGadgets.Gadgets.Net;
using ZenGadgets.Gadgets.Note;
using ZenGadgets.Gadgets.Ocr;
using ZenGadgets.Gadgets.Pin;
using ZenGadgets.Gadgets.Qr;
using ZenGadgets.Gadgets.Rename;
using ZenGadgets.Gadgets.Screen;
using ZenGadgets.Gadgets.Snap;
using ZenGadgets.Gadgets.FocusTimer;
using ZenGadgets.Models;
using ZenGadgets.Native;
using ZenGadgets.Services;
using ZenGadgets.Views;
using Application = System.Windows.Application;
using Clipboard = System.Windows.Clipboard;

namespace ZenGadgets;

public partial class App : Application
{
    private const string SingleInstanceMutexName = "ZenGadgets_SingleInstance_Mutex_v1";

    private Mutex? _instanceMutex;
    private CancellationTokenSource? _ipcCts;

    private ZenSettingsService? _settingsService;
    private TelemetryService? _telemetry;
    private ZenAwakeService? _awakeService;
    private ZenClipService? _clipService;
    private ZenScreenService? _screenService;
    private ZenLaunchService? _launchService;
    private ZenNoteService? _noteService;
    private ZenColorService? _colorService;
    private ZenTimerService? _timerService;
    private GlobalHotkeyService? _hotkeys;
    private WatchdogMonitor? _watchdog;
    private TrayIconService? _tray;
    private MiniWidgetWindow? _widget;

    // Lazy windows
    private DashboardPopup? _dashboard;
    private ZenHubWindow? _hub;
    private ZenPaletteWindow? _palette;
    private readonly Dictionary<string, StandaloneGadgetWindow> _standaloneWindows = new(StringComparer.OrdinalIgnoreCase);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 1. Headless AI-agent / script CLI mode (zero GUI created, exits immediately with stdout & exit code)
        if (ZenCliHandler.IsCliInvocation(e.Args))
        {
            int code = ZenCliHandler.Execute(e.Args);
            Shutdown(code);
            return;
        }

        string requestedCommand = ParseGuiCommand(e.Args);

        _instanceMutex = new Mutex(true, SingleInstanceMutexName, out bool isNew);
        if (!isNew)
        {
            TrySendIpcCommand(requestedCommand == "minimized" ? "hub" : requestedCommand);
            Shutdown();
            return;
        }

        _settingsService = new ZenSettingsService();
        var settings = _settingsService.Load();

        _telemetry = new TelemetryService();
        _awakeService = new ZenAwakeService(settings.AwakeKeepDisplayOn);
        _clipService = new ZenClipService(
            _settingsService.DataDirectory,
            settings.IsGadgetEnabled("clip") && settings.ClipMonitorEnabled,
            settings.ClipMaxHistory);
        _screenService = new ZenScreenService(_settingsService);
        _hotkeys = new GlobalHotkeyService();
        _watchdog = new WatchdogMonitor();
        _tray = new TrayIconService(settings);

        WireCoreEvents(settings);
        ApplyGlobalHotkeys(settings);
        StartIpcServer();

        _telemetry.SnapshotUpdated += OnSnapshotUpdated;
        if (settings.IsGadgetEnabled("pulse"))
        {
            if (settings.ShowMiniWidget)
                EnsureWidget().Show();
            _telemetry.Start(settings.UpdateIntervalMs);
        }

        HandleIpcCommand(requestedCommand);

        _ = Task.Delay(2500).ContinueWith(_ =>
        {
            bool anyHeavyUi = Dispatcher.Invoke(() => (_hub?.IsVisible == true) || (_dashboard?.IsVisible == true));
            Win32Native.TrimMemory(aggressive: !anyHeavyUi);
        });
    }

    private static string ParseGuiCommand(string[] args)
    {
        foreach (string raw in args)
        {
            string a = raw.Trim().ToLowerInvariant();
            if (a == "--minimized") return "minimized";
            if (a == "--hub") return "hub";
            if (a == "--palette") return "palette";
            if (a == "--blackout") return "blackout";
            if (a is "--gadget=pulse" or "--gadget=pulsetray" or "--pulse" or "--pulsetray") return "pulse";
            if (a is "--gadget=launch" or "--launch") return "launch";
            if (a is "--gadget=tidy" or "--gadget=filetidy" or "--tidy" or "--filetidy") return "tidy";
            if (a is "--gadget=eject" or "--eject") return "eject";
            if (a is "--gadget=clean" or "--clean") return "clean";
            if (a is "--gadget=awake" or "--awake") return "awake";
            if (a is "--gadget=clip" or "--clip") return "clip";
            if (a is "--gadget=screen" or "--screen") return "screen";
            if (a is "--gadget=pin" or "--pin") return "pin";
            if (a is "--gadget=audio" or "--audio") return "audio";
            if (a is "--gadget=note" or "--note") return "note";
            if (a is "--gadget=snap" or "--snap") return "snap";
            if (a is "--gadget=rename" or "--rename") return "rename";
            if (a is "--gadget=color" or "--color") return "color";
            if (a is "--gadget=ocr" or "--ocr") return "ocr";
            if (a is "--gadget=timer" or "--timer") return "timer";
            if (a is "--gadget=net" or "--net") return "net";
            if (a is "--gadget=qr" or "--qr") return "qr";
        }
        return "default";
    }

    private static void TrySendIpcCommand(string command)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", ZenCliHandler.IpcPipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            client.Connect(600);
            var utf8NoBom = new UTF8Encoding(false);
            using var writer = new StreamWriter(client, utf8NoBom, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(client, utf8NoBom, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
            writer.WriteLine(command);
            using var cts = new CancellationTokenSource(1500);
            _ = reader.ReadLineAsync(cts.Token).AsTask().GetAwaiter().GetResult();
        }
        catch { }
    }

    private void StartIpcServer()
    {
        _ipcCts = new CancellationTokenSource();
        var ct = _ipcCts.Token;
        var utf8NoBom = new UTF8Encoding(false);
        Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(
                        ZenCliHandler.IpcPipeName,
                        PipeDirection.InOut,
                        1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(ct);
                    using var reader = new StreamReader(server, utf8NoBom, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
                    using var writer = new StreamWriter(server, utf8NoBom, leaveOpen: true) { AutoFlush = true };

                    string? cmd = await reader.ReadLineAsync(ct);
                    string reply = "OK";
                    if (!string.IsNullOrWhiteSpace(cmd))
                    {
                        reply = await Dispatcher.InvokeAsync(() => HandleIpcCommand(cmd.Trim().TrimStart('\uFEFF')));
                    }
                    await writer.WriteLineAsync(reply);
                    await writer.FlushAsync(ct);
                }
                catch (OperationCanceledException) { break; }
                catch { await Task.Delay(250, ct); }
            }
        }, ct);
    }

    private string HandleIpcCommand(string cmd)
    {
        if (_settingsService == null) return "NOT_READY";

        if (cmd.StartsWith("awake-on:", StringComparison.OrdinalIgnoreCase))
        {
            int mins = int.TryParse(cmd["awake-on:".Length..], out int m) ? m : 0;
            _awakeService?.Enable(mins > 0 ? TimeSpan.FromMinutes(mins) : null);
            return _awakeService?.StatusSummary ?? "ON";
        }
        if (cmd == "awake-off")
        {
            _awakeService?.Disable();
            return _awakeService?.StatusSummary ?? "OFF";
        }
        if (cmd == "awake-status")
        {
            return _awakeService?.StatusSummary ?? "OFF";
        }
        if (cmd.StartsWith("screen-blackout:", StringComparison.OrdinalIgnoreCase))
        {
            string mon = cmd["screen-blackout:".Length..].Trim();
            var sc = System.Windows.Forms.Screen.AllScreens.FirstOrDefault(s =>
                s.DeviceName.Equals(mon, StringComparison.OrdinalIgnoreCase) ||
                s.DeviceName.EndsWith(mon, StringComparison.OrdinalIgnoreCase));
            if (sc == null) return $"Monitor not found: {mon}";
            _screenService?.BlackoutMonitor(sc.DeviceName, sc.Bounds);
            return $"Blacked out {sc.DeviceName}";
        }
        if (cmd.StartsWith("screen-wake:", StringComparison.OrdinalIgnoreCase))
        {
            string mon = cmd["screen-wake:".Length..].Trim();
            var sc = System.Windows.Forms.Screen.AllScreens.FirstOrDefault(s =>
                s.DeviceName.Equals(mon, StringComparison.OrdinalIgnoreCase) ||
                s.DeviceName.EndsWith(mon, StringComparison.OrdinalIgnoreCase));
            _screenService?.WakeMonitor(sc?.DeviceName ?? mon);
            return $"Woke {mon}";
        }
        if (cmd == "screen-status")
        {
            var devs = _screenService?.GetBlackedOutDevices() ?? Array.Empty<string>();
            return devs.Count == 0 ? "NONE" : string.Join("|", devs);
        }
        if (cmd == "screen-wake-all")
        {
            _screenService?.WakeAll();
            return "All screens woken";
        }
        if (cmd == "screen-save-layout")
        {
            int n = _screenService?.LayoutGuard.CaptureSnapshot() ?? 0;
            return $"Saved {n} window positions";
        }
        if (cmd == "screen-restore-layout")
        {
            int n = _screenService?.LayoutGuard.RestoreSnapshot() ?? 0;
            return $"Restored {n} window positions";
        }
        if (cmd.StartsWith("gadget-toggle:", StringComparison.OrdinalIgnoreCase))
        {
            var parts = cmd.Split(':');
            if (parts.Length == 3)
            {
                SetGadgetEnabled(parts[1], parts[2] == "1");
                return $"{parts[1]}={(parts[2] == "1" ? "ON" : "OFF")}";
            }
        }
        if (cmd == "reload-settings")
        {
            _settingsService.Load();
            SyncAllUi();
            return "Settings reloaded";
        }
        if (cmd == "reload-launch")
        {
            _launchService?.Reload();
            return "Launch items reloaded";
        }
        if (cmd == "reload-clip")
        {
            _clipService?.Reload();
            return "Clip items reloaded";
        }
        if (cmd == "reload-note")
        {
            _noteService?.Reload();
            return "Notes reloaded";
        }
        if (cmd == "reload-all")
        {
            ReloadAllServices();
            return "All configs reloaded";
        }
        if (cmd.StartsWith("timer-start:", StringComparison.OrdinalIgnoreCase))
        {
            var parts = cmd["timer-start:".Length..].Split('|');
            double mins = double.TryParse(parts[0], out double m) ? m : 3;
            string lbl = parts.Length > 1 ? parts[1] : $"{mins:0.#}分タイマー";
            var ts = EnsureTimerService();
            ts.StartCountdown(TimeSpan.FromMinutes(Math.Max(0.1, mins)), lbl);
            return ts.StatusSummary;
        }
        if (cmd == "timer-pomodoro")
        {
            var ts = EnsureTimerService();
            ts.StartPomodoro(25, 5);
            return ts.StatusSummary;
        }
        if (cmd == "timer-stop")
        {
            _timerService?.Reset();
            return "STOPPED";
        }
        if (cmd == "timer-status")
        {
            return _timerService?.StatusSummary ?? "待機中";
        }

        switch (cmd)
        {
            case "minimized": return "OK";
            case "palette":
                SummonPalette();
                return "OK";
            case "pulse":
                if (_settingsService.Current.IsGadgetEnabled("pulse"))
                    EnsureDashboard().ShowAnchoredNearTray();
                else
                    OpenHub("Settings");
                return "OK";
            case "launch":
            case "tidy":
            case "eject":
            case "clean":
            case "awake":
            case "clip":
            case "screen":
            case "pin":
            case "audio":
            case "note":
            case "snap":
            case "rename":
            case "color":
            case "ocr":
            case "timer":
            case "net":
            case "qr":
                OpenGadget(cmd);
                return "OK";
            case "blackout":
                if (_settingsService.Current.IsGadgetEnabled("screen"))
                    _screenService?.BlackoutAll();
                return "Blacked out all screens";
            case "hub":
                OpenHub("Home");
                return "OK";
            default:
                if (_settingsService.Current.PresentationMode == GadgetPresentationMode.UnifiedHub || !_settingsService.Current.IsGadgetEnabled("pulse"))
                    OpenHub("Home");
                else
                    EnsureDashboard().ShowAnchoredNearTray();
                return "OK";
        }
    }

    private ZenLaunchService EnsureLaunchService()
    {
        if (_launchService != null) return _launchService;
        _launchService = new ZenLaunchService(_settingsService!.DataDirectory);
        _launchService.ItemsChanged += () => Dispatcher.BeginInvoke(() => _tray?.UpdateLaunchItems(_launchService.Items));
        return _launchService;
    }

    private ZenNoteService EnsureNoteService() => _noteService ??= new ZenNoteService();

    private ZenColorService EnsureColorService() => _colorService ??= new ZenColorService();

    private ZenTimerService EnsureTimerService()
    {
        if (_timerService != null) return _timerService;
        _timerService = new ZenTimerService();
        _timerService.StateChanged += () => Dispatcher.BeginInvoke(() => _tray?.UpdateTimerState(_timerService.IsRunning, _timerService.StatusSummary));
        _timerService.Completed += (t, b) => Dispatcher.BeginInvoke(() => _tray?.ShowNotification(t, b, isWarning: false));
        return _timerService;
    }

    private MiniWidgetWindow EnsureWidget()
    {
        if (_widget != null) return _widget;
        var settings = _settingsService!.Current;
        _widget = new MiniWidgetWindow(settings);
        _widget.OpenDashboardRequested += () => EnsureDashboard().ShowAnchoredNearTray();
        _widget.OpenHubRequested += () => OpenHub("Home");
        _widget.OpenFileTidyRequested += () => OpenGadget("tidy");
        _widget.HideRequested += () => SetWidgetVisible(false);
        _widget.LayoutChanged += SetWidgetLayout;
        _widget.TopMostChanged += SetWidgetTopMost;
        _widget.OpacityChanged += SetWidgetOpacity;
        _widget.PositionChanged += (left, top) =>
        {
            settings.WidgetLeft = left;
            settings.WidgetTop = top;
            _settingsService.Save();
        };
        return _widget;
    }

    private static void ScheduleAggressiveTrim()
    {
        _ = Task.Delay(350).ContinueWith(_ => Win32Native.TrimMemory(aggressive: true));
    }

    private void WireCoreEvents(ZenSettings settings)
    {
        if (_tray == null || _settingsService == null || _awakeService == null) return;

        _awakeService.StateChanged += () => Dispatcher.BeginInvoke(() => _tray?.UpdateAwakeState(_awakeService.IsActive, _awakeService.StatusSummary));
        if (_hotkeys != null)
        {
            _hotkeys.HotkeyPressed += action => Dispatcher.BeginInvoke(() => HandleHotkeyAction(action));
        }

        _tray.OpenHubRequested += () => Dispatcher.BeginInvoke(() => OpenHub("Home"));
        _tray.OpenPaletteRequested += () => Dispatcher.BeginInvoke(SummonPalette);
        _tray.TimerPresetRequested += mins => Dispatcher.BeginInvoke(() =>
        {
            var ts = EnsureTimerService();
            if (mins < 0) ts.Reset();
            else if (mins == 0) ts.StartPomodoro(25, 5);
            else ts.StartCountdown(TimeSpan.FromMinutes(mins), $"{mins}分タイマー");
        });
        _tray.TogglePulseFlyoutRequested += () => Dispatcher.BeginInvoke(() =>
        {
            if (_settingsService.Current.IsGadgetEnabled("pulse"))
                EnsureDashboard().ToggleFlyout();
            else
                OpenHub("Home");
        });
        _tray.OpenGadgetRequested += key => Dispatcher.BeginInvoke(() => OpenGadget(key));
        _tray.LaunchMenuOpening += () => Dispatcher.BeginInvoke(() => _tray?.UpdateLaunchItems(EnsureLaunchService().Items));
        _tray.LaunchFavoriteRequested += item => Dispatcher.BeginInvoke(() => EnsureLaunchService().Launch(item));
        _tray.AudioMenuOpening += () => Dispatcher.BeginInvoke(() => _tray?.UpdateAudioDevices(ZenAudioEngine.GetPlaybackDevices()));
        _tray.AudioDeviceSwitchRequested += devId => Dispatcher.BeginInvoke(() =>
        {
            if (ZenAudioEngine.SetDefaultPlaybackDevice(devId))
                _tray?.UpdateAudioDevices(ZenAudioEngine.GetPlaybackDevices());
        });
        if (_watchdog != null)
        {
            _watchdog.AlertTriggered += (title, body, warn) => Dispatcher.BeginInvoke(() => _tray?.ShowNotification(title, body, warn));
        }
        _tray.BlackoutAllRequested += () => Dispatcher.BeginInvoke(() => _screenService?.BlackoutAll());
        _tray.SaveLayoutRequested += () => Dispatcher.BeginInvoke(() => _screenService?.LayoutGuard.CaptureSnapshot());
        _tray.RestoreLayoutRequested += () => Dispatcher.BeginInvoke(() => _screenService?.LayoutGuard.RestoreSnapshot());
        _tray.AwakePresetRequested += mins => Dispatcher.BeginInvoke(() =>
        {
            if (mins < 0) _awakeService.Disable();
            else if (mins == 0) _awakeService.Enable(null);
            else _awakeService.Enable(TimeSpan.FromMinutes(mins));
        });
        _tray.ToggleWidgetRequested += show => Dispatcher.BeginInvoke(() => SetWidgetVisible(show));
        _tray.WidgetLayoutChanged += l => Dispatcher.BeginInvoke(() => SetWidgetLayout(l));
        _tray.WidgetTopMostChanged += t => Dispatcher.BeginInvoke(() => SetWidgetTopMost(t));
        _tray.WidgetOpacityChanged += o => Dispatcher.BeginInvoke(() => SetWidgetOpacity(o));
        _tray.TrayIconModeChanged += m => Dispatcher.BeginInvoke(() => SetTrayIconMode(m));
        _tray.UpdateIntervalChanged += ms => Dispatcher.BeginInvoke(() => SetUpdateInterval(ms));
        _tray.PresentationModeChanged += p => Dispatcher.BeginInvoke(() => SetPresentationMode(p));
        _tray.AutoStartChanged += a => Dispatcher.BeginInvoke(() => SetAutoStart(a));
        _tray.ExitRequested += () => Dispatcher.BeginInvoke(ExitApplication);
    }

    private DashboardPopup EnsureDashboard()
    {
        if (_dashboard != null) return _dashboard;
        var s = _settingsService!.Current;
        _dashboard = new DashboardPopup(s);
        _dashboard.OpenHubRequested += () => OpenHub("Home");
        _dashboard.OpenFileTidyRequested += () => OpenGadget("tidy");
        _dashboard.ToggleWidgetRequested += SetWidgetVisible;
        _dashboard.PinChanged += SetPopupPinned;
        _dashboard.UpdateIntervalChanged += SetUpdateInterval;
        _dashboard.TrayIconModeChanged += SetTrayIconMode;
        _dashboard.WidgetLayoutChanged += SetWidgetLayout;
        _dashboard.WidgetOpacityChanged += SetWidgetOpacity;
        _dashboard.AutoStartChanged += SetAutoStart;
        _dashboard.ExitRequested += ExitApplication;
        _dashboard.VisibilityStateChanged += vis =>
        {
            UpdateProcessCollectionState();
            if (!vis && (_hub?.IsVisible != true)) ScheduleAggressiveTrim();
        };
        return _dashboard;
    }

    private void UpdateProcessCollectionState()
    {
        if (_telemetry == null) return;
        bool needProcs = (_dashboard?.IsVisible == true) || (_hub?.IsPulseTabVisible == true);
        _telemetry.CollectTopProcesses = needProcs;
        if (needProcs)
        {
            var snap = _telemetry.GetLatestWithHistory();
            if (snap != null)
            {
                if (_dashboard is { IsVisible: true }) _dashboard.UpdateSnapshot(snap);
                if (_hub is { IsVisible: true }) _hub.UpdateSnapshot(snap);
            }
        }
    }

    private void OpenHub(string initialTab)
    {
        if (_settingsService == null || _awakeService == null || _clipService == null || _screenService == null) return;
        if (_hub == null)
        {
            _hub = new ZenHubWindow(_settingsService, _awakeService, _clipService, _screenService, EnsureLaunchService, EnsureNoteService, EnsureColorService, EnsureTimerService);
            _hub.OpenPulseFlyoutRequested += () => EnsureDashboard().ShowAnchoredNearTray();
            _hub.PulseVisibilityChanged += _ => UpdateProcessCollectionState();
            _hub.OpenGadgetStandaloneRequested += key => OpenGadget(key, forceStandalone: true);
            _hub.GadgetEnabledChanged += SetGadgetEnabled;
            _hub.GadgetOrderMoveRequested += MoveGadgetOrder;
            _hub.ToggleWidgetRequested += SetWidgetVisible;
            _hub.PresentationModeChanged += SetPresentationMode;
            _hub.UpdateIntervalChanged += SetUpdateInterval;
            _hub.TrayIconModeChanged += SetTrayIconMode;
            _hub.WidgetLayoutChanged += SetWidgetLayout;
            _hub.WidgetOpacityChanged += SetWidgetOpacity;
            _hub.AutoStartChanged += SetAutoStart;
            _hub.HotkeysConfigChanged += () => ApplyGlobalHotkeys(_settingsService.Current);
            _hub.ConfigRestored += ReloadAllServices;
            _hub.OpenPaletteRequested += SummonPalette;
            _hub.ExitRequested += ExitApplication;
            _hub.Closed += (_, _) =>
            {
                _hub = null;
                UpdateProcessCollectionState();
                ScheduleAggressiveTrim();
            };
        }

        _hub.SelectTab(initialTab);
        var initialSnap = _hub.IsPulseTabVisible ? _telemetry?.GetLatestWithHistory() : _telemetry?.Latest;
        if (initialSnap != null) _hub.UpdateSnapshot(initialSnap);

        if (!_hub.IsVisible) _hub.Show();
        if (_hub.WindowState == WindowState.Minimized) _hub.WindowState = WindowState.Normal;
        _hub.Activate();
    }

    private void OpenGadget(string key, bool? forceStandalone = null)
    {
        if (_settingsService == null || _awakeService == null || _clipService == null || _screenService == null) return;
        string norm = key.ToLowerInvariant();
        if (!_settingsService.Current.IsGadgetEnabled(norm))
        {
            OpenHub("Settings");
            return;
        }
        if (norm == "pulse") { EnsureDashboard().ShowAnchoredNearTray(); return; }

        bool standalone = forceStandalone ?? (_settingsService.Current.PresentationMode == GadgetPresentationMode.StandaloneWindows);
        if (!standalone)
        {
            string tab = norm switch
            {
                "launch" => "Launch",
                "tidy" => "Tidy",
                "eject" => "Eject",
                "clean" => "Clean",
                "awake" => "Awake",
                "clip" => "Clip",
                "screen" => "Screen",
                "pin" => "Pin",
                "audio" => "Audio",
                "note" => "Note",
                "snap" => "Snap",
                "rename" => "Rename",
                "color" => "Color",
                "ocr" => "Ocr",
                "timer" => "Timer",
                "net" => "Net",
                "qr" => "Qr",
                _ => "Home"
            };
            OpenHub(tab);
            return;
        }

        if (_standaloneWindows.TryGetValue(norm, out var existing))
        {
            if (!existing.IsVisible) existing.Show();
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }

        (string Title, object Content, double W, double H) spec = norm switch
        {
            "launch" => ("Zen Launch — アプリランチャー", new ZenLaunchView(EnsureLaunchService()), 860, 580),
            "tidy" => ("Zen Tidy — ファイル整理", new FileTidyView(_settingsService), 960, 660),
            "eject" => ("Zen Eject — USB 安全な取り外し", new ZenEjectView(_settingsService), 820, 560),
            "clean" => ("Zen Clean — 安全ワンクリック掃除", new ZenCleanView(), 840, 560),
            "awake" => ("Zen Awake — スリープ防止", new ZenAwakeView(_awakeService, _settingsService), 720, 480),
            "clip" => ("Zen Clip — クリップボード履歴", new ZenClipView(_clipService, _settingsService), 860, 600),
            "screen" => ("Zen Screen — DP対策・画面オフ", new ZenScreenView(_screenService, _settingsService), 820, 620),
            "pin" => ("Zen Pin — ウィンドウ最前面固定 & 透過", new ZenPinView(), 820, 580),
            "audio" => ("Zen Audio — 出力デバイス切替 & 音量", new ZenAudioView(), 760, 540),
            "note" => ("Zen Note — クイックメモ帳", new ZenNoteView(EnsureNoteService()), 880, 600),
            "snap" => ("Zen Snap — 画像リサイズ & EXIF削除", new ZenSnapView(), 880, 600),
            "rename" => ("Zen Rename — 一括ファイルリネーム", new ZenRenameView(), 920, 620),
            "color" => ("Zen Color — 画面スポイト & カラー変換", new ZenColorView(EnsureColorService()), 820, 580),
            "ocr" => ("Zen OCR — 画面テキスト文字起こし", new ZenOcrView(), 820, 560),
            "timer" => ("Zen Timer — ポモドーロ & タイマー", new ZenTimerView(EnsureTimerService()), 760, 560),
            "net" => ("Zen Net — ポート監視・IP・Wake-on-LAN", new ZenNetView(), 900, 600),
            "qr" => ("Zen QR — オフライン QR コード生成", new ZenQrView(), 820, 540),
            _ => ("Zen Gadgets", new ZenLaunchView(EnsureLaunchService()), 860, 580)
        };

        var win = new StandaloneGadgetWindow(spec.Title, spec.Content) { Width = spec.W, Height = spec.H };
        win.OpenHubRequested += () => OpenHub("Home");
        win.Closed += (_, _) =>
        {
            _standaloneWindows.Remove(norm);
            ScheduleAggressiveTrim();
        };
        _standaloneWindows[norm] = win;
        win.Show();
        win.Activate();
    }

    private void OnSnapshotUpdated(SystemSnapshot snap)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_settingsService == null) return;
            var s = _settingsService.Current;
            _watchdog?.Evaluate(snap, s);
            _tray?.Update(snap, s.TrayIconMode);
            if (_widget is { IsVisible: true }) _widget.UpdateSnapshot(snap);
            if (_dashboard is { IsVisible: true }) _dashboard.UpdateSnapshot(snap);
            if (_hub is { IsVisible: true }) _hub.UpdateSnapshot(snap);
        });
    }

    private void SetWidgetVisible(bool visible)
    {
        if (_settingsService == null) return;
        _settingsService.Current.ShowMiniWidget = visible;
        _settingsService.Save();
        if (visible && _settingsService.Current.IsGadgetEnabled("pulse"))
        {
            var w = EnsureWidget();
            w.Show();
            if (_telemetry?.Latest != null) w.UpdateSnapshot(_telemetry.Latest);
        }
        else _widget?.Hide();
        SyncAllUi();
    }

    private void SetWidgetLayout(WidgetLayoutMode layout)
    {
        if (_settingsService == null) return;
        _settingsService.Current.WidgetLayout = layout;
        _settingsService.Save();
        _widget?.ApplySettings(_settingsService.Current);
        SyncAllUi();
    }

    private void SetWidgetTopMost(bool topMost)
    {
        if (_settingsService == null) return;
        _settingsService.Current.WidgetTopMost = topMost;
        _settingsService.Save();
        _widget?.ApplySettings(_settingsService.Current);
        SyncAllUi();
    }

    private void SetWidgetOpacity(double opacity)
    {
        if (_settingsService == null) return;
        _settingsService.Current.WidgetOpacity = Math.Clamp(opacity, 0.35, 1.0);
        _settingsService.Save();
        _widget?.ApplySettings(_settingsService.Current);
        SyncAllUi();
    }

    private void SetTrayIconMode(TrayIconMode mode)
    {
        if (_settingsService == null) return;
        _settingsService.Current.TrayIconMode = mode;
        _settingsService.Save();
        if (_telemetry?.Latest != null) _tray?.Update(_telemetry.Latest, mode);
        SyncAllUi();
    }

    private void SetUpdateInterval(int ms)
    {
        if (_settingsService == null || _telemetry == null) return;
        _settingsService.Current.UpdateIntervalMs = Math.Clamp(ms, 500, 5000);
        _settingsService.Save();
        _telemetry.SetInterval(_settingsService.Current.UpdateIntervalMs);
        SyncAllUi();
    }

    private void SetGadgetEnabled(string key, bool enabled)
    {
        if (_settingsService == null) return;
        string norm = key.ToLowerInvariant();
        _settingsService.Current.SetGadgetEnabled(norm, enabled);
        _settingsService.Save();

        switch (norm)
        {
            case "pulse":
                if (enabled)
                {
                    _telemetry?.Start(_settingsService.Current.UpdateIntervalMs);
                    if (_settingsService.Current.ShowMiniWidget)
                        EnsureWidget().Show();
                }
                else
                {
                    _telemetry?.Stop();
                    _widget?.Hide();
                    _dashboard?.HidePopup();
                }
                break;

            case "clip":
                _clipService?.SetEnabled(enabled && _settingsService.Current.ClipMonitorEnabled);
                break;

            case "awake":
                if (!enabled) _awakeService?.Disable();
                break;

            case "screen":
                if (!enabled) _screenService?.WakeAll();
                break;
        }

        if (!enabled)
        {
            if (_standaloneWindows.TryGetValue(norm, out var win))
            {
                win.Close();
                _standaloneWindows.Remove(norm);
            }
            Win32Native.TrimMemory();
        }

        SyncAllUi();
    }

    private void MoveGadgetOrder(string key, int delta)
    {
        if (_settingsService == null) return;
        _settingsService.Current.MoveGadgetOrder(key, delta);
        _settingsService.Save();
        SyncAllUi();
    }

    private void SetPresentationMode(GadgetPresentationMode mode)
    {
        if (_settingsService == null) return;
        _settingsService.Current.PresentationMode = mode;
        _settingsService.Save();
        SyncAllUi();
    }

    private void SetPopupPinned(bool pinned)
    {
        if (_settingsService == null) return;
        _settingsService.Current.PopupPinned = pinned;
        _settingsService.Save();
        SyncAllUi();
    }

    private void SetAutoStart(bool enable)
    {
        if (_settingsService == null) return;
        _settingsService.SetAutoStart(enable);
        SyncAllUi();
    }

    private void SyncAllUi()
    {
        if (_settingsService == null) return;
        var s = _settingsService.Current;
        _tray?.SyncMenuState(s);
        _dashboard?.SyncSettingsUi(s);
        _hub?.SyncSettingsUi(s);
    }

    private void ApplyGlobalHotkeys(ZenSettings s)
    {
        if (_hotkeys == null) return;
        var map = new Dictionary<string, string>
        {
            ["palette"] = s.HotkeyPalette,
            ["blackout"] = s.HotkeyBlackout,
            ["audio_cycle"] = s.HotkeyAudioCycle,
            ["clip"] = s.HotkeyClip,
            ["ocr"] = s.HotkeyOcr,
            ["color"] = s.HotkeyColor
        };
        _hotkeys.ApplyBindings(s.HotkeysEnabled, map);
    }

    private void HandleHotkeyAction(string action)
    {
        switch (action)
        {
            case "palette":
                SummonPalette();
                break;
            case "blackout":
                if (_screenService != null)
                {
                    if (_screenService.GetBlackedOutDevices().Count > 0) _screenService.WakeAll();
                    else _screenService.BlackoutAll();
                }
                break;
            case "audio_cycle":
                CycleNextAudioDevice();
                break;
            case "clip":
                OpenGadget("clip");
                break;
            case "ocr":
                _ = QuickRegionOcrAsync();
                break;
            case "color":
                QuickScreenColorPick();
                break;
        }
    }

    private void CycleNextAudioDevice()
    {
        var devs = ZenAudioEngine.GetPlaybackDevices();
        if (devs.Count < 2) return;
        int cur = devs.FindIndex(d => d.IsDefault);
        var next = devs[(cur + 1) % devs.Count];
        if (ZenAudioEngine.SetDefaultPlaybackDevice(next.Id))
        {
            _tray?.UpdateAudioDevices(ZenAudioEngine.GetPlaybackDevices());
            _tray?.ShowNotification("Zen Audio: 出力デバイス切替", next.Name);
        }
    }

    private void QuickScreenColorPick()
    {
        var overlay = new ColorPickerOverlayWindow();
        overlay.ShowDialog();
        if (overlay.Picked)
        {
            var saved = EnsureColorService().Record(overlay.PickedR, overlay.PickedG, overlay.PickedB);
            string hex = saved.Hex;
            try { Clipboard.SetText(hex); } catch { }
            _tray?.ShowNotification("Zen Color: 色を取得してコピーしました", $"{hex}  ({ZenColorService.FormatRgb(overlay.PickedR, overlay.PickedG, overlay.PickedB)})");
        }
    }

    private async Task QuickRegionOcrAsync()
    {
        var overlay = new ScreenRegionOverlayWindow();
        overlay.ShowDialog();
        if (!overlay.HasSelection) return;
        var res = await ZenOcrEngine.RecognizeScreenRectAsync(overlay.SelectedPhysicalRect, "auto");
        if (res.Success && !string.IsNullOrWhiteSpace(res.Text))
        {
            try { Clipboard.SetText(res.Text); } catch { }
            string preview = res.Text.Replace("\r", "").Replace("\n", " ");
            if (preview.Length > 72) preview = preview[..72] + "…";
            _tray?.ShowNotification($"Zen OCR: {res.Text.Length}文字をコピーしました", preview);
        }
        else
        {
            _tray?.ShowNotification("Zen OCR", res.Error ?? "文字が検出されませんでした。", isWarning: true);
        }
    }

    private void SummonPalette()
    {
        _palette ??= new ZenPaletteWindow(BuildPaletteItems);
        _palette.Summon();
    }

    private List<PaletteCommandItem> BuildPaletteItems()
    {
        var items = new List<PaletteCommandItem>();
        if (_settingsService == null) return items;
        var s = _settingsService.Current;

        var bgAct = PaletteCommandItem.Freeze(System.Windows.Media.Color.FromArgb(44, 52, 211, 153));
        var fgAct = PaletteCommandItem.Freeze(System.Windows.Media.Color.FromRgb(52, 211, 153));
        var bgGad = PaletteCommandItem.Freeze(System.Windows.Media.Color.FromArgb(40, 56, 189, 248));
        var fgGad = PaletteCommandItem.Freeze(System.Windows.Media.Color.FromRgb(56, 189, 248));
        var bgApp = PaletteCommandItem.Freeze(System.Windows.Media.Color.FromArgb(40, 167, 139, 250));
        var fgApp = PaletteCommandItem.Freeze(System.Windows.Media.Color.FromRgb(167, 139, 250));
        var bgNote = PaletteCommandItem.Freeze(System.Windows.Media.Color.FromArgb(40, 251, 191, 36));
        var fgNote = PaletteCommandItem.Freeze(System.Windows.Media.Color.FromRgb(251, 191, 36));

        // 1. High-value Quick Actions
        items.Add(new PaletteCommandItem { Category = "ACTION", Title = "画面を範囲選択して文字起こし (Zen OCR)", Subtitle = "Windows オフライン OCR でコピー", Keywords = "ocr text screen capture 文字起こし", BadgeBg = bgAct, BadgeFg = fgAct, Execute = () => _ = QuickRegionOcrAsync() });
        items.Add(new PaletteCommandItem { Category = "ACTION", Title = "画面スポイトで色を拾う (Zen Color)", Subtitle = "拡大ルーペで HEX を即コピー", Keywords = "color picker eyedropper hex rgb スポイト 色", BadgeBg = bgAct, BadgeFg = fgAct, Execute = QuickScreenColorPick });
        items.Add(new PaletteCommandItem { Category = "ACTION", Title = "全画面を DP 安全オフ (Zen Screen)", Subtitle = "配置を崩さずブラックアウト", Keywords = "screen blackout off monitor 画面オフ 消灯", BadgeBg = bgAct, BadgeFg = fgAct, Execute = () => _screenService?.BlackoutAll() });
        items.Add(new PaletteCommandItem { Category = "ACTION", Title = "出力オーディオデバイスを次へ切替 (Zen Audio)", Subtitle = "スピーカー ⇔ ヘッドホン", Keywords = "audio sound speaker headphone 音量 出力 切替", BadgeBg = bgAct, BadgeFg = fgAct, Execute = CycleNextAudioDevice });
        items.Add(new PaletteCommandItem { Category = "ACTION", Title = "ポモドーロ 25分を開始 (Zen Timer)", Subtitle = "集中タイマーをすぐスタート", Keywords = "timer pomodoro 25 タイマー ポモドーロ", BadgeBg = bgAct, BadgeFg = fgAct, Execute = () => EnsureTimerService().StartPomodoro(25, 5) });
        items.Add(new PaletteCommandItem { Category = "ACTION", Title = "3分タイマーを開始 (Zen Timer)", Subtitle = "カップ麺・ちょっとした計測に", Keywords = "timer 3min タイマー 3分", BadgeBg = bgAct, BadgeFg = fgAct, Execute = () => EnsureTimerService().StartCountdown(TimeSpan.FromMinutes(3), "3分タイマー") });
        items.Add(new PaletteCommandItem { Category = "ACTION", Title = "スリープ防止を切替 (Zen Awake)", Subtitle = $"現在: {_awakeService?.StatusSummary ?? "OFF"}", Keywords = "awake sleep caffeine スリープ防止", BadgeBg = bgAct, BadgeFg = fgAct, Execute = () => _awakeService?.ToggleQuick() });

        // 2. All Enabled Gadgets
        var gadgetLabels = new (string Key, string Title, string Sub)[]
        {
            ("pulse", "Zen Pulse", "PCモニター・温度・プロセス"),
            ("launch", "Zen Launch", "お気に入りアプリランチャー"),
            ("tidy", "Zen Tidy", "ファイル整理・重複掃除"),
            ("eject", "Zen Eject", "USB 安全取り外し"),
            ("clean", "Zen Clean", "キャッシュ安全掃除"),
            ("awake", "Zen Awake", "スリープ防止タイマー"),
            ("clip", "Zen Clip", "クリップボード履歴"),
            ("screen", "Zen Screen", "DP対策・画面オフ"),
            ("pin", "Zen Pin", "ウィンドウ最前面固定・透過"),
            ("audio", "Zen Audio", "オーディオ出力切替・音量"),
            ("note", "Zen Note", "軽量自動保存メモ帳"),
            ("snap", "Zen Snap", "画像リサイズ・EXIF削除"),
            ("rename", "Zen Rename", "一括ファイルリネーム"),
            ("color", "Zen Color", "画面スポイト・カラー変換"),
            ("ocr", "Zen OCR", "画面テキスト文字起こし"),
            ("timer", "Zen Timer", "ポモドーロ・タイマー"),
            ("net", "Zen Net", "ポート監視・IP・Wake-on-LAN"),
            ("qr", "Zen QR", "オフライン QR コード生成")
        };
        foreach (var g in gadgetLabels)
        {
            if (!s.IsGadgetEnabled(g.Key)) continue;
            string k = g.Key;
            items.Add(new PaletteCommandItem
            {
                Category = "GADGET",
                Title = g.Title,
                Subtitle = g.Sub,
                Keywords = $"{k} {g.Title} {g.Sub}",
                BadgeBg = bgGad,
                BadgeFg = fgGad,
                Execute = () => OpenGadget(k)
            });
        }

        // 3. Favorite Apps (Zen Launch)
        foreach (var app in EnsureLaunchService().Items)
        {
            var captured = app;
            items.Add(new PaletteCommandItem
            {
                Category = "LAUNCH",
                Title = app.Name,
                Subtitle = $"{app.Category} · {app.TargetPath}",
                Keywords = $"{app.Name} {app.Category} {app.TargetPath}",
                BadgeBg = bgApp,
                BadgeFg = fgApp,
                Execute = () => EnsureLaunchService().Launch(captured)
            });
        }

        // 4. Audio Playback Devices
        foreach (var dev in ZenAudioEngine.GetPlaybackDevices())
        {
            var captured = dev;
            items.Add(new PaletteCommandItem
            {
                Category = "AUDIO",
                Title = (dev.IsDefault ? "★ " : "") + dev.Name,
                Subtitle = "既定の再生デバイスに切替",
                Keywords = $"audio sound output {dev.Name} 出力 音",
                BadgeBg = bgAct,
                BadgeFg = fgAct,
                Execute = () =>
                {
                    if (ZenAudioEngine.SetDefaultPlaybackDevice(captured.Id))
                    {
                        _tray?.UpdateAudioDevices(ZenAudioEngine.GetPlaybackDevices());
                        _tray?.ShowNotification("Zen Audio: 切替完了", captured.Name);
                    }
                }
            });
        }

        // 5. Notes (Zen Note)
        foreach (var n in EnsureNoteService().GetAll().Take(20))
        {
            items.Add(new PaletteCommandItem
            {
                Category = "NOTE",
                Title = n.Title,
                Subtitle = (n.Content ?? "").Replace("\r", "").Replace("\n", " "),
                Keywords = $"note memo {n.Title} {n.Content}",
                BadgeBg = bgNote,
                BadgeFg = fgNote,
                Execute = () => OpenGadget("note")
            });
        }

        return items;
    }

    private void ReloadAllServices()
    {
        if (_settingsService == null) return;
        var s = _settingsService.Load();
        _launchService?.Reload();
        _clipService?.Reload();
        _noteService?.Reload();
        _colorService?.Reload();
        ApplyGlobalHotkeys(s);
        SyncAllUi();
    }

    private void CleanupResources()
    {
        try { _ipcCts?.Cancel(); } catch { }
        _ipcCts?.Dispose(); _ipcCts = null;
        _hotkeys?.Dispose(); _hotkeys = null;
        _timerService?.Dispose(); _timerService = null;
        _telemetry?.Dispose(); _telemetry = null;
        _awakeService?.Dispose(); _awakeService = null;
        _clipService?.Dispose(); _clipService = null;
        _screenService?.Dispose(); _screenService = null;
        _tray?.Dispose(); _tray = null;
    }

    private void ExitApplication()
    {
        CleanupResources();
        _palette?.Close();
        _widget?.Close();
        _dashboard?.Close();
        _hub?.Close();
        foreach (var w in _standaloneWindows.Values.ToList()) w.Close();
        _standaloneWindows.Clear();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        CleanupResources();
        if (_instanceMutex != null)
        {
            try { _instanceMutex.ReleaseMutex(); } catch { }
            _instanceMutex.Dispose();
            _instanceMutex = null;
        }
        base.OnExit(e);
    }
}
