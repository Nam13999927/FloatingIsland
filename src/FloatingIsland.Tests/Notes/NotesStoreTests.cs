using FloatingIsland.Core.Notes;

namespace FloatingIsland.Tests.Notes;

public sealed class NotesStoreTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _notesPath;

    public NotesStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "FloatingIsland.Tests.Notes." + Guid.NewGuid().ToString("N"));
        _notesPath = Path.Combine(_tempDir, "notes.json");
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch { }
    }

    [Fact]
    public void CrudAndPinSorting_RoundTripsToDisk()
    {
        var store = new NotesStore(_notesPath);
        var n1 = store.CreateNote("First", "Body 1");
        Thread.Sleep(10);
        var n2 = store.CreateNote("Second", "Body 2");

        Assert.True(store.UpdateNote(n1.Id, "First Updated", "Updated body"));
        Assert.True(store.TogglePin(n2.Id));

        var ordered = store.GetNotes();
        Assert.Equal(2, ordered.Count);
        Assert.Equal(n2.Id, ordered[0].Id); // pinned first
        Assert.Equal(n1.Id, ordered[1].Id);

        // Reload from disk
        var reloaded = new NotesStore(_notesPath);
        var loaded = reloaded.GetNotes();
        Assert.Equal(2, loaded.Count);
        Assert.Equal("Second", loaded[0].Title);
        Assert.True(loaded[0].IsPinned);
        Assert.Equal("First Updated", loaded[1].Title);
        Assert.Equal("Updated body", loaded[1].Content);

        Assert.True(reloaded.DeleteNote(n2.Id));
        Assert.Single(reloaded.GetNotes());
    }

    [Fact]
    public void CorruptJsonFile_LoadsGracefullyAsEmpty()
    {
        Directory.CreateDirectory(_tempDir);
        File.WriteAllText(_notesPath, "{ invalid json !!!");

        var store = new NotesStore(_notesPath);
        Assert.Empty(store.GetNotes());
    }
}
