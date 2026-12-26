using System.Text.Json;
using FloatingIsland.Core.SystemFlyouts;

namespace FloatingIsland.Platform.SystemFlyouts;

public sealed record BatteryHelperSnapshot(
    int Version,
    DateTimeOffset? UpdatedUtc,
    IReadOnlyList<RawBatteryDeviceReading> Devices);

public static class BatteryHelperProtocol
{
    public static bool TryParseSnapshotLine(string? line, out BatteryHelperSnapshot? snapshot)
    {
        snapshot = null;
        if (string.IsNullOrWhiteSpace(line))
            return false;

        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return false;

            if (!root.TryGetProperty("version", out var verProp) || !verProp.TryGetInt32(out int version) || version != 1)
                return false;

            if (!root.TryGetProperty("devices", out var devsProp) || devsProp.ValueKind != JsonValueKind.Array)
                return false;

            DateTimeOffset? updated = ParseOptionalDate(root, "updated");
            var devices = new List<RawBatteryDeviceReading>(devsProp.GetArrayLength());

            foreach (var el in devsProp.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.Object)
                    continue;

                string key = GetString(el, "key");
                if (string.IsNullOrWhiteSpace(key))
                    continue;

                var batteries = new List<BatteryComponentReading>();
                if (el.TryGetProperty("batteries", out var batArr) && batArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var b in batArr.EnumerateArray())
                    {
                        if (b.ValueKind != JsonValueKind.Object)
                            continue;
                        batteries.Add(new BatteryComponentReading(
                            Name: GetString(b, "name"),
                            Percent: GetInt(b, "percent", -1),
                            IsCharging: GetBool(b, "charging"),
                            IsFull: GetBool(b, "full")));
                    }
                }

                devices.Add(new RawBatteryDeviceReading(
                    Key: key,
                    Name: GetString(el, "name"),
                    Kind: ParseKind(GetString(el, "kind")),
                    Via: GetString(el, "via"),
                    Percent: GetInt(el, "percent", -1),
                    IsLive: GetBool(el, "live"),
                    IsDimmed: GetBool(el, "dim"),
                    IsCharging: GetBool(el, "charging"),
                    IsChargeKnown: GetBool(el, "chargeKnown"),
                    IsFull: GetBool(el, "full"),
                    IsAsleep: GetBool(el, "asleep"),
                    IsConnected: GetBool(el, "connected", defaultValue: true),
                    Detail: GetString(el, "detail"),
                    LevelText: GetString(el, "levelText"),
                    State: GetString(el, "state"),
                    Reason: GetString(el, "reason"),
                    LastReadingAtUtc: ParseOptionalDate(el, "last_reading_at"),
                    ReadingAgeSeconds: GetNullableLong(el, "reading_age_seconds"),
                    Batteries: batteries));
            }

            snapshot = new BatteryHelperSnapshot(version, updated, devices);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static BatteryDeviceKind ParseKind(string kind) => kind.Trim().ToLowerInvariant() switch
    {
        "laptop" => BatteryDeviceKind.Laptop,
        "headset" => BatteryDeviceKind.Headset,
        "mouse" => BatteryDeviceKind.Mouse,
        "keyboard" => BatteryDeviceKind.Keyboard,
        "gamepad" => BatteryDeviceKind.Gamepad,
        _ => BatteryDeviceKind.Other
    };

    private static string GetString(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? string.Empty) : string.Empty;

    private static int GetInt(JsonElement el, string prop, int defaultValue) =>
        el.TryGetProperty(prop, out var v) && v.TryGetInt32(out int val) ? val : defaultValue;

    private static long? GetNullableLong(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long val) ? val : null;

    private static bool GetBool(JsonElement el, string prop, bool defaultValue = false) =>
        el.TryGetProperty(prop, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False)
            ? v.GetBoolean()
            : defaultValue;

    private static DateTimeOffset? ParseOptionalDate(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var v) || v.ValueKind != JsonValueKind.String)
            return null;
        return DateTimeOffset.TryParse(v.GetString(), out var dt) ? dt : null;
    }
}
