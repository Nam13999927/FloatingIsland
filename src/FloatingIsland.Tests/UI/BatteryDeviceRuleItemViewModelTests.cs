using FloatingIsland.App.ViewModels;
using FloatingIsland.Core.SystemFlyouts;
using Xunit;

namespace FloatingIsland.Tests.UI;

public sealed class BatteryDeviceRuleItemViewModelTests
{
    [Fact]
    public void CriticalOptions_OnlyIncludeValuesStrictlyBelowEffectiveWarning_AndCustomLowAppearsInList()
    {
        var item10 = new BatteryDeviceRuleItemViewModel(
            "m1", "Mouse", BatteryDeviceKind.Mouse, "2.4 GHz", true, 50,
            alertsEnabled: true, lowThreshold: 12, criticalThreshold: 20, defaultLow: 20,
            onChanged: () => { }, onRemove: _ => { });

        // Non-multiple-of-5 custom Low (12%) must be present and selected
        Assert.Contains("12%", item10.LowOptions);
        Assert.Equal("12%", item10.SelectedLowOption);

        // CriticalOptions must exclude values >= 12%
        Assert.DoesNotContain("12%", item10.CriticalOptions);
        Assert.DoesNotContain("15%", item10.CriticalOptions);
        Assert.DoesNotContain("20%", item10.CriticalOptions);
        Assert.Contains("10%", item10.CriticalOptions);
        Assert.Contains("5%", item10.CriticalOptions);
        Assert.NotEqual("20%", item10.SelectedCriticalOption);
    }

    [Fact]
    public void UpdateStatus_UpdatesPercentTextWithoutRecreatingItem()
    {
        var item = new BatteryDeviceRuleItemViewModel(
            "m1", "Mouse", BatteryDeviceKind.Mouse, "2.4 GHz", true, 84,
            alertsEnabled: true, lowThreshold: null, criticalThreshold: null, defaultLow: 20,
            onChanged: () => { }, onRemove: _ => { });

        item.UpdateRuntimeState(isOnline: true, currentPercent: 82);
        Assert.Equal("82%", item.StatusText);
        Assert.True(item.IsOnline);
        Assert.False(item.CanRemove);
    }

    [Fact]
    public void LoweringWarningBelowCustomCritical_ClampsCriticalAndKeepsOptionInList()
    {
        var item = new BatteryDeviceRuleItemViewModel(
            "m1", "Mouse", BatteryDeviceKind.Mouse, "2.4 GHz", true, 50,
            alertsEnabled: true, lowThreshold: 20, criticalThreshold: 15, defaultLow: 20,
            onChanged: () => { }, onRemove: _ => { });

        item.SelectedLowOption = "10%";

        Assert.Equal(10, item.LowThresholdPercent);
        Assert.Equal(9, item.CriticalThresholdPercent);
        Assert.Equal("9%", item.SelectedCriticalOption);
        Assert.Contains("9%", item.CriticalOptions);
    }

    [Fact]
    public void IconResourceKey_ResolvesByDeviceKind_AndStatusTextShowsCharging()
    {
        var laptop = new BatteryDeviceRuleItemViewModel(
            "system:laptop", "Laptop", BatteryDeviceKind.Laptop, "System", true, 80,
            alertsEnabled: true, lowThreshold: null, criticalThreshold: null, defaultLow: 20,
            onChanged: () => { }, onRemove: _ => { }, isCharging: true);

        Assert.Equal("IconLaptop", laptop.IconResourceKey);
        Assert.Equal("80% · Đang sạc", laptop.StatusText);

        laptop.UpdateRuntimeState(isOnline: true, currentPercent: 78, isCharging: false);
        Assert.Equal("78%", laptop.StatusText);

        laptop.UpdateRuntimeState(isOnline: false, currentPercent: null, isCharging: true);
        Assert.Equal("Ngoại tuyến", laptop.StatusText);
    }
}
