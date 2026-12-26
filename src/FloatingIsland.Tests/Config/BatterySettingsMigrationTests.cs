using FloatingIsland.Core.Config;
using Xunit;

namespace FloatingIsland.Tests.Config;

public sealed class BatterySettingsMigrationTests : IDisposable
{
    private readonly string _tempDir;

    public BatterySettingsMigrationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"fi-bat-mig-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void Load_LegacyJsonWithEnableBluetoothBatteryFalse_AndMissingEnableBatteryMonitor_MigratesToFalse()
    {
        var path = Path.Combine(_tempDir, "settings.json");
        File.WriteAllText(path, """{ "enableBluetoothBattery": false }""");

        var loaded = new SettingsStore(path).Load();

        Assert.False(loaded.EnableBatteryMonitor);
        Assert.False(loaded.EnableBluetoothBattery);
    }

    [Fact]
    public void Load_JsonWithExplicitEnableBatteryMonitorTrue_KeepsTrueEvenIfLegacyFalse()
    {
        var path = Path.Combine(_tempDir, "settings.json");
        File.WriteAllText(path, """{ "enableBluetoothBattery": false, "enableBatteryMonitor": true }""");

        var loaded = new SettingsStore(path).Load();

        Assert.True(loaded.EnableBatteryMonitor);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }
}
