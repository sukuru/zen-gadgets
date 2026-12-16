using System;
using System.Media;
using System.Timers;
using Timer = System.Timers.Timer;

namespace ZenGadgets.Gadgets.FocusTimer;

public enum ZenTimerMode
{
    Countdown = 0,
    Pomodoro = 1,
    Stopwatch = 2
}

public sealed class ZenTimerService : IDisposable
{
    private readonly Timer _timer;
    private readonly object _lock = new();
    private DateTime _lastTickUtc;

    public ZenTimerMode Mode { get; private set; } = ZenTimerMode.Countdown;
    public bool IsRunning { get; private set; }
    public bool PlaySound { get; set; } = true;
    public string Label { get; private set; } = "ポモドーロ";
    public TimeSpan TotalDuration { get; private set; } = TimeSpan.FromMinutes(25);
    public TimeSpan Remaining { get; private set; } = TimeSpan.FromMinutes(25);
    public TimeSpan Elapsed { get; private set; } = TimeSpan.Zero;

    public int PomodoroFocusMinutes { get; private set; } = 25;
    public int PomodoroBreakMinutes { get; private set; } = 5;
    public bool IsBreakPhase { get; private set; }
    public int CompletedPomodoros { get; private set; }

    public event Action? StateChanged;
    public event Action<string, string>? Completed;

    public ZenTimerService()
    {
        _timer = new Timer(250) { AutoReset = true };
        _timer.Elapsed += OnTick;
    }

    public double ProgressRatio
    {
        get
        {
            if (Mode == ZenTimerMode.Stopwatch || TotalDuration.TotalSeconds <= 0) return 0;
            return Math.Clamp(1.0 - Remaining.TotalSeconds / TotalDuration.TotalSeconds, 0, 1);
        }
    }

    public string DisplayClock
    {
        get
        {
            var ts = Mode == ZenTimerMode.Stopwatch ? Elapsed : Remaining;
            if (ts < TimeSpan.Zero) ts = TimeSpan.Zero;
            return ts.TotalHours >= 1
                ? $"{(int)ts.TotalHours:00}:{ts.Minutes:00}:{ts.Seconds:00}"
                : $"{ts.Minutes:00}:{ts.Seconds:00}";
        }
    }

    public string StatusSummary
    {
        get
        {
            if (!IsRunning && Elapsed == TimeSpan.Zero && Remaining == TotalDuration) return "待機中";
            string state = IsRunning ? "" : " (一時停止)";
            return $"{Label} {DisplayClock}{state}";
        }
    }

    public void StartCountdown(TimeSpan duration, string label)
    {
        if (duration <= TimeSpan.Zero) duration = TimeSpan.FromMinutes(1);
        lock (_lock)
        {
            Mode = ZenTimerMode.Countdown;
            Label = string.IsNullOrWhiteSpace(label) ? "タイマー" : label.Trim();
            TotalDuration = duration;
            Remaining = duration;
            Elapsed = TimeSpan.Zero;
            IsBreakPhase = false;
            IsRunning = true;
            _lastTickUtc = DateTime.UtcNow;
            _timer.Start();
        }
        StateChanged?.Invoke();
    }

    public void StartPomodoro(int focusMinutes = 25, int breakMinutes = 5, bool startBreak = false)
    {
        lock (_lock)
        {
            Mode = ZenTimerMode.Pomodoro;
            PomodoroFocusMinutes = Math.Clamp(focusMinutes, 1, 180);
            PomodoroBreakMinutes = Math.Clamp(breakMinutes, 1, 60);
            IsBreakPhase = startBreak;
            Label = startBreak ? "ポモドーロ休憩" : "ポモドーロ集中";
            TotalDuration = TimeSpan.FromMinutes(startBreak ? PomodoroBreakMinutes : PomodoroFocusMinutes);
            Remaining = TotalDuration;
            Elapsed = TimeSpan.Zero;
            IsRunning = true;
            _lastTickUtc = DateTime.UtcNow;
            _timer.Start();
        }
        StateChanged?.Invoke();
    }

    public void StartStopwatch()
    {
        lock (_lock)
        {
            Mode = ZenTimerMode.Stopwatch;
            Label = "ストップウォッチ";
            TotalDuration = TimeSpan.Zero;
            Remaining = TimeSpan.Zero;
            Elapsed = TimeSpan.Zero;
            IsRunning = true;
            _lastTickUtc = DateTime.UtcNow;
            _timer.Start();
        }
        StateChanged?.Invoke();
    }

    public void TogglePauseResume()
    {
        lock (_lock)
        {
            if (IsRunning)
            {
                IsRunning = false;
                _timer.Stop();
            }
            else
            {
                if (Mode != ZenTimerMode.Stopwatch && Remaining <= TimeSpan.Zero)
                    Remaining = TotalDuration > TimeSpan.Zero ? TotalDuration : TimeSpan.FromMinutes(3);
                IsRunning = true;
                _lastTickUtc = DateTime.UtcNow;
                _timer.Start();
            }
        }
        StateChanged?.Invoke();
    }

    public void Reset()
    {
        lock (_lock)
        {
            IsRunning = false;
            _timer.Stop();
            Elapsed = TimeSpan.Zero;
            Remaining = TotalDuration;
        }
        StateChanged?.Invoke();
    }

    private void OnTick(object? sender, ElapsedEventArgs e)
    {
        string? doneTitle = null;
        string? doneBody = null;

        lock (_lock)
        {
            if (!IsRunning) return;
            DateTime now = DateTime.UtcNow;
            TimeSpan delta = now - _lastTickUtc;
            _lastTickUtc = now;

            if (Mode == ZenTimerMode.Stopwatch)
            {
                Elapsed += delta;
            }
            else
            {
                Remaining -= delta;
                if (Remaining <= TimeSpan.Zero)
                {
                    Remaining = TimeSpan.Zero;
                    IsRunning = false;
                    _timer.Stop();

                    if (Mode == ZenTimerMode.Pomodoro)
                    {
                        if (!IsBreakPhase)
                        {
                            CompletedPomodoros++;
                            doneTitle = "Zen Timer: 集中セッション完了！";
                            doneBody = $"{PomodoroFocusMinutes} 分完了（通算 {CompletedPomodoros} 回）。{PomodoroBreakMinutes} 分休憩しましょう。";
                        }
                        else
                        {
                            doneTitle = "Zen Timer: 休憩終了！";
                            doneBody = $"{PomodoroBreakMinutes} 分の休憩が終わりました。次の集中を始められます。";
                        }
                    }
                    else
                    {
                        doneTitle = $"Zen Timer: 「{Label}」完了";
                        doneBody = "設定した時間になりました！";
                    }
                }
            }
        }

        StateChanged?.Invoke();

        if (doneTitle != null && doneBody != null)
        {
            if (PlaySound)
            {
                try { SystemSounds.Exclamation.Play(); } catch { }
            }
            Completed?.Invoke(doneTitle, doneBody);
        }
    }

    public void Dispose()
    {
        _timer.Stop();
        _timer.Dispose();
    }
}
