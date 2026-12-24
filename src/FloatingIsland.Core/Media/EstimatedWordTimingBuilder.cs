namespace FloatingIsland.Core.Media;

public sealed record EstimatedWordSpan(
    string Text,
    double StartMs,
    double EndMs,
    bool PrecededBySpace);

public sealed record EstimatedLineTiming(
    IReadOnlyList<EstimatedWordSpan> Words,
    double SyllablesPerSecond,
    bool ShouldSweep);

/// <summary>
/// Builds syllable-weighted, pace-learned soft word timing for line-only LRC tracks.
/// Preserves Vietnamese diacritics intact, adds pause weights for punctuation and
/// held final words, and caps sung duration >= 120ms before the next line.
/// </summary>
public static class EstimatedWordTimingBuilder
{
    public const double MinLineGapForPaceSec = 0.4;
    public const double MaxLineGapForPaceSec = 10.0;
    public const double DefaultPaceSecPerSyllable = 0.28;
    public const double MinPaceSecPerSyllable = 0.12;
    public const double MaxPaceSecPerSyllable = 0.65;
    public const double MinTrailingClearanceMs = 120.0;
    public const double MinSweepDurationMs = 220.0;
    public const double DefaultLastLineWindowMs = 6000.0;
    public const double CommaPauseWeight = 0.35;
    public const double SentencePauseWeight = 0.60;
    public const double HeldLastWordWeight = 0.50;

    public static IReadOnlyList<EstimatedLineTiming> Build(IReadOnlyList<LyricLine> lines)
    {
        if (lines.Count == 0)
            return Array.Empty<EstimatedLineTiming>();

        var tokenized = new List<(List<(string Text, bool PrecededBySpace, double Weight, int Syllables)> Tokens, double TotalWeight, int TotalSyllables)>(lines.Count);
        for (int i = 0; i < lines.Count; i++)
        {
            var tokens = Tokenize(lines[i].Text);
            double totalWeight = 0.0;
            int totalSyllables = 0;
            for (int t = 0; t < tokens.Count; t++)
            {
                totalWeight += tokens[t].Weight;
                totalSyllables += tokens[t].Syllables;
            }
            tokenized.Add((tokens, totalWeight, totalSyllables));
        }

        double paceSec = LearnMedianPace(lines, tokenized);
        var results = new EstimatedLineTiming[lines.Count];

        for (int i = 0; i < lines.Count; i++)
        {
            var (tokens, totalWeight, totalSyllables) = tokenized[i];
            if (tokens.Count <= 1 || totalWeight <= 0.0)
            {
                results[i] = new EstimatedLineTiming(Array.Empty<EstimatedWordSpan>(), 0.0, ShouldSweep: false);
                continue;
            }

            double startMs = lines[i].Timestamp.TotalMilliseconds;
            double nextGapMs;
            if (i + 1 < lines.Count)
            {
                double rawGap = lines[i + 1].Timestamp.TotalMilliseconds - startMs;
                nextGapMs = Math.Max(180.0, rawGap - MinTrailingClearanceMs);
            }
            else
            {
                nextGapMs = DefaultLastLineWindowMs;
            }

            if (lines[i].EndTimestamp is { } explicitEnd && explicitEnd > lines[i].Timestamp)
            {
                double explicitDur = explicitEnd.TotalMilliseconds - startMs;
                if (explicitDur > 0 && explicitDur < nextGapMs)
                    nextGapMs = explicitDur;
            }

            double sungDurMs = Math.Min(nextGapMs, Math.Max(MinSweepDurationMs, totalWeight * paceSec * 1000.0));
            if (sungDurMs < MinSweepDurationMs)
            {
                results[i] = new EstimatedLineTiming(Array.Empty<EstimatedWordSpan>(), 0.0, ShouldSweep: false);
                continue;
            }

            var spans = new EstimatedWordSpan[tokens.Count];
            double cursorMs = startMs;
            for (int t = 0; t < tokens.Count; t++)
            {
                var tok = tokens[t];
                double durMs = (t == tokens.Count - 1)
                    ? Math.Max(20.0, (startMs + sungDurMs) - cursorMs)
                    : sungDurMs * (tok.Weight / totalWeight);
                double endMs = (t == tokens.Count - 1)
                    ? startMs + sungDurMs
                    : cursorMs + durMs;
                spans[t] = new EstimatedWordSpan(tok.Text, cursorMs, endMs, tok.PrecededBySpace);
                cursorMs = endMs;
            }

            double sylPerSec = totalSyllables / (sungDurMs / 1000.0);
            results[i] = new EstimatedLineTiming(spans, sylPerSec, ShouldSweep: true);
        }

        return results;
    }

    private static double LearnMedianPace(
        IReadOnlyList<LyricLine> lines,
        List<(List<(string Text, bool PrecededBySpace, double Weight, int Syllables)> Tokens, double TotalWeight, int TotalSyllables)> tokenized)
    {
        var samples = new List<double>();
        for (int i = 0; i + 1 < lines.Count; i++)
        {
            double totalWeight = tokenized[i].TotalWeight;
            if (totalWeight <= 0.5)
                continue;

            double gapSec = (lines[i + 1].Timestamp - lines[i].Timestamp).TotalSeconds;
            if (gapSec < MinLineGapForPaceSec || gapSec > MaxLineGapForPaceSec)
                continue;

            double candidate = gapSec / totalWeight;
            if (candidate >= 0.08 && candidate <= 0.85)
                samples.Add(candidate);
        }

        if (samples.Count == 0)
            return DefaultPaceSecPerSyllable;

        samples.Sort();
        int mid = samples.Count / 2;
        double median = (samples.Count % 2 == 1)
            ? samples[mid]
            : (samples[mid - 1] + samples[mid]) * 0.5;
        return Math.Clamp(median, MinPaceSecPerSyllable, MaxPaceSecPerSyllable);
    }

    private static List<(string Text, bool PrecededBySpace, double Weight, int Syllables)> Tokenize(string? text)
    {
        var list = new List<(string Text, bool PrecededBySpace, double Weight, int Syllables)>();
        if (string.IsNullOrWhiteSpace(text))
            return list;

        var rawParts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int p = 0; p < rawParts.Length; p++)
        {
            string part = rawParts[p];
            bool spaceBefore = p > 0;

            if (IsSpacelessCjkRun(part))
            {
                for (int i = 0; i < part.Length; i++)
                {
                    char c = part[i];
                    // Attach trailing CJK punctuation to the previous unit so it never lights alone
                    if (i > 0 && IsTrailingPunctuation(c) && list.Count > 0)
                    {
                        var prev = list[^1];
                        list[^1] = (prev.Text + c, prev.PrecededBySpace, prev.Weight + GetPunctuationBonus(c), prev.Syllables);
                        continue;
                    }
                    double w = 1.0 + GetPunctuationBonus(c);
                    list.Add((c.ToString(), i == 0 && spaceBefore, w, 1));
                }
            }
            else
            {
                int syllables = LrcParser.EstimateSyllableCount(part);
                double bonus = part.Length > 0 ? GetPunctuationBonus(part[^1]) : 0.0;
                list.Add((part, spaceBefore, syllables + bonus, syllables));
            }
        }

        if (list.Count > 0)
        {
            var last = list[^1];
            list[^1] = (last.Text, last.PrecededBySpace, last.Weight + HeldLastWordWeight, last.Syllables);
        }

        return list;
    }

    private static bool IsSpacelessCjkRun(string part)
    {
        if (part.Length <= 1)
            return false;
        int cjkChars = 0;
        for (int i = 0; i < part.Length; i++)
        {
            if (IsCjkChar(part[i]))
                cjkChars++;
        }
        return cjkChars >= 2 && cjkChars >= part.Length / 2;
    }

    private static bool IsCjkChar(char c) =>
        (c >= 0x3040 && c <= 0x30FF) ||
        (c >= 0x3400 && c <= 0x9FFF) ||
        (c >= 0xAC00 && c <= 0xD7AF) ||
        (c >= 0xF900 && c <= 0xFAFF);

    private static bool IsTrailingPunctuation(char c) =>
        c is ',' or ';' or '、' or '，' or '；' or '.' or '?' or '!' or '。' or '？' or '！' or '…';

    private static double GetPunctuationBonus(char c) => c switch
    {
        ',' or ';' or '、' or '，' or '；' => CommaPauseWeight,
        '.' or '?' or '!' or '。' or '？' or '！' or '…' => SentencePauseWeight,
        _ => 0.0
    };
}
