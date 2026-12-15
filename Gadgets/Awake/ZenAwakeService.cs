using System.Windows.Threading;
using ZenGadgets.Native;

namespace ZenGadgets.Gadgets.Awake;

public sealed class ZenAwakeService : IDisposable
{
    private readonly DispatcherTimer _timer;
    private DateTime? _expiresAt;
    private bool _keepDisplayOn = true;

    public bool IsActive { get; private set; }
    public bool KeepDisplayOn
    {
        get => _keepDisplayOn;
        set
        {
            _keepDisplayOn = value;
            if (IsActive) ApplyExecutionState(true);
            StateChanged?.Invoke();
        }
    }

    public TimeSpan? Remaining => IsActive && _expiresAt.HasValue
        ? (_expiresAt.Value > DateTime.Now ? _expiresAt.Value - DateTime.Now : TimeSpan.Zero)
        : null;

    public bool IsIndefinite => IsActive && !_expiresAt.HasValue;

    public string StatusSummary
    {
        get
        {
            if (!IsActive) return "OFF（通常スリープ）";
            if (!_expiresAt.HasValue) return KeepDisplayOn ? "ON（無期限・画面維持）" : "ON（無期限・システム維持）";
            var rem = Remaining ?? TimeSpan.Zero;
            return $"ON（残り {(int)rem.TotalHours:00}:{rem.Minutes:00}:{rem.Seconds:00}）";
        }
    }

    public event Action? StateChanged;

    public ZenAwakeService(bool keepDisplayOn)
    {
        _keepDisplayOn = keepDisplayOn;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += OnTick;
    }

    public void Enable(TimeSpan? duration)
    {
        IsActive = true;
        _expiresAt = duration.HasValue ? DateTime.Now.Add(duration.Value) : null;
        ApplyExecutionState(true);
        if (_expiresAt.HasValue) _timer.Start();
        else _timer.Stop();
        StateChanged?.Invoke();
    }

    public void Disable()
    {
        IsActive = false;
        _expiresAt = null;
        _timer.Stop();
        ApplyExecutionState(false);
        StateChanged?.Invoke();
    }

    public void ToggleQuick()
    {
        if (IsActive) Disable();
        else Enable(null);
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (!IsActive || !_expiresAt.HasValue)
        {
            _timer.Stop();
            return;
        }

        if (DateTime.Now >= _expiresAt.Value)
        {
            Disable();
            return;
        }

        StateChanged?.Invoke();
    }

    private void ApplyExecutionState(bool preventSleep)
    {
        uint flags = Win32Native.ES_CONTINUOUS;
        if (preventSleep)
        {
            flags |= Win32Native.ES_SYSTEM_REQUIRED;
            if (_keepDisplayOn)
                flags |= Win32Native.ES_DISPLAY_REQUIRED;
        }
        Win32Native.SetThreadExecutionState(flags);
    }

    public void Dispose()
    {
        _timer.Stop();
        if (IsActive)
        {
            IsActive = false;
            ApplyExecutionState(false);
        }
    }
}
