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
using ZenGadgets.Gadgets.Eject;
using ZenGadgets.Gadgets.Launch;
using ZenGadgets.Gadgets.Note;
using ZenGadgets.Gadgets.Pin;
using ZenGadgets.Gadgets.Rename;
using ZenGadgets.Gadgets.Screen;
using ZenGadgets.Gadgets.Snap;
using ZenGadgets.Models;
using ZenGadgets.Native;
using ZenGadgets.Services;
using ZenGadgets.Views;
using Application = System.Windows.Application;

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
    private WatchdogMonitor? _watchdog;
    private TrayIconService? _tray;
    private MiniWidgetWindow? _widget;

    // Lazy windows
    private DashboardPopup? _dashboard;
    private ZenHubWindow? _hub;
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
        _launchService = new ZenLaunchService(_settingsService.DataDirectory);
        _noteService = new ZenNoteService();
        _watchdog = new WatchdogMonitor();
        _tray = new TrayIconService(settings);
        _widget = new MiniWidgetWindow(settings);

        WireCoreEvents(settings);
        _tray.UpdateLaunchItems(_launchService.Items);
        _tray.UpdateAudioDevices(ZenAudioEngine.GetPlaybackDevices());
        StartIpcServer();

        _telemetry.SnapshotUpdated += OnSnapshotUpdated;
        if (settings.IsGadgetEnabled("pulse"))
        {
            if (settings.ShowMiniWidget)
                _widget.Show();
            _telemetry.Start(settings.UpdateIntervalMs);
        }

        HandleIpcCommand(requestedCommand);

        _ = Task.Delay(4500).ContinueWith(_ => Win32Native.TrimMemory());
    }

    private static string ParseGuiCommand(string[] args)
    {
        foreach (string raw in args)
        {
            string a = raw.Trim().ToLowerInvariant();
            if (a == "--minimized") return "minimized";
            if (a == "--hub") return "hub";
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

        switch (cmd)
        {
            case "minimized": return "OK";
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

    private void WireCoreEvents(ZenSettings settings)
    {
        if (_tray == null || _widget == null || _settingsService == null || _awakeService == null || _launchService == null) return;

        _awakeService.StateChanged += () => Dispatcher.BeginInvoke(() => _tray?.UpdateAwakeState(_awakeService.IsActive, _awakeService.StatusSummary));
        _launchService.ItemsChanged += () => Dispatcher.BeginInvoke(() => _tray?.UpdateLaunchItems(_launchService.Items));

        _tray.OpenHubRequested += () => Dispatcher.BeginInvoke(() => OpenHub("Home"));
        _tray.TogglePulseFlyoutRequested += () => Dispatcher.BeginInvoke(() =>
        {
            if (_settingsService.Current.IsGadgetEnabled("pulse"))
                EnsureDashboard().ToggleFlyout();
            else
                OpenHub("Home");
        });
        _tray.OpenGadgetRequested += key => Dispatcher.BeginInvoke(() => OpenGadget(key));
        _tray.LaunchFavoriteRequested += item => Dispatcher.BeginInvoke(() => _launchService.Launch(item));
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
        _dashboard.VisibilityStateChanged += _ => UpdateProcessCollectionState();
        return _dashboard;
    }

    private void UpdateProcessCollectionState()
    {
        if (_telemetry == null) return;
        bool needProcs = (_dashboard?.IsVisible == true) || (_hub?.IsPulseTabVisible == true);
        _telemetry.CollectTopProcesses = needProcs;
        if (needProcs && _telemetry.Latest != null)
        {
            if (_dashboard is { IsVisible: true }) _dashboard.UpdateSnapshot(_telemetry.Latest);
            if (_hub is { IsVisible: true }) _hub.UpdateSnapshot(_telemetry.Latest);
        }
    }

    private void OpenHub(string initialTab)
    {
        if (_settingsService == null || _awakeService == null || _clipService == null || _screenService == null || _launchService == null || _noteService == null) return;
        if (_hub == null)
        {
            _hub = new ZenHubWindow(_settingsService, _awakeService, _clipService, _screenService, _launchService, _noteService);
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
            _hub.ExitRequested += ExitApplication;
            _hub.Closed += (_, _) =>
            {
                _hub = null;
                UpdateProcessCollectionState();
                Win32Native.TrimMemory();
            };
        }

        _hub.SelectTab(initialTab);
        if (_telemetry?.Latest != null) _hub.UpdateSnapshot(_telemetry.Latest);

        if (!_hub.IsVisible) _hub.Show();
        if (_hub.WindowState == WindowState.Minimized) _hub.WindowState = WindowState.Normal;
        _hub.Activate();
    }

    private void OpenGadget(string key, bool? forceStandalone = null)
    {
        if (_settingsService == null || _awakeService == null || _clipService == null || _screenService == null || _launchService == null || _noteService == null) return;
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
            "launch" => ("Zen Launch — アプリランチャー", new ZenLaunchView(_launchService), 860, 580),
            "tidy" => ("Zen Tidy — ファイル整理", new FileTidyView(_settingsService), 960, 660),
            "eject" => ("Zen Eject — USB 安全な取り外し", new ZenEjectView(_settingsService), 820, 560),
            "clean" => ("Zen Clean — 安全ワンクリック掃除", new ZenCleanView(), 840, 560),
            "awake" => ("Zen Awake — スリープ防止", new ZenAwakeView(_awakeService, _settingsService), 720, 480),
            "clip" => ("Zen Clip — クリップボード履歴", new ZenClipView(_clipService, _settingsService), 860, 600),
            "screen" => ("Zen Screen — DP対策・画面オフ", new ZenScreenView(_screenService, _settingsService), 820, 620),
            "pin" => ("Zen Pin — ウィンドウ最前面固定 & 透過", new ZenPinView(), 820, 580),
            "audio" => ("Zen Audio — 出力デバイス切替 & 音量", new ZenAudioView(), 760, 540),
            "note" => ("Zen Note — クイックメモ帳", new ZenNoteView(_noteService), 880, 600),
            "snap" => ("Zen Snap — 画像リサイズ & EXIF削除", new ZenSnapView(), 880, 600),
            "rename" => ("Zen Rename — 一括ファイルリネーム", new ZenRenameView(), 920, 620),
            _ => ("Zen Gadgets", new ZenLaunchView(_launchService), 860, 580)
        };

        var win = new StandaloneGadgetWindow(spec.Title, spec.Content) { Width = spec.W, Height = spec.H };
        win.OpenHubRequested += () => OpenHub("Home");
        win.Closed += (_, _) =>
        {
            _standaloneWindows.Remove(norm);
            Win32Native.TrimMemory();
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
        if (_settingsService == null || _widget == null) return;
        _settingsService.Current.ShowMiniWidget = visible;
        _settingsService.Save();
        if (visible && _settingsService.Current.IsGadgetEnabled("pulse"))
        {
            _widget.Show();
            if (_telemetry?.Latest != null) _widget.UpdateSnapshot(_telemetry.Latest);
        }
        else _widget.Hide();
        SyncAllUi();
    }

    private void SetWidgetLayout(WidgetLayoutMode layout)
    {
        if (_settingsService == null || _widget == null) return;
        _settingsService.Current.WidgetLayout = layout;
        _settingsService.Save();
        _widget.ApplySettings(_settingsService.Current);
        SyncAllUi();
    }

    private void SetWidgetTopMost(bool topMost)
    {
        if (_settingsService == null || _widget == null) return;
        _settingsService.Current.WidgetTopMost = topMost;
        _settingsService.Save();
        _widget.ApplySettings(_settingsService.Current);
        SyncAllUi();
    }

    private void SetWidgetOpacity(double opacity)
    {
        if (_settingsService == null || _widget == null) return;
        _settingsService.Current.WidgetOpacity = Math.Clamp(opacity, 0.35, 1.0);
        _settingsService.Save();
        _widget.ApplySettings(_settingsService.Current);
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
                    if (_settingsService.Current.ShowMiniWidget && _widget != null)
                        _widget.Show();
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

    private void CleanupResources()
    {
        try { _ipcCts?.Cancel(); } catch { }
        _ipcCts?.Dispose(); _ipcCts = null;
        _telemetry?.Dispose(); _telemetry = null;
        _awakeService?.Dispose(); _awakeService = null;
        _clipService?.Dispose(); _clipService = null;
        _screenService?.Dispose(); _screenService = null;
        _tray?.Dispose(); _tray = null;
    }

    private void ExitApplication()
    {
        CleanupResources();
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
