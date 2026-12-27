using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FloatingIsland.Core.SystemFlyouts;

public enum ExternalBatteryCommandKind
{
    Upsert,
    Remove
}

public sealed record ExternalBatteryReading(
    string Key,
    string Name,
    BatteryDeviceKind Kind,
    string Via,
    int Percent,
    bool IsCharging,
    bool IsChargeKnown,
    bool IsFull,
    bool IsAsleep,
    bool IsConnected,
    string Detail,
    int TtlSeconds,
    string ExpireAction,
    DateTimeOffset UpdatedAtUtc,
    IReadOnlyList<BatteryComponentReading> Batteries);

public sealed record ExternalBatteryParseResult(
    ExternalBatteryCommandKind Kind,
    IReadOnlyList<ExternalBatteryReading> Readings,
    string? RemoveKey,
    string? Error);

public static class ExternalBatteryProtocol
{
    public const int MaxFileBytes = 64 * 1024;
    public const int MaxPipeLineBytes = 32 * 1024;
    public const int DefaultTtlSeconds = 300;
    public const int MinTtlSeconds = 15;
    public const int MaxTtlSeconds = 86400;
    public const int MaxDimGraceSeconds = 600;

    private static readonly Regex SafeKeyRegex = new("^[a-zA-Z0-9._:\\-]{1,80}$", RegexOptions.Compiled);

    public static bool TryParsePayload(string json, DateTimeOffset fallbackUpdatedAtUtc, out ExternalBatteryParseResult result)
    {
        result = new ExternalBatteryParseResult(ExternalBatteryCommandKind.Upsert, Array.Empty<ExternalBatteryReading>(), null, "JSON trống.");
        if (string.IsNullOrWhiteSpace(json))
            return false;

        if (Encoding.UTF8.GetByteCount(json) > MaxFileBytes)
        {
            result = result with { Error = $"Payload vượt quá giới hạn {MaxFileBytes / 1024} KB." };
            return false;
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16, CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException ex)
        {
            result = result with { Error = $"JSON không hợp lệ: {ex.Message}" };
            return false;
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                result = result with { Error = "Root JSON phải là object." };
                return false;
            }

            bool hasSchemaVersion = root.TryGetProperty("schemaVersion", out var verEl);
            if (hasSchemaVersion && (!verEl.TryGetInt32(out int ver) || ver != 1))
            {
                result = result with { Error = "schemaVersion phải bằng 1." };
                return false;
            }

            string? action = GetString(root, "action")?.Trim().ToLowerInvariant();
            if (action == "remove")
            {
                if (!hasSchemaVersion)
                {
                    result = result with { Error = "action 'remove' bắt buộc có schemaVersion: 1." };
                    return false;
                }

                if (!TryNormalizeKey(GetString(root, "key"), out var removeKey, out var keyErr))
                {
                    result = result with { Error = keyErr };
                    return false;
                }

                result = new ExternalBatteryParseResult(ExternalBatteryCommandKind.Remove, Array.Empty<ExternalBatteryReading>(), removeKey, null);
                return true;
            }

            if (root.TryGetProperty("devices", out var devsEl))
            {
                if (!hasSchemaVersion)
                {
                    result = result with { Error = "Batch envelope 'devices' bắt buộc có schemaVersion: 1." };
                    return false;
                }

                if (devsEl.ValueKind != JsonValueKind.Array)
                {
                    result = result with { Error = "devices phải là mảng." };
                    return false;
                }

                var list = new List<ExternalBatteryReading>();
                foreach (var el in devsEl.EnumerateArray())
                {
                    if (!TryParseSingleDevice(el, fallbackUpdatedAtUtc, out var reading, out var err))
                    {
                        result = result with { Error = err };
                        return false;
                    }
                    list.Add(reading!);
                }

                result = new ExternalBatteryParseResult(ExternalBatteryCommandKind.Upsert, list, null, null);
                return true;
            }

            if (!TryParseSingleDevice(root, fallbackUpdatedAtUtc, out var single, out var singleErr))
            {
                result = result with { Error = singleErr };
                return false;
            }

            result = new ExternalBatteryParseResult(ExternalBatteryCommandKind.Upsert, new[] { single! }, null, null);
            return true;
        }
    }

    public static bool EvaluateReading(ExternalBatteryReading reading, DateTimeOffset nowUtc, out RawBatteryDeviceReading? output)
    {
        output = null;
        if (!reading.IsConnected)
            return false;

        double ageSec = Math.Max(0.0, (nowUtc - reading.UpdatedAtUtc).TotalSeconds);
        bool isLive = ageSec <= reading.TtlSeconds;
        bool isDimmed = false;

        if (!isLive)
        {
            if (string.Equals(reading.ExpireAction, "hide", StringComparison.OrdinalIgnoreCase))
                return false;

            double graceSec = Math.Min(reading.TtlSeconds, MaxDimGraceSeconds);
            if (ageSec > reading.TtlSeconds + graceSec)
                return false;

            isDimmed = true;
        }

        output = new RawBatteryDeviceReading(
            Key: reading.Key,
            Name: reading.Name,
            Kind: reading.Kind,
            Via: reading.Via,
            Percent: reading.Percent,
            IsLive: isLive,
            IsDimmed: isDimmed,
            IsCharging: reading.IsCharging,
            IsChargeKnown: reading.IsChargeKnown,
            IsFull: reading.IsFull,
            IsAsleep: reading.IsAsleep,
            IsConnected: reading.IsConnected,
            Detail: reading.Detail,
            LevelText: string.Empty,
            State: isLive ? "current" : "last_known",
            Reason: isLive ? (reading.IsAsleep ? "sleep_reported" : "none") : "reading_aged",
            LastReadingAtUtc: reading.UpdatedAtUtc,
            ReadingAgeSeconds: (long)Math.Floor(ageSec),
            Batteries: reading.Batteries);
        return true;
    }

    public static bool TryNormalizeKey(string? rawKey, out string normalized, out string? error)
    {
        normalized = string.Empty;
        error = null;

        var key = rawKey?.Trim() ?? string.Empty;
        if (key.Length == 0 || !SafeKeyRegex.IsMatch(key))
        {
            error = "key phải khớp ^[a-zA-Z0-9._:-]{1,80}$.";
            return false;
        }

        if (key.StartsWith("system:", StringComparison.OrdinalIgnoreCase))
        {
            error = "Không được phép dùng tiền tố 'system:'.";
            return false;
        }

        normalized = key.StartsWith("ext:", StringComparison.OrdinalIgnoreCase)
            ? "ext:" + key[4..]
            : "ext:" + key;

        if (normalized.Length > 84)
        {
            error = "key quá dài sau khi gắn tiền tố 'ext:'.";
            return false;
        }

        return true;
    }

    private static bool TryParseSingleDevice(JsonElement el, DateTimeOffset fallbackUpdatedAtUtc, out ExternalBatteryReading? reading, out string? error)
    {
        reading = null;
        error = null;

        if (el.ValueKind != JsonValueKind.Object)
        {
            error = "Mỗi thiết bị phải là JSON object.";
            return false;
        }

        if (!TryNormalizeKey(GetString(el, "key"), out var key, out error))
            return false;

        string name = GetString(el, "name")?.Trim() ?? string.Empty;
        if (name.Length == 0 || name.Length > 80)
        {
            error = "name bắt buộc (1..80 ký tự).";
            return false;
        }

        var kind = BatteryDeviceKind.Other;
        string? kindStr = GetString(el, "kind");
        if (!string.IsNullOrWhiteSpace(kindStr) && !CustomBatteryDriverValidator.TryParseKind(kindStr, out kind))
        {
            error = "kind không hợp lệ.";
            return false;
        }

        string via = GetString(el, "via")?.Trim() ?? "External";
        if (via.Length == 0) via = "External";
        if (via.Length > 40) via = via[..40];

        bool connected = GetBool(el, "connected", defaultValue: true);
        bool asleep = GetBool(el, "asleep", defaultValue: false);
        bool full = GetBool(el, "full", defaultValue: false);

        if (!el.TryGetProperty("percent", out var pctEl) || !pctEl.TryGetInt32(out int pct))
        {
            error = "percent bắt buộc là số nguyên.";
            return false;
        }

        if (pct == -1)
        {
            if (connected && !asleep)
            {
                error = "percent = -1 chỉ hợp lệ khi connected=false hoặc asleep=true.";
                return false;
            }
        }
        else if (pct < 0 || pct > 100)
        {
            error = "percent phải từ 0 đến 100.";
            return false;
        }

        bool hasChargingProp = el.TryGetProperty("charging", out var chgEl) &&
                               (chgEl.ValueKind == JsonValueKind.True || chgEl.ValueKind == JsonValueKind.False);
        bool isCharging = hasChargingProp && chgEl.GetBoolean();
        bool isChargeKnown = el.TryGetProperty("chargeKnown", out var ckEl) &&
                             (ckEl.ValueKind == JsonValueKind.True || ckEl.ValueKind == JsonValueKind.False)
            ? ckEl.GetBoolean()
            : hasChargingProp;

        string detail = GetString(el, "detail")?.Trim() ?? string.Empty;
        if (detail.Length > 120) detail = detail[..120];

        int ttlSeconds = DefaultTtlSeconds;
        if (el.TryGetProperty("ttlSeconds", out var ttlEl) && ttlEl.TryGetInt32(out int rawTtl))
            ttlSeconds = Math.Clamp(rawTtl, MinTtlSeconds, MaxTtlSeconds);

        string expireAction = GetString(el, "expireAction")?.Trim().ToLowerInvariant() ?? "dim";
        if (expireAction != "hide")
            expireAction = "dim";

        DateTimeOffset updatedAt = fallbackUpdatedAtUtc.ToUniversalTime();
        if (el.TryGetProperty("updatedAt", out var updEl) && updEl.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(updEl.GetString(), out var parsedDt))
        {
            updatedAt = parsedDt.ToUniversalTime();
        }

        var maxAllowed = fallbackUpdatedAtUtc.ToUniversalTime().AddSeconds(60);
        if (updatedAt > maxAllowed)
            updatedAt = maxAllowed;

        var batteries = new List<BatteryComponentReading>();
        if (el.TryGetProperty("batteries", out var batEl) && batEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var b in batEl.EnumerateArray())
            {
                if (b.ValueKind != JsonValueKind.Object)
                    continue;
                int bp = b.TryGetProperty("percent", out var bpEl) && bpEl.TryGetInt32(out int bpi) ? bpi : -1;
                if (bp < -1 || bp > 100)
                    continue;
                batteries.Add(new BatteryComponentReading(
                    Name: GetString(b, "name")?.Trim() ?? string.Empty,
                    Percent: bp,
                    IsCharging: GetBool(b, "charging", false),
                    IsFull: GetBool(b, "full", false)));
            }
        }

        reading = new ExternalBatteryReading(
            key, name, kind, via, pct,
            isCharging, isChargeKnown, full, asleep, connected,
            detail, ttlSeconds, expireAction, updatedAt, batteries);
        return true;
    }

    private static string? GetString(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool GetBool(JsonElement el, string prop, bool defaultValue) =>
        el.TryGetProperty(prop, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False)
            ? v.GetBoolean()
            : defaultValue;
}
