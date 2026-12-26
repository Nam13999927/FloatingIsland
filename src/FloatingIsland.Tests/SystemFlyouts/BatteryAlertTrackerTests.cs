using FloatingIsland.Core.SystemFlyouts;
using Xunit;

namespace FloatingIsland.Tests.SystemFlyouts;

public sealed class BatteryAlertTrackerTests
{
    private static BatteryDeviceSnapshot MakeDevice(
        string key = "logi:mouse",
        string name = "MX Master 3S",
        int percent = 80,
        bool isLive = true,
        bool isDimmed = false,
        bool isCharging = false,
        bool isFull = false,
        bool isAsleep = false,
        bool alertsEnabled = true,
        int effectiveLow = 20,
        int? effectiveCritical = 10) =>
        new(
            Key: key,
            Name: name,
            Kind: BatteryDeviceKind.Mouse,
            Via: "2.4 GHz receiver",
            Percent: percent,
            IsLive: isLive,
            IsDimmed: isDimmed,
            IsCharging: isCharging,
            IsChargeKnown: true,
            IsFull: isFull,
            IsAsleep: isAsleep,
            IsConnected: true,
            Detail: string.Empty,
            LevelText: string.Empty,
            State: isLive ? "current" : "last_known",
            Reason: isAsleep ? "sleep_reported" : "none",
            LastReadingAtUtc: DateTimeOffset.UtcNow,
            ReadingAgeSeconds: 0,
            EffectiveLowThreshold: effectiveLow,
            EffectiveCriticalThreshold: effectiveCritical,
            IsLow: !isCharging && !isFull && percent >= 0 && percent <= effectiveLow,
            IsCritical: effectiveCritical.HasValue && !isCharging && !isFull && percent >= 0 && percent <= effectiveCritical.Value,
            AlertsEnabled: alertsEnabled);

    [Fact]
    public void GlobalDefaults_FiresLowAt20_CriticalAt10_WithPlus5Hysteresis()
    {
        var tracker = new BatteryAlertTracker();

        // Initial seed suppresses alerts
        Assert.Empty(tracker.Update(new[] { MakeDevice(percent: 50) }, globalAlertsEnabled: true));

        Assert.Empty(tracker.Update(new[] { MakeDevice(percent: 21) }, true));

        var low1 = tracker.Update(new[] { MakeDevice(percent: 20) }, true);
        Assert.Single(low1);
        Assert.Equal(BatteryAlertKind.LowBattery, low1[0].Kind);
        Assert.Equal(20, low1[0].ThresholdPercent);

        // No repeat below reset threshold (25)
        Assert.Empty(tracker.Update(new[] { MakeDevice(percent: 19) }, true));
        Assert.Empty(tracker.Update(new[] { MakeDevice(percent: 24) }, true));

        // Reset at 25, then fire again at 20
        Assert.Empty(tracker.Update(new[] { MakeDevice(percent: 25) }, true));
        var low2 = tracker.Update(new[] { MakeDevice(percent: 20) }, true);
        Assert.Single(low2);
        Assert.Equal(BatteryAlertKind.LowBattery, low2[0].Kind);

        // Critical fires at 10
        var crit1 = tracker.Update(new[] { MakeDevice(percent: 10) }, true);
        Assert.Single(crit1);
        Assert.Equal(BatteryAlertKind.CriticalBattery, crit1[0].Kind);
        Assert.Equal(10, crit1[0].ThresholdPercent);

        // No repeat until 15
        Assert.Empty(tracker.Update(new[] { MakeDevice(percent: 14) }, true));
        Assert.Empty(tracker.Update(new[] { MakeDevice(percent: 15) }, true));
        var crit2 = tracker.Update(new[] { MakeDevice(percent: 10) }, true);
        Assert.Single(crit2);
        Assert.Equal(BatteryAlertKind.CriticalBattery, crit2[0].Kind);
    }

    [Fact]
    public void DirectDropFrom30To8_FiresOnlyCritical()
    {
        var tracker = new BatteryAlertTracker();
        Assert.Empty(tracker.Update(new[] { MakeDevice(percent: 30) }, true));

        var events = tracker.Update(new[] { MakeDevice(percent: 8) }, true);
        Assert.Single(events);
        Assert.Equal(BatteryAlertKind.CriticalBattery, events[0].Kind);
        Assert.Equal(10, events[0].ThresholdPercent);

        // Rising to 16 resets critical, still below warning latch so no extra low alert until reset at 25
        Assert.Empty(tracker.Update(new[] { MakeDevice(percent: 16) }, true));
    }

    [Fact]
    public void InitialStartupSnapshot_SeedsLatchesWithoutToast()
    {
        var tracker = new BatteryAlertTracker();
        var startup = tracker.Update(new[] { MakeDevice(percent: 12), MakeDevice(key: "kb", percent: 5) }, true);
        Assert.Empty(startup);

        // Next poll at same levels stays quiet
        Assert.Empty(tracker.Update(new[] { MakeDevice(percent: 12), MakeDevice(key: "kb", percent: 5) }, true));
    }

    [Fact]
    public void PerDeviceOverrides_ClampCriticalBelowCustomWarning_AndDisableAt5()
    {
        var pref8 = new BatteryDevicePreference { Key = "m1", LowThresholdPercent = 8, CriticalThresholdPercent = null };
        Assert.Equal((8, (int?)null), BatteryAlertTracker.ResolveThresholds(pref8, defaultLow: 20, defaultCritical: 10));

        var pref10 = new BatteryDevicePreference { Key = "m2", LowThresholdPercent = 10, CriticalThresholdPercent = null };
        Assert.Equal((10, (int?)5), BatteryAlertTracker.ResolveThresholds(pref10, defaultLow: 20, defaultCritical: 10));

        var pref5 = new BatteryDevicePreference { Key = "m3", LowThresholdPercent = 5, CriticalThresholdPercent = 5 };
        Assert.Equal((5, (int?)null), BatteryAlertTracker.ResolveThresholds(pref5, defaultLow: 20, defaultCritical: 10));

        var prefCustomHigh = new BatteryDevicePreference { Key = "m4", LowThresholdPercent = 15, CriticalThresholdPercent = 20 };
        Assert.Equal((15, (int?)14), BatteryAlertTracker.ResolveThresholds(prefCustomHigh, defaultLow: 20, defaultCritical: 10));

        var pref30 = new BatteryDevicePreference { Key = "m5", LowThresholdPercent = 30, CriticalThresholdPercent = null };
        Assert.Equal((30, (int?)10), BatteryAlertTracker.ResolveThresholds(pref30, defaultLow: 20, defaultCritical: 10));
    }

    [Fact]
    public void SuppressedWhenChargingFullStaleAsleepOrDeviceDisabled()
    {
        var tracker = new BatteryAlertTracker();
        Assert.Empty(tracker.Update(new[] { MakeDevice(percent: 50) }, true));

        Assert.Empty(tracker.Update(new[] { MakeDevice(percent: 10, isCharging: true) }, true));
        Assert.Empty(tracker.Update(new[] { MakeDevice(percent: 10, isFull: true) }, true));
        Assert.Empty(tracker.Update(new[] { MakeDevice(percent: 10, isLive: false) }, true));
        Assert.Empty(tracker.Update(new[] { MakeDevice(percent: 10, isDimmed: true) }, true));
        Assert.Empty(tracker.Update(new[] { MakeDevice(percent: 10, isAsleep: true) }, true));
        Assert.Empty(tracker.Update(new[] { MakeDevice(percent: 10, alertsEnabled: false) }, true));
        Assert.Empty(tracker.Update(new[] { MakeDevice(percent: 10) }, globalAlertsEnabled: false));

        // Live, discharging, enabled now fires Critical
        var events = tracker.Update(new[] { MakeDevice(percent: 10) }, globalAlertsEnabled: true);
        Assert.Single(events);
        Assert.Equal(BatteryAlertKind.CriticalBattery, events[0].Kind);
    }
}
