using FloatingIsland.Core.SystemFlyouts;

namespace FloatingIsland.Tests.SystemFlyouts;

public sealed class BluetoothBatteryAlertTrackerTests
{
    [Fact]
    public void Update_InitialSnapshotAndHysteresis_AlertsOnceUntilResetOrReconnect()
    {
        var tracker = new BluetoothBatteryAlertTracker();

        var initial = tracker.Update(new[]
        {
            new BluetoothBatteryDevice("a", "AirPods Pro", 80, "Audio"),
            new BluetoothBatteryDevice("b", "MX Master 3S", 15, "Mouse")
        });
        Assert.Single(initial);
        Assert.Equal("b", initial[0].Device.Id);
        Assert.Equal(BluetoothBatteryEventKind.LowBattery, initial[0].Kind);

        // Flapping around 20% must not re-alert
        Assert.Empty(tracker.Update(new[]
        {
            new BluetoothBatteryDevice("a", "AirPods Pro", 80, "Audio"),
            new BluetoothBatteryDevice("b", "MX Master 3S", 15, "Mouse")
        }));
        Assert.Empty(tracker.Update(new[]
        {
            new BluetoothBatteryDevice("a", "AirPods Pro", 80, "Audio"),
            new BluetoothBatteryDevice("b", "MX Master 3S", 20, "Mouse")
        }));
        Assert.Empty(tracker.Update(new[]
        {
            new BluetoothBatteryDevice("a", "AirPods Pro", 80, "Audio"),
            new BluetoothBatteryDevice("b", "MX Master 3S", 19, "Mouse")
        }));

        // Hysteresis reset at >= 25%
        Assert.Empty(tracker.Update(new[]
        {
            new BluetoothBatteryDevice("a", "AirPods Pro", 80, "Audio"),
            new BluetoothBatteryDevice("b", "MX Master 3S", 25, "Mouse")
        }));
        var reAlert = tracker.Update(new[]
        {
            new BluetoothBatteryDevice("a", "AirPods Pro", 80, "Audio"),
            new BluetoothBatteryDevice("b", "MX Master 3S", 18, "Mouse")
        });
        Assert.Single(reAlert);
        Assert.Equal(BluetoothBatteryEventKind.LowBattery, reAlert[0].Kind);

        // Disconnect A then reconnect A at 18% -> emits Connected and LowBattery
        Assert.Empty(tracker.Update(new[]
        {
            new BluetoothBatteryDevice("b", "MX Master 3S", 18, "Mouse")
        }));
        var reconnect = tracker.Update(new[]
        {
            new BluetoothBatteryDevice("a", "AirPods Pro", 18, "Audio"),
            new BluetoothBatteryDevice("b", "MX Master 3S", 18, "Mouse")
        });
        Assert.Equal(2, reconnect.Count);
        Assert.Contains(reconnect, e => e.Device.Id == "a" && e.Kind == BluetoothBatteryEventKind.Connected);
        Assert.Contains(reconnect, e => e.Device.Id == "a" && e.Kind == BluetoothBatteryEventKind.LowBattery);
    }
}
