using System.Text.Json;
using System.Text.Json.Serialization;

namespace FloatingIsland.Core.Config;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    public string SettingsPath { get; }

    public SettingsStore(string? settingsPath = null)
    {
        SettingsPath = settingsPath ?? GetDefaultSettingsPath();
    }

    public static string GetDefaultAppDataDir() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FloatingIsland");

    public static string GetDefaultSettingsPath() =>
        Path.Combine(GetDefaultAppDataDir(), "settings.json");

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
                return new AppSettings();

            var json = File.ReadAllText(SettingsPath);
            bool hasV2MonitorSelection = false;
            bool hasEnableBatteryMonitor = false;
            using (var doc = JsonDocument.Parse(json))
            {
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in doc.RootElement.EnumerateObject())
                    {
                        if (string.Equals(prop.Name, "monitorSelectionVersion", StringComparison.OrdinalIgnoreCase) &&
                            prop.Value.TryGetInt32(out int version) &&
                            version >= 2)
                        {
                            hasV2MonitorSelection = true;
                        }
                        else if (string.Equals(prop.Name, "enableBatteryMonitor", StringComparison.OrdinalIgnoreCase))
                        {
                            hasEnableBatteryMonitor = true;
                        }
                    }
                }
            }

            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            if (!hasV2MonitorSelection)
            {
                settings.SelectedMonitorDeviceName = null;
                settings.MonitorSelectionVersion = 2;
            }
            if (!hasEnableBatteryMonitor && !settings.EnableBluetoothBattery)
            {
                settings.EnableBatteryMonitor = false;
            }
            settings.BatteryDefaultLowThresholdPercent = Math.Clamp(settings.BatteryDefaultLowThresholdPercent, 5, 50);
            settings.BatteryDefaultCriticalThresholdPercent = Math.Clamp(settings.BatteryDefaultCriticalThresholdPercent, 5, 30);
            settings.BatteryDevicePreferences ??= new();
            LiquidGlassSettingsClamp.Normalize(settings);
            ClockFaceSettingsClamp.Normalize(settings);
            HoldToHideSettingsClamp.Normalize(settings);
            return settings;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        LiquidGlassSettingsClamp.Normalize(settings);
        ClockFaceSettingsClamp.Normalize(settings);
        HoldToHideSettingsClamp.Normalize(settings);

        var dir = Path.GetDirectoryName(SettingsPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var json = JsonSerializer.Serialize(settings, JsonOptions);
        var tempPath = SettingsPath + ".tmp";
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, SettingsPath, overwrite: true);
    }
}
