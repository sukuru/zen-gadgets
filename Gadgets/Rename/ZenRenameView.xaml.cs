using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using DataFormats = System.Windows.DataFormats;
using DragDropEffects = System.Windows.DragDropEffects;
using DragEventArgs = System.Windows.DragEventArgs;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using UserControl = System.Windows.Controls.UserControl;

namespace ZenGadgets.Gadgets.Rename;

public partial class ZenRenameView : UserControl
{
    private readonly List<string> _sourcePaths = new();
    private List<RenamePreviewRow> _lastPreview = new();
    private bool _isReady;

    public ZenRenameView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            _isReady = true;
            UpdateUndoButton();
            RebuildPreview();
        };
    }

    private void AddPaths(IEnumerable<string> paths)
    {
        var set = new HashSet<string>(_sourcePaths, StringComparer.OrdinalIgnoreCase);
        foreach (var raw in paths)
        {
            if (Directory.Exists(raw))
            {
                foreach (var f in Directory.EnumerateFiles(raw).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    if (set.Add(f)) _sourcePaths.Add(f);
                }
            }
            else if (File.Exists(raw) && set.Add(raw))
            {
                _sourcePaths.Add(raw);
            }
        }
        RebuildPreview();
    }

    private RenameRule BuildRule()
    {
        return new RenameRule
        {
            FindText = TxtFind.Text ?? "",
            ReplaceText = TxtReplace.Text ?? "",
            UseRegex = ChkRegex.IsChecked == true,
            IgnoreCase = ChkIgnoreCase.IsChecked == true,
            Prefix = TxtPrefix.Text ?? "",
            Suffix = TxtSuffix.Text ?? "",
            NewExtension = TxtNewExt.Text ?? "",
            AddNumbering = ChkNumber.IsChecked == true,
            NumberStart = int.TryParse(TxtNumStart.Text, out int s) ? s : 1,
            NumberDigits = int.TryParse(TxtNumDigits.Text, out int d) ? d : 3,
            AddDatePrefix = ChkDate.IsChecked == true,
            LowercaseExtension = ChkLowerExt.IsChecked == true
        };
    }

    private void RebuildPreview()
    {
        if (!_isReady) return;
        DropHint.Visibility = _sourcePaths.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        _lastPreview = ZenRenameEngine.BuildPreview(_sourcePaths, BuildRule());
        GridPreview.ItemsSource = _lastPreview;

        int willChange = _lastPreview.Count(r => r.WillChange);
        int collisions = _lastPreview.Count(r => r.HasCollision);
        BtnExecute.IsEnabled = willChange > 0 && collisions == 0;

        if (_sourcePaths.Count == 0)
        {
            TxtStatus.Text = "ファイルを追加するとプレビューが表示されます。";
        }
        else if (collisions > 0)
        {
            TxtStatus.Text = $"警告: {collisions} 件の名前衝突・エラーがあります。ルールを調整してください。";
        }
        else
        {
            TxtStatus.Text = $"対象 {_sourcePaths.Count} 件中、{willChange} 件がリネームされます。";
        }
    }

    private void UpdateUndoButton()
    {
        int count = ZenRenameEngine.GetUndoCount();
        BtnUndo.IsEnabled = count > 0;
        BtnUndo.Content = count > 0 ? $"元に戻す ({count})" : "元に戻す";
    }

    private void Rule_Changed(object sender, RoutedEventArgs e) => RebuildPreview();

    private void Root_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Root_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            AddPaths(files);
        }
    }

    private void BtnPickFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "リネーム対象ファイルが入ったフォルダを選択"
        };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            _sourcePaths.Clear();
            AddPaths(new[] { dlg.SelectedPath });
        }
    }

    private void BtnAddFiles_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Multiselect = true, Filter = "すべてのファイル|*.*" };
        if (dlg.ShowDialog() == true)
        {
            AddPaths(dlg.FileNames);
        }
    }

    private void BtnClear_Click(object sender, RoutedEventArgs e)
    {
        _sourcePaths.Clear();
        RebuildPreview();
    }

    private void BtnExecute_Click(object sender, RoutedEventArgs e)
    {
        var res = ZenRenameEngine.Execute(_lastPreview);
        if (res.Applied.Count > 0)
        {
            var map = res.Applied.ToDictionary(p => p.FromPath, p => p.ToPath, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _sourcePaths.Count; i++)
            {
                if (map.TryGetValue(_sourcePaths[i], out var next))
                    _sourcePaths[i] = next;
            }
        }
        UpdateUndoButton();
        RebuildPreview();
        TxtStatus.Text = res.Message;
    }

    private void BtnUndo_Click(object sender, RoutedEventArgs e)
    {
        var res = ZenRenameEngine.UndoLast();
        if (res.Applied.Count > 0)
        {
            var map = res.Applied.ToDictionary(p => p.FromPath, p => p.ToPath, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _sourcePaths.Count; i++)
            {
                if (map.TryGetValue(_sourcePaths[i], out var restored))
                    _sourcePaths[i] = restored;
            }
        }
        UpdateUndoButton();
        RebuildPreview();
        TxtStatus.Text = res.Message;
    }
}
