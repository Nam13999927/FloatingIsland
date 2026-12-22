using System.Text.RegularExpressions;

namespace FloatingIsland.Core.Media;

public sealed record LyricLine(TimeSpan Timestamp, string Text);

public static partial class LrcParser
{
    [GeneratedRegex(@"\[(\d{1,2}):(\d{2})(?:\.(\d{1,3}))?\]")]
    private static partial Regex TimestampRegex();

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

                timestamps.Add(new TimeSpan(0, 0, minutes, seconds, ms));
                textStart = m.Index + m.Length;
            }

            if (timestamps.Count == 0)
                continue;

            string text = rawLine[textStart..].Trim();
            if (string.IsNullOrWhiteSpace(text))
                continue;

            foreach (var ts in timestamps)
                result.Add(new LyricLine(ts, text));
        }

        if (offset != TimeSpan.Zero)
        {
            for (int i = 0; i < result.Count; i++)
            {
                var shifted = result[i].Timestamp - offset;
                if (shifted < TimeSpan.Zero)
                    shifted = TimeSpan.Zero;
                result[i] = new LyricLine(shifted, result[i].Text);
            }
        }

        result.Sort((a, b) => a.Timestamp.CompareTo(b.Timestamp));
        return result;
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
}
