using System.Text;
using System.Text.RegularExpressions;

namespace FloatingIsland.Core.Media;

public sealed record LyricWord(
    string Text,
    int CharStart,
    int CharLength,
    TimeSpan Start,
    TimeSpan? End = null);

public sealed record LyricLine(
    TimeSpan Timestamp,
    string Text,
    TimeSpan? EndTimestamp = null,
    IReadOnlyList<LyricWord>? Words = null,
    string? SecondaryText = null,
    bool IsBackingVocal = false);

public static partial class LrcParser
{
    private const double DuplicateTimestampMergeMs = 20.0;

    [GeneratedRegex(@"\[(\d{1,2}):(\d{2})(?:\.(\d{1,3}))?\]")]
    private static partial Regex TimestampRegex();

    [GeneratedRegex(@"<(\d{1,2}):(\d{2})(?:\.(\d{1,3}))?>")]
    private static partial Regex InlineTimestampRegex();

    [GeneratedRegex(@"^\s*\[offset:\s*([+-]?\d+)\s*\]\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex OffsetTagRegex();

    public static IReadOnlyList<LyricLine> Parse(string? lrcText)
    {
        if (string.IsNullOrWhiteSpace(lrcText))
            return Array.Empty<LyricLine>();

        var result = new List<LyricLine>();
        var offset = TimeSpan.Zero;
        var lines = lrcText.Replace("\r\n", "\n").Split('\n');

        foreach (var rawLine in lines)
        {
            if (string.IsNullOrWhiteSpace(rawLine))
                continue;

            var offsetMatch = OffsetTagRegex().Match(rawLine);
            if (offsetMatch.Success)
            {
                if (int.TryParse(offsetMatch.Groups[1].Value, out int offsetMs))
                    offset = TimeSpan.FromMilliseconds(Math.Clamp(offsetMs, -60000, 60000));
                continue;
            }

            var matches = TimestampRegex().Matches(rawLine);
            if (matches.Count == 0)
                continue;

            int textStart = 0;
            var timestamps = new List<TimeSpan>(matches.Count);
            foreach (Match m in matches)
            {
                if (m.Index != textStart)
                    break;

                timestamps.Add(ParseTimeGroups(m));
                textStart = m.Index + m.Length;
            }

            if (timestamps.Count == 0)
                continue;

            string body = rawLine[textStart..].Trim();
            if (string.IsNullOrWhiteSpace(body))
                continue;

            var inlineMatches = InlineTimestampRegex().Matches(body);
            if (inlineMatches.Count > 0 && timestamps.Count == 1)
            {
                var (cleanText, words, endTs) = ParseEnhancedLineBody(body, timestamps[0], inlineMatches);
                if (!string.IsNullOrWhiteSpace(cleanText))
                {
                    result.Add(new LyricLine(
                        timestamps[0],
                        cleanText,
                        EndTimestamp: endTs,
                        Words: words.Count > 0 ? words : null));
                }
            }
            else
            {
                string cleanBody = inlineMatches.Count > 0
                    ? InlineTimestampRegex().Replace(body, string.Empty).Trim()
                    : body;
                if (string.IsNullOrWhiteSpace(cleanBody))
                    continue;

                foreach (var ts in timestamps)
                    result.Add(new LyricLine(ts, cleanBody));
            }
        }

        if (offset != TimeSpan.Zero)
        {
            for (int i = 0; i < result.Count; i++)
                result[i] = ShiftLine(result[i], -offset);
        }

        return FinalizeLines(result);
    }

    internal static List<LyricLine> FinalizeLines(List<LyricLine> lines)
    {
        if (lines.Count == 0)
            return lines;

        var sorted = lines.OrderBy(l => l.Timestamp).ToList();

        var merged = new List<LyricLine>(sorted.Count);
        foreach (var raw in sorted)
        {
            if (string.IsNullOrWhiteSpace(raw.Text))
                continue;

            var line = raw.IsBackingVocal || IsWrappedInParentheses(raw.Text)
                ? raw with { IsBackingVocal = true }
                : raw;

            if (merged.Count > 0)
            {
                var prev = merged[^1];
                double deltaMs = Math.Abs((line.Timestamp - prev.Timestamp).TotalMilliseconds);
                if (deltaMs <= DuplicateTimestampMergeMs &&
                    prev.SecondaryText is null &&
                    line.IsBackingVocal == prev.IsBackingVocal &&
                    line.Words is null &&
                    !string.Equals(prev.Text.Trim(), line.Text.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    merged[^1] = prev with { SecondaryText = line.Text.Trim() };
                    continue;
                }
            }

            merged.Add(line);
        }

        return merged;
    }

    public static int FindActiveIndex(IReadOnlyList<LyricLine> lines, TimeSpan position)
    {
        if (lines.Count == 0 || position < lines[0].Timestamp)
            return -1;

        int lo = 0;
        int hi = lines.Count - 1;
        int best = -1;

        while (lo <= hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (lines[mid].Timestamp <= position)
            {
                best = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return best;
    }

    public static TimeSpan ComputeEffectiveWordEnd(LyricLine line, int wordIndex, TimeSpan? nextLineTimestamp)
    {
        if (line.Words is null || wordIndex < 0 || wordIndex >= line.Words.Count)
            return line.EndTimestamp ?? nextLineTimestamp ?? line.Timestamp;

        var word = line.Words[wordIndex];
        LyricWord? nextWord = wordIndex + 1 < line.Words.Count ? line.Words[wordIndex + 1] : null;
        TimeSpan minEnd = word.Start + TimeSpan.FromMilliseconds(60);

        if (word.End is { } explicitEnd && explicitEnd > word.Start)
        {
            if (nextWord is not null && nextWord.Start > word.Start && explicitEnd > nextWord.Start)
                return nextWord.Start > minEnd ? nextWord.Start : minEnd;
            return explicitEnd > minEnd ? explicitEnd : minEnd;
        }

        TimeSpan fallbackBound;
        if (nextWord is not null && nextWord.Start > word.Start)
            fallbackBound = nextWord.Start;
        else if (line.EndTimestamp is { } lineEnd && lineEnd > word.Start)
            fallbackBound = lineEnd;
        else if (nextLineTimestamp is { } nextLine && nextLine > word.Start)
            fallbackBound = nextLine;
        else
            fallbackBound = word.Start + TimeSpan.FromMilliseconds(1200);

        int syllables = EstimateSyllableCount(word.Text);
        var maxDuration = TimeSpan.FromMilliseconds(300 + syllables * 550);
        var capped = word.Start + maxDuration;
        var chosen = fallbackBound < capped ? fallbackBound : capped;
        return chosen > minEnd ? chosen : minEnd;
    }

    internal static int EstimateSyllableCount(string? word)
    {
        if (string.IsNullOrWhiteSpace(word))
            return 1;

        int cjkCount = 0;
        bool hasVietnameseSpecific = false;
        int letterCount = 0;
        var vowelGroups = new List<(int Start, int Stop)>();

        for (int i = 0; i < word.Length;)
        {
            char c = word[i];
            if (IsCjkLike(c))
            {
                cjkCount++;
                i++;
                continue;
            }

            if (IsVietnameseSpecificChar(c))
                hasVietnameseSpecific = true;

            if (char.IsLetter(c))
                letterCount++;

            if (IsVowel(c))
            {
                int start = i;
                while (i < word.Length && IsVowel(word[i]))
                {
                    if (IsVietnameseSpecificChar(word[i]))
                        hasVietnameseSpecific = true;
                    letterCount++;
                    i++;
                }
                // Compensate for initial letterCount++
                letterCount--;
                vowelGroups.Add((start, i));
            }
            else
            {
                i++;
            }
        }

        if (cjkCount > 0)
            return Math.Max(1, cjkCount + (hasVietnameseSpecific ? 1 : 0));

        // Vietnamese single-syllable words with diacritics (e.g., "người", "được", "mười").
        if (hasVietnameseSpecific)
            return 1;

        int count = vowelGroups.Count;
        // Silent final 'e' in English (e.g., "make", "time"), excluding "-le" and "-ee".
        if (count > 1 && letterCount > 2)
        {
            var last = vowelGroups[^1];
            if (last.Start == word.Length - 1 &&
                char.ToLowerInvariant(word[last.Start]) == 'e' &&
                last.Start >= 2 &&
                char.ToLowerInvariant(word[last.Start - 1]) != 'l' &&
                !IsVowel(word[last.Start - 1]))
            {
                count--;
            }
        }

        return Math.Max(1, count);
    }

    private static (string CleanText, List<LyricWord> Words, TimeSpan? EndTimestamp) ParseEnhancedLineBody(
        string body,
        TimeSpan lineStart,
        MatchCollection inlineMatches)
    {
        var sb = new StringBuilder(body.Length);
        var words = new List<LyricWord>(inlineMatches.Count + 1);
        TimeSpan? lastTimestamp = null;

        int cursor = 0;
        TimeSpan currentStart = lineStart;
        bool hasPendingStart = inlineMatches[0].Index > 0;

        for (int i = 0; i < inlineMatches.Count; i++)
        {
            var m = inlineMatches[i];
            var tagTime = ParseTimeGroups(m);

            if (m.Index > cursor)
            {
                string rawChunk = body[cursor..m.Index];
                if (hasPendingStart)
                {
                    AppendEnhancedChunk(sb, words, rawChunk, currentStart, tagTime);
                }
                else
                {
                    sb.Append(rawChunk);
                }
            }

            currentStart = tagTime;
            lastTimestamp = tagTime;
            hasPendingStart = true;
            cursor = m.Index + m.Length;
        }

        bool hasTextAfterLastTag = false;
        if (cursor < body.Length)
        {
            string tail = body[cursor..];
            if (!string.IsNullOrWhiteSpace(tail))
            {
                hasTextAfterLastTag = true;
                AppendEnhancedChunk(sb, words, tail, currentStart, endTime: null);
            }
        }

        string cleanText = sb.ToString().TrimEnd();
        // Trim any leading space shift from CharStart if body started with spaces before a tag.
        int leadTrim = 0;
        while (leadTrim < cleanText.Length && char.IsWhiteSpace(cleanText[leadTrim]))
            leadTrim++;
        if (leadTrim > 0)
        {
            cleanText = cleanText[leadTrim..];
            for (int i = 0; i < words.Count; i++)
            {
                var w = words[i];
                words[i] = w with { CharStart = Math.Max(0, w.CharStart - leadTrim) };
            }
        }

        // Clamp CharLength in case trailing whitespace was trimmed.
        for (int i = 0; i < words.Count; i++)
        {
            var w = words[i];
            if (w.CharStart >= cleanText.Length)
            {
                words.RemoveRange(i, words.Count - i);
                break;
            }
            if (w.CharStart + w.CharLength > cleanText.Length)
                words[i] = w with { CharLength = cleanText.Length - w.CharStart };
        }

        TimeSpan? endTs = null;
        if (!hasTextAfterLastTag && words.Count > 0 && lastTimestamp.HasValue && lastTimestamp.Value > lineStart)
            endTs = lastTimestamp.Value;

        return (cleanText, words, endTs);
    }

    private static void AppendEnhancedChunk(
        StringBuilder sb,
        List<LyricWord> words,
        string rawChunk,
        TimeSpan startTime,
        TimeSpan? endTime)
    {
        if (string.IsNullOrEmpty(rawChunk))
            return;

        int charStart = sb.Length;
        sb.Append(rawChunk);

        // Trim leading/trailing whitespace from the word's highlight span while preserving spacing in sb.
        int innerStart = 0;
        while (innerStart < rawChunk.Length && char.IsWhiteSpace(rawChunk[innerStart]))
            innerStart++;
        int innerEnd = rawChunk.Length;
        while (innerEnd > innerStart && char.IsWhiteSpace(rawChunk[innerEnd - 1]))
            innerEnd--;

        if (innerEnd <= innerStart)
            return;

        string tokenText = rawChunk[innerStart..innerEnd];
        words.Add(new LyricWord(
            tokenText,
            charStart + innerStart,
            innerEnd - innerStart,
            startTime,
            endTime is { } e && e > startTime ? e : null));
    }

    private static LyricLine ShiftLine(LyricLine line, TimeSpan delta)
    {
        static TimeSpan ClampZero(TimeSpan ts) => ts < TimeSpan.Zero ? TimeSpan.Zero : ts;

        var shiftedTs = ClampZero(line.Timestamp + delta);
        TimeSpan? shiftedEnd = line.EndTimestamp.HasValue ? ClampZero(line.EndTimestamp.Value + delta) : null;
        IReadOnlyList<LyricWord>? shiftedWords = null;
        if (line.Words is { Count: > 0 })
        {
            var list = new LyricWord[line.Words.Count];
            for (int i = 0; i < line.Words.Count; i++)
            {
                var w = line.Words[i];
                list[i] = w with
                {
                    Start = ClampZero(w.Start + delta),
                    End = w.End.HasValue ? ClampZero(w.End.Value + delta) : null
                };
            }
            shiftedWords = list;
        }

        return line with
        {
            Timestamp = shiftedTs,
            EndTimestamp = shiftedEnd,
            Words = shiftedWords
        };
    }

    private static TimeSpan ParseTimeGroups(Match m)
    {
        int minutes = int.Parse(m.Groups[1].Value);
        int seconds = int.Parse(m.Groups[2].Value);
        int ms = 0;
        if (m.Groups[3].Success)
        {
            var frac = m.Groups[3].Value;
            ms = frac.Length switch
            {
                1 => int.Parse(frac) * 100,
                2 => int.Parse(frac) * 10,
                _ => int.Parse(frac[..3])
            };
        }
        return new TimeSpan(0, 0, minutes, seconds, ms);
    }

    private static bool IsWrappedInParentheses(string text)
    {
        var t = text.Trim();
        return t.Length >= 2 &&
               ((t[0] == '(' && t[^1] == ')') || (t[0] == '（' && t[^1] == '）'));
    }

    private static bool IsCjkLike(char c) =>
        (c >= 0x3040 && c <= 0x30FF) ||
        (c >= 0x3400 && c <= 0x9FFF) ||
        (c >= 0xAC00 && c <= 0xD7AF) ||
        (c >= 0xF900 && c <= 0xFAFF);

    private static bool IsVietnameseSpecificChar(char c)
    {
        char lo = char.ToLowerInvariant(c);
        return lo == 'đ' ||
               lo is 'ă' or 'â' or 'ê' or 'ô' or 'ơ' or 'ư' or 'ĩ' or 'ũ' ||
               (lo >= 0x1EA0 && lo <= 0x1EF9);
    }

    private static bool IsVowel(char c)
    {
        char lo = char.ToLowerInvariant(c);
        return lo is 'a' or 'e' or 'i' or 'o' or 'u' or 'y'
            or 'а' or 'е' or 'ё' or 'и' or 'о' or 'у' or 'ы' or 'э' or 'ю' or 'я'
            || (lo >= 0x00E0 && lo <= 0x00E6)
            || (lo >= 0x00E8 && lo <= 0x00EF)
            || (lo >= 0x00F2 && lo <= 0x00F6)
            || (lo >= 0x00F9 && lo <= 0x00FD)
            || lo == 0x00FF
            || (lo >= 0x0102 && lo <= 0x0103)
            || (lo >= 0x0128 && lo <= 0x0129)
            || (lo >= 0x0168 && lo <= 0x0169)
            || (lo >= 0x01A0 && lo <= 0x01A1)
            || (lo >= 0x01AF && lo <= 0x01B0)
            || (lo >= 0x1EA0 && lo <= 0x1EF9);
    }
}
