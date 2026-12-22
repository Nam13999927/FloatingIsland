using FloatingIsland.Core.Config;

namespace FloatingIsland.Tests.Config;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _settingsPath;

    public SettingsStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"fi-settings-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _settingsPath = Path.Combine(_tempDir, "settings.json");
    }

    [Fact]
    public void Load_WhenFileDoesNotExist_ReturnsSpecDefaults()
    {
        var store = new SettingsStore(_settingsPath);
        var settings = store.Load();

        Assert.Equal(NotchDisplayMode.AutoSlim, settings.DisplayMode);
        Assert.Equal(IslandShape.Notch, settings.IslandShape);
        Assert.Equal(1.0, settings.IslandScale);
        Assert.True(settings.ShowCopyToastOnIsland);
        Assert.True(settings.LyricsSyncEnabled);
        Assert.Equal(0.6, settings.LyricsOffsetSeconds);
        Assert.True(settings.AdaptiveSpectrumColors);
        Assert.True(settings.HideOnExclusiveFullscreen);
        Assert.False(settings.GameModeManualEnabled);
        Assert.False(settings.ShowClockDateOnPill);
        Assert.Equal(53317, settings.LocalSendPort);
        Assert.True(settings.LocalSendEnabled);
        Assert.False(settings.AutoAcceptTrustedFingerprints);
        Assert.Equal("vi", settings.Language);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsAllProperties()
    {
        var store = new SettingsStore(_settingsPath);
        var original = new AppSettings
        {
            DisplayMode = NotchDisplayMode.AlwaysFullPill,
            HideOnExclusiveFullscreen = false,
            Use24HourClock = false,
            ShowClockSeconds = true,
            ShowClockDateOnPill = true,
            AnimationSpeed = 1.35,
            Language = "en",
            SelectedMonitorDeviceName = @"\\.\DISPLAY2",
            DeviceAlias = "My-Workstation",
            LocalSendPort = 53319,
            LocalSendEnabled = false,
            LocalSendDownloadDir = @"D:\Incoming",
            AutoAcceptTrustedFingerprints = true,
            TrustedFingerprints = new List<string> { "abc123" }
        };

        store.Save(original);
        var loaded = store.Load();

        Assert.Equal(NotchDisplayMode.AlwaysFullPill, loaded.DisplayMode);
        Assert.False(loaded.HideOnExclusiveFullscreen);
        Assert.False(loaded.Use24HourClock);
        Assert.True(loaded.ShowClockSeconds);
        Assert.True(loaded.ShowClockDateOnPill);
        Assert.Equal(1.35, loaded.AnimationSpeed);
        Assert.Equal("en", loaded.Language);
        Assert.Equal(@"\\.\DISPLAY2", loaded.SelectedMonitorDeviceName);
        Assert.Equal("My-Workstation", loaded.DeviceAlias);
        Assert.Equal(53319, loaded.LocalSendPort);
        Assert.False(loaded.LocalSendEnabled);
        Assert.Equal(@"D:\Incoming", loaded.LocalSendDownloadDir);
        Assert.True(loaded.AutoAcceptTrustedFingerprints);
        Assert.Equal(new[] { "abc123" }, loaded.TrustedFingerprints);
    }

    [Fact]
    public void Load_WhenJsonCorrupted_ReturnsDefaultsWithoutThrowing()
    {
        File.WriteAllText(_settingsPath, "{ invalid json !!!");
        var store = new SettingsStore(_settingsPath);

        var settings = store.Load();

        Assert.Equal(NotchDisplayMode.AutoSlim, settings.DisplayMode);
        Assert.Equal(53317, settings.LocalSendPort);
    }

    [Fact]
    public void Load_LegacyJsonWithoutUiOverhaulFields_PreservesDisplayModeAndAppliesNewDefaults()
    {
        File.WriteAllText(_settingsPath, """{"displayMode":"AutoSlim","localSendPort":53318,"islandScale":0.8}""");
        var store = new SettingsStore(_settingsPath);

        var settings = store.Load();

        Assert.Equal(NotchDisplayMode.AutoSlim, settings.DisplayMode);
        Assert.Equal(53318, settings.LocalSendPort);
        Assert.Equal(IslandShape.Notch, settings.IslandShape);
        Assert.Equal(0.8, settings.IslandScale);
        Assert.True(settings.ShowCopyToastOnIsland);
        Assert.True(settings.LyricsSyncEnabled);
        Assert.True(settings.AdaptiveSpectrumColors);
        Assert.False(settings.ShowClockDateOnPill);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }
}
