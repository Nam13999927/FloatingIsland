using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace FloatingIsland.Core.Media;

/// <summary>
/// Safe, bounded parser for Apple Music / AMLL TTML synchronized lyrics.
/// Supports word-level <c>&lt;span begin="..." end="..."&gt;</c> timings,
/// <c>ttm:role="x-bg"</c> backing vocals, and <c>ttm:role="x-translation"</c>
/// secondary translations while prohibiting DTD/external XML resolution.
/// </summary>
public static class TtmlLyricsParser
{
    public const int MaxLines = 5000;
    public const int MaxTotalWords = 40000;

    public static IReadOnlyList<LyricLine> Parse(string? ttml)
    {
        if (string.IsNullOrWhiteSpace(ttml))
            return Array.Empty<LyricLine>();

        XDocument doc;
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreComments = true,
                IgnoreWhitespace = false,
                MaxCharactersInDocument = 4 * 1024 * 1024
            };
            using var stringReader = new StringReader(ttml);
            using var xmlReader = XmlReader.Create(stringReader, settings);
            doc = XDocument.Load(xmlReader, LoadOptions.PreserveWhitespace);
        }
        catch
        {
            return Array.Empty<LyricLine>();
        }

        var body = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "body");
        if (body is null)
            return Array.Empty<LyricLine>();

        var result = new List<LyricLine>();
        int totalWords = 0;

        foreach (var p in body.Descendants().Where(e => e.Name.LocalName == "p"))
        {
            if (result.Count >= MaxLines)
                break;

            var lineBegin = TryParseAttributeTime(p, "begin");
            var lineEnd = TryParseAttributeTime(p, "end");
            string? pRole = GetRoleAttribute(p);
            bool pIsBg = string.Equals(pRole, "x-bg", StringComparison.OrdinalIgnoreCase);

            var sb = new StringBuilder();
            var words = new List<LyricWord>();
            string? translation = null;

            bool hasTimedSpan = false;
            var bgParts = new List<(string Text, TimeSpan Start, TimeSpan? End, List<LyricWord> Words)>();

            foreach (var node in p.Nodes())
            {
                if (node is XText txt)
                {
                    sb.Append(txt.Value.Normalize(NormalizationForm.FormC));
                    continue;
                }

                if (node is not XElement span || span.Name.LocalName != "span")
                    continue;

                string? role = GetRoleAttribute(span);
                if (string.Equals(role, "x-translation", StringComparison.OrdinalIgnoreCase))
                {
                    string tr = NormalizeInlineWhitespace(span.Value);
                    if (!string.IsNullOrEmpty(tr))
                        translation = translation is null ? tr : $"{translation} {tr}";
                    continue;
                }

                if (string.Equals(role, "x-roman", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!pIsBg && string.Equals(role, "x-bg", StringComparison.OrdinalIgnoreCase))
                {
                    var (bgText, bgWords, bgStart, bgEnd) = ParseBgSpan(span, lineBegin, ref totalWords);
                    if (!string.IsNullOrWhiteSpace(bgText))
                        bgParts.Add((bgText, bgStart, bgEnd, bgWords));
                    continue;
                }

                var spanBegin = TryParseAttributeTime(span, "begin");
                var spanEnd = TryParseAttributeTime(span, "end");
                string spanText = span.Value;
                if (string.IsNullOrEmpty(spanText))
                    continue;

                if (spanBegin.HasValue && totalWords < MaxTotalWords)
                {
                    hasTimedSpan = true;
                    AppendTimedSpan(sb, words, spanText, spanBegin.Value, spanEnd, ref totalWords);
                }
                else
                {
                    sb.Append(spanText.Normalize(NormalizationForm.FormC));
                }
            }

            string rawText = sb.ToString();
            var (cleanText, trimmedWords) = TrimAndRebaseWords(rawText, words);

            TimeSpan? effectiveStart = lineBegin;
            if (!effectiveStart.HasValue && trimmedWords.Count > 0)
                effectiveStart = trimmedWords[0].Start;

            if (effectiveStart.HasValue && !string.IsNullOrWhiteSpace(cleanText))
            {
                TimeSpan? effEnd = (lineEnd.HasValue && lineEnd.Value > effectiveStart.Value) ? lineEnd : null;
                result.Add(new LyricLine(
                    effectiveStart.Value,
                    cleanText,
                    effEnd,
                    (hasTimedSpan && trimmedWords.Count > 0) ? trimmedWords : null,
                    translation,
                    pIsBg));
            }

            foreach (var bg in bgParts)
            {
                if (result.Count >= MaxLines)
                    break;
                TimeSpan? effBgEnd = (bg.End.HasValue && bg.End.Value > bg.Start) ? bg.End : null;
                result.Add(new LyricLine(
                    bg.Start,
                    bg.Text,
                    effBgEnd,
                    bg.Words.Count > 0 ? bg.Words : null,
                    null,
                    IsBackingVocal: true));
            }
        }

        return LrcParser.FinalizeLines(result);
    }

    private static (string Text, List<LyricWord> Words, TimeSpan Start, TimeSpan? End) ParseBgSpan(
        XElement bgSpan,
        TimeSpan? fallbackStart,
        ref int totalWords)
    {
        var sb = new StringBuilder();
        var words = new List<LyricWord>();
        var bgBegin = TryParseAttributeTime(bgSpan, "begin") ?? fallbackStart;
        var bgEnd = TryParseAttributeTime(bgSpan, "end");

        foreach (var node in bgSpan.Nodes())
        {
            if (node is XText txt)
            {
                sb.Append(txt.Value.Normalize(NormalizationForm.FormC));
                continue;
            }
            if (node is not XElement child || child.Name.LocalName != "span")
                continue;
            string? role = GetRoleAttribute(child);
            if (string.Equals(role, "x-translation", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(role, "x-roman", StringComparison.OrdinalIgnoreCase))
                continue;

            var b = TryParseAttributeTime(child, "begin");
            var e = TryParseAttributeTime(child, "end");
            if (b.HasValue && totalWords < MaxTotalWords)
                AppendTimedSpan(sb, words, child.Value, b.Value, e, ref totalWords);
            else
                sb.Append(child.Value.Normalize(NormalizationForm.FormC));
        }

        var (cleanText, trimmedWords) = TrimAndRebaseWords(sb.ToString(), words);
        TimeSpan start = bgBegin ?? (trimmedWords.Count > 0 ? trimmedWords[0].Start : TimeSpan.Zero);
        return (cleanText, trimmedWords, start, bgEnd);
    }

    private static void AppendTimedSpan(
        StringBuilder sb,
        List<LyricWord> words,
        string rawSpanText,
        TimeSpan begin,
        TimeSpan? end,
        ref int totalWords)
    {
        string normalized = rawSpanText.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Normalize(NormalizationForm.FormC);
        int charStart = sb.Length;
        sb.Append(normalized);

        int innerStart = 0;
        while (innerStart < normalized.Length && char.IsWhiteSpace(normalized[innerStart]))
            innerStart++;
        int innerEnd = normalized.Length;
        while (innerEnd > innerStart && char.IsWhiteSpace(normalized[innerEnd - 1]))
            innerEnd--;

        if (innerEnd <= innerStart)
            return;

        string token = normalized[innerStart..innerEnd];
        TimeSpan? validEnd = (end.HasValue && end.Value > begin) ? end : null;
        words.Add(new LyricWord(token, charStart + innerStart, innerEnd - innerStart, begin, validEnd));
        totalWords++;
    }

    private static (string CleanText, List<LyricWord> Words) TrimAndRebaseWords(string raw, List<LyricWord> words)
    {
        var collapsed = new StringBuilder(raw.Length);
        var map = new int[raw.Length + 1];
        bool prevSpace = false;

        for (int i = 0; i < raw.Length; i++)
        {
            map[i] = collapsed.Length;
            char c = raw[i];
            if (c is '\r' or '\n' or '\t')
                c = ' ';

            if (c == ' ')
            {
                if (collapsed.Length == 0 || prevSpace)
                    continue;
                collapsed.Append(' ');
                prevSpace = true;
            }
            else
            {
                collapsed.Append(c);
                prevSpace = false;
            }
        }
        map[raw.Length] = collapsed.Length;

        while (collapsed.Length > 0 && collapsed[^1] == ' ')
            collapsed.Length--;

        string collapsedStr = collapsed.ToString();
        bool alreadyFormC = collapsedStr.IsNormalized(NormalizationForm.FormC);
        string clean = alreadyFormC ? collapsedStr : collapsedStr.Normalize(NormalizationForm.FormC);
        var rebased = new List<LyricWord>(words.Count);
        if (alreadyFormC)
        {
            foreach (var w in words)
            {
                int rawStart = Math.Clamp(w.CharStart, 0, raw.Length);
                int rawEnd = Math.Clamp(w.CharStart + w.CharLength, rawStart, raw.Length);
                int newStart = map[rawStart];
                int newEnd = map[rawEnd];
                if (newEnd > clean.Length)
                    newEnd = clean.Length;
                if (newEnd <= newStart)
                    continue;
                rebased.Add(w with { Text = clean[newStart..newEnd], CharStart = newStart, CharLength = newEnd - newStart });
            }
        }
        else
        {
            int cursor = 0;
            foreach (var w in words)
            {
                string tok = w.Text.Normalize(NormalizationForm.FormC);
                if (tok.Length == 0)
                    continue;
                int idx = clean.IndexOf(tok, cursor, StringComparison.Ordinal);
                if (idx < 0)
                    continue;
                rebased.Add(w with { Text = tok, CharStart = idx, CharLength = tok.Length });
                cursor = idx + tok.Length;
            }
        }

        // Reject severely inverted timestamps so broken files fall back gracefully
        for (int i = 1; i < rebased.Count; i++)
        {
            if (rebased[i].Start < rebased[i - 1].Start)
            {
                if ((rebased[i - 1].Start - rebased[i].Start).TotalMilliseconds > 10)
                    return (clean, new List<LyricWord>());
                rebased[i] = rebased[i] with { Start = rebased[i - 1].Start };
            }
        }

        return (clean, rebased);
    }

    private static string NormalizeInlineWhitespace(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;
        var sb = new StringBuilder(text.Length);
        bool prevSpace = false;
        foreach (char raw in text)
        {
            char c = raw is '\r' or '\n' or '\t' ? ' ' : raw;
            if (c == ' ')
            {
                if (sb.Length == 0 || prevSpace)
                    continue;
                sb.Append(' ');
                prevSpace = true;
            }
            else
            {
                sb.Append(c);
                prevSpace = false;
            }
        }
        return sb.ToString().Trim().Normalize(NormalizationForm.FormC);
    }

    private static string? GetRoleAttribute(XElement el) =>
        el.Attributes().FirstOrDefault(a => a.Name.LocalName == "role")?.Value;

    private static TimeSpan? TryParseAttributeTime(XElement el, string localName)
    {
        var raw = el.Attribute(localName)?.Value;
        return TryParseTimestamp(raw);
    }

    private const double MaxTimestampSeconds = 86_400.0;

    public static TimeSpan? TryParseTimestamp(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        string s = raw.Trim();
        if (s.EndsWith("ms", StringComparison.OrdinalIgnoreCase))
        {
            if (double.TryParse(s[..^2], NumberStyles.Float, CultureInfo.InvariantCulture, out double ms) &&
                double.IsFinite(ms) && ms >= 0 && ms <= MaxTimestampSeconds * 1000.0)
                return TimeSpan.FromMilliseconds(ms);
            return null;
        }
        if (s.EndsWith("s", StringComparison.OrdinalIgnoreCase))
        {
            if (double.TryParse(s[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double sec) &&
                double.IsFinite(sec) && sec >= 0 && sec <= MaxTimestampSeconds)
                return TimeSpan.FromSeconds(sec);
            return null;
        }

        var parts = s.Split(':');
        if (parts.Length == 1)
        {
            if (double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double sec) &&
                double.IsFinite(sec) && sec >= 0 && sec <= MaxTimestampSeconds)
                return TimeSpan.FromSeconds(sec);
            return null;
        }
        if (parts.Length == 2)
        {
            if (int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int m) &&
                double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double sec) &&
                m >= 0 && double.IsFinite(sec) && sec >= 0 && (m * 60.0 + sec) <= MaxTimestampSeconds)
                return TimeSpan.FromMinutes(m) + TimeSpan.FromSeconds(sec);
            return null;
        }
        if (parts.Length == 3)
        {
            if (int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int h) &&
                int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int m) &&
                double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double sec) &&
                h >= 0 && m >= 0 && double.IsFinite(sec) && sec >= 0 && (h * 3600.0 + m * 60.0 + sec) <= MaxTimestampSeconds)
                return TimeSpan.FromHours(h) + TimeSpan.FromMinutes(m) + TimeSpan.FromSeconds(sec);
            return null;
        }
        if (parts.Length == 4)
        {
            // hh:mm:ss:ff (approximate 30fps frame fraction fallback)
            if (int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int h) &&
                int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int m) &&
                int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int sec) &&
                int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int frames) &&
                h >= 0 && h <= 24 && m >= 0 && m < 60 && sec >= 0 && sec < 60 && frames >= 0 && frames < 60)
            {
                double totalSec = h * 3600.0 + m * 60.0 + sec + frames / 30.0;
                if (totalSec <= MaxTimestampSeconds)
                    return TimeSpan.FromSeconds(totalSec);
            }
        }

        return null;
    }
}
