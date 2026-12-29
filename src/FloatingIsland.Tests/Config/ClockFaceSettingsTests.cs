using FloatingIsland.Core.Config;
using FloatingIsland.Core.Theme;
using FloatingIsland.Core.UI;

namespace FloatingIsland.Tests.Config;

public sealed class ClockFaceSettingsTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _settingsPath;

    public ClockFaceSettingsTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"fi-clockface-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _settingsPath = Path.Combine(_tempDir, "settings.json");
    }

    [Fact]
    public void SettingsStore_RoundTripsClockFaceProperties()
    {
        var store = new SettingsStore(_settingsPath);
        var original = new AppSettings
        {
            ClockStyle = ClockFaceStyle.Rails,
            ClockWeightStep = 3,
            ClockColorHex = "#101018",
            ClockColorShade = 0.42,
            ClockMaterial = ClockFaceMaterial.Glass
        };

        store.Save(original);
        var loaded = store.Load();

        Assert.Equal(ClockFaceStyle.Rails, loaded.ClockStyle);
        Assert.Equal(3, loaded.ClockWeightStep);
        Assert.Equal("#101018", loaded.ClockColorHex);
        Assert.Equal(0.42, loaded.ClockColorShade);
        Assert.Equal(ClockFaceMaterial.Glass, loaded.ClockMaterial);
    }

    [Fact]
    public void SettingsStore_LegacyJsonWithoutClockFields_UsesDefaults()
    {
        File.WriteAllText(_settingsPath, "{}");
        var store = new SettingsStore(_settingsPath);
        var loaded = store.Load();

        Assert.Equal(ClockFaceStyle.Default, loaded.ClockStyle);
        Assert.Equal(0, loaded.ClockWeightStep);
        Assert.Equal("#FFFFFF", loaded.ClockColorHex);
        Assert.Equal(0.75, loaded.ClockColorShade);
        Assert.Equal(ClockFaceMaterial.Solid, loaded.ClockMaterial);
    }

    [Fact]
    public void ClockFaceSettingsClamp_NormalizesCorruptValues_WithoutMutatingValidDarkHex()
    {
        var corrupt = new AppSettings
        {
            ClockStyle = (ClockFaceStyle)999,
            ClockMaterial = (ClockFaceMaterial)999,
            ClockColorHex = "bad",
            ClockColorShade = double.NaN,
            ClockWeightStep = -5
        };

        ClockFaceSettingsClamp.Normalize(corrupt);

        Assert.Equal(ClockFaceStyle.Default, corrupt.ClockStyle);
        Assert.Equal(ClockFaceMaterial.Solid, corrupt.ClockMaterial);
        Assert.Equal("#FFFFFF", corrupt.ClockColorHex);
        Assert.Equal(0.75, corrupt.ClockColorShade);
        Assert.Equal(0, corrupt.ClockWeightStep);

        corrupt.ClockColorShade = -1.0;
        corrupt.ClockWeightStep = 99;
        ClockFaceSettingsClamp.Normalize(corrupt);
        Assert.Equal(0.0, corrupt.ClockColorShade);
        Assert.Equal(5, corrupt.ClockWeightStep);

        corrupt.ClockColorShade = 9.0;
        corrupt.ClockColorHex = "#101018";
        ClockFaceSettingsClamp.Normalize(corrupt);
        Assert.Equal(1.0, corrupt.ClockColorShade);
        Assert.Equal("#101018", corrupt.ClockColorHex);

        corrupt.ClockColorHex = "#7dd3fc";
        ClockFaceSettingsClamp.Normalize(corrupt);
        Assert.Equal("#7DD3FC", corrupt.ClockColorHex);
    }

    [Fact]
    public void SettingsSearchIndex_FindsClockFaceKeywords()
    {
        var fontHits = SettingsSearchIndex.Search("phông chữ");
        Assert.Contains(fontHits, e => e.Id == "media.clock.face" && e.Section == SettingsSectionId.MediaClock);

        var glassHits = SettingsSearchIndex.Search("thủy tinh");
        Assert.Contains(glassHits, e => e.Id == "media.clock.material" && e.Section == SettingsSectionId.MediaClock);

        var railsHits = SettingsSearchIndex.Search("rails");
        Assert.Contains(railsHits, e => e.Id == "media.clock.face" && e.Section == SettingsSectionId.MediaClock);

        var licenseHits = SettingsSearchIndex.Search("giấy phép phông chữ");
        Assert.Contains(licenseHits, e => e.Id == "about.licenses" && e.Section == SettingsSectionId.General && e.SubPage == SettingsSubPageId.AboutUpdate);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
        }
    }
}
