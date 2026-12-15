using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using DataFormats = System.Windows.DataFormats;
using DragEventArgs = System.Windows.DragEventArgs;
using MessageBox = System.Windows.MessageBox;
using UserControl = System.Windows.Controls.UserControl;

namespace ZenGadgets.Gadgets.Launch;

public partial class ZenLaunchView : UserControl
{
    private const string TileDragFormat = "ZenLaunchTileId";
    private readonly ZenLaunchService _launch;
    private string _selectedCategory = "すべて";
    private string? _editingId;
    private System.Windows.Point _dragStartPoint;
    private string? _dragSourceId;
    private bool _wasDragging;

    private static readonly SolidColorBrush DropBorderNormal = Freeze(Color.FromArgb(38, 148, 163, 184));
    private static readonly SolidColorBrush DropBorderHover = Freeze(Color.FromRgb(56, 189, 248));
    private static readonly SolidColorBrush ActiveBg = Freeze(Color.FromRgb(29, 78, 120));
    private static readonly SolidColorBrush ActiveBorder = Freeze(Color.FromRgb(56, 189, 248));
    private static readonly SolidColorBrush InactiveBg = Freeze(Color.FromRgb(30, 41, 59));
    private static readonly SolidColorBrush InactiveBorder = Freeze(Color.FromRgb(51, 65, 85));
    private static readonly SolidColorBrush TextWhite = Freeze(Color.FromRgb(248, 250, 252));
    private static readonly SolidColorBrush TextMuted = Freeze(Color.FromRgb(148, 163, 184));

    private sealed class TileVm
    {
        public LaunchItem Item { get; init; } = null!;
        public string Name => Item.Name;
        public string Category => string.IsNullOrWhiteSpace(Item.Category) ? "アプリ" : Item.Category;
        public string CountText => Item.LaunchCount > 0 ? $"{Item.LaunchCount}回" : "";
        public ImageSource? Icon { get; init; }
        public Visibility FallbackVisibility => Icon == null ? Visibility.Visible : Visibility.Collapsed;
        public string FallbackInitial => string.IsNullOrWhiteSpace(Item.Name) ? "?" : Item.Name[..1].ToUpperInvariant();
        public string TooltipText => $"{Item.Name}\n{Item.TargetPath}" + (Item.RunAsAdmin ? "\n(管理者として実行)" : "");
    }

    public ZenLaunchView(ZenLaunchService launch)
    {
        InitializeComponent();
        _launch = launch;
        _launch.ItemsChanged += OnItemsChanged;
        Unloaded += (_, _) => _launch.ItemsChanged -= OnItemsChanged;
        RefreshAll();
    }

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private void OnItemsChanged() => Dispatcher.BeginInvoke(RefreshAll);

    private void RefreshAll()
    {
        RebuildCategoryPills();
        RefreshTiles();
    }

    private void RebuildCategoryPills()
    {
        CategoryFilterPanel.Children.Clear();
        var cats = new List<string> { "すべて" };
        cats.AddRange(_launch.Items
            .Select(i => string.IsNullOrWhiteSpace(i.Category) ? "アプリ" : i.Category.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => c));

        if (!cats.Contains(_selectedCategory, StringComparer.OrdinalIgnoreCase))
            _selectedCategory = "すべて";

        foreach (string cat in cats)
        {
            bool active = cat.Equals(_selectedCategory, StringComparison.OrdinalIgnoreCase);
            var btn = new System.Windows.Controls.Button
            {
                Content = cat,
                Tag = cat,
                Style = (Style)FindResource("PillToggleButtonStyle"),
                Margin = new Thickness(0, 0, 5, 0),
                Padding = new Thickness(10, 3, 10, 3),
                Background = active ? ActiveBg : InactiveBg,
                BorderBrush = active ? ActiveBorder : InactiveBorder,
                Foreground = active ? TextWhite : TextMuted
            };
            btn.Click += (_, _) =>
            {
                _selectedCategory = cat;
                RefreshAll();
            };
            CategoryFilterPanel.Children.Add(btn);
        }
    }

    private void RefreshTiles()
    {
        string q = TxtSearch.Text.Trim();
        IEnumerable<LaunchItem> items = _launch.Items;

        if (!_selectedCategory.Equals("すべて", StringComparison.OrdinalIgnoreCase))
            items = items.Where(i => (string.IsNullOrWhiteSpace(i.Category) ? "アプリ" : i.Category).Equals(_selectedCategory, StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrEmpty(q))
        {
            items = items.Where(i =>
                i.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                i.TargetPath.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                i.Category.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        int sortIdx = CmbSort?.SelectedIndex ?? 0;
        if (sortIdx == 1)
            items = items.OrderByDescending(i => i.LaunchCount).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase);
        else if (sortIdx == 2)
            items = items.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase);

        var vms = items.Select(i => new TileVm { Item = i, Icon = _launch.GetIcon(i) }).ToList();
        TilesControl.ItemsSource = vms;
        EmptyState.Visibility = vms.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e) => RefreshTiles();

    private void CmbSort_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) RefreshTiles();
    }

    // ==================== Tile Interactions & Drag Reorder ====================
    private void Tile_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStartPoint = e.GetPosition(this);
        _wasDragging = false;
        _dragSourceId = (sender is FrameworkElement fe && fe.DataContext is TileVm vm) ? vm.Item.Id : null;
    }

    private void Tile_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || string.IsNullOrEmpty(_dragSourceId)) return;
        if ((CmbSort?.SelectedIndex ?? 0) != 0) return; // Drag reorder applies to Custom order

        var pos = e.GetPosition(this);
        if (Math.Abs(pos.X - _dragStartPoint.X) > SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(pos.Y - _dragStartPoint.Y) > SystemParameters.MinimumVerticalDragDistance)
        {
            _wasDragging = true;
            var data = new System.Windows.DataObject(TileDragFormat, _dragSourceId);
            DragDrop.DoDragDrop((DependencyObject)sender, data, System.Windows.DragDropEffects.Move);
            _dragSourceId = null;
        }
    }

    private void Tile_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(TileDragFormat) &&
            e.Data.GetData(TileDragFormat) is string srcId &&
            sender is FrameworkElement fe && fe.DataContext is TileVm targetVm)
        {
            e.Handled = true;
            if (_launch.MoveItemTo(srcId, targetVm.Item.Id))
                TxtStatus.Text = "タイルの並び順を更新しました";
        }
    }

    private void Tile_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_wasDragging) { _wasDragging = false; return; }
        if (sender is FrameworkElement fe && fe.DataContext is TileVm vm)
        {
            var (_, msg) = _launch.Launch(vm.Item);
            TxtStatus.Text = msg;
        }
    }

    private void Tile_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.DataContext is not TileVm vm) return;

        var menu = new ContextMenu();

        var mRun = new MenuItem { Header = $"「{vm.Name}」を起動" };
        mRun.Click += (_, _) => { TxtStatus.Text = _launch.Launch(vm.Item).Message; };
        menu.Items.Add(mRun);

        var mAdmin = new MenuItem { Header = "管理者として起動" };
        mAdmin.Click += (_, _) => { TxtStatus.Text = _launch.Launch(vm.Item, forceAdmin: true).Message; };
        menu.Items.Add(mAdmin);

        if (File.Exists(vm.Item.TargetPath) || Directory.Exists(vm.Item.TargetPath))
        {
            var mFolder = new MenuItem { Header = "ファイルの場所を開く" };
            mFolder.Click += (_, _) =>
            {
                try
                {
                    string arg = File.Exists(vm.Item.TargetPath) ? $"/select,\"{vm.Item.TargetPath}\"" : $"\"{vm.Item.TargetPath}\"";
                    Process.Start(new ProcessStartInfo("explorer.exe", arg) { UseShellExecute = true });
                }
                catch { }
            };
            menu.Items.Add(mFolder);
        }

        menu.Items.Add(new Separator());

        var mEdit = new MenuItem { Header = "編集..." };
        mEdit.Click += (_, _) => OpenEditorFor(vm.Item);
        menu.Items.Add(mEdit);

        var mPrev = new MenuItem { Header = "← 前へ移動" };
        mPrev.Click += (_, _) => _launch.MoveItem(vm.Item, -1);
        menu.Items.Add(mPrev);

        var mNext = new MenuItem { Header = "→ 後ろへ移動" };
        mNext.Click += (_, _) => _launch.MoveItem(vm.Item, 1);
        menu.Items.Add(mNext);

        menu.Items.Add(new Separator());

        var mDel = new MenuItem { Header = "一覧から削除" };
        mDel.Click += (_, _) =>
        {
            _launch.Remove(vm.Item);
            TxtStatus.Text = $"「{vm.Name}」をランチャーから削除しました";
        };
        menu.Items.Add(mDel);

        menu.IsOpen = true;
    }

    // ==================== Drag & Drop ====================
    private void UserControl_DragEnter(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(TileDragFormat))
        {
            e.Effects = System.Windows.DragDropEffects.Move;
        }
        else if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = System.Windows.DragDropEffects.Copy;
            DropFrame.BorderBrush = DropBorderHover;
        }
        else
        {
            e.Effects = System.Windows.DragDropEffects.None;
        }
    }

    private void UserControl_DragLeave(object sender, DragEventArgs e)
    {
        DropFrame.BorderBrush = DropBorderNormal;
    }

    private void UserControl_Drop(object sender, DragEventArgs e)
    {
        DropFrame.BorderBrush = DropBorderNormal;
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;

        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
        {
            int added = 0;
            foreach (string p in paths)
            {
                if (_launch.AddFromDroppedPath(p) != null) added++;
            }
            TxtStatus.Text = added > 0
                ? $"{added} 件をランチャーに追加しました！"
                : "すでに登録済みの項目でした";
        }
    }

    // ==================== Editor ====================
    private void BtnToggleEditor_Click(object sender, RoutedEventArgs e)
    {
        if (EditorDrawer.Visibility == Visibility.Visible && _editingId == null)
        {
            EditorDrawer.Visibility = Visibility.Collapsed;
            return;
        }

        _editingId = null;
        TxtEditorTitle.Text = "新しいショートカットを登録";
        TxtName.Text = "";
        TxtPath.Text = "";
        TxtIconPath.Text = "";
        TxtArgs.Text = "";
        TxtCategory.Text = _selectedCategory == "すべて" ? "アプリ" : _selectedCategory;
        ChkAdmin.IsChecked = false;
        EditorDrawer.Visibility = Visibility.Visible;
        TxtName.Focus();
    }

    private void OpenEditorFor(LaunchItem item)
    {
        _editingId = item.Id;
        TxtEditorTitle.Text = $"「{item.Name}」を編集";
        TxtName.Text = item.Name;
        TxtPath.Text = item.TargetPath;
        TxtIconPath.Text = item.IconPath;
        TxtArgs.Text = item.Arguments;
        TxtCategory.Text = item.Category;
        ChkAdmin.IsChecked = item.RunAsAdmin;
        EditorDrawer.Visibility = Visibility.Visible;
        TxtName.Focus();
    }

    private void BtnCancelEditor_Click(object sender, RoutedEventArgs e)
    {
        EditorDrawer.Visibility = Visibility.Collapsed;
        _editingId = null;
    }

    private void BtnBrowseFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "起動するアプリ・ファイルを選択",
            Filter = "アプリ / ショートカット (*.exe;*.lnk;*.bat;*.cmd;*.ps1)|*.exe;*.lnk;*.bat;*.cmd;*.ps1|すべてのファイル (*.*)|*.*"
        };
        if (dlg.ShowDialog() == true)
        {
            TxtPath.Text = dlg.FileName;
            if (string.IsNullOrWhiteSpace(TxtName.Text))
                TxtName.Text = Path.GetFileNameWithoutExtension(dlg.FileName);
        }
    }

    private void BtnBrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "開くフォルダを選択" };
        if (dlg.ShowDialog() == true)
        {
            TxtPath.Text = dlg.FolderName;
            if (string.IsNullOrWhiteSpace(TxtName.Text))
                TxtName.Text = Path.GetFileName(dlg.FolderName.TrimEnd('\\'));
            if (string.IsNullOrWhiteSpace(TxtCategory.Text) || TxtCategory.Text == "アプリ")
                TxtCategory.Text = "フォルダ";
        }
    }

    private void BtnBrowseIcon_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "カスタムアイコンを選択",
            Filter = "アイコン / 画像 / 実行ファイル (*.ico;*.png;*.jpg;*.exe;*.dll)|*.ico;*.png;*.jpg;*.exe;*.dll|すべてのファイル (*.*)|*.*"
        };
        if (dlg.ShowDialog() == true)
            TxtIconPath.Text = dlg.FileName;
    }

    private void BtnSaveItem_Click(object sender, RoutedEventArgs e)
    {
        string path = TxtPath.Text.Trim();
        if (string.IsNullOrWhiteSpace(path))
        {
            MessageBox.Show("起動先（パスまたは URL）を入力してください。", "Zen Launch", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string name = TxtName.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
            name = Path.GetFileNameWithoutExtension(path);
        if (string.IsNullOrWhiteSpace(name))
            name = path;

        var existing = _editingId != null ? _launch.Items.FirstOrDefault(i => i.Id == _editingId) : null;
        var item = existing ?? new LaunchItem();
        item.Name = name;
        item.TargetPath = path;
        item.IconPath = TxtIconPath.Text.Trim();
        item.Arguments = TxtArgs.Text.Trim();
        item.Category = string.IsNullOrWhiteSpace(TxtCategory.Text) ? "アプリ" : TxtCategory.Text.Trim();
        item.RunAsAdmin = ChkAdmin.IsChecked == true;

        _launch.AddOrUpdate(item);
        EditorDrawer.Visibility = Visibility.Collapsed;
        _editingId = null;
        TxtStatus.Text = $"「{item.Name}」を保存しました";
    }
}
