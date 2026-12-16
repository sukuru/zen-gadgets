using System;
using System.Windows;
using Button = System.Windows.Controls.Button;
using UserControl = System.Windows.Controls.UserControl;

namespace ZenGadgets.Gadgets.FocusTimer;

public partial class ZenTimerView : UserControl
{
    private readonly ZenTimerService _service;

    public ZenTimerView(ZenTimerService service)
    {
        InitializeComponent();
        _service = service;
        _service.StateChanged += OnStateChanged;
        Loaded += (_, _) => SyncUi();
        Unloaded += (_, _) => _service.StateChanged -= OnStateChanged;
    }

    private void OnStateChanged() => Dispatcher.BeginInvoke(SyncUi);

    private void SyncUi()
    {
        TxtPhase.Text = _service.Label;
        TxtClock.Text = _service.DisplayClock;
        TxtPomCount.Text = $"完了ポモドーロ: {_service.CompletedPomodoros}";
        BarProgress.Width = 420.0 * _service.ProgressRatio;
        BtnStartPause.Content = _service.IsRunning ? "一時停止" : "開始";
        ChkSound.IsChecked = _service.PlaySound;
    }

    private void BtnStartPause_Click(object sender, RoutedEventArgs e) => _service.TogglePauseResume();
    private void BtnReset_Click(object sender, RoutedEventArgs e) => _service.Reset();
    private void ChkSound_Click(object sender, RoutedEventArgs e) => _service.PlaySound = ChkSound.IsChecked == true;
    private void BtnPomFocus_Click(object sender, RoutedEventArgs e) => _service.StartPomodoro(25, 5, startBreak: false);
    private void BtnPomBreak_Click(object sender, RoutedEventArgs e) => _service.StartPomodoro(25, 5, startBreak: true);
    private void BtnStopwatch_Click(object sender, RoutedEventArgs e) => _service.StartStopwatch();

    private void BtnPresetMin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && int.TryParse(b.Tag?.ToString(), out int min))
            _service.StartCountdown(TimeSpan.FromMinutes(min), $"{min}分タイマー");
    }

    private void BtnCustomStart_Click(object sender, RoutedEventArgs e)
    {
        int m = int.TryParse(TxtMin.Text, out int mv) ? Math.Clamp(mv, 0, 999) : 0;
        int s = int.TryParse(TxtSec.Text, out int sv) ? Math.Clamp(sv, 0, 59) : 0;
        var span = TimeSpan.FromMinutes(m) + TimeSpan.FromSeconds(s);
        if (span <= TimeSpan.Zero) span = TimeSpan.FromSeconds(30);
        _service.StartCountdown(span, TxtLabel.Text);
    }
}
