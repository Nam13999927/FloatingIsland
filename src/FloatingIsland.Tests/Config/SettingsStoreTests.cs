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
        Assert.False(settings.ShowLyricsOnPill);
        Assert.Equal(0.0, settings.LyricsOffsetSeconds);
        Assert.True(settings.EnableEstimatedWordSweep);
        Assert.True(settings.AdaptiveSpectrumColors);
        Assert.True(settings.EnableMusicSpectrum);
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
            TrustedFingerprints = new List<string> { "abc123" },
            CaptureSaveDir = @"D:\Captures",
            AutoSaveScreenshotPng = true,
            HideIslandFromCapture = false,
            ScreenshotHotkey = "Alt+Shift+S",
            RecordHotkey = "Alt+Shift+R",
            RecordSystemAudio = false,
            RecordMicrophone = true,
            RecordingFps = 60,
            RecordingQuality = "High",
            EnableVolumeFlyout = false,
            EnableBrightnessFlyout = false,
            EnableMicPrivacyIndicator = false,
            EnableBluetoothBattery = false,
            EnableMusicSpectrum = false,
            EnableEstimatedWordSweep = false,
            ShowLyricsOnPill = true,
            StartWithWindows = true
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
        Assert.Equal(@"D:\Captures", loaded.CaptureSaveDir);
        Assert.True(loaded.AutoSaveScreenshotPng);
        Assert.False(loaded.HideIslandFromCapture);
        Assert.Equal("Alt+Shift+S", loaded.ScreenshotHotkey);
        Assert.Equal("Alt+Shift+R", loaded.RecordHotkey);
        Assert.False(loaded.RecordSystemAudio);
        Assert.True(loaded.RecordMicrophone);
        Assert.Equal(60, loaded.RecordingFps);
        Assert.Equal("High", loaded.RecordingQuality);
        Assert.False(loaded.EnableVolumeFlyout);
        Assert.False(loaded.EnableBrightnessFlyout);
        Assert.False(loaded.EnableMicPrivacyIndicator);
        Assert.False(loaded.EnableBluetoothBattery);
        Assert.False(loaded.EnableMusicSpectrum);
        Assert.False(loaded.EnableEstimatedWordSweep);
        Assert.True(loaded.ShowLyricsOnPill);
        Assert.True(loaded.StartWithWindows);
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
        Assert.False(settings.ShowLyricsOnPill);
        Assert.True(settings.EnableMusicSpectrum);
        Assert.True(settings.AdaptiveSpectrumColors);
        Assert.False(settings.ShowClockDateOnPill);
    }

    [Fact]
    public void Load_LegacyJsonWithoutStage3Fields_AppliesStage3Defaults()
    {
        File.WriteAllText(_settingsPath, """{"displayMode":"MakeRoom","localSendPort":53320}""");
        var store = new SettingsStore(_settingsPath);

        var settings = store.Load();

        Assert.Equal(NotchDisplayMode.MakeRoom, settings.DisplayMode);
        Assert.Equal(53320, settings.LocalSendPort);
        Assert.EndsWith("FloatingIsland", settings.CaptureSaveDir);
        Assert.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), settings.CaptureSaveDir);
        Assert.False(settings.AutoSaveScreenshotPng);
        Assert.True(settings.HideIslandFromCapture);
        Assert.Equal("Ctrl+Shift+S", settings.ScreenshotHotkey);
        Assert.Equal("Ctrl+Shift+R", settings.RecordHotkey);
        Assert.True(settings.RecordSystemAudio);
        Assert.False(settings.RecordMicrophone);
        Assert.Equal(30, settings.RecordingFps);
        Assert.Equal("Standard", settings.RecordingQuality);
        Assert.True(settings.EnableVolumeFlyout);
        Assert.True(settings.EnableBrightnessFlyout);
        Assert.True(settings.EnableMicPrivacyIndicator);
        Assert.True(settings.EnableBluetoothBattery);
        Assert.False(settings.StartWithWindows);
    }

    [Fact]
    public void Load_LegacyJsonWithoutTheme_DefaultsToObsidian()
    {
        File.WriteAllText(_settingsPath, """{"displayMode":"AutoSlim","localSendPort":53317}""");
        var store = new SettingsStore(_settingsPath);

        var settings = store.Load();

        Assert.Equal(IslandTheme.Obsidian, settings.Theme);
    }

    [Fact]
    public void Load_LegacyJsonWithoutWave2Fields_AppliesWave2Defaults()
    {
        File.WriteAllText(_settingsPath, """{"displayMode":"AutoSlim","localSendPort":53317}""");
        var store = new SettingsStore(_settingsPath);

        var settings = store.Load();

        Assert.True(settings.MaskSensitivePreviewsByDefault);
        Assert.True(settings.EnableCameraPrivacyIndicator);
        Assert.Equal(25, settings.FocusDefaultMinutes);
    }

    [Fact]
    public void Load_WhenFileDoesNotExist_DefaultsToAutoIslandScaleAndAutoPrimaryMonitor()
    {
        var store = new SettingsStore(_settingsPath);
        var settings = store.Load();

        Assert.True(settings.AutoIslandScale);
        Assert.Equal(1.0, settings.IslandScale);
        Assert.Null(settings.SelectedMonitorDeviceName);
        Assert.Equal(2, settings.MonitorSelectionVersion);
    }

    [Fact]
    public void Load_LegacyJsonWithImplicitDisplay1AndNoMonitorSelectionVersion_MigratesToAutoPrimary()
    {
        File.WriteAllText(_settingsPath, """{"displayMode":"AutoSlim","selectedMonitorDeviceName":"\\\\.\\DISPLAY1"}""");
        var store = new SettingsStore(_settingsPath);

        var settings = store.Load();

        Assert.Null(settings.SelectedMonitorDeviceName);
        Assert.Equal(2, settings.MonitorSelectionVersion);
    }

    [Fact]
    public void SaveAndLoad_V2PinnedMonitorAndManualScale_PreservesPinnedMonitorAndAutoScaleFlag()
    {
        var store = new SettingsStore(_settingsPath);
        var original = new AppSettings
        {
            MonitorSelectionVersion = 2,
            SelectedMonitorDeviceName = @"\\.\DISPLAY2",
            AutoIslandScale = false,
            IslandScale = 0.85
        };

        store.Save(original);
        var loaded = store.Load();

        Assert.Equal(2, loaded.MonitorSelectionVersion);
        Assert.Equal(@"\\.\DISPLAY2", loaded.SelectedMonitorDeviceName);
        Assert.False(loaded.AutoIslandScale);
        Assert.Equal(0.85, loaded.IslandScale);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }
}
