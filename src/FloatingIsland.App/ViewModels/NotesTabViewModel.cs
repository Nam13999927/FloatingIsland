using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FloatingIsland.App.Services;
using FloatingIsland.Core.Clipboard;
using FloatingIsland.Core.Formatting;
using FloatingIsland.Core.LocalSend;
using FloatingIsland.Core.Notes;

namespace FloatingIsland.App.ViewModels;

public sealed class NoteSidebarItemViewModel
{
    public NoteItem Note { get; }
    public string Id => Note.Id;
    public string Title => Note.Title;
    public string Content => Note.Content;
    public bool IsPinned => Note.IsPinned;
    public DateTimeOffset UpdatedAt => Note.UpdatedAt;
    public string TimestampText { get; }

    public NoteSidebarItemViewModel(NoteItem note, DateTimeOffset nowLocal)
    {
        Note = note;
        TimestampText = IslandDisplayFormatters.FormatNoteSidebarTimestamp(note.UpdatedAt.ToLocalTime(), nowLocal);
    }
}

public sealed partial class NotesTabViewModel : ObservableObject
{
    private readonly NotesStore _notesStore;
    private readonly LocalSendTabViewModel _localSendTab;
    private readonly ClipboardHistoryStore _clipboardStore;
    private readonly DispatcherTimer _autoSaveTimer;
    private bool _suppressEditorSync;
    private bool _isRefreshingList;
    private bool _hasPendingEdit;

    [ObservableProperty] private NoteSidebarItemViewModel? _selectedNote;
    [ObservableProperty] private string _editorTitle = string.Empty;
    [ObservableProperty] private string _editorContent = string.Empty;
    [ObservableProperty] private string _saveStatusText = string.Empty;
    [ObservableProperty] private bool _hasSelectedNote;
    [ObservableProperty] private bool _selectedNoteIsPinned;
    [ObservableProperty] private string _notesCountText = "0 notes";

    public ObservableCollection<NoteSidebarItemViewModel> Notes { get; } = new();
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

    partial void OnSelectedNoteChanged(NoteSidebarItemViewModel? oldValue, NoteSidebarItemViewModel? newValue)
    {
        if (_isRefreshingList)
            return;

        if (oldValue is not null && _hasPendingEdit)
            SaveNoteImmediate(oldValue.Id, EditorTitle, EditorContent);

        _suppressEditorSync = true;
        try
        {
            HasSelectedNote = newValue is not null;
            SelectedNoteIsPinned = newValue?.IsPinned == true;
            EditorTitle = newValue?.Title ?? string.Empty;
            EditorContent = newValue?.Content ?? string.Empty;
            SaveStatusText = newValue is not null
                ? IslandDisplayFormatters.FormatNoteSavedStatus(newValue.UpdatedAt.ToLocalTime())
                : string.Empty;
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
        SaveStatusText = "Saving…";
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
        SaveStatusText = IslandDisplayFormatters.FormatNoteSavedStatus(DateTimeOffset.Now);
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

        var nowLocal = DateTimeOffset.Now;
        _isRefreshingList = true;
        try
        {
            Notes.Clear();
            foreach (var n in ordered)
                Notes.Add(new NoteSidebarItemViewModel(n, nowLocal));
            UpdateNotesCountText();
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
        var nowLocal = DateTimeOffset.Now;
        _isRefreshingList = true;
        try
        {
            Notes.Clear();
            foreach (var n in ordered)
                Notes.Add(new NoteSidebarItemViewModel(n, nowLocal));
            UpdateNotesCountText();

            var match = Notes.FirstOrDefault(n => n.Id == noteId);
            if (match is not null)
            {
                _suppressEditorSync = true;
                try
                {
                    SelectedNote = match;
                    HasSelectedNote = true;
                    SelectedNoteIsPinned = match.IsPinned;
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

    private void UpdateNotesCountText() =>
        NotesCountText = Notes.Count == 1 ? "1 note" : $"{Notes.Count} notes";

    [RelayCommand]
    private void CreateNote()
    {
        FlushPendingSave();
        var note = _notesStore.CreateNote("New note", string.Empty);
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
        SaveStatusText = ok ? "Copied" : "Copy failed";
    }

    public async Task SendNoteToPeerAsync(LocalSendPeer? peer)
    {
        if (SelectedNote is null)
            return;

        FlushPendingSave();
        var text = string.IsNullOrWhiteSpace(EditorContent) ? EditorTitle : EditorContent;
        if (string.IsNullOrWhiteSpace(text))
        {
            SaveStatusText = "Empty note";
            return;
        }

        SaveStatusText = await _localSendTab.QuickSendTextAsync(text, peer);
    }

    [RelayCommand]
    private Task SendNoteToLocalSendAsync() => SendNoteToPeerAsync(null);
}
