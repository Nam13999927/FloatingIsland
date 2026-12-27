using FloatingIsland.App.ViewModels;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.SystemFlyouts;
using Xunit;

namespace FloatingIsland.Tests.UI;

public sealed class BatteryPopoverViewModelTests
{
    private static BatteryDeviceSnapshot MakeSnap(
        string key,
        string name,
        BatteryDeviceKind kind,
        int percent,
        bool isLive = true,
        bool isDimmed = false,
        bool isCharging = false,
        bool isChargeKnown = true,
        bool isAsleep = false,
        int effectiveLow = 20,
        string detail = "") =>
        new(
            Key: key,
            Name: name,
            Kind: kind,
            Via: kind == BatteryDeviceKind.Laptop ? "System" : "2.4 GHz receiver",
            Percent: percent,
            IsLive: isLive,
            IsDimmed: isDimmed,
            IsCharging: isCharging,
            IsChargeKnown: isChargeKnown,
            IsFull: false,
            IsAsleep: isAsleep,
            IsConnected: true,
            Detail: detail,
            LevelText: string.Empty,
            State: isLive ? "current" : "last_known",
            Reason: isAsleep ? "sleep_reported" : (isLive ? "none" : "reading_aged"),
            LastReadingAtUtc: new DateTimeOffset(2026, 12, 27, 2, 15, 0, TimeSpan.Zero),
            ReadingAgeSeconds: isLive ? 0 : 420,
            EffectiveLowThreshold: effectiveLow,
            EffectiveCriticalThreshold: 10,
            IsLow: !isCharging && percent >= 0 && percent <= effectiveLow,
            IsCritical: !isCharging && percent >= 0 && percent <= 10,
            AlertsEnabled: true);

    [Fact]
    public void ZeroDevicesOrDisabled_SetsIsVisibleFalse()
    {
        var vm = new BatteryPopoverViewModel();
        var settings = new AppSettings { EnableBatteryMonitor = true };

        vm.UpdateDevices(Array.Empty<BatteryDeviceSnapshot>(), hasLaptopBattery: false, settings);
        Assert.False(vm.IsVisible);

        vm.UpdateDevices(new[] { MakeSnap("m", "Mouse", BatteryDeviceKind.Mouse, 80, isCharging: true) }, hasLaptopBattery: false,
            new AppSettings { EnableBatteryMonitor = true });
        Assert.True(vm.IsRepresentativeCharging);
        Assert.True(vm.IsAnyDeviceCharging);

        vm.UpdateDevices(new[] { MakeSnap("m", "Mouse", BatteryDeviceKind.Mouse, 80, isCharging: true) }, hasLaptopBattery: false,
            new AppSettings { EnableBatteryMonitor = false });
        Assert.False(vm.IsVisible);
        Assert.False(vm.IsRepresentativeCharging);
        Assert.False(vm.IsAnyDeviceCharging);

        vm.UpdateDevices(new[] { MakeSnap("m", "Mouse", BatteryDeviceKind.Mouse, 80, isCharging: true) }, hasLaptopBattery: false,
            new AppSettings { EnableBatteryMonitor = true });
        vm.UpdateDevices(Array.Empty<BatteryDeviceSnapshot>(), hasLaptopBattery: false,
            new AppSettings { EnableBatteryMonitor = true });
        Assert.False(vm.IsVisible);
        Assert.False(vm.IsRepresentativeCharging);
        Assert.False(vm.IsAnyDeviceCharging);
    }

    [Fact]
    public void StaleDevice_SetsOpacity055_HidesBoltWhenChargeUnknown_IncludesTimestampInTooltip()
    {
        var vm = new BatteryPopoverViewModel();
        var stale = MakeSnap("m", "Superlight", BatteryDeviceKind.Mouse, 40,
            isLive: false, isDimmed: true, isCharging: true, isChargeKnown: false, isAsleep: true,
            detail: "L 40% · R 45%");

        vm.UpdateDevices(new[] { stale }, hasLaptopBattery: false, new AppSettings());

        Assert.True(vm.IsVisible);
        Assert.Single(vm.Devices);
        var item = vm.Devices[0];
        Assert.Equal(0.55, item.Opacity, 2);
        Assert.False(item.IsCharging);
        Assert.Contains("L 40%", item.TooltipText);
        Assert.Contains(":15", item.TooltipText);
    }

    [Fact]
    public void LowDevice_SetsBadgeFlag_FooterWarning_AndFullAutomationName()
    {
        var vm = new BatteryPopoverViewModel();
        var devices = new[]
        {
            MakeSnap("laptop", "Laptop", BatteryDeviceKind.Laptop, 86, isCharging: true),
            MakeSnap("mouse", "Mouse", BatteryDeviceKind.Mouse, 18),
        };

        vm.UpdateDevices(devices, hasLaptopBattery: true, new AppSettings());

        Assert.True(vm.IsAnyDeviceLow);
        Assert.True(vm.HasFooterWarning);
        Assert.Contains("Mouse", vm.FooterWarningText);
        Assert.Contains("18%", vm.FooterWarningText);
        Assert.Contains("Mouse", vm.ButtonAutomationName);
        Assert.Contains("18", vm.ButtonAutomationName);
        Assert.Contains("low", vm.ButtonAutomationName, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DesktopWithoutBattery_SetsHasLaptopBatteryFalse()
    {
        var vm = new BatteryPopoverViewModel();
        vm.UpdateDevices(new[] { MakeSnap("m", "Mouse", BatteryDeviceKind.Mouse, 84) }, hasLaptopBattery: false, new AppSettings());

        Assert.False(vm.HasLaptopBattery);
        Assert.True(vm.IsVisible);
    }

    [Fact]
    public void UpdateDevices_PreservesFixedSortOrder_AndDoesNotReorderLowDevices()
    {
        var vm = new BatteryPopoverViewModel();
        var devices = new[]
        {
            MakeSnap("laptop", "Laptop", BatteryDeviceKind.Laptop, 90),
            MakeSnap("headset", "Arctis", BatteryDeviceKind.Headset, 70),
            MakeSnap("mouse", "Mouse", BatteryDeviceKind.Mouse, 12),
        };

        vm.UpdateDevices(devices, hasLaptopBattery: true, new AppSettings());

        Assert.Equal(new[] { "laptop", "headset", "mouse" }, vm.Devices.Select(d => d.Key).ToArray());
    }

    [Fact]
    public void UpdateDevices_ReconcilesExistingItemsInPlace_PreservingInstancesAndUpdatingProperties()
    {
        var vm = new BatteryPopoverViewModel();
        var settings = new AppSettings();

        vm.UpdateDevices(
            new[]
            {
                MakeSnap("mouse", "Mouse", BatteryDeviceKind.Mouse, 80),
                MakeSnap("kb", "Keyboard", BatteryDeviceKind.Keyboard, 60),
            },
            hasLaptopBattery: false,
            settings);

        var mouseRef = vm.Devices[0];
        var kbRef = vm.Devices[1];

        var updatedMouse = MakeSnap("mouse", "Mouse", BatteryDeviceKind.Mouse, 79) with
        {
            LastReadingAtUtc = new DateTimeOffset(2026, 12, 27, 2, 16, 0, TimeSpan.Zero)
        };
        vm.UpdateDevices(
            new[]
            {
                updatedMouse,
                MakeSnap("kb", "Keyboard", BatteryDeviceKind.Keyboard, 60),
            },
            hasLaptopBattery: false,
            settings);

        Assert.Same(mouseRef, vm.Devices[0]);
        Assert.Same(kbRef, vm.Devices[1]);
        Assert.Equal(79, vm.Devices[0].Percent);
        Assert.Equal("79%", vm.Devices[0].PercentText);

        vm.UpdateDevices(
            new[]
            {
                MakeSnap("headset", "Headset", BatteryDeviceKind.Headset, 90),
                updatedMouse,
            },
            hasLaptopBattery: false,
            settings);

        Assert.Equal(2, vm.Devices.Count);
        Assert.Equal("headset", vm.Devices[0].Key);
        Assert.Same(mouseRef, vm.Devices[1]);
    }

    [Fact]
    public void LiveBluetoothFallbackDevice_WithUnknownChargeState_IsNotDimmed_AndHidesBolt()
    {
        var vm = new BatteryPopoverViewModel();
        var btFallback = MakeSnap(
            "bt-mouse",
            "MX Master",
            BatteryDeviceKind.Mouse,
            65,
            isLive: true,
            isDimmed: false,
            isCharging: false,
            isChargeKnown: false,
            isAsleep: false);

        vm.UpdateDevices(new[] { btFallback }, hasLaptopBattery: false, new AppSettings());

        Assert.Single(vm.Devices);
        Assert.False(vm.Devices[0].IsDimmed);
        Assert.Equal(1.0, vm.Devices[0].Opacity, 2);
        Assert.False(vm.Devices[0].IsCharging);
    }

    [Fact]
    public void PluggedInLaptopAtChargeCap_ShowsBoltWithoutDuplicateChargingText()
    {
        var vm = new BatteryPopoverViewModel();
        var laptop = MakeSnap(
            "system:laptop",
            "Laptop",
            BatteryDeviceKind.Laptop,
            80,
            isCharging: true,
            isChargeKnown: true,
            detail: "Đang cắm nguồn");

        vm.UpdateDevices(new[] { laptop }, hasLaptopBattery: true, new AppSettings());

        Assert.True(vm.IsRepresentativeCharging);
        Assert.True(vm.Devices[0].IsCharging);
        Assert.Contains("Đang cắm nguồn", vm.ButtonTooltip);
        Assert.DoesNotContain("Charging", vm.ButtonTooltip);
        Assert.Contains("Đang cắm nguồn", vm.Devices[0].TooltipText);
        Assert.DoesNotContain("Charging", vm.Devices[0].TooltipText);
    }

    [Fact]
    public void NonRepresentativeDeviceCharging_SetsIsAnyDeviceChargingTrue_AndMentionsChargingDeviceInTooltip()
    {
        var vm = new BatteryPopoverViewModel();
        var devices = new[]
        {
            MakeSnap("system:laptop", "Laptop", BatteryDeviceKind.Laptop, 80, isCharging: true, isChargeKnown: true, detail: "Đang cắm nguồn"),
            MakeSnap("mouse:razer", "Razer DeathAdder", BatteryDeviceKind.Mouse, 79, isCharging: false, isChargeKnown: true),
        };

        vm.UpdateDevices(devices, hasLaptopBattery: true, new AppSettings());

        Assert.Equal(79, vm.RepresentativePercent);
        Assert.False(vm.IsRepresentativeCharging);
        Assert.True(vm.IsAnyDeviceCharging);
        Assert.Contains("Razer DeathAdder 79%", vm.ButtonTooltip);
        Assert.Contains("Laptop đang cắm nguồn", vm.ButtonTooltip);
        Assert.Contains("Laptop charging", vm.ButtonAutomationName);
    }

    [Fact]
    public void UnknownChargeStateDevice_DoesNotSetIsAnyDeviceChargingTrue()
    {
        var vm = new BatteryPopoverViewModel();
        var devices = new[]
        {
            MakeSnap("system:laptop", "Laptop", BatteryDeviceKind.Laptop, 80, isCharging: false, isChargeKnown: true),
            MakeSnap("mouse:stale", "Mouse", BatteryDeviceKind.Mouse, 40, isCharging: true, isChargeKnown: false),
        };

        vm.UpdateDevices(devices, hasLaptopBattery: true, new AppSettings());

        Assert.False(vm.IsRepresentativeCharging);
        Assert.False(vm.IsAnyDeviceCharging);
    }
}
