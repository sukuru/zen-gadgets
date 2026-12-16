using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Clipboard = System.Windows.Clipboard;
using MessageBox = System.Windows.MessageBox;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;
using UserControl = System.Windows.Controls.UserControl;

namespace ZenGadgets.Gadgets.Note;

public partial class ZenNoteView : UserControl
{
    private sealed class NoteRow
    {
        public string Id { get; init; } = "";
        public string Title { get; init; } = "";
        public string Preview { get; init; } = "";
        public string UpdatedText { get; init; } = "";
        public bool Pinned { get; init; }
        public Visibility PinVisibility => Pinned ? Visibility.Visible : Visibility.Collapsed;
    }

    private readonly ZenNoteService _service;
    private readonly DispatcherTimer _saveTimer;
    private string? _activeNoteId;
    private bool _suppressEditorEvents;
    private bool _dirty;

    public ZenNoteView(ZenNoteService service)
    {
        InitializeComponent();
        _service = service;

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _saveTimer.Tick += (_, _) => FlushSave();

        _service.ItemsChanged += OnExternalItemsChanged;
        Loaded += (_, _) => RefreshList(selectFirstIfNone: true);
        Unloaded += (_, _) =>
        {
            FlushSave();
            _service.ItemsChanged -= OnExternalItemsChanged;
        };
    }

    private void OnExternalItemsChanged()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (!_dirty)
            {
                RefreshList(selectFirstIfNone: false);
            }
        });
    }

    public void RefreshList(bool selectFirstIfNone = false)
    {
        string? prevId = _activeNoteId;
        var notes = _service.GetAll(TxtSearch?.Text);
        var rows = notes.Select(n =>
        {
            string firstLine = (n.Content ?? "")
                .Replace("\r", "")
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault() ?? "(空のメモ)";
            if (firstLine.Length > 48) firstLine = firstLine[..48] + "…";
            return new NoteRow
            {
                Id = n.Id,
                Title = string.IsNullOrWhiteSpace(n.Title) ? "(無題)" : n.Title,
                Preview = firstLine,
                UpdatedText = n.UpdatedAt.ToString("MM/dd HH:mm"),
                Pinned = n.Pinned
            };
        }).ToList();

        _suppressEditorEvents = true;
        LstNotes.ItemsSource = rows;

        NoteRow? toSelect = null;
        if (prevId != null)
            toSelect = rows.FirstOrDefault(r => r.Id == prevId);
        if (toSelect == null && selectFirstIfNone && rows.Count > 0)
            toSelect = rows[0];

        if (toSelect != null)
        {
            LstNotes.SelectedItem = toSelect;
            LoadNoteIntoEditor(toSelect.Id);
        }
        else if (rows.Count == 0)
        {
            _activeNoteId = null;
            TxtTitle.Text = "";
            TxtBody.Text = "";
            TxtTitle.IsEnabled = false;
            TxtBody.IsEnabled = false;
            UpdateStats();
        }
        _suppressEditorEvents = false;
    }

    private void LoadNoteIntoEditor(string id)
    {
        var item = _service.Get(id);
        if (item == null) return;

        _suppressEditorEvents = true;
        _activeNoteId = item.Id;
        TxtTitle.IsEnabled = true;
        TxtBody.IsEnabled = true;
        TxtTitle.Text = item.Title;
        TxtBody.Text = item.Content;
        BtnPin.Content = item.Pinned ? "ピン解除" : "ピン留め";
        _dirty = false;
        UpdateStats();
        TxtSaveState.Text = $"保存済み ({item.UpdatedAt:HH:mm:ss})";
        _suppressEditorEvents = false;
    }

    private void FlushSave()
    {
        _saveTimer.Stop();
        if (!_dirty || _activeNoteId == null) return;

        _dirty = false;
        var updated = _service.Update(_activeNoteId, TxtTitle.Text, TxtBody.Text);
        if (updated != null)
        {
            TxtSaveState.Text = $"自動保存済み ({updated.UpdatedAt:HH:mm:ss})";
            RefreshList(selectFirstIfNone: false);
        }
    }

    private void UpdateStats()
    {
        string text = TxtBody.Text ?? "";
        int chars = text.Length;
        int lines = string.IsNullOrEmpty(text) ? 1 : text.Count(c => c == '\n') + 1;
        TxtStats.Text = $"{chars:N0} 文字 / {lines:N0} 行";
    }

    private void LstNotes_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEditorEvents) return;
        FlushSave();
        if (LstNotes.SelectedItem is NoteRow row)
        {
            LoadNoteIntoEditor(row.Id);
        }
    }

    private void Editor_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressEditorEvents || _activeNoteId == null) return;
        _dirty = true;
        UpdateStats();
        TxtSaveState.Text = "編集中…";
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        FlushSave();
        RefreshList(selectFirstIfNone: true);
    }

    private void BtnNew_Click(object sender, RoutedEventArgs e)
    {
        FlushSave();
        var created = _service.Create($"新規メモ {DateTime.Now:HH:mm}");
        _activeNoteId = created.Id;
        TxtSearch.Text = "";
        RefreshList(selectFirstIfNone: false);
        TxtTitle.Focus();
        TxtTitle.SelectAll();
    }

    private void BtnPin_Click(object sender, RoutedEventArgs e)
    {
        if (_activeNoteId == null) return;
        FlushSave();
        var item = _service.Get(_activeNoteId);
        if (item == null) return;
        _service.Update(_activeNoteId, pinned: !item.Pinned);
        LoadNoteIntoEditor(_activeNoteId);
        RefreshList(selectFirstIfNone: false);
    }

    private void BtnCopy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(TxtBody.Text ?? "");
            TxtSaveState.Text = "クリップボードにコピーしました";
        }
        catch { }
    }

    private void BtnExport_Click(object sender, RoutedEventArgs e)
    {
        if (_activeNoteId == null) return;
        FlushSave();

        string safeName = string.Concat((TxtTitle.Text ?? "note")
            .Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
        if (string.IsNullOrWhiteSpace(safeName)) safeName = "note";

        var dlg = new SaveFileDialog
        {
            FileName = safeName,
            Filter = "テキストファイル (*.txt)|*.txt|Markdown (*.md)|*.md|すべてのファイル (*.*)|*.*",
            DefaultExt = ".txt"
        };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                File.WriteAllText(dlg.FileName, TxtBody.Text ?? "");
                TxtSaveState.Text = $"書き出し完了: {Path.GetFileName(dlg.FileName)}";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"書き出しに失敗しました:\n{ex.Message}", "Zen Note",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    private void BtnDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_activeNoteId == null) return;
        _saveTimer.Stop();
        _dirty = false;
        _service.Delete(_activeNoteId);
        _activeNoteId = null;
        RefreshList(selectFirstIfNone: true);
    }
}
