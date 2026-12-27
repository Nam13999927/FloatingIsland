using FloatingIsland.Core.SystemFlyouts;
using FloatingIsland.Platform.SystemFlyouts;
using Xunit;

namespace FloatingIsland.Tests.Platform;

public sealed class SystemLaptopBatteryReaderTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 27, 4, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Parse_PluggedInAtChargeCap_ReportsChargingTrueWithPluggedInDetail()
    {
        var reading = SystemLaptopBatteryReader.Parse(acLineStatus: 1, batteryFlag: 1, batteryLifePercent: 80, FixedNow);

        Assert.NotNull(reading);
        Assert.Equal(BatteryDeviceKind.Laptop, reading!.Kind);
        Assert.Equal(80, reading.Percent);
        Assert.True(reading.IsCharging);
        Assert.True(reading.IsChargeKnown);
        Assert.False(reading.IsFull);
        Assert.Equal("Đang cắm nguồn", reading.Detail);
    }

    [Fact]
    public void Parse_ActivelyCharging_ReportsChargingTrueWithoutPluggedInDetail()
    {
        var reading = SystemLaptopBatteryReader.Parse(acLineStatus: 1, batteryFlag: 9, batteryLifePercent: 55, FixedNow);

        Assert.NotNull(reading);
        Assert.Equal(55, reading!.Percent);
        Assert.True(reading.IsCharging);
        Assert.True(reading.IsChargeKnown);
        Assert.False(reading.IsFull);
        Assert.Equal(string.Empty, reading.Detail);
    }

    [Fact]
    public void Parse_PluggedInAt100WithoutChargingFlag_ReportsFull()
    {
        var reading = SystemLaptopBatteryReader.Parse(acLineStatus: 1, batteryFlag: 1, batteryLifePercent: 100, FixedNow);

        Assert.NotNull(reading);
        Assert.Equal(100, reading!.Percent);
        Assert.True(reading.IsCharging);
        Assert.True(reading.IsFull);
        Assert.Equal(string.Empty, reading.Detail);
    }

    [Fact]
    public void Parse_OnBattery_ReportsChargingFalse()
    {
        var reading = SystemLaptopBatteryReader.Parse(acLineStatus: 0, batteryFlag: 1, batteryLifePercent: 60, FixedNow);

        Assert.NotNull(reading);
        Assert.Equal(60, reading!.Percent);
        Assert.False(reading.IsCharging);
        Assert.True(reading.IsChargeKnown);
        Assert.False(reading.IsFull);
        Assert.Equal(string.Empty, reading.Detail);
    }
}
