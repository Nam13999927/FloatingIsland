namespace FloatingIsland.Core.SystemFlyouts;

public sealed record BluetoothBatteryDevice(
    string Id,
    string Name,
    int BatteryPercent,
    string Category);

public enum BluetoothBatteryEventKind
{
    Connected,
    LowBattery
}

public sealed record BluetoothBatteryEvent(
    BluetoothBatteryDevice Device,
    BluetoothBatteryEventKind Kind);
