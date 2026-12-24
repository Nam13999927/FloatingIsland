using System.Text;

namespace FloatingIsland.Core.Media;

/// <summary>
/// Bounded parser for the lyricsfile YAML schema served by lrc.red and LRCLIB
/// (<c>lines:</c> with <c>text</c>, <c>start_ms</c>, <c>end_ms</c>, and optional <c>words:</c>).
/// </summary>
public static class LyricsFileYamlParser
{
    public const int MaxLines = 5000;
    public const int MaxWordsPerLine = 300;
    public const int MaxTotalWords = 40000;
    public const int MaxWordLineChars = 1000;
    public const int MaxWordChars = 80;
    public const long MaxMs = 24L * 3600 * 1000;

    public static bool HasByModelFlag(string? yaml)
    {
        if (string.IsNullOrEmpty(yaml))
            return false;

        return yaml.Contains("bymodel: true", StringComparison.OrdinalIgnoreCase) ||
               yaml.Contains("bymodel:true", StringComparison.OrdinalIgnoreCase) ||
               yaml.Contains("by_model: true", StringComparison.OrdinalIgnoreCase) ||
               yaml.Contains("by_model:true", StringComparison.OrdinalIgnoreCase);
    }

    public static IReadOnlyList<LyricLine> Parse(string? yaml)
    {
        if (string.IsNullOrWhiteSpace(yaml))
            return Array.Empty<LyricLine>();

        var rawLines = new List<RawLine>();
        int totalWords = 0;
        bool inLines = false;
        bool inWords = false;
        int lineIndent = -1;

        int pos = 0;
        int len = yaml.Length;
        while (pos < len)
        {
            int nl = yaml.IndexOf('\n', pos);
            if (nl < 0)
                nl = len;

            ReadOnlySpan<char> raw = yaml.AsSpan(pos, nl - pos);
            pos = nl + 1;
            if (raw.Length > 0 && raw[^1] == '\r')
                raw = raw[..^1];

            int indent = 0;
            while (indent < raw.Length && raw[indent] == ' ')
                indent++;
            if (indent == raw.Length)
                continue;

            ReadOnlySpan<char> content = raw[indent..];
            if (content.Length > 0 && content[0] == '#')
                continue;

            bool isItem = content.StartsWith("- ");
            if (indent == 0 && !isItem)
            {
                inLines = content.Equals("lines:", StringComparison.Ordinal) ||
                          content.TrimEnd().Equals("lines:", StringComparison.Ordinal);
                inWords = false;
                continue;
            }

            if (!inLines)
                continue;

            if (isItem)
                content = content[2..];

            if (isItem && (lineIndent < 0 || indent == lineIndent))
            {
                if (rawLines.Count >= MaxLines)
                    return Array.Empty<LyricLine>();

                lineIndent = indent;
                var line = new RawLine();
                inWords = false;
                if (TryKeyValue(content, "text", out var txtVal))
                    line.Text = ParseLyricText(txtVal);
                else if (TryKeyValue(content, "start_ms", out var startVal) && TryParseMs(startVal, out long startMs))
                    line.StartMs = startMs;
                else if (TryKeyValue(content, "end_ms", out var endVal) && TryParseMs(endVal, out long endMs))
                    line.EndMs = endMs;
                rawLines.Add(line);
                continue;
            }

            if (rawLines.Count == 0)
                continue;

            var currentLine = rawLines[^1];
            if (isItem)
            {
                if (!inWords)
                    continue;

                if (currentLine.DropWords || currentLine.Words.Count >= MaxWordsPerLine || totalWords >= MaxTotalWords)
                {
                    currentLine.DropWords = true;
                    currentLine.Words.Clear();
                    continue;
                }

                totalWords++;
                var word = new RawWord();
                if (TryKeyValue(content, "text", out var wText))
                {
                    string parsedWord = ParseLyricText(wText);
                    if (parsedWord.Length > MaxWordChars)
                    {
                        currentLine.DropWords = true;
                        currentLine.Words.Clear();
                        continue;
                    }
                    word.Text = parsedWord;
                }
                else if (TryKeyValue(content, "start_ms", out var wStart) && TryParseMs(wStart, out long wStartMs))
                    word.StartMs = wStartMs;
                else if (TryKeyValue(content, "end_ms", out var wEnd) && TryParseMs(wEnd, out long wEndMs))
                    word.EndMs = wEndMs;
                currentLine.Words.Add(word);
                continue;
            }

            bool isWordField = inWords && (currentLine.Words.Count > 0 || currentLine.DropWords) && indent > lineIndent + 2;
            if (isWordField && currentLine.DropWords)
                continue;

            if (TryKeyValue(content, "start_ms", out var sVal))
            {
                if (TryParseMs(sVal, out long ms))
                {
                    if (isWordField)
                        currentLine.Words[^1].StartMs = ms;
                    else
                        currentLine.StartMs = ms;
                }
                else if (isWordField)
                {
                    currentLine.DropWords = true;
                    currentLine.Words.Clear();
                }
            }
            else if (TryKeyValue(content, "end_ms", out var eVal))
            {
                if (TryParseMs(eVal, out long ms))
                {
                    if (isWordField)
                        currentLine.Words[^1].EndMs = ms;
                    else
                        currentLine.EndMs = ms;
                }
            }
            else if (TryKeyValue(content, "text", out var tVal))
            {
                string parsed = ParseLyricText(tVal);
                if (isWordField)
                {
                    if (parsed.Length > MaxWordChars)
                    {
                        currentLine.DropWords = true;
                        currentLine.Words.Clear();
                    }
                    else
                    {
                        currentLine.Words[^1].Text = parsed;
                    }
                }
                else
                {
                    currentLine.Text = parsed;
                }
            }
            else if (!isWordField && content.TrimEnd().Equals("words:", StringComparison.Ordinal))
            {
                inWords = true;
            }
            else if (!isWordField && indent <= lineIndent + 2 && content.Contains(':'))
            {
                inWords = false;
            }
        }

        if (rawLines.Count == 0)
            return Array.Empty<LyricLine>();

        var result = new List<LyricLine>(rawLines.Count);
        foreach (var raw in rawLines)
        {
            if (raw.StartMs < 0 || raw.StartMs > MaxMs || string.IsNullOrWhiteSpace(raw.Text))
                continue;

            TimeSpan lineStart = TimeSpan.FromMilliseconds(raw.StartMs);
            TimeSpan? lineEnd = (raw.EndMs > raw.StartMs && raw.EndMs <= MaxMs)
                ? TimeSpan.FromMilliseconds(raw.EndMs)
                : null;

            string normalizedText = raw.Text.Normalize(NormalizationForm.FormC);
            IReadOnlyList<LyricWord>? mappedWords = null;
            if (!raw.DropWords && raw.Words.Count > 0 && normalizedText.Length <= MaxWordLineChars)
            {
                mappedWords = MapWordsToLine(normalizedText, raw.Words);
            }

            result.Add(new LyricLine(lineStart, normalizedText, lineEnd, mappedWords));
        }

        return LrcParser.FinalizeLines(result);
    }

    private static IReadOnlyList<LyricWord>? MapWordsToLine(string lineText, List<RawWord> rawWords)
    {
        var mapped = new List<LyricWord>(rawWords.Count);
        int searchFrom = 0;
        long prevStartMs = -1;

        foreach (var rw in rawWords)
        {
            if (rw.StartMs < 0 || rw.StartMs > MaxMs || string.IsNullOrEmpty(rw.Text))
                return null;

            // Tolerate tiny <= 5ms aligner rounding; reject genuine inversions.
            long effectiveStartMs = rw.StartMs;
            if (effectiveStartMs < prevStartMs)
            {
                if (prevStartMs - effectiveStartMs > 5)
                    return null;
                effectiveStartMs = prevStartMs;
            }

            string token = rw.Text.Trim().Normalize(NormalizationForm.FormC);
            if (token.Length == 0)
                continue;

            int idx = lineText.IndexOf(token, searchFrom, StringComparison.Ordinal);
            if (idx < 0)
            {
                // Retry case-insensitively before abandoning word mapping for this line.
                idx = lineText.IndexOf(token, searchFrom, StringComparison.OrdinalIgnoreCase);
                if (idx < 0)
                    return null;
            }

            TimeSpan start = TimeSpan.FromMilliseconds(effectiveStartMs);
            TimeSpan? end = (rw.EndMs > effectiveStartMs && rw.EndMs <= MaxMs)
                ? TimeSpan.FromMilliseconds(rw.EndMs)
                : null;

            mapped.Add(new LyricWord(token, idx, token.Length, start, end));
            searchFrom = idx + token.Length;
            prevStartMs = effectiveStartMs;
        }

        return mapped.Count > 0 ? mapped : null;
    }

    private static bool TryKeyValue(ReadOnlySpan<char> content, ReadOnlySpan<char> key, out ReadOnlySpan<char> value)
    {
        if (content.Length > key.Length &&
            content.StartsWith(key, StringComparison.Ordinal) &&
            content[key.Length] == ':')
        {
            value = content[(key.Length + 1)..];
            return true;
        }
        value = default;
        return false;
    }

    private static bool TryParseMs(ReadOnlySpan<char> raw, out long ms)
    {
        raw = raw.Trim();
        if (raw.Length == 0)
        {
            ms = -1;
            return false;
        }
        if (long.TryParse(raw, out ms))
            return ms >= 0 && ms <= MaxMs;
        if (double.TryParse(raw, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double d) &&
            double.IsFinite(d) && d >= 0 && d <= MaxMs)
        {
            ms = (long)Math.Round(d);
            return true;
        }
        ms = -1;
        return false;
    }

    private static string ParseLyricText(ReadOnlySpan<char> raw)
    {
        string scalar = ParseScalar(raw);
        if (scalar.Length == 0)
            return string.Empty;

        bool needsReplace = false;
        for (int i = 0; i < scalar.Length; i++)
        {
            if (scalar[i] < 0x20 || scalar[i] == 0x7F)
            {
                needsReplace = true;
                break;
            }
        }
        if (!needsReplace)
            return scalar;

        var chars = scalar.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (chars[i] < 0x20 || chars[i] == 0x7F)
                chars[i] = ' ';
        }
        return new string(chars);
    }

    private static string ParseScalar(ReadOnlySpan<char> raw)
    {
        raw = raw.Trim();
        if (raw.Length == 0)
            return string.Empty;

        if (raw.Length >= 2 && raw[0] == '\'' && raw[^1] == '\'')
        {
            var sb = new StringBuilder(raw.Length - 2);
            for (int i = 1; i + 1 < raw.Length; i++)
            {
                char c = raw[i];
                sb.Append(c);
                if (c == '\'' && i + 2 < raw.Length && raw[i + 1] == '\'')
                    i++;
            }
            return sb.ToString();
        }

        if (raw.Length >= 2 && raw[0] == '"' && raw[^1] == '"')
        {
            var sb = new StringBuilder(raw.Length - 2);
            for (int i = 1; i + 1 < raw.Length; i++)
            {
                if (raw[i] != '\\' || i + 2 >= raw.Length)
                {
                    sb.Append(raw[i]);
                    continue;
                }

                char e = raw[++i];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append(' '); break;
                    case 'u' when i + 4 < raw.Length && TryParseHex4(raw.Slice(i + 1, 4), out ushort code):
                        if (code != 0)
                            sb.Append((char)code);
                        i += 4;
                        break;
                    case 'U' when i + 8 < raw.Length && TryParseHex8(raw.Slice(i + 1, 8), out int codePoint):
                        if (codePoint > 0 && codePoint <= 0x10FFFF && (codePoint < 0xD800 || codePoint > 0xDFFF))
                            sb.Append(char.ConvertFromUtf32(codePoint));
                        i += 8;
                        break;
                    default:
                        sb.Append(e);
                        break;
                }
            }
            return sb.ToString();
        }

        return raw.ToString();
    }

    private static bool TryParseHex8(ReadOnlySpan<char> hex, out int value)
    {
        value = 0;
        for (int i = 0; i < 8; i++)
        {
            char h = hex[i];
            int d = h switch
            {
                >= '0' and <= '9' => h - '0',
                >= 'a' and <= 'f' => h - 'a' + 10,
                >= 'A' and <= 'F' => h - 'A' + 10,
                _ => -1
            };
            if (d < 0)
                return false;
            value = (value << 4) | d;
        }
        return true;
    }

    private static bool TryParseHex4(ReadOnlySpan<char> hex, out ushort value)
    {
        value = 0;
        for (int i = 0; i < 4; i++)
        {
            char h = hex[i];
            int d = h switch
            {
                >= '0' and <= '9' => h - '0',
                >= 'a' and <= 'f' => h - 'a' + 10,
                >= 'A' and <= 'F' => h - 'A' + 10,
                _ => -1
            };
            if (d < 0)
                return false;
            value = (ushort)((value << 4) | d);
        }
        return true;
    }

    private sealed class RawLine
    {
        public string Text = string.Empty;
        public long StartMs = -1;
        public long EndMs = -1;
        public bool DropWords;
        public readonly List<RawWord> Words = new();
    }

    private sealed class RawWord
    {
        public string Text = string.Empty;
        public long StartMs = -1;
        public long EndMs = -1;
    }
}
