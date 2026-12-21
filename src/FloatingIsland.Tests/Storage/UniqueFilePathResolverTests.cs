using FloatingIsland.Core.Storage;

namespace FloatingIsland.Tests.Storage;

public sealed class UniqueFilePathResolverTests : IDisposable
{
    private readonly string _rootDir;

    public UniqueFilePathResolverTests()
    {
        _rootDir = Path.Combine(Path.GetTempPath(), $"fi-path-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_rootDir);
    }

    [Fact]
    public void ResolveSafeFilePath_PreservesValidNestedRelativePath()
    {
        var resolved = UniqueFilePathResolver.ResolveSafeFilePath(_rootDir, "album/sub/photo.png");

        var expected = Path.GetFullPath(Path.Combine(_rootDir, "album", "sub", "photo.png"));
        Assert.Equal(expected, resolved);
    }

    [Fact]
    public void ResolveSafeFilePath_OnCollision_AppendsNumberedSuffix()
    {
        var first = UniqueFilePathResolver.ResolveSafeFilePath(_rootDir, "photo.png");
        File.WriteAllText(first, "1");

        var second = UniqueFilePathResolver.ResolveSafeFilePath(_rootDir, "photo.png");
        File.WriteAllText(second, "2");

        var third = UniqueFilePathResolver.ResolveSafeFilePath(_rootDir, "photo.png");

        Assert.Equal("photo.png", Path.GetFileName(first));
        Assert.Equal("photo (1).png", Path.GetFileName(second));
        Assert.Equal("photo (2).png", Path.GetFileName(third));
    }

    [Theory]
    [InlineData("../../evil.exe")]
    [InlineData("..\\..\\evil.exe")]
    [InlineData("album/../../evil.exe")]
    [InlineData("C:\\Windows\\System32\\evil.dll")]
    [InlineData("/etc/passwd")]
    [InlineData("")]
    [InlineData("   ")]
    public void ResolveSafeFilePath_RejectsPathTraversalAndRootedPaths(string maliciousPath)
    {
        Assert.Throws<InvalidOperationException>(() =>
            UniqueFilePathResolver.ResolveSafeFilePath(_rootDir, maliciousPath));
    }

    [Theory]
    [InlineData("CON", "_CON")]
    [InlineData("nul.txt", "_nul.txt")]
    [InlineData("COM1.log", "_COM1.log")]
    [InlineData("sub/LPT9", "_LPT9")]
    public void ResolveSafeFilePath_PrefixesWindowsReservedDeviceNames(string reservedInput, string expectedFileName)
    {
        var resolved = UniqueFilePathResolver.ResolveSafeFilePath(_rootDir, reservedInput);

        Assert.StartsWith(Path.GetFullPath(_rootDir), resolved, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(expectedFileName, Path.GetFileName(resolved));
    }

    public void Dispose()
    {
        if (Directory.Exists(_rootDir))
            Directory.Delete(_rootDir, recursive: true);
    }
}
