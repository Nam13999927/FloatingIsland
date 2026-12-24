using System.Globalization;
using FloatingIsland.Core.Media;

namespace FloatingIsland.Tests.Media;

public sealed class LyricsOffsetStoreTests : IDisposable
{
    private readonly string _filePath;

    public LyricsOffsetStoreTests()
    {
        _filePath = Path.Combine(Path.GetTempPath(), $"fi-offsets-{Guid.NewGuid():N}.json");
    }

    [Fact]
    public void Offsets_AddDeviceAndTrackWithStepSnappingAndPersistence()
    {
        var store1 = new LyricsOffsetStore(_filePath);
        var trackKey = LyricsOffsetStore.BuildTrackKey("Bài Hát", "Ca Sĩ", "Spotify.exe");

        store1.SetDeviceOffset("dev-bt", 0.24);   // snaps to +0.2
        store1.SetAppOffset("Spotify.exe", 0.44); // snaps to +0.4
        store1.SetTrackOffset(trackKey, -0.32);   // snaps to -0.3
        store1.SetTrackDisabled(trackKey, true);

        Assert.Equal(0.2, store1.GetDeviceOffset("dev-bt"), 2);
        Assert.Equal(0.4, store1.GetAppOffset("Spotify.exe"), 2);
        Assert.Equal(-0.3, store1.GetTrackOffset(trackKey), 2);
        Assert.Equal(-0.1, store1.GetTotalOffset("dev-bt", trackKey), 2);
        Assert.Equal(0.3, store1.GetTotalOffset("dev-bt", "Spotify.exe", trackKey), 2);
        Assert.Equal("+0.2s", LyricsOffsetStore.FormatOffsetLabel(0.2));
        Assert.Equal("-0.3s", LyricsOffsetStore.FormatOffsetLabel(-0.3));
        Assert.Equal("0.0s", LyricsOffsetStore.FormatOffsetLabel(0.0));
        Assert.True(store1.IsTrackDisabled(trackKey));

        // Reload in new instance
        var store2 = new LyricsOffsetStore(_filePath);
        Assert.Equal(0.2, store2.GetDeviceOffset("dev-bt"), 2);
        Assert.Equal(0.4, store2.GetAppOffset("Spotify.exe"), 2);
        Assert.Equal(-0.3, store2.GetTrackOffset(trackKey), 2);
        Assert.True(store2.IsTrackDisabled(trackKey));

        // Resetting to 0.0 removes entry from disk
        store2.SetAppOffset("Spotify.exe", 0.0);
        var store3 = new LyricsOffsetStore(_filePath);
        Assert.Equal(0.0, store3.GetAppOffset("Spotify.exe"), 2);

        // Clamping check
        Assert.Equal(5.0, store3.SetDeviceOffset("dev-bt", 12.0), 2);
        Assert.Equal(-5.0, store3.SetTrackOffset(trackKey, -9.0), 2);
        Assert.Equal(5.0, store3.SetAppOffset("AppleMusic", 9.0), 2);
    }

    [Fact]
    public void Offsets_LruEviction_RespectsMaxLimits()
    {
        var store = new LyricsOffsetStore(_filePath);
        for (int i = 0; i < LyricsOffsetStore.MaxApps + 5; i++)
            store.SetAppOffset($"app-{i}", 0.1);

        var reloaded = new LyricsOffsetStore(_filePath);
        int nonZero = 0;
        for (int i = 0; i < LyricsOffsetStore.MaxApps + 5; i++)
        {
            if (Math.Abs(reloaded.GetAppOffset($"app-{i}")) > 0.01)
                nonZero++;
        }
        Assert.Equal(LyricsOffsetStore.MaxApps, nonZero);
    }

    [Fact]
    public void FormatOffsetLabel_UsesInvariantDecimalSeparator_UnderVietnameseCulture()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("vi-VN");
            Assert.Equal("+0.2s", LyricsOffsetStore.FormatOffsetLabel(0.2));
            Assert.Equal("-0.3s", LyricsOffsetStore.FormatOffsetLabel(-0.3));
            Assert.Equal("0.0s", LyricsOffsetStore.FormatOffsetLabel(0.0));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    public void Dispose()
    {
        try
        {
            if (File.Exists(_filePath))
                File.Delete(_filePath);
        }
        catch { }
    }
}
