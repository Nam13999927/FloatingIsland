namespace FloatingIsland.Core.Media;

public enum WordWipePhase
{
    Unsung,
    Wiping,
    Sung
}

public readonly record struct WordWipeGradient(
    WordWipePhase Phase,
    double LitEdgeDip,
    double DimEdgeDip);

public readonly record struct WipeTokenSpan(
    double X,
    double Width,
    double StartMs,
    double EndMs);

/// <summary>
/// Computes soft-edge horizontal gradient wipe coordinates and active wavefront tip
/// with C0 continuity across adjacent syllables (gap &lt;= 50ms).
/// </summary>
public static class LyricWordWipeMath
{
    public static WordWipeGradient EvaluateWordWipe(
        double posMs,
        double startMs,
        double endMs,
        double widthDip,
        double featherDip,
        bool connectedLeft,
        bool connectedRight)
    {
        double width = Math.Max(1.0, double.IsFinite(widthDip) ? widthDip : 1.0);
        double feather = Math.Max(1.0, double.IsFinite(featherDip) ? featherDip : 1.0);

        if (!double.IsFinite(posMs) || !double.IsFinite(startMs) || !double.IsFinite(endMs) || endMs <= startMs)
        {
            return posMs <= startMs
                ? new WordWipeGradient(WordWipePhase.Unsung, -feather, 0.0)
                : new WordWipeGradient(WordWipePhase.Sung, width, width + feather);
        }

        double duration = endMs - startMs;
        double leadMs = connectedLeft ? Math.Min(120.0, duration * 0.35) : 0.0;
        double tailMs = connectedRight ? Math.Min(120.0, duration * 0.35) : 0.0;

        if (posMs <= startMs - leadMs)
            return new WordWipeGradient(WordWipePhase.Unsung, -feather, 0.0);

        if (posMs < startMs)
        {
            double u = Math.Clamp((posMs - (startMs - leadMs)) / Math.Max(1e-6, leadMs), 0.0, 1.0);
            double preLitEdge = -feather + (feather * 0.5) * u;
            return new WordWipeGradient(WordWipePhase.Wiping, preLitEdge, preLitEdge + feather);
        }

        if (posMs >= endMs + tailMs)
            return new WordWipeGradient(WordWipePhase.Sung, width, width + feather);

        double startLitEdge = connectedLeft ? -feather * 0.5 : -feather;
        double endLitEdge = connectedRight ? width - feather * 0.5 : width;
        double litEdge;

        if (posMs <= endMs)
        {
            double t = Math.Clamp((posMs - startMs) / duration, 0.0, 1.0);
            litEdge = startLitEdge + (endLitEdge - startLitEdge) * t;
        }
        else
        {
            double u = Math.Clamp((posMs - endMs) / Math.Max(1e-6, tailMs), 0.0, 1.0);
            litEdge = endLitEdge + (width - endLitEdge) * u;
        }

        return new WordWipeGradient(WordWipePhase.Wiping, litEdge, litEdge + feather);
    }

    public static double ComputeActiveWipeTipX(IReadOnlyList<WipeTokenSpan> tokens, double posMs)
    {
        if (tokens.Count == 0)
            return 0.0;

        if (posMs <= tokens[0].StartMs)
            return tokens[0].X;

        for (int i = 0; i < tokens.Count; i++)
        {
            var tok = tokens[i];
            if (posMs <= tok.EndMs)
            {
                double duration = tok.EndMs - tok.StartMs;
                double t = duration > 0.0 ? Math.Clamp((posMs - tok.StartMs) / duration, 0.0, 1.0) : 1.0;
                return tok.X + tok.Width * t;
            }

            if (i + 1 < tokens.Count)
            {
                var next = tokens[i + 1];
                if (posMs < next.StartMs)
                {
                    double gap = next.StartMs - tok.EndMs;
                    double u = gap > 0.0 ? Math.Clamp((posMs - tok.EndMs) / gap, 0.0, 1.0) : 1.0;
                    double fromX = tok.X + tok.Width;
                    return fromX + (next.X - fromX) * u;
                }
            }
        }

        var last = tokens[tokens.Count - 1];
        return last.X + last.Width;
    }
}
