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

    private static ExternalBatteryReading MakeExt(string key, string name, int percent, DateTimeOffset updatedAt, int ttlSeconds = 120, string expireAction = "dim") =>
        new(key, name, BatteryDeviceKind.Other, "External", percent, false, true, false, false, true, string.Empty,
            ttlSeconds, expireAction, updatedAt, Array.Empty<BatteryComponentReading>());

    [Fact]
    public void ExternalReading_MergesWithHelperDevices_AndTransitionsLiveToDimToEvictedByTtl()
    {
        var settings = new AppSettings { EnableBatteryMonitor = true, EnableExternalBatteryGateway = true, BatteryShowLaptop = false };
        using var service = new BatteryMonitorService(settings, "Z:\\nonexistent\\helper.exe", externalPipeName: "FI.Bat.Test." + Guid.NewGuid().ToString("N"));
        var t0 = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);

        service.ApplyTestReadings(new[] { MakeRaw("razer:007D", "Mouse", BatteryDeviceKind.Mouse, 80, t0) }, isHelperSnapshot: true);
        service.ApplyExternalReadingsForTest("pipe", new[] { MakeExt("ext:phone", "Pixel 9", 72, t0, ttlSeconds: 120, expireAction: "dim") }, t0);

        service.RecomputeAtForTest(t0.AddSeconds(60));
        var extLive = Assert.Single(service.Devices, d => d.Key == "ext:phone");
        Assert.True(extLive.IsLive);
        Assert.False(extLive.IsDimmed);
        Assert.Contains(service.Devices, d => d.Key == "razer:007D");

        service.RecomputeAtForTest(t0.AddSeconds(180));
        var extDim = Assert.Single(service.Devices, d => d.Key == "ext:phone");
        Assert.False(extDim.IsLive);
        Assert.True(extDim.IsDimmed);

        service.RecomputeAtForTest(t0.AddSeconds(241));
        Assert.DoesNotContain(service.Devices, d => d.Key == "ext:phone");
    }

    [Fact]
    public void FileDelete_DoesNotRemoveKeySupersededByNewerPipeReading()
    {
        var settings = new AppSettings { EnableBatteryMonitor = true, EnableExternalBatteryGateway = true, BatteryShowLaptop = false };
        using var service = new BatteryMonitorService(settings, "Z:\\nonexistent\\helper.exe", externalPipeName: "FI.Bat.Test." + Guid.NewGuid().ToString("N"));
        var t0 = DateTimeOffset.UtcNow;

        service.ApplyExternalReadingsForTest("file:C:\\ext\\phone.json", new[] { MakeExt("ext:phone", "Phone File", 50, t0) }, t0);
        service.ApplyExternalReadingsForTest("pipe", new[] { MakeExt("ext:phone", "Phone Pipe", 55, t0.AddSeconds(10)) }, t0.AddSeconds(10));

        service.RemoveExternalSourceForTest("file:C:\\ext\\phone.json");
        var dev = Assert.Single(service.Devices, d => d.Key == "ext:phone");
        Assert.Equal("Phone Pipe", dev.Name);
        Assert.Equal(55, dev.Percent);
    }

    [Fact]
    public void FileDelete_RemovesKeyStillOwnedByThatFile()
    {
        var settings = new AppSettings { EnableBatteryMonitor = true, EnableExternalBatteryGateway = true, BatteryShowLaptop = false };
        using var service = new BatteryMonitorService(settings, "Z:\\nonexistent\\helper.exe", externalPipeName: "FI.Bat.Test." + Guid.NewGuid().ToString("N"));
        var t0 = DateTimeOffset.UtcNow;

        service.ApplyExternalReadingsForTest("file:C:\\ext\\phone.json", new[] { MakeExt("ext:phone", "Phone File", 50, t0) }, t0);
        service.RemoveExternalSourceForTest("file:C:\\ext\\phone.json");

        Assert.DoesNotContain(service.Devices, d => d.Key == "ext:phone");
    }

    [Fact]
    public void DisablingExternalGatewayOrMasterBattery_ClearsExternalDevices()
    {
        var settings = new AppSettings { EnableBatteryMonitor = true, EnableExternalBatteryGateway = true, BatteryShowLaptop = false };
        using var service = new BatteryMonitorService(settings, "Z:\\nonexistent\\helper.exe", externalPipeName: "FI.Bat.Test." + Guid.NewGuid().ToString("N"));
        var t0 = DateTimeOffset.UtcNow;

        service.ApplyExternalReadingsForTest("pipe", new[] { MakeExt("ext:phone", "Phone", 60, t0) }, t0);
        Assert.Contains(service.Devices, d => d.Key == "ext:phone");

        service.UpdateSettings(new AppSettings { EnableBatteryMonitor = true, EnableExternalBatteryGateway = false, BatteryShowLaptop = false });
        Assert.DoesNotContain(service.Devices, d => d.Key == "ext:phone");

        service.UpdateSettings(new AppSettings { EnableBatteryMonitor = true, EnableExternalBatteryGateway = true, BatteryShowLaptop = false });
        service.ApplyExternalReadingsForTest("pipe", new[] { MakeExt("ext:phone", "Phone", 60, t0) }, t0);
        Assert.Contains(service.Devices, d => d.Key == "ext:phone");

        service.UpdateSettings(new AppSettings { EnableBatteryMonitor = false, EnableExternalBatteryGateway = true, BatteryShowLaptop = false });
        Assert.DoesNotContain(service.Devices, d => d.Key == "ext:phone");
    }

    [Fact]
    public void HiddenDevice_ExcludedFromDevices_ButPercentChangeInKnownStillRaisesDevicesChanged()
    {
        var settings = new AppSettings
        {
            EnableBatteryMonitor = true,
            BatteryShowLaptop = false,
            BatteryDevicePreferences = new List<BatteryDevicePreference>
            {
                new() { Key = "razer:007D", AlertsEnabled = false, ShowOnIsland = false }
            }
        };
        using var service = new BatteryMonitorService(settings, "Z:\\nonexistent\\helper.exe", externalPipeName: "FI.Bat.Test." + Guid.NewGuid().ToString("N"));
        int changedCount = 0;
        service.DevicesChanged += () => changedCount++;

        var t0 = DateTimeOffset.UtcNow;
        service.ApplyTestReadings(new[] { MakeRaw("razer:007D", "DeathAdder V2 Pro", BatteryDeviceKind.Mouse, 77, t0) }, isHelperSnapshot: true);
        Assert.Empty(service.Devices);
        Assert.Single(service.KnownDevices);
        Assert.Equal(1, changedCount);

        service.ApplyTestReadings(new[] { MakeRaw("razer:007D", "DeathAdder V2 Pro", BatteryDeviceKind.Mouse, 75, t0.AddSeconds(30)) }, isHelperSnapshot: true);
        Assert.Empty(service.Devices);
        Assert.Equal(75, Assert.Single(service.KnownDevices).Percent);
        Assert.Equal(2, changedCount);
    }

    [Fact]
    public void RemoveExternalDevice_AndIsRemovedTombstone_PreventReappearingAcrossPolls()
    {
        var settings = new AppSettings
        {
            EnableBatteryMonitor = true,
            EnableExternalBatteryGateway = true,
            BatteryShowLaptop = false
        };
        using var service = new BatteryMonitorService(settings, "Z:\\nonexistent\\helper.exe", externalPipeName: "FI.Bat.Test." + Guid.NewGuid().ToString("N"));
        var t0 = DateTimeOffset.UtcNow;

        service.ApplyExternalReadingsForTest("pipe", new[] { MakeExt("ext:phone", "Pixel 9", 60, t0) }, t0);
        service.ApplyTestReadings(new[] { MakeRaw("razer:007D", "DeathAdder V2 Pro", BatteryDeviceKind.Mouse, 79, t0) }, isHelperSnapshot: true);
        Assert.Equal(2, service.Devices.Count);

        service.RemoveExternalDevice("ext:phone");
        Assert.DoesNotContain(service.Devices, d => d.Key == "ext:phone");

        settings.BatteryDevicePreferences = new List<BatteryDevicePreference>
        {
            new() { Key = "razer:007D", AlertsEnabled = false, ShowOnIsland = false, IsRemoved = true }
        };
        service.UpdateSettings(settings);
        Assert.Empty(service.Devices);

        service.ApplyTestReadings(new[] { MakeRaw("razer:007D", "DeathAdder V2 Pro", BatteryDeviceKind.Mouse, 78, t0.AddSeconds(30)) }, isHelperSnapshot: true);
        Assert.Empty(service.Devices);
    }
}
