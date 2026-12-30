using System.Globalization;
using System.Text;
using System.Text.Json;

namespace FloatingIsland.Core.Media;

public sealed record KpoeParseResult(
    IReadOnlyList<LyricLine> Lines,
    bool IsWordSynced,
    string ProviderLabel,
    string? Title,
    string? Artist,
    double? DurationSeconds);

/// <summary>
/// Parses KPoe / LyricsPlus v2 JSON payloads (compatible with binimum/am-lyrics).
/// Handles word/syllable timing, intra-word part concatenation, CJK spacing,
/// backing vocals, transliteration SecondaryText, and line-synced fallback.
/// </summary>
public static class KpoeLyricsParser
{
    public static KpoeParseResult? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;

            JsonElement? dataObject = null;
            JsonElement? rawLyrics = null;
            if (root.TryGetProperty("lyrics", out var directLyrics) && directLyrics.ValueKind == JsonValueKind.Array)
                rawLyrics = directLyrics;
            if (root.TryGetProperty("data", out var dataProp))
            {
                if (dataProp.ValueKind == JsonValueKind.Object)
                {
                    dataObject = dataProp;
                    if (rawLyrics is null &&
                        dataProp.TryGetProperty("lyrics", out var nestedLyrics) &&
                        nestedLyrics.ValueKind == JsonValueKind.Array)
                        rawLyrics = nestedLyrics;
                }
                else if (rawLyrics is null && dataProp.ValueKind == JsonValueKind.Array)
                    rawLyrics = dataProp;
            }

            if (rawLyrics is null || rawLyrics.Value.GetArrayLength() == 0)
                return null;

            string? typeStr = TryGetString(root, "type")
                ?? (dataObject is { } dType ? TryGetString(dType, "type") : null);
            bool isLineType = string.Equals(typeStr, "Line", StringComparison.OrdinalIgnoreCase);

            string? rawSource = null;
            string? title = null;
            string? artist = null;
            double? durationSec = null;

            JsonElement meta = default;
            bool hasMeta = (root.TryGetProperty("metadata", out meta) && meta.ValueKind == JsonValueKind.Object)
                || (dataObject is { } dMeta && dMeta.TryGetProperty("metadata", out meta) && meta.ValueKind == JsonValueKind.Object);
            if (hasMeta)
            {
                rawSource = TryGetString(meta, "source") ?? TryGetString(meta, "provider");
                title = TryGetString(meta, "title") ?? TryGetString(meta, "trackName") ?? TryGetString(meta, "name");
                artist = TryGetString(meta, "artist") ?? TryGetString(meta, "artistName");
                durationSec = TryGetDurationSeconds(meta);
            }

            var collected = new List<LyricLine>();
            bool anyWordSynced = false;

            foreach (var entry in rawLyrics.Value.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object)
                    continue;

                string entryText = TryGetString(entry, "text") ?? string.Empty;
                double lineStartMs = entry.TryGetProperty("time", out var timeEl) ? ToMilliseconds(timeEl) : 0.0;
                double lineDurMs = entry.TryGetProperty("duration", out var durEl) ? ToMilliseconds(durEl) : 0.0;
                double explicitEndMs = entry.TryGetProperty("endTime", out var endEl) ? ToMilliseconds(endEl) : 0.0;
                double lineEndMs = explicitEndMs > 0.0 ? explicitEndMs : lineStartMs + lineDurMs;

                string? secondaryText = null;
                if (entry.TryGetProperty("transliteration", out var translit) && translit.ValueKind == JsonValueKind.Object)
                {
                    var trText = TryGetString(translit, "text")?.Trim();
                    if (!string.IsNullOrWhiteSpace(trText))
                        secondaryText = trText;
                }

                JsonElement? sylArray = null;
                if (!isLineType)
                {
                    if (entry.TryGetProperty("syllabus", out var s1) && s1.ValueKind == JsonValueKind.Array)
                        sylArray = s1;
                    else if (entry.TryGetProperty("words", out var s2) && s2.ValueKind == JsonValueKind.Array)
                        sylArray = s2;
                }

                var mainSyls = new List<RawSyllable>();
                var bgSyls = new List<RawSyllable>();
                if (sylArray is not null)
                {
                    int totalCount = sylArray.Value.GetArrayLength();
                    foreach (var syl in sylArray.Value.EnumerateArray())
                    {
                        if (syl.ValueKind != JsonValueKind.Object)
                            continue;
                        string? text = TryGetString(syl, "text");
                        if (string.IsNullOrEmpty(text))
                            continue;

                        double sylStartMs = syl.TryGetProperty("time", out var st) ? ToMilliseconds(st, lineStartMs) : lineStartMs;
                        double sylDurMs = syl.TryGetProperty("duration", out var sd) ? ToMilliseconds(sd) : 0.0;
                        double sylEndMs = (sylDurMs <= 0.0 && totalCount == 1 && lineEndMs > sylStartMs)
                            ? lineEndMs
                            : Math.Max(sylStartMs, sylStartMs + sylDurMs);

                        bool part = TryGetBool(syl, "part");
                        bool isBg = TryGetBool(syl, "isBackground");
                        var raw = new RawSyllable(text, sylStartMs, sylEndMs, part);
                        if (isBg)
                            bgSyls.Add(raw);
                        else
                            mainSyls.Add(raw);
                    }
                }

                if (mainSyls.Count > 0)
                {
                    var (builtText, builtWords) = BuildLineAndWords(mainSyls, entryText);
                    if (!string.IsNullOrWhiteSpace(builtText))
                    {
                        double startMs = Math.Min(lineStartMs > 0 ? lineStartMs : mainSyls[0].StartMs, mainSyls[0].StartMs);
                        double endMs = Math.Max(lineEndMs, builtWords.Count > 0 ? (builtWords[^1].End?.TotalMilliseconds ?? startMs) : startMs);
                        string? sec = IsDistinctSecondary(builtText, secondaryText) ? secondaryText : null;
                        collected.Add(new LyricLine(
                            TimeSpan.FromMilliseconds(Math.Max(0.0, startMs)),
                            builtText,
                            endMs > startMs ? TimeSpan.FromMilliseconds(endMs) : null,
                            builtWords.Count > 0 ? builtWords : null,
                            SecondaryText: sec,
                            IsBackingVocal: false));
                        if (builtWords.Count > 0)
                            anyWordSynced = true;
                    }
                }
                else if (!string.IsNullOrWhiteSpace(entryText))
                {
                    string trimmed = entryText.Trim();
                    string? sec = IsDistinctSecondary(trimmed, secondaryText) ? secondaryText : null;
                    collected.Add(new LyricLine(
                        TimeSpan.FromMilliseconds(Math.Max(0.0, lineStartMs)),
                        trimmed,
                        lineEndMs > lineStartMs ? TimeSpan.FromMilliseconds(lineEndMs) : null,
                        Words: null,
                        SecondaryText: sec,
                        IsBackingVocal: false));
                }

                if (bgSyls.Count > 0)
                {
                    var (bgText, bgWords) = BuildLineAndWords(bgSyls, fallbackText: string.Empty);
                    if (!string.IsNullOrWhiteSpace(bgText))
                    {
                        double bgStart = bgSyls[0].StartMs > 0 ? bgSyls[0].StartMs : lineStartMs;
                        double bgEnd = bgSyls.Max(s => s.EndMs);
                        collected.Add(new LyricLine(
                            TimeSpan.FromMilliseconds(Math.Max(0.0, bgStart)),
                            bgText,
                            bgEnd > bgStart ? TimeSpan.FromMilliseconds(bgEnd) : null,
                            bgWords.Count > 0 ? bgWords : null,
                            SecondaryText: null,
                            IsBackingVocal: true));
                        if (bgWords.Count > 0)
                            anyWordSynced = true;
                    }
                }
            }

            if (collected.Count == 0)
                return null;

            var finalized = LrcParser.FinalizeLines(collected);
            if (finalized.Count == 0)
                return null;

            return new KpoeParseResult(
                finalized,
                anyWordSynced,
                FormatProviderLabel(rawSource),
                title,
                artist,
                durationSec);
        }
        catch
        {
            return null;
        }
    }

    public static double ToMilliseconds(JsonElement element, double fallback = 0.0)
    {
        double num;
        if (element.ValueKind == JsonValueKind.Number)
        {
            if (!element.TryGetDouble(out num))
                return fallback;
        }
        else if (element.ValueKind == JsonValueKind.String)
        {
            if (!double.TryParse(element.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out num))
                return fallback;
        }
        else
        {
            return fallback;
        }

        if (!double.IsFinite(num))
            return fallback;

        // Exact am-lyrics rule: non-integer finite values are seconds; integers are milliseconds.
        if (Math.Abs(num - Math.Truncate(num)) > 1e-9)
            return Math.Max(0.0, Math.Round(num * 1000.0));

        return Math.Max(0.0, Math.Round(num));
    }

    private static (string Text, List<LyricWord> Words) BuildLineAndWords(List<RawSyllable> syllables, string fallbackText)
    {
        var sb = new StringBuilder();
        var words = new List<LyricWord>(syllables.Count);
        bool prevHadTrailingWs = false;

        for (int i = 0; i < syllables.Count; i++)
        {
            var syl = syllables[i];
            string cleanText = syl.Text;
            if (string.IsNullOrWhiteSpace(cleanText))
            {
                if (sb.Length > 0 && !char.IsWhiteSpace(sb[^1]))
                    sb.Append(' ');
                prevHadTrailingWs = true;
                continue;
            }

            bool hasLeadingWs = char.IsWhiteSpace(cleanText[0]);
            bool hasTrailingWs = char.IsWhiteSpace(cleanText[^1]);
            string trimmed = cleanText.Trim();
            if (trimmed.Length == 0)
                continue;

            bool prevWasPart = i > 0 && syllables[i - 1].Part;
            bool bothCjkNoWs = !hasLeadingWs &&
                               !prevHadTrailingWs &&
                               sb.Length > 0 &&
                               LyricMotionMath.IsCjkChar(sb[^1]) &&
                               LyricMotionMath.IsCjkChar(trimmed[0]);
            bool shouldInsertSpace = i > 0 &&
                                     sb.Length > 0 &&
                                     !char.IsWhiteSpace(sb[^1]) &&
                                     !prevWasPart &&
                                     !bothCjkNoWs &&
                                     (hasLeadingWs || !IsTrailingPunctuation(trimmed[0]));

            if (shouldInsertSpace)
                sb.Append(' ');

            int charStart = sb.Length;
            sb.Append(trimmed);
            double startMs = Math.Max(0.0, syl.StartMs);
            double endMs = Math.Max(startMs, syl.EndMs);

            words.Add(new LyricWord(
                trimmed,
                charStart,
                trimmed.Length,
                TimeSpan.FromMilliseconds(startMs),
                TimeSpan.FromMilliseconds(endMs)));

            if (hasTrailingWs && !syl.Part && i + 1 < syllables.Count)
                sb.Append(' ');
            prevHadTrailingWs = hasTrailingWs;
        }

        string finalText = sb.ToString().TrimEnd();
        return (finalText, words);
    }

    private static bool IsTrailingPunctuation(char c) =>
        c is ',' or '.' or '!' or '?' or ';' or ':' or ')' or ']' or '\'' or '”' or '’' or '。' or '，' or '！' or '？';

    private static bool IsDistinctSecondary(string primary, string? secondary)
    {
        if (string.IsNullOrWhiteSpace(secondary))
            return false;
        return !string.Equals(primary.Trim(), secondary.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatProviderLabel(string? rawSource)
    {
        if (string.IsNullOrWhiteSpace(rawSource))
            return "LyricsPlus";

        string lower = rawSource.Trim().ToLowerInvariant();
        if (lower.Contains("apple", StringComparison.Ordinal))
            return "Apple Music";
        if (lower.Contains("musixmatch", StringComparison.Ordinal))
            return "Musixmatch";
        if (lower.Contains("qq", StringComparison.Ordinal))
            return "QQ";
        if (lower.Contains("spotify", StringComparison.Ordinal))
            return "Spotify";
        if (lower.Contains("deezer", StringComparison.Ordinal))
            return "Deezer";
        return "LyricsPlus";
    }

    private static string? TryGetString(JsonElement el, string propName) =>
        el.TryGetProperty(propName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static bool TryGetBool(JsonElement el, string propName) =>
        el.TryGetProperty(propName, out var prop) && prop.ValueKind == JsonValueKind.True;

    private static double? TryGetDurationSeconds(JsonElement el)
    {
        if (el.TryGetProperty("durationMs", out var msProp) && TryReadFiniteDouble(msProp, out double msVal) && msVal > 0.0)
            return msVal / 1000.0;
        if (el.TryGetProperty("duration", out var dProp) && TryReadFiniteDouble(dProp, out double v) && v > 0.0)
            return v >= 10000.0 ? v / 1000.0 : v;
        return null;
    }

    private static bool TryReadFiniteDouble(JsonElement el, out double value)
    {
        if (el.ValueKind == JsonValueKind.Number)
            return el.TryGetDouble(out value) && double.IsFinite(value);
        if (el.ValueKind == JsonValueKind.String)
            return double.TryParse(el.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
        value = 0.0;
        return false;
    }

    private readonly record struct RawSyllable(string Text, double StartMs, double EndMs, bool Part);
}
