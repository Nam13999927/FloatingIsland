using FloatingIsland.Core.SystemFlyouts;
using Xunit;

namespace FloatingIsland.Tests.SystemFlyouts;

public sealed class ExternalBatteryProtocolTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 6, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TryParsePayload_SingleObject_AutoPrefixesExt_DefaultsChargeKnownAndClampsTtl()
    {
        const string json = """
        {
          "key": "phone-pixel",
          "name": "Pixel 9",
          "kind": "other",
          "percent": 74,
          "charging": true,
          "ttlSeconds": 5
        }
        """;

        bool ok = ExternalBatteryProtocol.TryParsePayload(json, Now, out var result);

        Assert.True(ok, result.Error);
        Assert.Equal(ExternalBatteryCommandKind.Upsert, result.Kind);
        Assert.Single(result.Readings);
        var r = result.Readings[0];
        Assert.Equal("ext:phone-pixel", r.Key);
        Assert.True(r.IsCharging);
        Assert.True(r.IsChargeKnown);
        Assert.Equal(15, r.TtlSeconds);
        Assert.Equal(Now, r.UpdatedAtUtc);
    }

    [Fact]
    public void TryParsePayload_WithoutCharging_SetsChargeKnownFalse_AndClampsFutureTimestamp()
    {
        var future = Now.AddMinutes(30);
        string json = $$"""
        {
          "key": "ext:ups",
          "name": "Desk UPS",
          "percent": 90,
          "updatedAt": "{{future:O}}"
        }
        """;

        bool ok = ExternalBatteryProtocol.TryParsePayload(json, Now, out var result);

        Assert.True(ok, result.Error);
        var r = result.Readings[0];
        Assert.False(r.IsChargeKnown);
        Assert.False(r.IsCharging);
        Assert.Equal(Now.AddSeconds(60), r.UpdatedAtUtc);
    }

    [Fact]
    public void TryParsePayload_BatchAndRemoveAndRejectsInvalidOrSystemSpoof()
    {
        const string batch = """
        {
          "schemaVersion": 1,
          "devices": [
            { "key": "d1", "name": "Dev 1", "percent": 50, "ttlSeconds": 999999 }
          ]
        }
        """;
        Assert.True(ExternalBatteryProtocol.TryParsePayload(batch, Now, out var batchRes));
        Assert.Equal(86400, batchRes.Readings[0].TtlSeconds);

        // Batch missing schemaVersion rejected
        Assert.False(ExternalBatteryProtocol.TryParsePayload("""{"devices":[{"key":"d1","name":"D1","percent":50}]}""", Now, out _));

        // Remove action normalized
        Assert.True(ExternalBatteryProtocol.TryParsePayload("""{"schemaVersion":1,"action":"remove","key":"phone"}""", Now, out var remRes));
        Assert.Equal(ExternalBatteryCommandKind.Remove, remRes.Kind);
        Assert.Equal("ext:phone", remRes.RemoveKey);

        // system: prefix rejected
        Assert.False(ExternalBatteryProtocol.TryParsePayload("""{"key":"system:laptop","name":"Fake","percent":1}""", Now, out _));

        // Explicit bad schemaVersion rejected
        Assert.False(ExternalBatteryProtocol.TryParsePayload("""{"schemaVersion":2,"key":"d1","name":"D1","percent":50}""", Now, out _));

        // Percent out of range when connected & awake rejected
        Assert.False(ExternalBatteryProtocol.TryParsePayload("""{"key":"d1","name":"D1","percent":120}""", Now, out _));
        Assert.False(ExternalBatteryProtocol.TryParsePayload("""{"key":"d1","name":"D1","percent":-1}""", Now, out _));
    }

    [Fact]
    public void EvaluateReading_TransitionsLiveToDimToEvicted_AndHideSkipsDim()
    {
        var dimReading = new ExternalBatteryReading(
            "ext:p", "Phone", BatteryDeviceKind.Other, "External", 50,
            false, true, false, false, true, "", 120, "dim", Now,
            Array.Empty<BatteryComponentReading>());

        Assert.True(ExternalBatteryProtocol.EvaluateReading(dimReading, Now.AddSeconds(120), out var live));
        Assert.True(live!.IsLive);
        Assert.False(live.IsDimmed);

        Assert.True(ExternalBatteryProtocol.EvaluateReading(dimReading, Now.AddSeconds(180), out var dimmed));
        Assert.False(dimmed!.IsLive);
        Assert.True(dimmed.IsDimmed);

        // Grace window is min(ttlSeconds, 600) = 120s -> evicted past 240s
        Assert.False(ExternalBatteryProtocol.EvaluateReading(dimReading, Now.AddSeconds(241), out _));

        var hideReading = dimReading with { ExpireAction = "hide" };
        Assert.False(ExternalBatteryProtocol.EvaluateReading(hideReading, Now.AddSeconds(121), out _));
    }
}
