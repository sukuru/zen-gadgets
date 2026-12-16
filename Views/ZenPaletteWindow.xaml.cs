using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace ZenGadgets.Views;

public sealed class PaletteCommandItem
{
    public string Category { get; init; } = "";
    public string Title { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public string Keywords { get; init; } = "";
    public Brush BadgeBg { get; init; } = Freeze(Color.FromArgb(40, 56, 189, 248));
    public Brush BadgeFg { get; init; } = Freeze(Color.FromRgb(56, 189, 248));
    public Action Execute { get; init; } = () => { };

    public static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
}

public partial class ZenPaletteWindow : Window
{
    private readonly Func<List<PaletteCommandItem>> _itemProvider;
    private List<PaletteCommandItem> _allItems = new();
    private bool _suppressDeactivate;

    public ZenPaletteWindow(Func<List<PaletteCommandItem>> itemProvider)
    {
        InitializeComponent();
        _itemProvider = itemProvider;
    }

    public void Summon()
    {
        _allItems = _itemProvider();

        // Center horizontally near top of active work area
        var wa = SystemParameters.WorkArea;
        Left = wa.Left + (wa.Width - Width) / 2.0;
        Top = wa.Top + Math.Max(48, wa.Height * 0.14);

        TxtQuery.Text = "";
        ApplyFilter("");

        _suppressDeactivate = true;
        if (!IsVisible) Show();
        Activate();
        TxtQuery.Focus();
        Dispatcher.BeginInvoke(() => _suppressDeactivate = false);
    }

    private void ApplyFilter(string query)
    {
        TxtPlaceholder.Visibility = string.IsNullOrEmpty(query) ? Visibility.Visible : Visibility.Collapsed;
        string q = query.Trim();

        List<PaletteCommandItem> matched;
        if (string.IsNullOrEmpty(q))
        {
            matched = _allItems.Take(12).ToList();
        }
        else
        {
            var terms = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            matched = _allItems
                .Where(item =>
                {
                    string hay = $"{item.Category} {item.Title} {item.Subtitle} {item.Keywords}";
                    return terms.All(t => hay.Contains(t, StringComparison.OrdinalIgnoreCase));
                })
                .Take(14)
                .ToList();
        }

        LstResults.ItemsSource = matched;
        if (matched.Count > 0) LstResults.SelectedIndex = 0;
        TxtHint.Text = matched.Count > 0
            ? $"{matched.Count} 件ヒット · ↑↓ 選択 · Enter 実行 · Esc 閉じる"
            : "該当するコマンドが見つかりません";
    }

    private void ExecuteSelected()
    {
        if (LstResults.SelectedItem is not PaletteCommandItem item) return;
        Hide();
        Dispatcher.BeginInvoke(item.Execute);
    }

    private void TxtQuery_TextChanged(object sender, TextChangedEventArgs e)
    {
        ApplyFilter(TxtQuery.Text ?? "");
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Hide();
            return;
        }
        if (e.Key == Key.Down)
        {
            e.Handled = true;
            if (LstResults.Items.Count > 0)
            {
                LstResults.SelectedIndex = (LstResults.SelectedIndex + 1) % LstResults.Items.Count;
                LstResults.ScrollIntoView(LstResults.SelectedItem);
            }
            return;
        }
        if (e.Key == Key.Up)
        {
            e.Handled = true;
            if (LstResults.Items.Count > 0)
            {
                int prev = LstResults.SelectedIndex - 1;
                if (prev < 0) prev = LstResults.Items.Count - 1;
                LstResults.SelectedIndex = prev;
                LstResults.ScrollIntoView(LstResults.SelectedItem);
            }
            return;
        }
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            ExecuteSelected();
        }
    }

    private void LstResults_MouseDoubleClick(object sender, MouseButtonEventArgs e) => ExecuteSelected();

    private void LstResults_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (LstResults.SelectedItem != null)
            ExecuteSelected();
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        if (!_suppressDeactivate && IsVisible)
            Hide();
    }
}
