using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FloatingIsland.Core.SystemFlyouts;

public sealed record CustomBatteryScaleRange(int MinRaw, int MaxRaw);

public sealed record CustomBatteryChecksum(string Type, int StartByte, int EndByte, int TargetByte);

public sealed record CustomBatteryResponseRule(
    byte? FeatureReportId,
    bool? StripReportId,
    string? MatchPrefixHex,
    int PercentByte,
    int PercentMask,
    int PercentShift,
    CustomBatteryScaleRange? PercentScale,
    IReadOnlyDictionary<int, int>? ValueMap,
    IReadOnlyList<int> SleepValues,
    int? ChargingByte,
    int ChargingMask,
    int ChargingEquals,
    int? FullByte,
    int FullMask,
    int FullEquals);

public sealed record CustomBatteryHidQuery(
    string Transport,
    string? RequestHex,
    CustomBatteryChecksum? Checksum,
    int TimeoutMs,
    int MaxReads,
    CustomBatteryResponseRule Response);

public sealed record CustomBatteryMatchRule(
    ushort Vid,
    IReadOnlyList<ushort> Pids,
    int Iface,
    ushort? UsagePage,
    ushort? Usage,
    int MinInLen,
    int MinOutLen,
    int MinFeatLen);

public sealed record CustomBatteryDriverDefinition(
    int SchemaVersion,
    string Id,
    string Name,
    BatteryDeviceKind Kind,
    string Via,
    bool Enabled,
    bool OverrideBuiltin,
    CustomBatteryMatchRule Match,
    string Mode,
    string? Family,
    CustomBatteryHidQuery? Query);

public static class CustomBatteryDriverValidator
{
    public const int MaxFileBytes = 64 * 1024;
    public const int MaxDriverFiles = 64;
    public const int MaxNestingDepth = 16;
    public const int MaxRequestBytes = 128;

    private static readonly Regex IdRegex = new("^[a-z0-9][a-z0-9._-]{0,63}$", RegexOptions.Compiled);

    public static readonly IReadOnlySet<string> SupportedFamilies = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "compx",
        "raigor",
        "nordic",
        "launcher",
        "darmoshark_nrf",
        "nuphy",
        "cbmouse",
        "holtek",
        "icarus",
        "sinowealth",
        "bitmouse",
        "semico",
        "telink",
        "mchose_g3",
        "evision",
        "drivercore",
        "race",
        "nearlink",
        "blk"
    };

    private static readonly HashSet<string> SupportedChecksums = new(StringComparer.OrdinalIgnoreCase)
    {
        "none",
        "sum8",
        "xor8",
        "neg_sum8",
        "sum8_55"
    };

    public static bool TryValidateJson(string json, out CustomBatteryDriverDefinition? definition, out string? error)
    {
        definition = null;
        error = null;

        if (string.IsNullOrWhiteSpace(json))
        {
            error = "Nội dung JSON trống.";
            return false;
        }

        if (Encoding.UTF8.GetByteCount(json) > MaxFileBytes)
        {
            error = $"File driver vượt quá giới hạn {MaxFileBytes / 1024} KB.";
            return false;
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = MaxNestingDepth, CommentHandling = JsonCommentHandling.Disallow });
        }
        catch (JsonException ex)
        {
            error = $"JSON không hợp lệ hoặc lồng quá sâu (> {MaxNestingDepth}): {ex.Message}";
            return false;
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                error = "Root JSON phải là object.";
                return false;
            }

            if (!root.TryGetProperty("schemaVersion", out var verProp) || !verProp.TryGetInt32(out int schemaVersion) || schemaVersion != 1)
            {
                error = "schemaVersion bắt buộc phải bằng 1.";
                return false;
            }

            string id = GetString(root, "id")?.Trim() ?? string.Empty;
            if (!IdRegex.IsMatch(id))
            {
                error = "id phải khớp ^[a-z0-9][a-z0-9._-]{0,63}$.";
                return false;
            }

            string name = GetString(root, "name")?.Trim() ?? string.Empty;
            if (name.Length == 0 || name.Length > 80)
            {
                error = "name bắt buộc (1..80 ký tự).";
                return false;
            }

            string? kindStr = GetString(root, "kind");
            if (!TryParseKind(kindStr, out var kind))
            {
                error = "kind không hợp lệ (laptop|headset|mouse|keyboard|gamepad|other).";
                return false;
            }

            string via = GetString(root, "via")?.Trim() ?? "Custom HID";
            if (via.Length == 0) via = "Custom HID";
            if (via.Length > 40) via = via[..40];

            bool enabled = GetBool(root, "enabled", defaultValue: true);
            bool overrideBuiltin = GetBool(root, "overrideBuiltin", defaultValue: false);

            if (!root.TryGetProperty("match", out var matchEl) || matchEl.ValueKind != JsonValueKind.Object)
            {
                error = "Thiếu object match.";
                return false;
            }

            if (!TryParseMatch(matchEl, out var match, out error))
                return false;

            string mode = GetString(root, "mode")?.Trim().ToLowerInvariant() ?? string.Empty;
            if (mode == "family")
            {
                string family = GetString(root, "family")?.Trim().ToLowerInvariant() ?? string.Empty;
                if (!SupportedFamilies.Contains(family))
                {
                    error = $"family '{family}' không được hỗ trợ.";
                    return false;
                }

                definition = new CustomBatteryDriverDefinition(
                    schemaVersion, id, name, kind, via, enabled, overrideBuiltin, match!, mode, family, null);
                return true;
            }

            if (mode == "hid_query")
            {
                if (!root.TryGetProperty("query", out var queryEl) || queryEl.ValueKind != JsonValueKind.Object)
                {
                    error = "mode 'hid_query' bắt buộc phải có object query.";
                    return false;
                }

                if (!TryParseQuery(queryEl, out var query, out error))
                    return false;

                definition = new CustomBatteryDriverDefinition(
                    schemaVersion, id, name, kind, via, enabled, overrideBuiltin, match!, mode, null, query);
                return true;
            }

            error = "mode phải là 'family' hoặc 'hid_query'.";
            return false;
        }
    }

    public static bool TryParseHexId(string? text, out ushort value, bool allowZero = false)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var s = text.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            s = s[2..];

        return ushort.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value) && (allowZero || value > 0);
    }

    public static bool TryParseHexBytes(string? hex, out byte[] bytes, out bool[] wildcards, bool allowWildcard)
    {
        bytes = Array.Empty<byte>();
        wildcards = Array.Empty<bool>();
        if (string.IsNullOrWhiteSpace(hex))
            return false;

        var tokens = hex.Split(new[] { ' ', '\t', '\r', '\n', ':', ',', '-' }, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
            return false;

        var bList = new List<byte>(tokens.Length);
        var wList = new List<bool>(tokens.Length);
        foreach (var rawTok in tokens)
        {
            var tok = rawTok.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? rawTok[2..] : rawTok;
            if (tok == "??")
            {
                if (!allowWildcard)
                    return false;
                bList.Add(0);
                wList.Add(true);
                continue;
            }

            if (tok.Length is < 1 or > 2 || !byte.TryParse(tok, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte val))
                return false;

            bList.Add(val);
            wList.Add(false);
        }

        bytes = bList.ToArray();
        wildcards = wList.ToArray();
        return true;
    }

    public static string CreateSampleRecipeJson() =>
        """
        {
          "schemaVersion": 1,
          "id": "sample-compx-mouse",
          "name": "Sample Wireless Mouse (Compx)",
          "kind": "mouse",
          "via": "2.4 GHz receiver",
          "enabled": false,
          "overrideBuiltin": false,
          "match": {
            "vid": "0x3554",
            "pids": ["0xF51A"],
            "usagePage": "0xFF02",
            "usage": "0x0002",
            "minInLen": 17,
            "minOutLen": 17
          },
          "mode": "family",
          "family": "compx"
        }
        """;

    public static bool TryParseKind(string? text, out BatteryDeviceKind kind)
    {
        kind = BatteryDeviceKind.Other;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        switch (text.Trim().ToLowerInvariant())
        {
            case "laptop": kind = BatteryDeviceKind.Laptop; return true;
            case "headset": kind = BatteryDeviceKind.Headset; return true;
            case "mouse": kind = BatteryDeviceKind.Mouse; return true;
            case "keyboard": kind = BatteryDeviceKind.Keyboard; return true;
            case "gamepad": kind = BatteryDeviceKind.Gamepad; return true;
            case "other": kind = BatteryDeviceKind.Other; return true;
            default: return false;
        }
    }

    private static bool TryParseMatch(JsonElement el, out CustomBatteryMatchRule? match, out string? error)
    {
        match = null;
        error = null;

        if (!el.TryGetProperty("vid", out var vidEl) || !TryParseU16Element(vidEl, out ushort vid, allowZero: false) || vid == 0)
        {
            error = "match.vid không hợp lệ (1..65535 hoặc chuỗi hex).";
            return false;
        }

        if (!el.TryGetProperty("pids", out var pidsEl) || pidsEl.ValueKind != JsonValueKind.Array)
        {
            error = "match.pids phải là mảng không rỗng.";
            return false;
        }

        var pids = new List<ushort>();
        foreach (var p in pidsEl.EnumerateArray())
        {
            if (!TryParseU16Element(p, out ushort pid, allowZero: false) || pid == 0)
            {
                error = "match.pids chứa giá trị không hợp lệ.";
                return false;
            }
            if (!pids.Contains(pid))
                pids.Add(pid);
        }

        if (pids.Count == 0 || pids.Count > 32)
        {
            error = "match.pids cần từ 1 đến 32 phần tử.";
            return false;
        }

        int iface = -1;
        if (el.TryGetProperty("iface", out var ifaceEl))
        {
            if (!ifaceEl.TryGetInt32(out iface) || iface < -1 || iface > 15)
            {
                error = "match.iface phải từ -1 đến 15.";
                return false;
            }
        }

        ushort? usagePage = null;
        if (el.TryGetProperty("usagePage", out var upEl) && upEl.ValueKind != JsonValueKind.Null)
        {
            if (!TryParseU16Element(upEl, out ushort up, allowZero: true))
            {
                error = "match.usagePage không hợp lệ.";
                return false;
            }
            usagePage = up;
        }

        ushort? usage = null;
        if (el.TryGetProperty("usage", out var uEl) && uEl.ValueKind != JsonValueKind.Null)
        {
            if (!TryParseU16Element(uEl, out ushort u, allowZero: true))
            {
                error = "match.usage không hợp lệ.";
                return false;
            }
            usage = u;
        }

        int minIn = GetOptionalNonNegInt(el, "minInLen");
        int minOut = GetOptionalNonNegInt(el, "minOutLen");
        int minFeat = GetOptionalNonNegInt(el, "minFeatLen");
        if (minIn < 0 || minOut < 0 || minFeat < 0)
        {
            error = "minInLen/minOutLen/minFeatLen phải >= 0.";
            return false;
        }

        match = new CustomBatteryMatchRule(vid, pids, iface, usagePage, usage, minIn, minOut, minFeat);
        return true;
    }

    private static bool TryParseQuery(JsonElement el, out CustomBatteryHidQuery? query, out string? error)
    {
        query = null;
        error = null;

        string transport = GetString(el, "transport")?.Trim().ToLowerInvariant() ?? string.Empty;
        if (transport is not ("feature" or "output_input"))
        {
            error = "query.transport phải là 'feature' hoặc 'output_input'.";
            return false;
        }

        string? requestHex = GetString(el, "requestHex")?.Trim();
        byte[] reqBytes = Array.Empty<byte>();
        if (!string.IsNullOrEmpty(requestHex))
        {
            if (!TryParseHexBytes(requestHex, out reqBytes, out _, allowWildcard: false) || reqBytes.Length > MaxRequestBytes)
            {
                error = $"query.requestHex không hợp lệ hoặc dài hơn {MaxRequestBytes} byte.";
                return false;
            }
        }
        else if (transport == "output_input")
        {
            error = "query.requestHex bắt buộc khi transport là 'output_input'.";
            return false;
        }

        CustomBatteryChecksum? checksum = null;
        if (el.TryGetProperty("checksum", out var csEl) && csEl.ValueKind == JsonValueKind.Object)
        {
            string csType = GetString(csEl, "type")?.Trim().ToLowerInvariant() ?? "none";
            if (!SupportedChecksums.Contains(csType))
            {
                error = $"query.checksum.type '{csType}' không hợp lệ.";
                return false;
            }
            if (csType != "none")
            {
                if (!csEl.TryGetProperty("startByte", out var sbEl) || !sbEl.TryGetInt32(out int startByte) ||
                    !csEl.TryGetProperty("endByte", out var ebEl) || !ebEl.TryGetInt32(out int endByte) ||
                    !csEl.TryGetProperty("targetByte", out var tbEl) || !tbEl.TryGetInt32(out int targetByte))
                {
                    error = "query.checksum cần startByte, endByte, targetByte.";
                    return false;
                }

                if (startByte < 0 || endByte < startByte || targetByte < 0 ||
                    endByte >= reqBytes.Length || targetByte >= reqBytes.Length)
                {
                    error = "query.checksum nằm ngoài độ dài requestHex.";
                    return false;
                }

                checksum = new CustomBatteryChecksum(csType, startByte, endByte, targetByte);
            }
        }

        int timeoutMs = 250;
        if (el.TryGetProperty("timeoutMs", out var toEl) && toEl.TryGetInt32(out int t))
            timeoutMs = Math.Clamp(t, 50, 1000);

        int maxReads = 4;
        if (el.TryGetProperty("maxReads", out var mrEl) && mrEl.TryGetInt32(out int m))
            maxReads = Math.Clamp(m, 1, 8);

        if (!el.TryGetProperty("response", out var respEl) || respEl.ValueKind != JsonValueKind.Object)
        {
            error = "query.response bắt buộc phải có.";
            return false;
        }

        if (!TryParseResponse(respEl, out var resp, out error))
            return false;

        query = new CustomBatteryHidQuery(transport, string.IsNullOrEmpty(requestHex) ? null : requestHex, checksum, timeoutMs, maxReads, resp!);
        return true;
    }

    private static bool TryParseResponse(JsonElement el, out CustomBatteryResponseRule? resp, out string? error)
    {
        resp = null;
        error = null;

        byte? featureReportId = null;
        if (el.TryGetProperty("featureReportId", out var frEl) && frEl.ValueKind != JsonValueKind.Null)
        {
            if (!frEl.TryGetInt32(out int fr) || fr < 0 || fr > 255)
            {
                error = "response.featureReportId phải từ 0 đến 255.";
                return false;
            }
            featureReportId = (byte)fr;
        }

        bool? stripReportId = null;
        if (el.TryGetProperty("stripReportId", out var srEl) && (srEl.ValueKind == JsonValueKind.True || srEl.ValueKind == JsonValueKind.False))
            stripReportId = srEl.GetBoolean();

        string? matchPrefixHex = GetString(el, "matchPrefixHex")?.Trim();
        if (!string.IsNullOrEmpty(matchPrefixHex) && !TryParseHexBytes(matchPrefixHex, out _, out _, allowWildcard: true))
        {
            error = "response.matchPrefixHex không hợp lệ.";
            return false;
        }

        if (!el.TryGetProperty("percentByte", out var pbEl) || !pbEl.TryGetInt32(out int percentByte) || percentByte < 0 || percentByte > 127)
        {
            error = "response.percentByte bắt buộc (0..127).";
            return false;
        }

        int percentMask = 255;
        if (el.TryGetProperty("percentMask", out var pmEl))
        {
            if (!pmEl.TryGetInt32(out percentMask) || percentMask < 1 || percentMask > 255)
            {
                error = "response.percentMask phải từ 1 đến 255.";
                return false;
            }
        }

        int percentShift = 0;
        if (el.TryGetProperty("percentShift", out var psEl))
        {
            if (!psEl.TryGetInt32(out percentShift) || percentShift < 0 || percentShift > 7)
            {
                error = "response.percentShift phải từ 0 đến 7.";
                return false;
            }
        }

        CustomBatteryScaleRange? percentScale = null;
        if (el.TryGetProperty("percentScale", out var scEl) && scEl.ValueKind == JsonValueKind.Object)
        {
            if (!scEl.TryGetProperty("minRaw", out var minEl) || !minEl.TryGetInt32(out int minRaw) ||
                !scEl.TryGetProperty("maxRaw", out var maxEl) || !maxEl.TryGetInt32(out int maxRaw) ||
                maxRaw <= minRaw)
            {
                error = "response.percentScale cần minRaw < maxRaw.";
                return false;
            }
            percentScale = new CustomBatteryScaleRange(minRaw, maxRaw);
        }

        Dictionary<int, int>? valueMap = null;
        if (el.TryGetProperty("valueMap", out var vmEl) && vmEl.ValueKind == JsonValueKind.Object)
        {
            valueMap = new Dictionary<int, int>();
            foreach (var prop in vmEl.EnumerateObject())
            {
                if (!int.TryParse(prop.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int rawKey) ||
                    !prop.Value.TryGetInt32(out int pctVal) || pctVal < 0 || pctVal > 100)
                {
                    error = "response.valueMap cần key là số nguyên và value 0..100.";
                    return false;
                }
                valueMap[rawKey] = pctVal;
            }
        }

        if (percentScale is not null && valueMap is not null)
        {
            error = "percentScale và valueMap không được dùng đồng thời.";
            return false;
        }

        var sleepValues = new List<int>();
        if (el.TryGetProperty("sleepValues", out var svEl) && svEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var sv in svEl.EnumerateArray())
            {
                if (sv.TryGetInt32(out int v))
                    sleepValues.Add(v);
            }
        }

        int? chargingByte = GetOptionalByteIndex(el, "chargingByte", out bool cbBad);
        if (cbBad) { error = "response.chargingByte không hợp lệ."; return false; }
        int chargingMask = GetOptionalMask(el, "chargingMask", 1);
        int chargingEquals = GetOptionalMask(el, "chargingEquals", chargingMask);

        int? fullByte = GetOptionalByteIndex(el, "fullByte", out bool fbBad);
        if (fbBad) { error = "response.fullByte không hợp lệ."; return false; }
        int fullMask = GetOptionalMask(el, "fullMask", 1);
        int fullEquals = GetOptionalMask(el, "fullEquals", fullMask);

        resp = new CustomBatteryResponseRule(
            featureReportId, stripReportId,
            string.IsNullOrEmpty(matchPrefixHex) ? null : matchPrefixHex,
            percentByte, percentMask, percentShift,
            percentScale, valueMap, sleepValues,
            chargingByte, chargingMask, chargingEquals,
            fullByte, fullMask, fullEquals);
        return true;
    }

    private static bool TryParseU16Element(JsonElement el, out ushort value, bool allowZero = false)
    {
        value = 0;
        if (el.ValueKind == JsonValueKind.Number)
            return el.TryGetInt32(out int n) && n >= (allowZero ? 0 : 1) && n <= 65535 && (value = (ushort)n) >= 0;
        if (el.ValueKind == JsonValueKind.String)
            return TryParseHexId(el.GetString(), out value, allowZero);
        return false;
    }

    private static int GetOptionalNonNegInt(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var v) || v.ValueKind == JsonValueKind.Null)
            return 0;
        return v.TryGetInt32(out int n) && n >= 0 ? n : -1;
    }

    private static int? GetOptionalByteIndex(JsonElement el, string prop, out bool invalid)
    {
        invalid = false;
        if (!el.TryGetProperty(prop, out var v) || v.ValueKind == JsonValueKind.Null)
            return null;
        if (!v.TryGetInt32(out int n) || n < 0 || n > 127)
        {
            invalid = true;
            return null;
        }
        return n;
    }

    private static int GetOptionalMask(JsonElement el, string prop, int defaultValue) =>
        el.TryGetProperty(prop, out var v) && v.TryGetInt32(out int n) ? Math.Clamp(n, 0, 255) : defaultValue;

    private static string? GetString(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool GetBool(JsonElement el, string prop, bool defaultValue) =>
        el.TryGetProperty(prop, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False)
            ? v.GetBoolean()
            : defaultValue;
}
