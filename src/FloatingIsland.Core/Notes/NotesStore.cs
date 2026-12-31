using System.Text.Json;
using FloatingIsland.Core.Config;

namespace FloatingIsland.Core.Notes;

public sealed class NotesStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _filePath;
    private readonly object _gate = new();
    private readonly List<NoteItem> _notes = new();

    public event Action? NotesChanged;

    public NotesStore(string? filePath = null)
    {
        _filePath = filePath ?? Path.Combine(SettingsStore.GetDefaultAppDataDir(), "notes.json");
        Load();
    }

    public IReadOnlyList<NoteItem> GetNotes()
    {
        lock (_gate)
        {
            return _notes
                .OrderByDescending(n => n.IsPinned)
                .ThenByDescending(n => n.UpdatedAt)
                .Select(n => new NoteItem
                {
                    Id = n.Id,
                    Title = n.Title,
                    Content = n.Content,
                    IsPinned = n.IsPinned,
                    CreatedAt = n.CreatedAt,
                    UpdatedAt = n.UpdatedAt
                })
                .ToList();
        }
    }

    public NoteItem CreateNote(string title = "", string content = "")
    {
        var now = DateTimeOffset.UtcNow;
        var note = new NoteItem
        {
            Title = title ?? string.Empty,
            Content = content ?? string.Empty,
            CreatedAt = now,
            UpdatedAt = now
        };

        lock (_gate)
        {
            _notes.Insert(0, note);
            SaveLocked();
        }

        NotesChanged?.Invoke();
        return note;
    }

    public bool UpdateNote(string id, string title, string content)
    {
        bool changed = false;
        lock (_gate)
        {
            var note = _notes.FirstOrDefault(n => n.Id == id);
            if (note is not null)
            {
                if (!string.Equals(note.Title, title ?? string.Empty, StringComparison.Ordinal) ||
                    !string.Equals(note.Content, content ?? string.Empty, StringComparison.Ordinal))
                {
                    note.Title = title ?? string.Empty;
                    note.Content = content ?? string.Empty;
                    note.UpdatedAt = DateTimeOffset.UtcNow;
                    SaveLocked();
                    changed = true;
                }
            }
        }

        if (changed)
            NotesChanged?.Invoke();
        return changed;
    }

    public bool TogglePin(string id)
    {
        bool changed = false;
        lock (_gate)
        {
            var note = _notes.FirstOrDefault(n => n.Id == id);
            if (note is not null)
            {
                note.IsPinned = !note.IsPinned;
                SaveLocked();
                changed = true;
            }
        }

        if (changed)
            NotesChanged?.Invoke();
        return changed;
    }

    public bool DeleteNote(string id)
    {
        bool removed = false;
        lock (_gate)
        {
            int idx = _notes.FindIndex(n => n.Id == id);
            if (idx >= 0)
            {
                _notes.RemoveAt(idx);
                SaveLocked();
                removed = true;
            }
        }

        if (removed)
            NotesChanged?.Invoke();
        return removed;
    }

    public void Save()
    {
        lock (_gate)
            SaveLocked();
    }

    private void Load()
    {
        if (!File.Exists(_filePath))
            return;

        try
        {
            var json = File.ReadAllText(_filePath);
            var loaded = JsonSerializer.Deserialize<List<NoteItem>>(json, JsonOptions);
            if (loaded is not null)
            {
                lock (_gate)
                {
                    _notes.Clear();
                    _notes.AddRange(loaded);
                }
            }
        }
        catch
        {
            // Ignore malformed JSON gracefully
        }
    }

    private void SaveLocked()
    {
        string? tmp = null;
        try
        {
            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            tmp = $"{_filePath}.{Guid.NewGuid():N}.tmp";
            var json = JsonSerializer.Serialize(_notes, JsonOptions);
            File.WriteAllText(tmp, json);
            File.Move(tmp, _filePath, overwrite: true);
        }
        catch
        {
            if (tmp is not null)
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }
    }
}
