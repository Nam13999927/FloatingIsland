namespace FloatingIsland.Core.Media;

public enum PillLyricPhase
{
    Intro,
    ActiveLine,
    Interlude
}

public readonly record struct PillLyricState(
    PillLyricPhase Phase,
    int ActiveLineIndex,
    double InterludeProgress,
    double InterludeFade = 1.0);

public static class PillLyricMath
{
    public const double DefaultInterludeGapThresholdMs = 5000.0;
    public const double InterludeEnterDelayMs = 400.0;
    public const double InterludeExitLeadMs = 150.0;
    public const double RealWordUnsungOpacity = 0.42;
    public const double DefaultEstimatedUnsungOpacity = 0.62;
    public const double MinEstimatedUnsungOpacity = 0.58;
    public const double MaxEstimatedUnsungOpacity = 0.78;
    public const double DefaultFocalRatio = 0.40;

    public static IReadOnlyList<int> GetDisplayLineIndices(IReadOnlyList<LyricLine>? lines)
    {
        if (lines is null || lines.Count == 0)
            return Array.Empty<int>();

        var primary = new List<int>(lines.Count);
        for (int i = 0; i < lines.Count; i++)
        {
            if (!lines[i].IsBackingVocal)
                primary.Add(i);
        }

        if (primary.Count > 0)
            return primary;

        var fallback = new List<int>(lines.Count);
        for (int i = 0; i < lines.Count; i++)
            fallback.Add(i);
        return fallback;
    }

    public static double GetEffectiveLineEndMs(LyricLine line, TimeSpan? nextTimestamp)
    {
        if (line.EndTimestamp.HasValue && line.EndTimestamp.Value > line.Timestamp)
            return line.EndTimestamp.Value.TotalMilliseconds;

        if (line.Words is { Count: > 0 })
        {
            var last = line.Words[line.Words.Count - 1];
            return (last.End ?? (last.Start + TimeSpan.FromMilliseconds(400))).TotalMilliseconds;
        }

        if (nextTimestamp.HasValue && nextTimestamp.Value > line.Timestamp)
            return Math.Min(line.Timestamp.TotalMilliseconds + 4000.0, nextTimestamp.Value.TotalMilliseconds);

        return line.Timestamp.TotalMilliseconds + 4000.0;
    }

    public static PillLyricState EvaluateState(
        IReadOnlyList<LyricLine>? lines,
        double positionMs,
        double interludeGapThresholdMs = DefaultInterludeGapThresholdMs)
    {
        var displayIndices = GetDisplayLineIndices(lines);
        return EvaluateState(lines, displayIndices, positionMs, interludeGapThresholdMs);
    }

    public static PillLyricState EvaluateState(
        IReadOnlyList<LyricLine>? lines,
        IReadOnlyList<int> displayIndices,
        double positionMs,
        double interludeGapThresholdMs = DefaultInterludeGapThresholdMs)
    {
        if (lines is null || displayIndices.Count == 0)
            return new PillLyricState(PillLyricPhase.Intro, -1, 0.0);

        var firstLine = lines[displayIndices[0]];
        if (positionMs < firstLine.Timestamp.TotalMilliseconds)
            return new PillLyricState(PillLyricPhase.Intro, -1, 0.0);

        int d = 0;
        for (int i = 1; i < displayIndices.Count; i++)
        {
            if (lines[displayIndices[i]].Timestamp.TotalMilliseconds <= positionMs)
                d = i;
            else
                break;
        }

        int activeIdx = displayIndices[d];
        if (d + 1 < displayIndices.Count)
        {
            var nextLine = lines[displayIndices[d + 1]];
            double lineEndMs = GetEffectiveLineEndMs(lines[activeIdx], nextLine.Timestamp);
            double nextStartMs = nextLine.Timestamp.TotalMilliseconds;
            if (nextStartMs - lineEndMs > interludeGapThresholdMs)
            {
                double interludeStart = lineEndMs + InterludeEnterDelayMs;
                if (positionMs >= interludeStart && positionMs < nextStartMs && nextStartMs > interludeStart)
                {
                    double progress = Math.Clamp((positionMs - interludeStart) / (nextStartMs - interludeStart), 0.0, 1.0);
                    double remainingMs = nextStartMs - positionMs;
                    double fade = remainingMs < InterludeExitLeadMs
                        ? Math.Clamp(remainingMs / InterludeExitLeadMs, 0.0, 1.0)
                        : 1.0;
                    return new PillLyricState(PillLyricPhase.Interlude, activeIdx, progress, fade);
                }
            }
        }

        return new PillLyricState(PillLyricPhase.ActiveLine, activeIdx, 0.0);
    }

    public static double ComputeTargetPanX(
        double activeWordCenterX,
        double lineWidth,
        double viewportWidth,
        double focalRatio = DefaultFocalRatio)
    {
        if (viewportWidth <= 0.0 || lineWidth <= viewportWidth)
            return 0.0;

        return Math.Clamp(activeWordCenterX - viewportWidth * focalRatio, 0.0, lineWidth - viewportWidth);
    }

    public static (bool FadeLeft, bool FadeRight) ResolveEdgeFade(
        double panX,
        double lineWidth,
        double viewportWidth,
        double epsilon = 1.0)
    {
        if (viewportWidth <= 0.0 || lineWidth <= viewportWidth + epsilon)
            return (false, false);

        double maxPan = lineWidth - viewportWidth;
        return (panX > epsilon, panX < maxPan - epsilon);
    }

    public static double ComputeWordOpacity(
        double wordStartMs,
        double wordEndMs,
        double positionMs,
        bool isRealWordSync,
        bool enableEstimatedSweep,
        bool reducedMotion,
        double estimatedUnsungOpacity = DefaultEstimatedUnsungOpacity)
    {
        if (reducedMotion || (!isRealWordSync && !enableEstimatedSweep))
            return 1.0;

        double unsung = isRealWordSync
            ? RealWordUnsungOpacity
            : Math.Clamp(estimatedUnsungOpacity, MinEstimatedUnsungOpacity, MaxEstimatedUnsungOpacity);

        if (positionMs <= wordStartMs)
            return unsung;

        if (positionMs >= wordEndMs)
            return 1.0;

        double t = Math.Clamp((positionMs - wordStartMs) / Math.Max(1.0, wordEndMs - wordStartMs), 0.0, 1.0);
        double smooth = t * t * (3.0 - 2.0 * t);
        return unsung + (1.0 - unsung) * smooth;
    }

    public static bool ShouldActivatePillLyrics(
        bool showLyricsOnPill,
        bool lyricsSyncEnabled,
        bool isPillHostVisible,
        bool isPlaying,
        bool hasSession,
        bool hasSyncedLyrics) =>
        showLyricsOnPill &&
        lyricsSyncEnabled &&
        isPillHostVisible &&
        isPlaying &&
        hasSession &&
        hasSyncedLyrics;
}
