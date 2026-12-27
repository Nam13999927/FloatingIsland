using FloatingIsland.Core.SystemFlyouts;
using Xunit;

namespace FloatingIsland.Tests.SystemFlyouts;

public sealed class BatteryOrderingAndGroupingTests
{
    private static RawBatteryDeviceReading MakeRaw(
        string key,
        string name,
        BatteryDeviceKind kind,
        int percent,
        bool connected = true,
        bool isCharging = false,
        IReadOnlyList<BatteryComponentReading>? batteries = null) =>
        new(
            Key: key,
            Name: name,
            Kind: kind,
            Via: "2.4 GHz receiver",
            Percent: percent,
            IsLive: true,
            IsDimmed: false,
            IsCharging: isCharging,
            IsChargeKnown: true,
            IsFull: false,
            IsAsleep: false,
            IsConnected: connected,
            Detail: string.Empty,
            LevelText: string.Empty,
            State: "current",
            Reason: "none",
            LastReadingAtUtc: DateTimeOffset.UtcNow,
            ReadingAgeSeconds: 0,
            Batteries: batteries ?? Array.Empty<BatteryComponentReading>());

    [Fact]
    public void FixedSortOrder_LowBatteryDoesNotJumpToFront()
    {
        var raw = new[]
        {
            MakeRaw("other", "Phone", BatteryDeviceKind.Other, 12),
            MakeRaw("pad", "DualSense", BatteryDeviceKind.Gamepad, 5),
            MakeRaw("kb", "Keychron Q1", BatteryDeviceKind.Keyboard, 70),
            MakeRaw("mouse", "Superlight", BatteryDeviceKind.Mouse, 18),
            MakeRaw("headset", "Arctis Nova", BatteryDeviceKind.Headset, 60),
            MakeRaw("laptop", "Laptop", BatteryDeviceKind.Laptop, 88),
        };

        var prefs = new Dictionary<string, BatteryDevicePreference>(StringComparer.OrdinalIgnoreCase);
        var (visible, _) = BatterySnapshotNormalizer.NormalizeAndSort(raw, prefs, defaultLow: 20, defaultCritical: 10);

        Assert.Equal(
            new[] { "laptop", "headset", "mouse", "kb", "pad", "other" },
            visible.Select(d => d.Key).ToArray());
    }

    [Fact]
    public void MultiBatteryExpansion_AirPods_EmitsEarbudsMinAndCase()
    {
        var withCase = MakeRaw(
            "airpods:1",
            "AirPods Pro",
            BatteryDeviceKind.Headset,
            percent: 75,
            batteries: new[]
            {
                new BatteryComponentReading("Left", 80, false, false),
                new BatteryComponentReading("Right", 75, true, false),
                new BatteryComponentReading("Case", 40, false, false)
            });

        var withoutCase = MakeRaw(
            "airpods:2",
            "Galaxy Buds",
            BatteryDeviceKind.Headset,
            percent: 90,
            batteries: new[]
            {
                new BatteryComponentReading("Left", 90, false, false),
                new BatteryComponentReading("Right", 85, false, false),
                new BatteryComponentReading("Case", -1, false, false)
            });

        var prefs = new Dictionary<string, BatteryDevicePreference>(StringComparer.OrdinalIgnoreCase);
        var (visible, _) = BatterySnapshotNormalizer.NormalizeAndSort(new[] { withCase, withoutCase }, prefs, 20, 10);

        Assert.Equal(3, visible.Count);
        Assert.Equal("airpods:1", visible[0].Key);
        Assert.Equal(75, visible[0].Percent);
        Assert.True(visible[0].IsCharging);
        Assert.Contains("L 80%", visible[0].Detail);
        Assert.Contains("R 75%", visible[0].Detail);

        Assert.Equal("airpods:1#case", visible[1].Key);
        Assert.Equal("AirPods Pro Case", visible[1].Name);
        Assert.Equal(40, visible[1].Percent);

        Assert.Equal("airpods:2", visible[2].Key);
        Assert.Equal(85, visible[2].Percent);
        Assert.DoesNotContain(visible, d => d.Key == "airpods:2#case");
    }

    [Fact]
    public void DisconnectedOrUnknownPercent_ExcludedFromVisible()
    {
        var raw = new[]
        {
            MakeRaw("disc", "Off Mouse", BatteryDeviceKind.Mouse, 50, connected: false),
            MakeRaw("unk", "Unknown KB", BatteryDeviceKind.Keyboard, -1, connected: true),
            MakeRaw("ok", "Live Mouse", BatteryDeviceKind.Mouse, 65, connected: true),
        };

        var prefs = new Dictionary<string, BatteryDevicePreference>(StringComparer.OrdinalIgnoreCase);
        var (visible, known) = BatterySnapshotNormalizer.NormalizeAndSort(raw, prefs, 20, 10);

        Assert.Single(visible);
        Assert.Equal("ok", visible[0].Key);
        Assert.Equal(3, known.Count);
    }

    [Fact]
    public void SelectRepresentative_PrefersLowestLowNonChargingDevice()
    {
        var raw = new[]
        {
            MakeRaw("laptop", "Laptop", BatteryDeviceKind.Laptop, 8, isCharging: true),
            MakeRaw("mouse", "Mouse", BatteryDeviceKind.Mouse, 18, isCharging: false),
            MakeRaw("kb", "Keyboard", BatteryDeviceKind.Keyboard, 55, isCharging: false),
        };
        var prefs = new Dictionary<string, BatteryDevicePreference>(StringComparer.OrdinalIgnoreCase);
        var (visible, _) = BatterySnapshotNormalizer.NormalizeAndSort(raw, prefs, 20, 10);

        var rep = BatterySnapshotNormalizer.SelectRepresentative(visible);
        Assert.NotNull(rep);
        Assert.Equal("mouse", rep!.Key);
    }

    [Fact]
    public void HiddenOrRemovedPreferences_ExcludedFromVisible_ButKeptInKnown()
    {
        var raw = new[]
        {
            MakeRaw("hidden", "Hidden Mouse", BatteryDeviceKind.Mouse, 75),
            MakeRaw("legacyOff", "Legacy Off KB", BatteryDeviceKind.Keyboard, 60),
            MakeRaw("removed", "Removed Headset", BatteryDeviceKind.Headset, 45),
            MakeRaw("shown", "Visible Pad", BatteryDeviceKind.Gamepad, 90),
        };

        var prefs = new Dictionary<string, BatteryDevicePreference>(StringComparer.OrdinalIgnoreCase)
        {
            ["hidden"] = new BatteryDevicePreference { Key = "hidden", AlertsEnabled = true, ShowOnIsland = false },
            ["legacyOff"] = new BatteryDevicePreference { Key = "legacyOff", AlertsEnabled = false, ShowOnIsland = null },
            ["removed"] = new BatteryDevicePreference { Key = "removed", AlertsEnabled = true, ShowOnIsland = true, IsRemoved = true },
        };

        var (visible, known) = BatterySnapshotNormalizer.NormalizeAndSort(raw, prefs, defaultLow: 20, defaultCritical: 10);

        Assert.Single(visible);
        Assert.Equal("shown", visible[0].Key);
        Assert.Equal(4, known.Count);
    }
}
