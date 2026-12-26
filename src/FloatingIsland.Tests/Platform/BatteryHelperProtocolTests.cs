using FloatingIsland.Core.SystemFlyouts;
using FloatingIsland.Platform.SystemFlyouts;
using Xunit;

namespace FloatingIsland.Tests.Platform;

public sealed class BatteryHelperProtocolTests
{
    [Fact]
    public void TryParseSnapshotLine_ValidJsonWithBatteriesArray_ParsesAllFields()
    {
        const string line =
            """{"version":1,"updated":"2026-12-27T02:00:00Z","devices":[{"key":"airpods:1","name":"AirPods Pro","kind":"headset","via":"Bluetooth","percent":75,"live":true,"dim":false,"charging":true,"chargeKnown":true,"full":false,"asleep":false,"connected":true,"detail":"L 80%, R 75%","levelText":"","state":"current","reason":"none","last_reading_at":"2026-12-27T02:00:00Z","reading_age_seconds":5,"batteries":[{"name":"Left","percent":80,"charging":false,"full":false},{"name":"Right","percent":75,"charging":true,"full":false},{"name":"Case","percent":40,"charging":false,"full":false}]}]}""";

        bool ok = BatteryHelperProtocol.TryParseSnapshotLine(line, out var snapshot);

        Assert.True(ok);
        Assert.NotNull(snapshot);
        Assert.Equal(1, snapshot!.Version);
        Assert.Single(snapshot.Devices);

        var d = snapshot.Devices[0];
        Assert.Equal("airpods:1", d.Key);
        Assert.Equal("AirPods Pro", d.Name);
        Assert.Equal(BatteryDeviceKind.Headset, d.Kind);
        Assert.Equal(75, d.Percent);
        Assert.True(d.IsLive);
        Assert.False(d.IsDimmed);
        Assert.True(d.IsCharging);
        Assert.True(d.IsChargeKnown);
        Assert.Equal(5, d.ReadingAgeSeconds);
        Assert.Equal(3, d.Batteries.Count);
        Assert.Equal("Case", d.Batteries[2].Name);
        Assert.Equal(40, d.Batteries[2].Percent);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{not json")]
    [InlineData("""{"version":2,"devices":[]}""")]
    [InlineData("""{"version":1}""")]
    public void TryParseSnapshotLine_MalformedPartialOrWrongVersion_ReturnsFalseWithoutThrow(string? line)
    {
        bool ok = BatteryHelperProtocol.TryParseSnapshotLine(line, out var snapshot);
        Assert.False(ok);
        Assert.Null(snapshot);
    }
}
