using System.Text;
using FloatingIsland.Core.SystemFlyouts;
using Xunit;

namespace FloatingIsland.Tests.SystemFlyouts;

public sealed class CustomBatteryDriverValidatorTests
{
    [Fact]
    public void TryValidateJson_ValidFamilyRecipe_ParsesHexAndDecimalIds()
    {
        const string json = """
        {
          "schemaVersion": 1,
          "id": "my-brand-mouse-x1",
          "name": "MyBrand Mouse X1",
          "kind": "mouse",
          "via": "2.4 GHz receiver",
          "enabled": true,
          "overrideBuiltin": false,
          "match": {
            "vid": "0x3554",
            "pids": ["F51A", 62747],
            "iface": 1,
            "usagePage": "0xFF02",
            "usage": "0x0002",
            "minInLen": 17,
            "minOutLen": 17
          },
          "mode": "family",
          "family": "compx"
        }
        """;

        bool ok = CustomBatteryDriverValidator.TryValidateJson(json, out var def, out var error);

        Assert.True(ok, error);
        Assert.NotNull(def);
        Assert.Equal("my-brand-mouse-x1", def!.Id);
        Assert.Equal((ushort)0x3554, def.Match.Vid);
        Assert.Equal(new ushort[] { 0xF51A, 62747 }, def.Match.Pids);
        Assert.Equal((ushort)0xFF02, def.Match.UsagePage);
        Assert.Equal("family", def.Mode);
        Assert.Equal("compx", def.Family);
        Assert.Equal(19, CustomBatteryDriverValidator.SupportedFamilies.Count);
    }

    [Fact]
    public void TryValidateJson_ValidHidQueryRecipe_WithSum855AndWildcardPrefix_Passes()
    {
        const string json = """
        {
          "schemaVersion": 1,
          "id": "custom-mouse-demo",
          "name": "Demo Mouse",
          "kind": "mouse",
          "match": { "vid": "0x1234", "pids": ["0x5678"] },
          "mode": "hid_query",
          "query": {
            "transport": "output_input",
            "requestHex": "00 55 04 00 00",
            "checksum": { "type": "sum8_55", "startByte": 1, "endByte": 3, "targetByte": 4 },
            "timeoutMs": 250,
            "maxReads": 4,
            "response": {
              "matchPrefixHex": "AA ?? 04",
              "percentByte": 3,
              "percentMask": 127,
              "sleepValues": [0],
              "chargingByte": 3,
              "chargingMask": 128,
              "chargingEquals": 128
            }
          }
        }
        """;

        bool ok = CustomBatteryDriverValidator.TryValidateJson(json, out var def, out var error);

        Assert.True(ok, error);
        Assert.NotNull(def?.Query);
        Assert.Equal("sum8_55", def!.Query!.Checksum!.Type);
        Assert.Equal("AA ?? 04", def.Query.Response.MatchPrefixHex);
    }

    [Fact]
    public void TryValidateJson_RejectsInvalidConfigs()
    {
        // Wrong schemaVersion
        Assert.False(CustomBatteryDriverValidator.TryValidateJson(
            """{"schemaVersion":2,"id":"a","name":"A","kind":"mouse","match":{"vid":"1234","pids":["5678"]},"mode":"family","family":"compx"}""",
            out _, out _));

        // Bad id regex
        Assert.False(CustomBatteryDriverValidator.TryValidateJson(
            """{"schemaVersion":1,"id":"../bad id","name":"A","kind":"mouse","match":{"vid":"1234","pids":["5678"]},"mode":"family","family":"compx"}""",
            out _, out _));

        // Unknown family
        Assert.False(CustomBatteryDriverValidator.TryValidateJson(
            """{"schemaVersion":1,"id":"a","name":"A","kind":"mouse","match":{"vid":"1234","pids":["5678"]},"mode":"family","family":"unknown_chip"}""",
            out _, out _));

        // Oversized (> 64 KB)
        string huge = new string('x', CustomBatteryDriverValidator.MaxFileBytes + 10);
        Assert.False(CustomBatteryDriverValidator.TryValidateJson(huge, out _, out _));

        // Nesting depth > 16
        string deep = new string('[', 20) + "0" + new string(']', 20);
        Assert.False(CustomBatteryDriverValidator.TryValidateJson(deep, out _, out _));

        // Out-of-bounds checksum targetByte
        Assert.False(CustomBatteryDriverValidator.TryValidateJson(
            """
            {"schemaVersion":1,"id":"a","name":"A","kind":"mouse","match":{"vid":"1234","pids":["5678"]},"mode":"hid_query",
             "query":{"transport":"output_input","requestHex":"00 01 02","checksum":{"type":"sum8","startByte":0,"endByte":1,"targetByte":9},"response":{"percentByte":2}}}
            """,
            out _, out _));

        // Mutually exclusive percentScale and valueMap
        Assert.False(CustomBatteryDriverValidator.TryValidateJson(
            """
            {"schemaVersion":1,"id":"a","name":"A","kind":"mouse","match":{"vid":"1234","pids":["5678"]},"mode":"hid_query",
             "query":{"transport":"output_input","requestHex":"00 01","response":{"percentByte":1,"percentScale":{"minRaw":0,"maxRaw":10},"valueMap":{"1":50}}}}
            """,
            out _, out _));

        // requestHex > 128 bytes
        string longHex = string.Join(' ', Enumerable.Repeat("00", 129));
        Assert.False(CustomBatteryDriverValidator.TryValidateJson(
            "{\"schemaVersion\":1,\"id\":\"a\",\"name\":\"A\",\"kind\":\"mouse\",\"match\":{\"vid\":\"1234\",\"pids\":[\"5678\"]},\"mode\":\"hid_query\",\"query\":{\"transport\":\"output_input\",\"requestHex\":\"" + longHex + "\",\"response\":{\"percentByte\":1}}}",
            out _, out _));

        // output_input missing requestHex
        Assert.False(CustomBatteryDriverValidator.TryValidateJson(
            """
            {"schemaVersion":1,"id":"a","name":"A","kind":"mouse","match":{"vid":"1234","pids":["5678"]},"mode":"hid_query",
             "query":{"transport":"output_input","response":{"percentByte":1}}}
            """,
            out _, out _));
    }

    [Fact]
    public void CreateSampleRecipeJson_ValidatesCleanlyAndIsDisabledByDefault()
    {
        string sample = CustomBatteryDriverValidator.CreateSampleRecipeJson();
        bool ok = CustomBatteryDriverValidator.TryValidateJson(sample, out var def, out var error);

        Assert.True(ok, error);
        Assert.NotNull(def);
        Assert.False(def!.Enabled);
        Assert.Equal("family", def.Mode);
        Assert.Equal("compx", def.Family);
    }

    [Fact]
    public void TryValidateJson_AllowsHexZeroUsage_AndRejectsJsonComments()
    {
        const string zeroUsage = """
        {
          "schemaVersion": 1,
          "id": "drivercore-zero",
          "name": "Chuột không dây tiếng Việt có dấu dài hơn sáu mươi ký tự nhé",
          "kind": "mouse",
          "match": { "vid": "0x1234", "pids": ["0x5678"], "usagePage": "0xFFFF", "usage": "0x0000" },
          "mode": "family",
          "family": "drivercore"
        }
        """;
        Assert.True(CustomBatteryDriverValidator.TryValidateJson(zeroUsage, out var def, out var err), err);
        Assert.Equal((ushort)0x0000, def!.Match.Usage);

        // Comments must be rejected to match C++ JsonParser
        const string withComment = """
        {
          // comment line
          "schemaVersion": 1,
          "id": "a", "name": "A", "kind": "mouse",
          "match": { "vid": "0x1234", "pids": ["0x5678"] },
          "mode": "family", "family": "compx"
        }
        """;
        Assert.False(CustomBatteryDriverValidator.TryValidateJson(withComment, out _, out _));

        // vid 0x0000 must still be rejected
        const string zeroVid = """
        {"schemaVersion":1,"id":"a","name":"A","kind":"mouse","match":{"vid":"0x0000","pids":["0x5678"]},"mode":"family","family":"compx"}
        """;
        Assert.False(CustomBatteryDriverValidator.TryValidateJson(zeroVid, out _, out _));
    }
}
