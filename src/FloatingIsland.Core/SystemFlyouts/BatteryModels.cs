namespace FloatingIsland.Core.SystemFlyouts;

public enum BatteryDeviceKind
{
    Laptop,
    Headset,
    Mouse,
    Keyboard,
    Gamepad,
    Other
}

public sealed record BatteryComponentReading(
    string Name,
    int Percent,
    bool IsCharging,
    bool IsFull);

public sealed record RawBatteryDeviceReading(
    string Key,
    string Name,
    BatteryDeviceKind Kind,
    string Via,
    int Percent,
    bool IsLive,
    bool IsDimmed,
    bool IsCharging,
    bool IsChargeKnown,
    bool IsFull,
    bool IsAsleep,
    bool IsConnected,
    string Detail,
    string LevelText,
    string State,
    string Reason,
    DateTimeOffset? LastReadingAtUtc,
    long? ReadingAgeSeconds,
    IReadOnlyList<BatteryComponentReading> Batteries);

public sealed class BatteryDevicePreference
{
    public string Key { get; set; } = string.Empty;
    public string LastKnownName { get; set; } = string.Empty;
    public BatteryDeviceKind Kind { get; set; } = BatteryDeviceKind.Other;
    public string Via { get; set; } = string.Empty;
    public bool AlertsEnabled { get; set; } = true;
    public bool? ShowOnIsland { get; set; }
    public bool IsRemoved { get; set; }
    public int? LowThresholdPercent { get; set; }
    public int? CriticalThresholdPercent { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool EffectiveShowOnIsland => ShowOnIsland ?? AlertsEnabled;
}

public sealed record BatteryDeviceSnapshot(
    string Key,
    string Name,
    BatteryDeviceKind Kind,
    string Via,
    int Percent,
    bool IsLive,
    bool IsDimmed,
    bool IsCharging,
    bool IsChargeKnown,
    bool IsFull,
    bool IsAsleep,
    bool IsConnected,
    string Detail,
    string LevelText,
    string State,
    string Reason,
    DateTimeOffset? LastReadingAtUtc,
    long? ReadingAgeSeconds,
    int EffectiveLowThreshold,
    int? EffectiveCriticalThreshold,
    bool IsLow,
    bool IsCritical,
    bool AlertsEnabled);

public enum BatteryAlertKind
{
    LowBattery,
    CriticalBattery
}

public sealed record BatteryAlertEvent(
    BatteryDeviceSnapshot Device,
    BatteryAlertKind Kind,
    int ThresholdPercent);
