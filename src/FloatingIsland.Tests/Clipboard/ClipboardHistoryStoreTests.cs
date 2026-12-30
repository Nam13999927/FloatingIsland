using FloatingIsland.Core.Clipboard;
using FloatingIsland.Core.Config;

namespace FloatingIsland.Tests.Clipboard;

public sealed class ClipboardHistoryStoreTests : IDisposable
{
    private readonly string _tempDir;

    public ClipboardHistoryStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "FloatingIsland.Tests.Clipboard." + Guid.NewGuid().ToString("N"));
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
    public void AddTextImageFiles_DeduplicatesAndPreservesPinAndFolder()
    {
        var settings = new AppSettings { ClipboardPersistToDisk = false, ClipboardMaxItems = 10 };
        var store = new ClipboardHistoryStore(settings, _tempDir);

        var t1 = store.AddText("hello world", "Code")!;
        store.TogglePin(t1.Id);
        store.SetFolder(t1.Id, "Snippets");

        store.AddImage(new byte[] { 1, 2, 3, 4 }, new byte[] { 1, 2 }, "mspaint");
        store.AddFiles(new[] { @"C:\a.txt", @"C:\b.txt" }, "explorer");

        // Re-adding duplicate text bumps to top while keeping pin & folder
        var bumped = store.AddText("hello world", "WindowsTerminal")!;
        var all = store.Query(ClipboardHistoryStore.FilterAll);

        Assert.Equal(3, all.Count);
        Assert.Equal(t1.Id, bumped.Id);
        Assert.Equal(t1.Id, all[0].Id);
        Assert.True(all[0].IsPinned);
        Assert.Equal("Snippets", all[0].FolderName);
        Assert.Equal("WindowsTerminal", all[0].SourceAppName);
    }

    [Fact]
    public void PauseAndSuppressHash_SkipsUnwantedCaptures()
    {
        var settings = new AppSettings { ClipboardPersistToDisk = false };
        var store = new ClipboardHistoryStore(settings, _tempDir);

        store.IsPaused = true;
        Assert.Null(store.AddText("ignored while paused", "notepad"));
        Assert.NotNull(store.AddText("accepted via bypass", "LocalSend", bypassPause: true));

        store.IsPaused = false;
        var hash = ClipboardContentHasher.HashText("self copy");
        store.SuppressNextHash(hash);
        Assert.Null(store.AddText("self copy", "FloatingIsland"));
        Assert.NotNull(store.AddText("self copy", "Code"));
    }

    [Fact]
    public void Retention_EvictsOldestUnpinnedAndKeepsPinned()
    {
        var settings = new AppSettings { ClipboardPersistToDisk = false, ClipboardMaxItems = 3 };
        var store = new ClipboardHistoryStore(settings, _tempDir);

        var pinned = store.AddText("pinned item", "Code")!;
        store.TogglePin(pinned.Id);
        store.AddText("item 2", "Code");
        store.AddText("item 3", "Code");
        store.AddText("item 4", "Code");

        var all = store.Query(ClipboardHistoryStore.FilterAll);
        Assert.Equal(3, all.Count);
        Assert.Contains(all, e => e.Id == pinned.Id);
        Assert.DoesNotContain(all, e => e.TextContent == "item 2");
        Assert.Contains(all, e => e.TextContent == "item 4");
    }

    [Fact]
    public void Folders_CreateAssignQueryAndDelete()
    {
        var settings = new AppSettings { ClipboardPersistToDisk = false };
        var store = new ClipboardHistoryStore(settings, _tempDir);

        Assert.True(store.CreateFolder("Links"));
        Assert.False(store.CreateFolder("All"));
        Assert.False(store.CreateFolder("Pinned"));
        Assert.False(store.CreateFolder("links")); // case-insensitive dedupe

        var e1 = store.AddText("https://example.com", "msedge")!;
        store.SetFolder(e1.Id, "Links");

        Assert.Single(store.Query("Links"));
        Assert.Empty(store.Query(ClipboardHistoryStore.FilterPinned));

        Assert.True(store.DeleteFolder("Links"));
        Assert.Empty(store.GetFolders());
        Assert.Null(store.Query(ClipboardHistoryStore.FilterAll)[0].FolderName);
    }

    [Fact]
    public void RamOnlyMode_NeverWritesFilesToDisk()
    {
        var settings = new AppSettings { ClipboardPersistToDisk = false };
        var store = new ClipboardHistoryStore(settings, _tempDir);

        store.AddText("ephemeral secret", "notepad");
        store.AddImage(new byte[] { 10, 20, 30 }, new byte[] { 10 }, "SnippingTool");

        Assert.False(Directory.Exists(_tempDir));
    }

    [Fact]
    public void DiskPersistence_RoundTripsAndPurgesWhenDisabledOrCleared()
    {
        var settings = new AppSettings { ClipboardPersistToDisk = true };
        var store = new ClipboardHistoryStore(settings, _tempDir);

        var imgBytes = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 99 };
        store.CreateFolder("Work");
        var t = store.AddText("persisted text", "Code")!;
        store.SetFolder(t.Id, "Work");
        var img = store.AddImage(imgBytes, new byte[] { 1, 2, 3 }, "SnippingTool")!;

        Assert.True(Directory.Exists(_tempDir));
        Assert.True(File.Exists(Path.Combine(_tempDir, "history.json")));

        // Reload in new store instance
        var reloaded = new ClipboardHistoryStore(settings, _tempDir);
        var items = reloaded.Query(ClipboardHistoryStore.FilterAll);
        Assert.Equal(2, items.Count);
        Assert.Contains(reloaded.GetFolders(), f => f == "Work");
        var loadedImg = items.Single(e => e.Id == img.Id);
        Assert.Equal(imgBytes, reloaded.GetImageBytes(loadedImg));

        // Switching to RAM-only removes disk files while preserving loaded image bytes in memory
        settings.ClipboardPersistToDisk = false;
        reloaded.ApplySettings();
        Assert.False(Directory.Exists(_tempDir));
        Assert.Equal(imgBytes, reloaded.GetImageBytes(loadedImg));

        // ClearAll clears memory too
        reloaded.ClearAll();
        Assert.Empty(reloaded.Query(ClipboardHistoryStore.FilterAll));
    }

    [Fact]
    public void SuppressNextImage_SkipsReencodedBytesOnce()
    {
        var settings = new AppSettings { ClipboardPersistToDisk = false };
        var store = new ClipboardHistoryStore(settings, _tempDir);

        store.SuppressNextImage(TimeSpan.FromSeconds(2));
        Assert.Null(store.AddImage(new byte[] { 1, 2, 3, 4 }, new byte[] { 1 }, "FloatingIsland"));
        Assert.NotNull(store.AddImage(new byte[] { 5, 6, 7, 8 }, new byte[] { 5 }, "SnippingTool"));
    }

    [Fact]
    public void RamOnlyMode_EnforcesByteSizeRetention()
    {
        var settings = new AppSettings
        {
            ClipboardPersistToDisk = false,
            ClipboardMaxItems = 100,
            ClipboardMaxDiskSizeMb = 1
        };
        var store = new ClipboardHistoryStore(settings, _tempDir);

        var big1 = new byte[700 * 1024];
        big1[0] = 1;
        var big2 = new byte[700 * 1024];
        big2[0] = 2;

        store.AddImage(big1, null, "App1");
        store.AddImage(big2, null, "App2");

        var items = store.Query(ClipboardHistoryStore.FilterAll);
        Assert.Single(items);
        Assert.Equal("App2", items[0].SourceAppName);
    }

    [Fact]
    public void ClearAll_WithDiskPersistence_PreservesFoldersAndDeletesImages()
    {
        var settings = new AppSettings { ClipboardPersistToDisk = true };
        var store = new ClipboardHistoryStore(settings, _tempDir);

        store.CreateFolder("Design");
        store.AddImage(new byte[] { 137, 80, 78, 71, 1 }, new byte[] { 1 }, "Paint");

        store.ClearAll();

        Assert.Empty(store.Query(ClipboardHistoryStore.FilterAll));
        Assert.False(Directory.Exists(Path.Combine(_tempDir, "images")));
        Assert.Contains("Design", store.GetFolders());

        var reloaded = new ClipboardHistoryStore(settings, _tempDir);
        Assert.Empty(reloaded.Query(ClipboardHistoryStore.FilterAll));
        Assert.Contains("Design", reloaded.GetFolders());
    }

    [Fact]
    public void AddImage_RamOnly_Enforces16MbCapEvenWhenMaxDiskSizeIs50Mb()
    {
        var settings = new AppSettings
        {
            ClipboardPersistToDisk = false,
            ClipboardMaxItems = 100,
            ClipboardMaxDiskSizeMb = 50
        };
        var store = new ClipboardHistoryStore(settings, _tempDir);

        for (byte i = 1; i <= 4; i++)
        {
            var payload = new byte[5 * 1024 * 1024];
            payload[0] = i;
            store.AddImage(payload, null, $"App{i}");
        }

        var items = store.Query(ClipboardHistoryStore.FilterAll);
        long totalBytes = items.Sum(e => (long)(e.ImagePngBytes?.Length ?? 0));
        Assert.True(totalBytes <= ClipboardHistoryStore.DefaultRamOnlyMaxBytes);
        Assert.Equal(3, items.Count);
        Assert.DoesNotContain(items, e => e.SourceAppName == "App1");
        Assert.False(Directory.Exists(_tempDir));
    }

    [Fact]
    public void AddImage_RamOnly_RespectsSmallerConfiguredMaxAndPreservesPinned()
    {
        var settings = new AppSettings
        {
            ClipboardPersistToDisk = false,
            ClipboardMaxItems = 100,
            ClipboardMaxDiskSizeMb = 8
        };
        var store = new ClipboardHistoryStore(settings, _tempDir);

        var p1 = new byte[4 * 1024 * 1024];
        p1[0] = 1;
        var e1 = store.AddImage(p1, null, "PinnedApp")!;
        store.TogglePin(e1.Id);

        var p2 = new byte[4 * 1024 * 1024];
        p2[0] = 2;
        store.AddImage(p2, null, "OldUnpinned");

        var p3 = new byte[4 * 1024 * 1024];
        p3[0] = 3;
        store.AddImage(p3, null, "NewUnpinned");

        var items = store.Query(ClipboardHistoryStore.FilterAll);
        long totalBytes = items.Sum(e => (long)(e.ImagePngBytes?.Length ?? 0));
        Assert.True(totalBytes <= 8L * 1024L * 1024L);
        Assert.Contains(items, e => e.Id == e1.Id);
        Assert.DoesNotContain(items, e => e.SourceAppName == "OldUnpinned");
        Assert.Contains(items, e => e.SourceAppName == "NewUnpinned");
    }

    [Fact]
    public void AddImage_PersistToDisk_StillAllowsUpToConfigured50Mb()
    {
        var settings = new AppSettings
        {
            ClipboardPersistToDisk = true,
            ClipboardMaxItems = 100,
            ClipboardMaxDiskSizeMb = 50
        };
        var store = new ClipboardHistoryStore(settings, _tempDir);

        for (byte i = 1; i <= 4; i++)
        {
            var payload = new byte[5 * 1024 * 1024];
            payload[0] = i;
            store.AddImage(payload, null, $"DiskApp{i}");
        }

        var items = store.Query(ClipboardHistoryStore.FilterAll);
        Assert.Equal(4, items.Count);
    }
}
