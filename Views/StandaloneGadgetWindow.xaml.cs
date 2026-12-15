using System.Windows;

namespace ZenGadgets.Views;

public partial class StandaloneGadgetWindow : Window
{
    public event Action? OpenHubRequested;

    public StandaloneGadgetWindow(string title, object content)
    {
        InitializeComponent();
        Title = $"Zen Gadgets — {title}";
        TxtTitle.Text = title;
        ContentHost.Content = content;
    }

    private void BtnSwitchToHub_Click(object sender, RoutedEventArgs e)
    {
        OpenHubRequested?.Invoke();
        Close();
    }

    private void BtnMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void BtnMaximize_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
