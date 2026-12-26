using FloatingIsland.Core.Config;
using FloatingIsland.Core.SystemFlyouts;
using FloatingIsland.Platform.SystemFlyouts;
using Xunit;

namespace FloatingIsland.Tests.Platform;

public sealed class BatteryMonitorServiceTests
{
    private static RawBatteryDeviceReading MakeRaw(
        string key,
        string name,
        BatteryDeviceKind kind,
        int pct,
        DateTimeOffset? readingAtUtc = null) =>
        new(
            Key: key,
            Name: name,
            Kind: kind,
            Via: kind == BatteryDeviceKind.Laptop ? "System" : "2.4 GHz receiver",
            Percent: pct,
            IsLive: true,
            IsDimmed: false,
            IsCharging: false,
            IsChargeKnown: true,
            IsFull: false,
            IsAsleep: false,
            IsConnected: true,
            Detail: string.Empty,
            LevelText: string.Empty,
            State: "current",
            Reason: "none",
            LastReadingAtUtc: readingAtUtc ?? DateTimeOffset.UtcNow,
            ReadingAgeSeconds: 0,
            Batteries: Array.Empty<BatteryComponentReading>());

    [Fact]
    public void Start_WhenHelperExeMissing_ReportsBluetoothFallbackStatus()
    {
        var missingPath = Path.Combine(Path.GetTempPath(), $"missing-helper-{Guid.NewGuid():N}.exe");
        using var service = new BatteryMonitorService(new AppSettings(), missingPath);

        service.Start();
        service.Stop();

        Assert.Contains("dự phòng Bluetooth", service.HelperStatus);
    }

    [Fact]
    public void StartupLaptopTick_BeforeFirstHelperSnapshot_DoesNotToastLowWirelessPeripheralOnFirstSnapshot()
    {
        var settings = new AppSettings { EnableBatteryMonitor = true, EnableLowBatteryAlerts = true };
        var existingHelper = typeof(BatteryMonitorServiceTests).Assembly.Location; // exists on disk
        using var service = new BatteryMonitorService(settings, existingHelper);
        var alerts = new List<BatteryAlertEvent>();
        service.AlertRaised += alerts.Add;

        // Simulate initial laptop tick before helper reports anything
        service.ApplyTestReadings(new[] { MakeRaw("system:laptop", "Laptop", BatteryDeviceKind.Laptop, 80) }, isHelperSnapshot: false);
        Assert.Empty(alerts);

        // First helper snapshot arrives with an already-low mouse -> MUST seed silently, zero toast!
        service.ApplyTestReadings(new[] { MakeRaw("razer:007D", "DeathAdder V2 Pro", BatteryDeviceKind.Mouse, 12) }, isHelperSnapshot: true);
        Assert.Empty(alerts);

        // Subsequent live drop to 9% -> MUST fire CriticalBattery!
        service.ApplyTestReadings(new[] { MakeRaw("razer:007D", "DeathAdder V2 Pro", BatteryDeviceKind.Mouse, 9) }, isHelperSnapshot: true);
        Assert.Single(alerts);
        Assert.Equal(BatteryAlertKind.CriticalBattery, alerts[0].Kind);
    }

    [Fact]
    public void WhenHelperGivesUpBeforeFirstSnapshot_LaptopAlertsStillUnlockAndFire()
    {
        var settings = new AppSettings { EnableBatteryMonitor = true, EnableLowBatteryAlerts = true };
        var existingHelper = typeof(BatteryMonitorServiceTests).Assembly.Location;
        using var service = new BatteryMonitorService(settings, existingHelper);
        var alerts = new List<BatteryAlertEvent>();
        service.AlertRaised += alerts.Add;

        // Initial reading while waiting for first helper snapshot -> seeded silently, no alert
        service.ApplyTestReadings(new[] { MakeRaw("system:laptop-test", "Laptop", BatteryDeviceKind.Laptop, 25) }, isHelperSnapshot: false);
        Assert.Empty(alerts);

        // Helper fails / hits crash cap before emitting any snapshot -> finalizes seeding silently
        service.NotifyHelperUnavailable();
        Assert.Empty(alerts);

        // Subsequent drop crosses 20% threshold -> MUST fire LowBattery!
        service.ApplyTestReadings(new[] { MakeRaw("system:laptop-test", "Laptop", BatteryDeviceKind.Laptop, 18) }, isHelperSnapshot: false);
        Assert.Single(alerts);
        Assert.Equal(BatteryAlertKind.LowBattery, alerts[0].Kind);
    }

    [Fact]
    public void WhenDevicePercentUnchangedButReadingMinuteAdvances_RaisesDevicesChanged()
    {
        var settings = new AppSettings { EnableBatteryMonitor = true, BatteryShowLaptop = false };
        var existingHelper = typeof(BatteryMonitorServiceTests).Assembly.Location;
        using var service = new BatteryMonitorService(settings, existingHelper);
        int changedCount = 0;
        service.DevicesChanged += () => changedCount++;

        var t0 = new DateTimeOffset(2026, 12, 27, 10, 0, 10, TimeSpan.Zero);
        var t0SameMinute = new DateTimeOffset(2026, 12, 27, 10, 0, 50, TimeSpan.Zero);
        var t1NextMinute = new DateTimeOffset(2026, 12, 27, 10, 1, 5, TimeSpan.Zero);

        service.ApplyTestReadings(new[] { MakeRaw("razer:007D", "DeathAdder V2 Pro", BatteryDeviceKind.Mouse, 80, t0) }, isHelperSnapshot: true);
        Assert.Equal(1, changedCount);

        service.ApplyTestReadings(new[] { MakeRaw("razer:007D", "DeathAdder V2 Pro", BatteryDeviceKind.Mouse, 80, t0SameMinute) }, isHelperSnapshot: true);
        Assert.Equal(1, changedCount);

        service.ApplyTestReadings(new[] { MakeRaw("razer:007D", "DeathAdder V2 Pro", BatteryDeviceKind.Mouse, 80, t1NextMinute) }, isHelperSnapshot: true);
        Assert.Equal(2, changedCount);
    }
}
