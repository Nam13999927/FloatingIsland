using FloatingIsland.Core.LocalSend;

namespace FloatingIsland.Tests.LocalSend;

public sealed class FileTrayStoreTests : IDisposable
{
    private readonly string _tempDir;

    public FileTrayStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"fi-tray-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void AddPaths_DeduplicatesCaseInsensitivelyAndDoesNotCopyFiles()
    {
        var fileA = Path.Combine(_tempDir, "notes.txt");
        File.WriteAllText(fileA, "hello");
        var subDir = Path.Combine(_tempDir, "docs");
        Directory.CreateDirectory(subDir);

        var tray = new FileTrayStore();
        tray.AddPaths(new[] { fileA, fileA.ToUpperInvariant(), subDir });

        Assert.Equal(2, tray.Items.Count);
        Assert.Contains(tray.Items, i => i.FullPath == fileA && !i.IsDirectory);
        Assert.Contains(tray.Items, i => i.FullPath == subDir && i.IsDirectory);

        tray.RemovePath(fileA);
        Assert.Single(tray.Items);

        tray.Clear();
        Assert.Empty(tray.Items);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }
}
