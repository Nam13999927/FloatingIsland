using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FloatingIsland.App.Services;
using FloatingIsland.Core.Clipboard;
using FloatingIsland.Core.LocalSend;
using FloatingIsland.Core.Notes;

namespace FloatingIsland.App.ViewModels;

public sealed partial class NotesTabViewModel : ObservableObject
{
    private readonly NotesStore _notesStore;
    private readonly LocalSendTabViewModel _localSendTab;
    private readonly ClipboardHistoryStore _clipboardStore;
    private readonly DispatcherTimer _autoSaveTimer;
    private bool _suppressEditorSync;
    private bool _isRefreshingList;
    private bool _hasPendingEdit;

    [ObservableProperty] private NoteItem? _selectedNote;
    [ObservableProperty] private string _editorTitle = string.Empty;
    [ObservableProperty] private string _editorContent = string.Empty;
    [ObservableProperty] private string _saveStatusText = "Đã lưu";
    [ObservableProperty] private bool _hasSelectedNote;

    public ObservableCollection<NoteItem> Notes { get; } = new();
    public ObservableCollection<LocalSendPeer> Peers => _localSendTab.Peers;

    public NotesTabViewModel(
        NotesStore notesStore,
        LocalSendTabViewModel localSendTab,
        ClipboardHistoryStore clipboardStore)
    {
        _notesStore = notesStore ?? throw new ArgumentNullException(nameof(notesStore));
        _localSendTab = localSendTab ?? throw new ArgumentNullException(nameof(localSendTab));
        _clipboardStore = clipboardStore ?? throw new ArgumentNullException(nameof(clipboardStore));

        _autoSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _autoSaveTimer.Tick += (_, _) => FlushPendingSave();

        RefreshNotes(selectFirstIfNone: true);
    }

    partial void OnSelectedNoteChanged(NoteItem? oldValue, NoteItem? newValue)
    {
        if (_isRefreshingList)
            return;

        if (oldValue is not null && _hasPendingEdit)
            SaveNoteImmediate(oldValue.Id, EditorTitle, EditorContent);

        _suppressEditorSync = true;
        try
        {
            HasSelectedNote = newValue is not null;
            EditorTitle = newValue?.Title ?? string.Empty;
            EditorContent = newValue?.Content ?? string.Empty;
            SaveStatusText = newValue is not null ? "Đã lưu" : string.Empty;
        }
        finally
        {
            _suppressEditorSync = false;
        }
    }

    partial void OnEditorTitleChanged(string value) => ScheduleAutoSave();
    partial void OnEditorContentChanged(string value) => ScheduleAutoSave();

    private void ScheduleAutoSave()
    {
        if (_suppressEditorSync || SelectedNote is null)
            return;

        _hasPendingEdit = true;
        SaveStatusText = "Đang lưu...";
        _autoSaveTimer.Stop();
        _autoSaveTimer.Start();
    }

    public void FlushPendingSave()
    {
        _autoSaveTimer.Stop();
        if (!_hasPendingEdit || SelectedNote is null)
            return;

        SaveNoteImmediate(SelectedNote.Id, EditorTitle, EditorContent);
    }

    private void SaveNoteImmediate(string noteId, string title, string content)
    {
        _hasPendingEdit = false;
        _notesStore.UpdateNote(noteId, title, content);
        SaveStatusText = "Đã lưu";
        RefreshNotesKeepSelection(noteId);
    }

    private void RefreshNotes(bool selectFirstIfNone)
    {
        var currentId = SelectedNote?.Id;
        var ordered = _notesStore.GetNotes();

        if (currentId is not null && ordered.Any(n => n.Id == currentId))
        {
            RefreshNotesKeepSelection(currentId);
            return;
        }

        _isRefreshingList = true;
        try
        {
            Notes.Clear();
            foreach (var n in ordered)
                Notes.Add(n);
        }
        finally
        {
            _isRefreshingList = false;
        }

        if (selectFirstIfNone)
            SelectedNote = Notes.FirstOrDefault();
    }

    private void RefreshNotesKeepSelection(string noteId)
    {
        var ordered = _notesStore.GetNotes();
        _isRefreshingList = true;
        try
        {
            Notes.Clear();
            foreach (var n in ordered)
                Notes.Add(n);

            var match = Notes.FirstOrDefault(n => n.Id == noteId);
            if (match is not null)
            {
                _suppressEditorSync = true;
                try
                {
                    SelectedNote = match;
                    HasSelectedNote = true;
                }
                finally
                {
                    _suppressEditorSync = false;
                }
            }
        }
        finally
        {
            _isRefreshingList = false;
        }
    }

    [RelayCommand]
    private void CreateNote()
    {
        FlushPendingSave();
        var note = _notesStore.CreateNote("Ghi chú mới", string.Empty);
        RefreshNotes(selectFirstIfNone: false);
        SelectedNote = Notes.FirstOrDefault(n => n.Id == note.Id);
    }

    [RelayCommand]
    private void DeleteNote()
    {
        if (SelectedNote is null)
            return;

        _autoSaveTimer.Stop();
        _hasPendingEdit = false;
        var id = SelectedNote.Id;
        _notesStore.DeleteNote(id);
        SelectedNote = null;
        RefreshNotes(selectFirstIfNone: true);
    }

    [RelayCommand]
    private void TogglePinNote()
    {
        if (SelectedNote is null)
            return;

        FlushPendingSave();
        var id = SelectedNote.Id;
        _notesStore.TogglePin(id);
        RefreshNotesKeepSelection(id);
    }

    [RelayCommand]
    private void CopyNote()
    {
        if (SelectedNote is null)
            return;

        FlushPendingSave();
        var text = string.IsNullOrWhiteSpace(EditorContent) ? EditorTitle : EditorContent;
        if (string.IsNullOrWhiteSpace(text))
            return;

        bool ok = WpfClipboardMonitor.TrySetClipboardText(text, _clipboardStore);
        SaveStatusText = ok ? "Đã copy" : "Lỗi copy";
    }

    public async Task SendNoteToPeerAsync(LocalSendPeer? peer)
    {
        if (SelectedNote is null)
            return;

        FlushPendingSave();
        var text = string.IsNullOrWhiteSpace(EditorContent) ? EditorTitle : EditorContent;
        if (string.IsNullOrWhiteSpace(text))
        {
            SaveStatusText = "Ghi chú trống";
            return;
        }

        SaveStatusText = await _localSendTab.QuickSendTextAsync(text, peer);
    }

    [RelayCommand]
    private Task SendNoteToLocalSendAsync() => SendNoteToPeerAsync(null);
}
