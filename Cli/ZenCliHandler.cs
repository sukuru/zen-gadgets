using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ZenGadgets.FileTidy;
using ZenGadgets.Gadgets.Audio;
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
using ZenGadgets.Gadgets.Screen;
using ZenGadgets.Gadgets.Snap;
using ZenGadgets.Models;
using ZenGadgets.Native;
using ZenGadgets.Services;

namespace ZenGadgets.Cli;

/// <summary>
/// Headless CLI interface for AI agents and scripts.
/// Supports structured --json output, deterministic exit codes, and live IPC sync to the resident ZenGadgets instance.
/// </summary>
public static class ZenCliHandler
{
    public const string IpcPipeName = "ZenGadgets_IPC_Pipe_v1";

    private static readonly HashSet<string> CliCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "help", "--help", "-h", "version", "--version",
        "status", "launch", "tidy", "eject", "clean", "awake", "clip", "screen",
        "pin", "audio", "note", "snap", "rename",
        "color", "ocr", "timer", "net", "qr",
        "profiles", "dim", "grid", "dev", "pass",
        "backup", "update", "gadgets", "selftest"
    };

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static bool IsCliInvocation(string[] args)
        => args.Length > 0 && CliCommands.Contains(args[0].Trim());

    public static int Execute(string[] args)
    {
        bool attached = false;
        if (!Console.IsOutputRedirected)
            attached = Win32Native.AttachConsole(-1);

        try
        {
            if (Console.IsOutputRedirected)
            {
                Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });
                Console.SetError(new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)) { AutoFlush = true });
            }
            else
            {
                try { Console.OutputEncoding = Encoding.UTF8; } catch { }
            }

            bool json = args.Any(a => a.Equals("--json", StringComparison.OrdinalIgnoreCase));
            string cmd = args[0].Trim().ToLowerInvariant();
            string[] rest = args.Skip(1).ToArray();

            return cmd switch
            {
                "help" or "--help" or "-h" => HandleHelp(json),
                "version" or "--version" => PrintOk(json, new { version = "4.1.1", product = "Zen Gadgets" }, "Zen Gadgets 4.1.1"),
                "status" => HandleStatus(json),
                "launch" => HandleLaunch(rest, json),
                "eject" => HandleEject(rest, json),
                "clean" => HandleClean(rest, json),
                "tidy" => HandleTidy(rest, json),
                "clip" => HandleClip(rest, json),
                "awake" => HandleAwake(rest, json),
                "screen" => HandleScreen(rest, json),
                "pin" => HandlePin(rest, json),
                "audio" => HandleAudio(rest, json),
                "note" => HandleNote(rest, json),
                "snap" => HandleSnap(rest, json),
                "rename" => HandleRename(rest, json),
                "color" => HandleColor(rest, json),
                "ocr" => HandleOcr(rest, json),
                "timer" => HandleTimer(rest, json),
                "net" => HandleNet(rest, json),
                "qr" => HandleQr(rest, json),
                "profiles" => HandleProfiles(rest, json),
                "dim" => HandleDim(rest, json),
                "grid" => HandleGrid(rest, json),
                "dev" => HandleDev(rest, json),
                "pass" => HandlePass(rest, json),
                "backup" => HandleBackup(rest, json),
                "update" => HandleUpdate(rest, json),
                "gadgets" => HandleGadgets(rest, json),
                "selftest" => HandleSelfTest(json),
                _ => PrintError(json, $"Unknown command: {cmd}")
            };
        }
        catch (Exception ex)
        {
            bool json = args.Any(a => a.Equals("--json", StringComparison.OrdinalIgnoreCase));
            return PrintError(json, ex.Message);
        }
        finally
        {
            Console.Out.Flush();
            if (attached) Win32Native.FreeConsole();
        }
    }

    // ==================== status ====================
    private static int HandleStatus(bool json)
    {
        using var ts = new TelemetryService();
        ts.CollectTopProcesses = true;
        _ = ts.SampleOnce();
        Thread.Sleep(920); // >= 0.85s so per-process CPU deltas populate cleanly
        var s = ts.SampleOnce();

        // Safe non-fatal reads for extended diagnostics
        var (residentConnected, blackedOutDevices) = QueryResidentScreenBlackout();
        List<DisplayDetailInfo> monitors;
        try { monitors = DisplayInfoReader.GetActiveDisplays(residentConnected ? blackedOutDevices : null); }
        catch { monitors = new List<DisplayDetailInfo>(); }

        SessionLockInfo session;
        try { session = SessionStateReader.Read(); }
        catch { session = new SessionLockInfo(); }

        PowerHistorySummary powerHistory;
        try { powerHistory = PowerHistoryReader.ReadRecent(5); }
        catch { powerHistory = new PowerHistorySummary(); }

        var data = new
        {
            health = s.HealthLabel,
            uptimeSec = (long)s.Uptime.TotalSeconds,
            processCount = s.ProcessCount,
            cpu = new
            {
                name = s.CpuName,
                percent = Math.Round(s.CpuPercent, 1),
                clockGhz = Math.Round(s.CpuClockGhz, 2),
                cores = s.LogicalCores,
                tempC = s.CpuTempC,
                tempSource = s.CpuTempSource
            },
            memory = new
            {
                percent = Math.Round(s.MemoryPercent, 1),
                usedGb = Math.Round(s.MemoryUsedGb, 2),
                totalGb = Math.Round(s.MemoryTotalGb, 2),
                availableGb = Math.Round(s.MemoryAvailableGb, 2)
            },
            gpu = new
            {
                available = s.GpuAvailable,
                name = s.GpuName,
                source = s.GpuSource,
                percent = Math.Round(s.GpuPercent, 1),
                tempC = s.GpuTempC,
                vramUsedGb = Math.Round(s.GpuVramUsedGb, 2),
                vramTotalGb = Math.Round(s.GpuVramTotalGb, 2),
                powerWatts = s.GpuPowerWatts,
                fanPercent = s.GpuFanPercent
            },
            temperatures = new
            {
                cpuC = s.CpuTempC,
                cpuSource = s.CpuTempSource,
                gpuC = s.GpuTempC,
                gpuSource = s.GpuTempC.HasValue ? s.GpuSource : null
            },
            disk = new
            {
                activePercent = Math.Round(s.DiskActivePercent, 1),
                readBps = Math.Round(s.DiskReadBytesPerSec, 0),
                writeBps = Math.Round(s.DiskWriteBytesPerSec, 0),
                drives = s.Drives.Select(d =>
                {
                    double freePct = d.TotalGb > 0 ? Math.Round(d.FreeGb / d.TotalGb * 100.0, 1) : 0;
                    return new
                    {
                        name = d.Name,
                        label = d.Label,
                        totalGb = Math.Round(d.TotalGb, 1),
                        usedGb = Math.Round(d.UsedGb, 1),
                        freeGb = Math.Round(d.FreeGb, 1),
                        usedPercent = Math.Round(d.UsagePercent, 1),
                        freePercent = freePct,
                        lowSpaceWarning = freePct < 15.0 || d.FreeGb < 100.0
                    };
                }).ToList()
            },
            network = new
            {
                adapter = s.NetworkAdapterName,
                downBps = Math.Round(s.NetDownBytesPerSec, 0),
                upBps = Math.Round(s.NetUpBytesPerSec, 0)
            },
            displays = new
            {
                count = monitors.Count,
                residentConnected,
                blackoutActive = residentConnected ? (bool?)(blackedOutDevices.Count > 0) : null,
                blackoutMonitors = residentConnected ? blackedOutDevices : new List<string>(),
                monitors = monitors.Select(m => new
                {
                    deviceName = m.DeviceName,
                    name = m.Name,
                    connection = m.Connection,
                    width = m.Width,
                    height = m.Height,
                    refreshRateHz = m.RefreshRateHz,
                    orientation = m.Orientation,
                    primary = m.Primary,
                    x = m.X,
                    y = m.Y,
                    blackout = m.Blackout
                }).ToList()
            },
            session = new
            {
                locked = session.Locked,
                interactive = session.Interactive,
                state = session.State,
                consoleSessionId = session.ConsoleSessionId,
                source = session.Source
            },
            powerHistory = new
            {
                lastSleepAt = powerHistory.LastSleepAt,
                lastWakeAt = powerHistory.LastWakeAt,
                lastWakeSource = powerHistory.LastWakeSource,
                lastWakeSourceDetail = powerHistory.LastWakeSourceDetail,
                lastWakeLikelyWol = powerHistory.LastWakeLikelyWol,
                history = powerHistory.History.Select(h => new
                {
                    eventType = h.EventType,
                    sleepTime = h.SleepTime,
                    wakeTime = h.WakeTime,
                    sleepDurationSec = h.SleepDurationSec,
                    wakeSource = h.WakeSource,
                    wakeSourceDetail = h.WakeSourceDetail,
                    likelyWakeOnLan = h.LikelyWakeOnLan
                }).ToList()
            },
            topProcesses = new
            {
                cpu = s.TopCpuProcesses.Select(p => new { pid = p.Pid, name = p.Name, cpuPercent = Math.Round(p.CpuPercent, 1), memoryMb = Math.Round(p.MemoryMb, 1) }).ToList(),
                memory = s.TopMemoryProcesses.Select(p => new { pid = p.Pid, name = p.Name, cpuPercent = Math.Round(p.CpuPercent, 1), memoryMb = Math.Round(p.MemoryMb, 1) }).ToList()
            }
        };

        string monText = string.Join(", ", monitors.Select(m => $"{m.Name}({m.Width}x{m.Height}@{m.RefreshRateHz?.ToString("0") ?? "?"}Hz {m.Connection})"));
        string text = $"[{s.HealthLabel}] CPU {s.CpuPercent:0.0}% ({s.CpuClockGhz:0.00} GHz) | RAM {s.MemoryPercent:0.0}% ({s.MemoryUsedGb:0.1}/{s.MemoryTotalGb:0.0} GB) | GPU {(s.GpuAvailable ? $"{s.GpuName} {s.GpuPercent:0}% {(s.GpuTempC.HasValue ? $"{s.GpuTempC:0}C" : "")}" : "N/A")} | Session={session.State} | Monitors=[{monText}]";
        return PrintOk(json, data, text);
    }

    private static (bool Connected, List<string> BlackedOut) QueryResidentScreenBlackout()
    {
        string? reply = SendIpcCommand("screen-status");
        if (reply == null) return (false, new List<string>());
        if (reply.Equals("NONE", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(reply))
            return (true, new List<string>());
        return (true, reply.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList());
    }

    // ==================== launch ====================
    private static int HandleLaunch(string[] args, bool json)
    {
        var settings = new ZenSettingsService();
        var svc = new ZenLaunchService(settings.DataDirectory);
        string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "list";
        string[] rest = args.Skip(1).ToArray();

        switch (sub)
        {
            case "list":
                return PrintOk(json, new { count = svc.Items.Count, items = svc.Items },
                    string.Join(Environment.NewLine, svc.Items.Select((x, i) => $"[{i}] {x.Name} ({x.Category}) -> {x.TargetPath} [id={x.Id}]")));

            case "run":
            {
                string? query = GetPositional(rest, 0);
                if (string.IsNullOrWhiteSpace(query)) return PrintError(json, "Usage: launch run <name-or-id> [--admin]");
                var item = FindLaunchItem(svc, query);
                if (item == null) return PrintError(json, $"Launch item not found: {query}");
                bool admin = HasFlag(rest, "--admin");
                var (ok, msg) = svc.Launch(item, admin ? true : null);
                NotifyResident("reload-launch");
                return ok ? PrintOk(json, new { item.Id, item.Name, item.TargetPath, message = msg }, msg) : PrintError(json, msg);
            }

            case "add":
            {
                string? target = GetPositional(rest, 0);
                if (string.IsNullOrWhiteSpace(target)) return PrintError(json, "Usage: launch add <path-or-url> [--name N] [--category C] [--args A] [--admin]");
                string? name = GetOption(rest, "--name");
                string? category = GetOption(rest, "--category");
                string? arguments = GetOption(rest, "--args");
                string? iconPath = GetOption(rest, "--icon");
                bool admin = HasFlag(rest, "--admin");

                var item = new LaunchItem
                {
                    Name = string.IsNullOrWhiteSpace(name) ? (Path.GetFileNameWithoutExtension(target) is { Length: > 0 } stem ? stem : target) : name,
                    TargetPath = target,
                    IconPath = iconPath ?? "",
                    Category = string.IsNullOrWhiteSpace(category) ? "アプリ" : category,
                    Arguments = arguments ?? "",
                    RunAsAdmin = admin
                };
                svc.AddOrUpdate(item);
                NotifyResident("reload-launch");
                return PrintOk(json, new { added = item }, $"Added launch item: {item.Name} (id={item.Id})");
            }

            case "remove":
            {
                string? query = GetPositional(rest, 0);
                if (string.IsNullOrWhiteSpace(query)) return PrintError(json, "Usage: launch remove <name-or-id>");
                var item = FindLaunchItem(svc, query);
                if (item == null) return PrintError(json, $"Launch item not found: {query}");
                svc.Remove(item);
                NotifyResident("reload-launch");
                return PrintOk(json, new { removedId = item.Id, removedName = item.Name }, $"Removed: {item.Name}");
            }

            case "move":
            {
                string? query = GetPositional(rest, 0);
                string? idxStr = GetPositional(rest, 1);
                if (string.IsNullOrWhiteSpace(query) || !int.TryParse(idxStr, out int idx))
                    return PrintError(json, "Usage: launch move <name-or-id> <targetIndex>");
                var item = FindLaunchItem(svc, query);
                if (item == null) return PrintError(json, $"Launch item not found: {query}");
                svc.MoveItemToIndex(item, idx);
                NotifyResident("reload-launch");
                return PrintOk(json, new { movedId = item.Id, newIndex = svc.Items.IndexOf(item) }, $"Moved {item.Name} to index {svc.Items.IndexOf(item)}");
            }

            default:
                return PrintError(json, $"Unknown launch subcommand: {sub}");
        }
    }

    private static LaunchItem? FindLaunchItem(ZenLaunchService svc, string query)
    {
        if (int.TryParse(query, out int idx) && idx >= 0 && idx < svc.Items.Count)
            return svc.Items[idx];
        return svc.Items.FirstOrDefault(x => x.Id.Equals(query, StringComparison.OrdinalIgnoreCase))
            ?? svc.Items.FirstOrDefault(x => x.Name.Equals(query, StringComparison.OrdinalIgnoreCase))
            ?? svc.Items.FirstOrDefault(x => x.Name.Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    // ==================== eject ====================
    private static int HandleEject(string[] args, bool json)
    {
        string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "list";
        string[] rest = args.Skip(1).ToArray();

        if (sub == "list")
        {
            var drives = UsbEjectEngine.GetEjectableDrives();
            return PrintOk(json, new { count = drives.Count, drives },
                drives.Count == 0 ? "No ejectable USB/removable drives found." : string.Join(Environment.NewLine, drives.Select(d => $"{d.DriveLetter} {d.ModelName} ({d.BusName}, {d.FreeGb:0.1}/{d.TotalGb:0.1} GB free)")));
        }

        if (sub == "run")
        {
            string? letter = GetPositional(rest, 0)?.TrimEnd('\\');
            if (string.IsNullOrWhiteSpace(letter)) return PrintError(json, "Usage: eject run <driveLetter> (e.g. E:)");
            if (!letter.EndsWith(":")) letter += ":";
            var drive = UsbEjectEngine.GetEjectableDrives().FirstOrDefault(d => d.DriveLetter.Equals(letter, StringComparison.OrdinalIgnoreCase));
            if (drive == null) return PrintError(json, $"Ejectable drive not found: {letter}");
            var res = UsbEjectEngine.EjectDrive(drive);
            return res.Success
                ? PrintOk(json, res, res.Message)
                : PrintError(json, res.Message, res);
        }

        return PrintError(json, $"Unknown eject subcommand: {sub}");
    }

    // ==================== clean ====================
    private static int HandleClean(string[] args, bool json)
    {
        string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "scan";
        string[] rest = args.Skip(1).ToArray();

        var targets = ZenCleanEngine.ScanAsync(CancellationToken.None).GetAwaiter().GetResult();
        if (sub == "scan")
        {
            long total = targets.Sum(t => t.SizeBytes);
            return PrintOk(json, new
            {
                totalBytes = total,
                totalText = FormatHelper.FormatBytes(total),
                categories = targets.Select(t => new { key = t.Kind.ToString(), t.Name, t.Selected, t.SizeBytes, t.SizeText, t.FileCount })
            }, string.Join(Environment.NewLine, targets.Select(t => $"{t.Kind}: {t.SizeText} ({t.CountText}) - {t.Name}")));
        }

        if (sub == "run")
        {
            bool all = HasFlag(rest, "--all");
            string? cats = GetOption(rest, "--categories");
            if (all)
            {
                foreach (var t in targets) t.Selected = true;
            }
            else if (!string.IsNullOrWhiteSpace(cats))
            {
                var wanted = cats.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                foreach (var t in targets)
                    t.Selected = wanted.Any(w => t.Kind.ToString().Contains(w, StringComparison.OrdinalIgnoreCase));
            }

            var res = ZenCleanEngine.CleanAsync(targets, CancellationToken.None).GetAwaiter().GetResult();
            return PrintOk(json, new { res.FreedBytes, freedText = FormatHelper.FormatBytes(res.FreedBytes), res.DeletedFiles, res.SkippedLocked },
                $"Freed {FormatHelper.FormatBytes(res.FreedBytes)} ({res.DeletedFiles} deleted, {res.SkippedLocked} skipped)");
        }

        return PrintError(json, $"Unknown clean subcommand: {sub}");
    }

    // ==================== tidy ====================
    private static int HandleTidy(string[] args, bool json)
    {
        var settings = new ZenSettingsService();
        var store = new RuleStore(settings.DataDirectory);
        var engine = new FileTidyEngine(store);
        string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "history";
        string[] rest = args.Skip(1).ToArray();

        if (sub == "history")
        {
            return PrintOk(json, new { count = store.History.Count, batches = store.History.Select(b => new { b.Id, b.ExecutedAt, b.Description, b.Undone, count = b.Records.Count }) },
                string.Join(Environment.NewLine, store.History.Select(b => $"{b.Id} [{b.StatusText}] {b.TimeText} {b.Description}")));
        }

        if (sub == "undo")
        {
            string? id = GetPositional(rest, 0);
            var batch = string.IsNullOrWhiteSpace(id)
                ? store.History.FirstOrDefault(b => !b.Undone)
                : store.History.FirstOrDefault(b => b.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (batch == null) return PrintError(json, "No undoable batch found.");
            var res = engine.UndoBatchAsync(batch, CancellationToken.None).GetAwaiter().GetResult();
            return PrintOk(json, new { batch.Id, res.Succeeded, res.Skipped, res.Failed }, $"Undone {batch.Id}: {res.Succeeded} restored");
        }

        string? dir = GetPositional(rest, 0);
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            return PrintError(json, "Valid target directory required.");

        bool recursive = HasFlag(rest, "--recursive");
        bool hidden = HasFlag(rest, "--hidden");

        if (sub == "duplicates")
        {
            var dups = engine.FindDuplicatesAsync(dir, recursive, hidden, DuplicateKeepPolicy.Newest, null, CancellationToken.None).GetAwaiter().GetResult();
            return PrintOk(json, new { count = dups.Count, groups = dups.Select(d => d.GroupIndex).Distinct().Count(), items = dups },
                $"Found {dups.Count} duplicate entries across {dups.Select(d => d.GroupIndex).Distinct().Count()} groups.");
        }

        if (sub is "plan" or "run")
        {
            string modeStr = (GetOption(rest, "--mode") ?? "category").ToLowerInvariant();
            var mode = modeStr switch
            {
                "date" => SortMode.Date,
                "category_date" or "both" => SortMode.CategoryAndDate,
                "rules" or "custom" => SortMode.CustomRules,
                _ => SortMode.Category
            };
            var cfg = new SortConfig { SourceDir = dir, Mode = mode, Recursive = recursive, IncludeHidden = hidden };
            var plan = engine.BuildOrganizePlanAsync(cfg, CancellationToken.None).GetAwaiter().GetResult();

            if (sub == "plan")
            {
                return PrintOk(json, new { count = plan.Count, totalBytes = plan.Sum(p => p.SizeBytes), actions = plan.Select(p => new { p.SourcePath, p.DestinationPath, action = p.Action.ToString(), p.Reason, p.SizeBytes }) },
                    $"Planned {plan.Count} actions ({FormatHelper.FormatBytes(plan.Sum(p => p.SizeBytes))})");
            }

            var res = engine.ExecutePlanAsync(plan, CollisionPolicy.Rename, HasFlag(rest, "--remove-empty"), dir, $"CLI {mode}: {Path.GetFileName(dir)}", CancellationToken.None).GetAwaiter().GetResult();
            return PrintOk(json, new { res.Succeeded, res.Skipped, res.Failed, res.ProcessedBytes, batchId = store.History.FirstOrDefault()?.Id },
                $"Executed: {res.Succeeded} succeeded, {res.Skipped} skipped, {res.Failed} failed");
        }

        return PrintError(json, $"Unknown tidy subcommand: {sub}");
    }

    // ==================== clip ====================
    private static int HandleClip(string[] args, bool json)
    {
        var settings = new ZenSettingsService();
        using var svc = new ZenClipService(settings.DataDirectory, enabled: false);
        string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "list";
        string[] rest = args.Skip(1).ToArray();

        if (sub == "list")
        {
            bool pinnedOnly = HasFlag(rest, "--pinned");
            int limit = int.TryParse(GetOption(rest, "--limit"), out int l) ? Math.Clamp(l, 1, 200) : 25;
            var list = svc.Items.Where(x => !pinnedOnly || x.Pinned).OrderByDescending(x => x.Pinned).ThenByDescending(x => x.CapturedAt).Take(limit).ToList();
            return PrintOk(json, new { count = list.Count, items = list },
                string.Join(Environment.NewLine, list.Select((x, i) => $"[{i}] {(x.Pinned ? "[PIN] " : "")}{x.DisplayTitle}: {x.Preview} (id={x.Id})")));
        }

        if (sub == "add")
        {
            string? text = GetPositional(rest, 0);
            if (string.IsNullOrWhiteSpace(text)) return PrintError(json, "Usage: clip add <text> [--title T]");
            svc.AddSnippet(GetOption(rest, "--title") ?? "", text);
            NotifyResident("reload-clip");
            return PrintOk(json, new { added = svc.Items.FirstOrDefault() }, "Snippet added.");
        }

        if (sub == "copy")
        {
            string? query = GetPositional(rest, 0);
            if (string.IsNullOrWhiteSpace(query)) return PrintError(json, "Usage: clip copy <id-or-index>");
            ClipEntry? item = int.TryParse(query, out int idx) && idx >= 0 && idx < svc.Items.Count
                ? svc.Items[idx]
                : svc.Items.FirstOrDefault(x => x.Id.Equals(query, StringComparison.OrdinalIgnoreCase));
            if (item == null) return PrintError(json, $"Clip item not found: {query}");
            bool ok = svc.CopyToClipboard(item.Text);
            return ok ? PrintOk(json, new { copiedId = item.Id }, "Copied to clipboard.") : PrintError(json, "Failed to write to clipboard.");
        }

        return PrintError(json, $"Unknown clip subcommand: {sub}");
    }

    // ==================== awake (IPC to resident) ====================
    private static int HandleAwake(string[] args, bool json)
    {
        string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "status";
        string[] rest = args.Skip(1).ToArray();

        string ipcCmd = sub switch
        {
            "on" => $"awake-on:{(int.TryParse(GetOption(rest, "--minutes"), out int m) && m > 0 ? m : 0)}",
            "off" => "awake-off",
            "status" => "awake-status",
            _ => ""
        };
        if (string.IsNullOrEmpty(ipcCmd)) return PrintError(json, "Usage: awake <on|off|status> [--minutes N]");

        string? reply = SendIpcCommand(ipcCmd);
        if (reply == null)
            return PrintError(json, "ZenGadgets resident process is not running. Start with 'ZenGadgets.exe --minimized' first.");
        return PrintOk(json, new { command = sub, residentReply = reply }, reply);
    }

    // ==================== screen (IPC + monitor list) ====================
    private static int HandleScreen(string[] args, bool json)
    {
        string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "monitors";
        string[] rest = args.Skip(1).ToArray();

        if (sub == "monitors")
        {
            var (connected, blackedOut) = QueryResidentScreenBlackout();
            var monitors = DisplayInfoReader.GetActiveDisplays(connected ? blackedOut : null);
            return PrintOk(json, new
            {
                count = monitors.Count,
                residentConnected = connected,
                blackoutActive = connected ? (bool?)(blackedOut.Count > 0) : null,
                blackoutMonitors = connected ? blackedOut : new List<string>(),
                monitors
            }, string.Join(Environment.NewLine, monitors.Select(m => $"{m.DeviceName} {m.Name} {(m.Primary ? "[Primary] " : "")}{m.Width}x{m.Height}@{m.RefreshRateHz?.ToString("0.#") ?? "?"}Hz ({m.Connection}, {m.Orientation})")));
        }

        string? mon = GetOption(rest, "--monitor");
        string ipcCmd = sub switch
        {
            "blackout" => string.IsNullOrWhiteSpace(mon) ? "blackout" : $"screen-blackout:{mon}",
            "wake" => string.IsNullOrWhiteSpace(mon) ? "screen-wake-all" : $"screen-wake:{mon}",
            "save-layout" => "screen-save-layout",
            "restore-layout" => "screen-restore-layout",
            _ => ""
        };
        if (string.IsNullOrEmpty(ipcCmd))
            return PrintError(json, "Usage: screen <monitors|blackout|wake|save-layout|restore-layout> [--monitor DISPLAY1]");

        string? reply = SendIpcCommand(ipcCmd);
        if (reply == null)
            return PrintError(json, "ZenGadgets resident process is not running. Start with 'ZenGadgets.exe --minimized' first.");
        return PrintOk(json, new { command = sub, residentReply = reply }, reply);
    }

    // ==================== pin ====================
    private static int HandlePin(string[] args, bool json)
    {
        string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "list";
        string[] rest = args.Skip(1).ToArray();

        if (sub == "list")
        {
            var wins = ZenPinEngine.ListWindows();
            var data = wins.Select((w, i) => new
            {
                index = i,
                hwnd = w.Handle.ToInt64(),
                pid = w.Pid,
                process = w.ProcessName,
                title = w.Title,
                topMost = w.IsTopMost,
                opacityPercent = w.OpacityPercent
            }).ToList();
            return PrintOk(json, new { count = data.Count, windows = data },
                string.Join(Environment.NewLine, data.Select(w => $"[{w.index}] {(w.topMost ? "[TOP] " : "")}{w.title} ({w.process}, {w.opacityPercent}%)")));
        }

        if (sub == "set")
        {
            string? query = GetPositional(rest, 0);
            if (string.IsNullOrWhiteSpace(query))
                return PrintError(json, "Usage: pin set <title-or-process-or-index> [--topmost true|false] [--opacity 35..100]");

            var wins = ZenPinEngine.ListWindows();
            PinWindowItem? target = int.TryParse(query, out int idx) && idx >= 0 && idx < wins.Count
                ? wins[idx]
                : wins.FirstOrDefault(w => w.Title.Contains(query, StringComparison.OrdinalIgnoreCase) || w.ProcessName.Equals(query, StringComparison.OrdinalIgnoreCase));
            if (target == null) return PrintError(json, $"Window not found: {query}");

            string? topArg = GetOption(rest, "--topmost");
            string? opArg = GetOption(rest, "--opacity");
            bool topMost = target.IsTopMost;
            int opacity = target.OpacityPercent;

            if (!string.IsNullOrWhiteSpace(topArg) && bool.TryParse(topArg, out bool parsedTop))
            {
                ZenPinEngine.SetTopMost(target.Handle, parsedTop);
                topMost = parsedTop;
            }
            if (!string.IsNullOrWhiteSpace(opArg) && int.TryParse(opArg, out int parsedOp))
            {
                ZenPinEngine.SetOpacity(target.Handle, parsedOp);
                opacity = Math.Clamp(parsedOp, 30, 100);
            }
            if (string.IsNullOrWhiteSpace(topArg) && string.IsNullOrWhiteSpace(opArg))
            {
                topMost = !target.IsTopMost;
                ZenPinEngine.SetTopMost(target.Handle, topMost);
            }

            return PrintOk(json, new { target.Title, target.ProcessName, topMost, opacityPercent = opacity },
                $"Updated '{target.Title}': topMost={topMost}, opacity={opacity}%");
        }

        if (sub == "reset")
        {
            int count = ZenPinEngine.ResetAllModified();
            return PrintOk(json, new { resetCount = count }, $"Reset {count} windows.");
        }

        return PrintError(json, $"Unknown pin subcommand: {sub}");
    }

    // ==================== audio ====================
    private static int HandleAudio(string[] args, bool json)
    {
        string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "list";
        string[] rest = args.Skip(1).ToArray();

        if (sub == "list")
        {
            var devices = ZenAudioEngine.GetPlaybackDevices();
            var apps = ZenAudioEngine.GetAppSessions();
            var (vol, muted) = ZenAudioEngine.GetMasterVolume();
            return PrintOk(json, new { volumePercent = vol, muted, deviceCount = devices.Count, devices, appCount = apps.Count, apps },
                $"Master Volume: {vol}% {(muted ? "[MUTED]" : "")}\n" +
                "[Devices]\n" +
                string.Join(Environment.NewLine, devices.Select((d, i) => $"  [{i}] {(d.IsDefault ? "* " : "  ")}{d.Name} ({d.VolumePercent}%{(d.Muted ? " MUTED" : "")})")) +
                "\n[Apps]\n" +
                (apps.Count == 0 ? "  (none)" : string.Join(Environment.NewLine, apps.Select(a => $"  [PID {a.Pid}] {(a.IsActive ? "[PLAYING] " : "")}{a.DisplayName}: {a.VolumePercent}%{(a.Muted ? " MUTED" : "")}"))));
        }

        if (sub == "apps")
        {
            var apps = ZenAudioEngine.GetAppSessions();
            return PrintOk(json, new { count = apps.Count, apps },
                apps.Count == 0
                    ? "No active audio application sessions."
                    : string.Join(Environment.NewLine, apps.Select(a => $"[PID {a.Pid}] {(a.IsActive ? "* " : "  ")}{a.DisplayName} ({a.ProcessName}): {a.VolumePercent}%{(a.Muted ? " [MUTED]" : "")}")));
        }

        if (sub == "app-volume")
        {
            string? query = GetPositional(rest, 0);
            string? valStr = GetPositional(rest, 1);
            if (string.IsNullOrWhiteSpace(query) || !int.TryParse(valStr, out int pct))
                return PrintError(json, "Usage: audio app-volume <process-or-pid> <0..100>");

            var apps = ZenAudioEngine.GetAppSessions();
            var target = ZenAudioEngine.FindAppSession(apps, query);
            if (target == null) return PrintError(json, $"Audio app session not found: {query}");

            int clamped = Math.Clamp(pct, 0, 100);
            bool ok = ZenAudioEngine.SetAppVolume(target, clamped);
            if (ok && target.Muted && clamped > 0) ZenAudioEngine.SetAppMute(target, false);
            return ok
                ? PrintOk(json, new { target.Pid, target.ProcessName, target.DisplayName, volumePercent = clamped }, $"Set {target.ProcessName} volume to {clamped}%")
                : PrintError(json, $"Failed to set volume for {target.ProcessName}");
        }

        if (sub == "app-mute")
        {
            string? query = GetPositional(rest, 0);
            if (string.IsNullOrWhiteSpace(query))
                return PrintError(json, "Usage: audio app-mute <process-or-pid> [on|off|toggle]");

            var apps = ZenAudioEngine.GetAppSessions();
            var target = ZenAudioEngine.FindAppSession(apps, query);
            if (target == null) return PrintError(json, $"Audio app session not found: {query}");

            string mode = (GetPositional(rest, 1) ?? "toggle").ToLowerInvariant();
            bool mute = mode switch
            {
                "on" or "true" or "1" => true,
                "off" or "false" or "0" => false,
                _ => !target.Muted
            };
            bool ok = ZenAudioEngine.SetAppMute(target, mute);
            return ok
                ? PrintOk(json, new { target.Pid, target.ProcessName, muted = mute }, $"{target.ProcessName} mute -> {(mute ? "ON" : "OFF")}")
                : PrintError(json, $"Failed to change mute for {target.ProcessName}");
        }

        if (sub == "device-volume")
        {
            string? query = GetPositional(rest, 0);
            string? valStr = GetPositional(rest, 1);
            if (string.IsNullOrWhiteSpace(query) || !int.TryParse(valStr, out int pct))
                return PrintError(json, "Usage: audio device-volume <device-name-or-index> <0..100>");

            var devices = ZenAudioEngine.GetPlaybackDevices();
            AudioDeviceInfo? dev = int.TryParse(query, out int idx) && idx >= 0 && idx < devices.Count
                ? devices[idx]
                : devices.FirstOrDefault(d => d.Id.Equals(query, StringComparison.OrdinalIgnoreCase))
                  ?? devices.FirstOrDefault(d => d.Name.Contains(query, StringComparison.OrdinalIgnoreCase));
            if (dev == null) return PrintError(json, $"Audio device not found: {query}");

            int clamped = Math.Clamp(pct, 0, 100);
            bool ok = ZenAudioEngine.SetDeviceVolume(dev.Id, clamped);
            if (ok && dev.Muted && clamped > 0) ZenAudioEngine.SetDeviceMute(dev.Id, false);
            return ok
                ? PrintOk(json, new { dev.Id, dev.Name, volumePercent = clamped }, $"Set device '{dev.Name}' volume to {clamped}%")
                : PrintError(json, $"Failed to set volume for '{dev.Name}'");
        }

        if (sub == "set")
        {
            string? query = GetPositional(rest, 0);
            if (string.IsNullOrWhiteSpace(query)) return PrintError(json, "Usage: audio set <name-or-id-or-index>");
            var devices = ZenAudioEngine.GetPlaybackDevices();
            AudioDeviceInfo? dev = int.TryParse(query, out int idx) && idx >= 0 && idx < devices.Count
                ? devices[idx]
                : devices.FirstOrDefault(d => d.Id.Equals(query, StringComparison.OrdinalIgnoreCase))
                  ?? devices.FirstOrDefault(d => d.Name.Contains(query, StringComparison.OrdinalIgnoreCase));
            if (dev == null) return PrintError(json, $"Audio device not found: {query}");

            bool ok = ZenAudioEngine.SetDefaultPlaybackDevice(dev.Id);
            return ok
                ? PrintOk(json, new { switchedTo = dev.Name, id = dev.Id }, $"Switched default output to: {dev.Name}")
                : PrintError(json, $"Failed to switch default output to: {dev.Name}");
        }

        if (sub == "volume")
        {
            string? valStr = GetPositional(rest, 0);
            if (string.IsNullOrWhiteSpace(valStr) || !int.TryParse(valStr, out int pct))
            {
                var (cur, muted) = ZenAudioEngine.GetMasterVolume();
                return PrintOk(json, new { volumePercent = cur, muted }, $"Volume: {cur}% {(muted ? "[MUTED]" : "")}");
            }
            bool ok = ZenAudioEngine.SetMasterVolume(pct);
            var (after, m2) = ZenAudioEngine.GetMasterVolume();
            return ok
                ? PrintOk(json, new { volumePercent = after, muted = m2 }, $"Volume set to {after}%")
                : PrintError(json, "Failed to set master volume.");
        }

        if (sub == "mute")
        {
            string arg = (GetPositional(rest, 0) ?? "toggle").ToLowerInvariant();
            var (_, curMute) = ZenAudioEngine.GetMasterVolume();
            bool target = arg switch
            {
                "on" or "true" or "1" => true,
                "off" or "false" or "0" => false,
                _ => !curMute
            };
            bool ok = ZenAudioEngine.SetMasterMute(target);
            return ok
                ? PrintOk(json, new { muted = target }, $"Mute: {(target ? "ON" : "OFF")}")
                : PrintError(json, "Failed to change mute state.");
        }

        return PrintError(json, $"Unknown audio subcommand: {sub}");
    }

    // ==================== note ====================
    private static int HandleNote(string[] args, bool json)
    {
        var svc = new ZenNoteService();
        string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "list";
        string[] rest = args.Skip(1).ToArray();

        if (sub == "list")
        {
            var list = svc.GetAll(GetOption(rest, "--query"));
            return PrintOk(json, new { count = list.Count, notes = list },
                string.Join(Environment.NewLine, list.Select(n => $"[{n.Id}] {(n.Pinned ? "[PIN] " : "")}{n.Title} ({n.UpdatedAt:yyyy-MM-dd HH:mm})")));
        }

        if (sub == "get")
        {
            string? q = GetPositional(rest, 0);
            if (string.IsNullOrWhiteSpace(q)) return PrintError(json, "Usage: note get <id-or-title>");
            var n = svc.Get(q);
            return n == null
                ? PrintError(json, $"Note not found: {q}")
                : PrintOk(json, n, $"# {n.Title}\n{n.Content}");
        }

        if (sub == "add")
        {
            string? title = GetPositional(rest, 0);
            if (string.IsNullOrWhiteSpace(title)) return PrintError(json, "Usage: note add <title> [--content TEXT] [--pin]");
            string content = GetOption(rest, "--content") ?? "";
            bool pin = HasFlag(rest, "--pin");
            var created = svc.Create(title, content, pin);
            NotifyResident("reload-note");
            return PrintOk(json, new { created }, $"Created note [{created.Id}] {created.Title}");
        }

        if (sub == "delete")
        {
            string? q = GetPositional(rest, 0);
            if (string.IsNullOrWhiteSpace(q)) return PrintError(json, "Usage: note delete <id-or-title>");
            bool ok = svc.Delete(q);
            if (ok) NotifyResident("reload-note");
            return ok ? PrintOk(json, new { deleted = q }, $"Deleted note: {q}") : PrintError(json, $"Note not found: {q}");
        }

        return PrintError(json, $"Unknown note subcommand: {sub}");
    }

    // ==================== snap ====================
    private static int HandleSnap(string[] args, bool json)
    {
        string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "convert";
        string[] rest = args.Skip(1).ToArray();
        if (sub != "convert") return PrintError(json, "Usage: snap convert <file-or-dir> [--format jpg|png|bmp] [--quality 85] [--max-edge 1920] [--out DIR] [--keep-exif]");

        string? target = GetPositional(rest, 0);
        if (string.IsNullOrWhiteSpace(target)) return PrintError(json, "Input image file or directory required.");

        var opts = new SnapOptions
        {
            Format = GetOption(rest, "--format") ?? "jpg",
            JpegQuality = int.TryParse(GetOption(rest, "--quality"), out int q) ? q : 85,
            MaxEdge = int.TryParse(GetOption(rest, "--max-edge"), out int m) ? m : 1920,
            OutputDirectory = GetOption(rest, "--out"),
            StripMetadata = !HasFlag(rest, "--keep-exif")
        };

        var batch = ZenSnapEngine.ConvertBatch(new[] { target }, opts);
        return batch.SucceededCount > 0 || batch.TotalCount == 0
            ? PrintOk(json, batch, $"Converted {batch.SucceededCount}/{batch.TotalCount} images (saved {ZenSnapEngine.FormatBytes(batch.SavedBytes)})")
            : PrintError(json, "All image conversions failed.", batch);
    }

    // ==================== rename ====================
    private static int HandleRename(string[] args, bool json)
    {
        string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "preview";
        string[] rest = args.Skip(1).ToArray();

        if (sub == "undo")
        {
            var undoRes = ZenRenameEngine.UndoLast();
            return PrintOk(json, undoRes, undoRes.Message);
        }

        if (sub is not ("preview" or "run"))
            return PrintError(json, "Usage: rename <preview|run|undo> <dir> [--find F] [--replace R] [--regex] [--prefix P] [--suffix S] [--number] [--start 1] [--digits 3] [--date] [--ext E] [--lower-ext]");

        string? dir = GetPositional(rest, 0);
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            return PrintError(json, "Valid target directory required.");

        var rule = new RenameRule
        {
            FindText = GetOption(rest, "--find") ?? "",
            ReplaceText = GetOption(rest, "--replace") ?? "",
            UseRegex = HasFlag(rest, "--regex"),
            Prefix = GetOption(rest, "--prefix") ?? "",
            Suffix = GetOption(rest, "--suffix") ?? "",
            AddNumbering = HasFlag(rest, "--number"),
            NumberStart = int.TryParse(GetOption(rest, "--start"), out int s) ? s : 1,
            NumberDigits = int.TryParse(GetOption(rest, "--digits"), out int d) ? d : 3,
            AddDatePrefix = HasFlag(rest, "--date"),
            NewExtension = GetOption(rest, "--ext") ?? "",
            LowercaseExtension = HasFlag(rest, "--lower-ext")
        };

        var files = Directory.EnumerateFiles(dir).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        var preview = ZenRenameEngine.BuildPreview(files, rule);

        if (sub == "preview")
        {
            return PrintOk(json, new { total = preview.Count, willChange = preview.Count(r => r.WillChange), collisions = preview.Count(r => r.HasCollision), items = preview },
                string.Join(Environment.NewLine, preview.Select(r => $"{r.OriginalName} -> {r.NewName} [{r.Status}]")));
        }

        if (preview.Any(r => r.HasCollision))
            return PrintError(json, "Rename aborted due to name collisions or invalid characters.", preview.Where(r => r.HasCollision));

        var exec = ZenRenameEngine.Execute(preview);
        return PrintOk(json, exec, exec.Message);
    }

    // ==================== color ====================
    private static int HandleColor(string[] args, bool json)
    {
        string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "history";
        string[] rest = args.Skip(1).ToArray();

        if (sub == "convert")
        {
            string? hex = GetPositional(rest, 0);
            if (string.IsNullOrWhiteSpace(hex) || !ZenColorService.TryParseHex(hex, out byte r, out byte g, out byte b))
                return PrintError(json, "Usage: color convert <#RRGGBB>");
            var (h, s, l) = ZenColorService.RgbToHsl(r, g, b);
            var data = new
            {
                hex = ZenColorService.FormatHex(r, g, b),
                wpf = ZenColorService.FormatWpfHex(r, g, b),
                rgb = ZenColorService.FormatRgb(r, g, b),
                hsl = ZenColorService.FormatHsl(r, g, b),
                r, g, b, h, s, l
            };
            return PrintOk(json, data, $"{data.hex} | {data.rgb} | {data.hsl}");
        }

        if (sub == "history")
        {
            var svc = new ZenColorService();
            var list = svc.GetAll();
            return PrintOk(json, new { count = list.Count, colors = list },
                string.Join(Environment.NewLine, list.Select(c => $"{c.Hex} rgb({c.R},{c.G},{c.B})")));
        }

        return PrintError(json, $"Unknown color subcommand: {sub}");
    }

    // ==================== ocr ====================
    private static int HandleOcr(string[] args, bool json)
    {
        string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "file";
        string[] rest = args.Skip(1).ToArray();
        if (sub != "file") return PrintError(json, "Usage: ocr file <imagePath> [--lang auto|ja|en-US]");

        string? path = GetPositional(rest, 0);
        if (string.IsNullOrWhiteSpace(path)) return PrintError(json, "Image file path required.");

        string? lang = GetOption(rest, "--lang");
        var res = ZenOcrEngine.RecognizeImageFileAsync(path, lang).GetAwaiter().GetResult();
        return res.Success
            ? PrintOk(json, res, res.Text)
            : PrintError(json, res.Error ?? "OCR failed", res);
    }

    // ==================== timer (IPC to resident) ====================
    private static int HandleTimer(string[] args, bool json)
    {
        string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "status";
        string[] rest = args.Skip(1).ToArray();

        string ipcCmd = sub switch
        {
            "start" => $"timer-start:{(GetPositional(rest, 0) ?? "3")}|{GetOption(rest, "--label") ?? "タイマー"}",
            "pomodoro" => "timer-pomodoro",
            "stop" or "reset" => "timer-stop",
            "status" => "timer-status",
            _ => ""
        };
        if (string.IsNullOrEmpty(ipcCmd))
            return PrintError(json, "Usage: timer <start <min>|pomodoro|stop|status> [--label NAME]");

        string? reply = SendIpcCommand(ipcCmd);
        if (reply == null)
            return PrintError(json, "ZenGadgets resident process is not running. Start with 'ZenGadgets.exe --minimized' first.");
        return PrintOk(json, new { command = sub, residentReply = reply }, reply);
    }

    // ==================== net ====================
    private static int HandleNet(string[] args, bool json)
    {
        string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "ports";
        string[] rest = args.Skip(1).ToArray();

        if (sub == "ports")
        {
            bool listenOnly = !HasFlag(rest, "--all");
            var ports = ZenNetEngine.GetActivePorts(listenOnly);
            return PrintOk(json, new { count = ports.Count, ports },
                string.Join(Environment.NewLine, ports.Take(40).Select(p => $"{p.Protocol,-4} {p.LocalAddress}:{p.LocalPort,-6} {p.State,-11} PID={p.Pid,-6} {p.ProcessName}")));
        }

        if (sub == "adapters")
        {
            var adapters = ZenNetEngine.GetLocalAdapters();
            return PrintOk(json, new { count = adapters.Count, adapters },
                string.Join(Environment.NewLine, adapters.Select(a => $"{a.Name}: {a.IPv4} (MAC {a.MacAddress}, GW {a.Gateway})")));
        }

        if (sub == "ip")
        {
            var (ok, ip) = ZenNetEngine.FetchPublicIpAsync().GetAwaiter().GetResult();
            return ok ? PrintOk(json, new { publicIp = ip }, ip) : PrintError(json, ip);
        }

        if (sub == "wol")
        {
            string? query = GetPositional(rest, 0);
            if (string.IsNullOrWhiteSpace(query)) return PrintError(json, "Usage: net wol <mac-or-saved-name> [--ip 255.255.255.255] [--port 9]");

            var saved = ZenNetEngine.LoadWolTargets()
                .FirstOrDefault(t => t.Name.Equals(query, StringComparison.OrdinalIgnoreCase) || t.Id.Equals(query, StringComparison.OrdinalIgnoreCase));
            string mac = saved?.MacAddress ?? query;
            string ip = GetOption(rest, "--ip") ?? saved?.BroadcastIp ?? "255.255.255.255";
            int port = int.TryParse(GetOption(rest, "--port"), out int p) ? p : (saved?.Port ?? 9);

            var (ok, msg) = ZenNetEngine.SendWakeOnLan(mac, ip, port);
            return ok ? PrintOk(json, new { mac, broadcastIp = ip, port, message = msg }, msg) : PrintError(json, msg);
        }

        return PrintError(json, $"Unknown net subcommand: {sub}");
    }

    // ==================== qr ====================
    private static int HandleQr(string[] args, bool json)
    {
        string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "generate";
        string[] rest = args.Skip(1).ToArray();
        string? outPath = GetOption(rest, "--out");

        string payload;
        if (sub == "wifi")
        {
            string? ssid = GetPositional(rest, 0);
            if (string.IsNullOrWhiteSpace(ssid)) return PrintError(json, "Usage: qr wifi <ssid> --pass <password> --out <file.png>");
            payload = ZenQrEngine.BuildWifiPayload(ssid, GetOption(rest, "--pass") ?? "");
        }
        else if (sub == "generate")
        {
            payload = GetPositional(rest, 0) ?? "";
            if (string.IsNullOrWhiteSpace(payload)) return PrintError(json, "Usage: qr generate <text> --out <file.png>");
        }
        else
        {
            return PrintError(json, $"Unknown qr subcommand: {sub}");
        }

        var qr = ZenQrEngine.Encode(payload);
        if (!qr.Success) return PrintError(json, qr.Error ?? "QR encode failed.");

        if (!string.IsNullOrWhiteSpace(outPath))
        {
            ZenQrEngine.SavePng(qr, outPath);
        }
        return PrintOk(json, new { qr.Version, qr.Size, qr.PayloadBytes, outputPath = outPath },
            $"QR v{qr.Version} ({qr.Size}x{qr.Size}, {qr.PayloadBytes} bytes)" + (outPath != null ? $" -> {outPath}" : ""));
    }

    // ==================== backup ====================
    private static int HandleBackup(string[] args, bool json)
    {
        var settings = new ZenSettingsService();
        string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "";
        string[] rest = args.Skip(1).ToArray();
        string? path = GetPositional(rest, 0);
        if (string.IsNullOrWhiteSpace(path)) return PrintError(json, "Usage: backup <export|import> <file.json>");

        if (sub == "export")
        {
            var (ok, count, msg) = ConfigBackupService.ExportToFile(settings.DataDirectory, path);
            return ok ? PrintOk(json, new { path, fileCount = count, message = msg }, msg) : PrintError(json, msg);
        }
        if (sub == "import")
        {
            var (ok, count, msg) = ConfigBackupService.ImportFromFile(settings.DataDirectory, path);
            if (ok) NotifyResident("reload-all");
            return ok ? PrintOk(json, new { path, fileCount = count, message = msg }, msg) : PrintError(json, msg);
        }
        return PrintError(json, "Usage: backup <export|import> <file.json>");
    }

    // ==================== profiles ====================
    private static int HandleProfiles(string[] args, bool json)
    {
        var svc = new ZenProfilesService();
        string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "list";
        string[] rest = args.Skip(1).ToArray();

        if (sub == "list")
        {
            var list = svc.GetAll();
            return PrintOk(json, new { count = list.Count, profiles = list },
                string.Join(Environment.NewLine, list.Select(p => $"[{p.Id}] {p.Name}: {p.Description}")));
        }

        if (sub == "run")
        {
            string? query = GetPositional(rest, 0);
            if (string.IsNullOrWhiteSpace(query)) return PrintError(json, "Usage: profiles run <id-or-name>");
            string? reply = SendIpcCommand($"profile-run:{query}");
            if (reply == null)
                return PrintError(json, "ZenGadgets resident process is not running. Start with 'ZenGadgets.exe --minimized' first.");
            return PrintOk(json, new { query, residentReply = reply }, reply);
        }

        return PrintError(json, "Usage: profiles <list|run> [id-or-name]");
    }

    // ==================== dim ====================
    private static int HandleDim(string[] args, bool json)
    {
        string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "list";
        string[] rest = args.Skip(1).ToArray();

        if (sub == "list")
        {
            var mons = ZenDimEngine.GetMonitors();
            return PrintOk(json, new { count = mons.Count, monitors = mons },
                string.Join(Environment.NewLine, mons.Select(m => $"{m.FriendlyName}: {(m.DdcSupported ? $"{m.BrightnessPercent}%" : "DDC unsupported")}")));
        }

        if (sub == "brightness")
        {
            string? pctStr = GetPositional(rest, 0);
            if (!int.TryParse(pctStr, out int pct))
                return PrintError(json, "Usage: dim brightness <0..100> [--monitor DISPLAY1]");

            string? monQuery = GetOption(rest, "--monitor");
            var mons = ZenDimEngine.GetMonitors();
            var targets = string.IsNullOrWhiteSpace(monQuery)
                ? mons
                : mons.Where(m => m.DeviceName.Contains(monQuery, StringComparison.OrdinalIgnoreCase) || m.FriendlyName.Contains(monQuery, StringComparison.OrdinalIgnoreCase)).ToList();

            int okCount = 0;
            foreach (var m in targets)
            {
                if (ZenDimEngine.SetMonitorBrightnessPercent(m.Bounds, pct)) okCount++;
            }
            return PrintOk(json, new { brightnessPercent = Math.Clamp(pct, 0, 100), updatedMonitors = okCount },
                $"Set brightness to {Math.Clamp(pct, 0, 100)}% on {okCount} monitor(s).");
        }

        return PrintError(json, "Usage: dim <list|brightness <0..100>>");
    }

    // ==================== grid ====================
    private static int HandleGrid(string[] args, bool json)
    {
        string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "list";
        string[] rest = args.Skip(1).ToArray();

        if (sub == "list")
        {
            var wins = ZenGridEngine.ListWindows();
            return PrintOk(json, new { count = wins.Count, windows = wins },
                string.Join(Environment.NewLine, wins.Select((w, i) => $"[{i}] ({w.ProcessName}) {w.Title} [{w.MonitorName} {w.Width}x{w.Height}]")));
        }

        if (sub == "snap")
        {
            string? query = GetPositional(rest, 0);
            string? zone = GetPositional(rest, 1) ?? "left";
            if (string.IsNullOrWhiteSpace(query))
                return PrintError(json, "Usage: grid snap <title-or-process-or-index> <left|right|top|bottom|topleft|topright|bottomleft|bottomright|center75|full>");

            var wins = ZenGridEngine.ListWindows();
            GridWindowInfo? target = int.TryParse(query, out int idx) && idx >= 0 && idx < wins.Count
                ? wins[idx]
                : wins.FirstOrDefault(w => w.Title.Contains(query, StringComparison.OrdinalIgnoreCase) || w.ProcessName.Equals(query, StringComparison.OrdinalIgnoreCase));
            if (target == null) return PrintError(json, $"Window not found: {query}");

            bool ok = ZenGridEngine.SnapWindow(target.Handle, zone, GetOption(rest, "--monitor"));
            return ok
                ? PrintOk(json, new { target.Title, target.ProcessName, zone }, $"Snapped '{target.Title}' -> {zone}")
                : PrintError(json, $"Failed to snap '{target.Title}'");
        }

        if (sub == "presets")
        {
            var presets = ZenGridEngine.LoadPresets();
            return PrintOk(json, new { count = presets.Count, presets },
                presets.Count == 0 ? "No saved presets." : string.Join(Environment.NewLine, presets.Select(p => $"[{p.Id}] {p.Name} ({p.Windows.Count} windows)")));
        }

        if (sub == "apply")
        {
            string? q = GetPositional(rest, 0);
            if (string.IsNullOrWhiteSpace(q)) return PrintError(json, "Usage: grid apply <preset-name-or-id>");
            var preset = ZenGridEngine.LoadPresets().FirstOrDefault(p => p.Id.Equals(q, StringComparison.OrdinalIgnoreCase) || p.Name.Contains(q, StringComparison.OrdinalIgnoreCase));
            if (preset == null) return PrintError(json, $"Preset not found: {q}");
            int moved = ZenGridEngine.ApplyPreset(preset);
            return PrintOk(json, new { preset.Name, movedWindows = moved }, $"Applied '{preset.Name}': moved {moved} window(s).");
        }

        return PrintError(json, "Usage: grid <list|snap|presets|apply>");
    }

    // ==================== dev ====================
    private static int HandleDev(string[] args, bool json)
    {
        string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "";
        string[] rest = args.Skip(1).ToArray();
        string input = GetPositional(rest, 0) ?? "";

        switch (sub)
        {
            case "json":
            {
                var (ok, outStr) = ZenDevEngine.FormatJson(input, HasFlag(rest, "--minify"));
                return ok ? PrintOk(json, new { output = outStr }, outStr) : PrintError(json, outStr);
            }
            case "base64":
            {
                if (HasFlag(rest, "--decode"))
                {
                    var (ok, outStr) = ZenDevEngine.DecodeBase64(input);
                    return ok ? PrintOk(json, new { output = outStr }, outStr) : PrintError(json, outStr);
                }
                string enc = ZenDevEngine.EncodeBase64(input);
                return PrintOk(json, new { output = enc }, enc);
            }
            case "url":
            {
                if (HasFlag(rest, "--decode"))
                {
                    var (ok, outStr) = ZenDevEngine.DecodeUrl(input);
                    return ok ? PrintOk(json, new { output = outStr }, outStr) : PrintError(json, outStr);
                }
                string enc = ZenDevEngine.EncodeUrl(input);
                return PrintOk(json, new { output = enc }, enc);
            }
            case "hash":
            {
                if (File.Exists(input))
                {
                    var (ok, s256, s1, m5, sz, rep) = ZenDevEngine.ComputeFileHashes(input);
                    return ok ? PrintOk(json, new { file = input, sizeBytes = sz, sha256 = s256, sha1 = s1, md5 = m5 }, rep) : PrintError(json, rep);
                }
                string rep2 = ZenDevEngine.ComputeTextHashes(input);
                return PrintOk(json, new { report = rep2 }, rep2);
            }
            case "time":
            {
                string rep = ZenDevEngine.ConvertTimestamp(input);
                return PrintOk(json, new { output = rep }, rep);
            }
            default:
                return PrintError(json, "Usage: dev <json|base64|url|hash|time> <input>");
        }
    }

    // ==================== pass ====================
    private static int HandlePass(string[] args, bool json)
    {
        string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "gen";
        string[] rest = args.Skip(1).ToArray();

        if (sub == "uuid")
        {
            string u = ZenPassEngine.GenerateUuidV4();
            return PrintOk(json, new { uuid = u }, u);
        }

        if (sub == "phrase")
        {
            int words = int.TryParse(GetOption(rest, "--words"), out int w) ? w : 4;
            string p = ZenPassEngine.GeneratePassphrase(words);
            var (bits, lbl) = ZenPassEngine.EstimateStrength(p);
            return PrintOk(json, new { passphrase = p, bits, strength = lbl }, p);
        }

        int len = int.TryParse(GetOption(rest, "--length"), out int l) ? l : 16;
        string pw = ZenPassEngine.Generate(new PassOptions
        {
            Length = len,
            IncludeSymbols = !HasFlag(rest, "--no-symbols"),
            ExcludeAmbiguous = !HasFlag(rest, "--allow-ambiguous")
        });
        var (ebits, elbl) = ZenPassEngine.EstimateStrength(pw);
        return PrintOk(json, new { password = pw, length = pw.Length, bits = ebits, strength = elbl }, pw);
    }

    // ==================== update ====================
    private static int HandleUpdate(string[] args, bool json)
    {
        string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "check";
        var res = GitHubUpdateChecker.CheckLatestAsync("4.1.1").GetAwaiter().GetResult();
        if (!res.Success)
            return PrintError(json, res.Message, res);

        if (sub == "apply")
        {
            if (!res.HasUpdate)
                return PrintOk(json, new { updated = false, res.CurrentVersion, res.LatestTag, res.Message }, res.Message);

            var staged = GitHubUpdateChecker.DownloadAndStageUpdateAsync(res).GetAwaiter().GetResult();
            if (!staged.Success)
                return PrintError(json, staged.Message, staged);

            bool launched = GitHubUpdateChecker.LaunchStagedReplacer(staged, Environment.ProcessId, "--minimized");
            if (!launched)
                return PrintError(json, "Failed to launch updater process.");

            return PrintOk(json, new
            {
                updated = true,
                targetVersion = res.LatestTag,
                verifiedSha256 = staged.VerifiedSha256,
                message = $"Staged {res.LatestTag} (SHA-256 verified={staged.VerifiedSha256}). Replacing now."
            }, $"Updating to {res.LatestTag}...");
        }

        return PrintOk(json, res, res.Message);
    }

    // ==================== selftest (instantiates all 27 tabs & views) ====================
    private static int HandleSelfTest(bool json)
    {
        var settings = new ZenSettingsService();
        settings.Load();
        using var awake = new ZenGadgets.Gadgets.Awake.ZenAwakeService(true);
        using var clip = new ZenClipService(settings.DataDirectory, enabled: false);
        using var screen = new ZenScreenService(settings);
        var launch = new ZenLaunchService(settings.DataDirectory);
        var note = new ZenNoteService();
        var color = new ZenColorService();
        using var timer = new ZenGadgets.Gadgets.FocusTimer.ZenTimerService();
        var profiles = new ZenProfilesService();
        using var dim = new ZenDimService();
        using var guard = new ZenGuardService();

        var hub = new ZenGadgets.Views.ZenHubWindow(
            settings, awake, clip, screen,
            () => launch, () => note, () => color, () => timer,
            () => profiles, () => dim, () => guard, _ => "OK");

        string[] tabs =
        {
            "Home", "Pulse", "Launch", "Profiles", "Tidy", "Eject", "Clean", "Awake", "Clip", "Screen",
            "Pin", "Audio", "Dim", "Grid", "Note", "Snap", "Rename", "Color", "Ocr", "Timer",
            "Net", "Qr", "Dev", "Pass", "Ruler", "Guard", "Settings"
        };
        var passed = new List<string>();
        foreach (string tab in tabs)
        {
            hub.SelectTab(tab);
            passed.Add(tab);
        }
        hub.Close();
        return PrintOk(json, new { verifiedCount = passed.Count, tabs = passed }, $"All {passed.Count} views instantiated cleanly.");
    }

    // ==================== gadgets (ON/OFF & Order) ====================
    private static int HandleGadgets(string[] args, bool json)
    {
        var svc = new ZenSettingsService();
        var s = svc.Load();
        string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "list";
        string[] rest = args.Skip(1).ToArray();

        if (sub == "list")
        {
            var order = s.GetNormalizedGadgetOrder();
            var list = order.Select((k, idx) => new { index = idx, key = k, enabled = s.IsGadgetEnabled(k) }).ToList();
            return PrintOk(json, new { order, gadgets = list },
                string.Join(Environment.NewLine, list.Select(g => $"[{g.index}] {g.key}: {(g.enabled ? "ON" : "OFF")}")));
        }

        if (sub is "enable" or "disable")
        {
            string? key = GetPositional(rest, 0)?.ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(key) || !ZenSettings.DefaultGadgetKeys.Contains(key))
                return PrintError(json, $"Valid gadget key required: {string.Join(", ", ZenSettings.DefaultGadgetKeys)}");
            bool enable = sub == "enable";
            s.SetGadgetEnabled(key, enable);
            svc.Save();
            NotifyResident($"gadget-toggle:{key}:{(enable ? "1" : "0")}");
            return PrintOk(json, new { key, enabled = enable }, $"{key} -> {(enable ? "ON" : "OFF")}");
        }

        if (sub == "order")
        {
            string? csv = GetPositional(rest, 0);
            if (string.IsNullOrWhiteSpace(csv))
                return PrintError(json, "Usage: gadgets order pulse,launch,tidy,eject,clean,awake,clip,screen,pin,audio,note,snap,rename");
            s.GadgetOrder = csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            s.GadgetOrder = s.GetNormalizedGadgetOrder();
            svc.Save();
            NotifyResident("reload-settings");
            return PrintOk(json, new { order = s.GadgetOrder }, $"Order updated: {string.Join(", ", s.GadgetOrder)}");
        }

        return PrintError(json, $"Unknown gadgets subcommand: {sub}");
    }

    // ==================== help ====================
    private static int HandleHelp(bool json)
    {
        var commands = new[]
        {
            "status [--json]                                  : Live PC telemetry (CPU/RAM/GPU/Temp/Drives/Monitors/Session/Power/TopProcs)",
            "launch list|run|add|remove|move ... [--json]     : Manage and launch favorite apps/URLs",
            "eject list|run <drive> [--json]                  : List or safely eject USB drives",
            "clean scan|run [--all|--categories ...] [--json] : Scan or clean safe temp/cache files",
            "tidy plan|run|duplicates|history|undo ...        : Organize files, find duplicates, undo",
            "clip list|add|copy ... [--json]                  : Query or add clipboard snippets",
            "awake on|off|status [--minutes N] [--json]       : Control sleep prevention (via resident)",
            "screen monitors|blackout|wake|save-layout|restore-layout [--monitor X] [--json]",
            "pin list|set|reset ... [--json]                  : Window Always-On-Top & opacity control",
            "audio list|apps|set|volume|mute|app-volume|app-mute|device-volume ... [--json]",
            "note list|get|add|delete ... [--json]            : Manage quick notes",
            "snap convert <path> [--format|--quality|--max-edge|--out|--keep-exif] [--json]",
            "rename preview|run|undo <dir> [--find|--replace|--regex|--prefix|--suffix|--number|--date|--ext] [--json]",
            "color convert <#HEX> | history [--json]          : Convert color codes or inspect picked history",
            "ocr file <imagePath> [--lang auto|ja|en-US] [--json] : Offline Windows OCR text extraction",
            "timer start <min>|pomodoro|stop|status [--json]  : Control Pomodoro & countdown timer (via resident)",
            "net ports|adapters|ip|wol ... [--json]           : Listening ports, local/public IP, Wake-on-LAN",
            "qr generate|wifi <text> --out <file.png> [--json]: Pure offline QR code generator",
            "profiles list|run <id-or-name> [--json]          : List or execute scene macro profiles (via resident)",
            "dim list|brightness <0..100> [--monitor X] [--json] : Inspect or adjust monitor DDC/CI brightness",
            "grid list|snap|presets|apply ... [--json]        : Snap windows to zones or apply layout presets",
            "dev json|base64|url|hash|time <input> [--json]   : Offline developer data/hash conversions",
            "pass gen|phrase|uuid [--length N] [--json]       : Cryptographic password / passphrase / UUID generator",
            "backup export|import <file.json> [--json]        : Export or import all Zen Gadgets settings",
            "update check|apply [--json]                      : Check or seamlessly apply GitHub Releases update",
            "gadgets list|enable|disable|order ... [--json]   : Manage gadget ON/OFF and display order"
        };
        return PrintOk(json, new { product = "Zen Gadgets", version = "4.1.1", commands },
            "Zen Gadgets v4.1.1 CLI (AI-Agent & Script Ready)\n\n" + string.Join(Environment.NewLine, commands));
    }

    // ==================== IPC & Helpers ====================
    private static void NotifyResident(string command) => _ = SendIpcCommand(command);

    private static string? SendIpcCommand(string command)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", IpcPipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            client.Connect(800);
            var utf8NoBom = new UTF8Encoding(false);
            using var writer = new StreamWriter(client, utf8NoBom, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(client, utf8NoBom, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
            writer.WriteLine(command);
            using var cts = new CancellationTokenSource(2500);
            return reader.ReadLineAsync(cts.Token).AsTask().GetAwaiter().GetResult() ?? "OK";
        }
        catch { return null; }
    }

    private static string? GetPositional(string[] args, int index)
    {
        int seen = 0;
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (a.StartsWith("--"))
            {
                if (a is "--name" or "--category" or "--args" or "--icon" or "--mode" or "--categories" or "--limit" or "--title" or "--minutes" or "--monitor"
                    or "--topmost" or "--opacity" or "--query" or "--content" or "--format" or "--quality" or "--max-edge" or "--out"
                    or "--find" or "--replace" or "--prefix" or "--suffix" or "--start" or "--digits" or "--ext"
                    or "--lang" or "--label" or "--ip" or "--port" or "--pass"
                    or "--words" or "--length")
                    i++; // skip option value
                continue;
            }
            if (seen == index) return a;
            seen++;
        }
        return null;
    }

    private static string? GetOption(string[] args, string name)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                return args[i + 1];
            if (args[i].StartsWith(name + "=", StringComparison.OrdinalIgnoreCase))
                return args[i][(name.Length + 1)..];
        }
        return null;
    }

    private static bool HasFlag(string[] args, string flag)
        => args.Any(a => a.Equals(flag, StringComparison.OrdinalIgnoreCase));

    private static int PrintOk(bool json, object data, string plainText)
    {
        if (json)
            Console.WriteLine(JsonSerializer.Serialize(new { ok = true, data }, JsonOpts));
        else
            Console.WriteLine(plainText);
        return 0;
    }

    private static int PrintError(bool json, string error, object? details = null)
    {
        if (json)
            Console.WriteLine(JsonSerializer.Serialize(new { ok = false, error, details }, JsonOpts));
        else
            Console.Error.WriteLine($"Error: {error}");
        return 1;
    }
}
