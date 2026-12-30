namespace FloatingIsland.Core.Theme;

public enum LiquidGlassCacheTier
{
    Expanded,
    Tight
}

/// <summary>
/// Two-tier GPU cache policy for Liquid Glass: promotes immediately to Expanded when
/// active/animating/hovered, and shrinks to Tight only after remaining continuously
/// settled in a collapsed state for <see cref="DefaultShrinkDelay"/> (5s) to prevent thrashing.
/// </summary>
public sealed class LiquidGlassCacheTierPolicy
{
    public static readonly TimeSpan DefaultShrinkDelay = TimeSpan.FromSeconds(5);

    private readonly TimeSpan _shrinkDelay;
    private TimeSpan? _tightRequestedSince;

    public LiquidGlassCacheTier CurrentTier { get; private set; } = LiquidGlassCacheTier.Expanded;

    public LiquidGlassCacheTierPolicy(TimeSpan? shrinkDelay = null)
    {
        _shrinkDelay = shrinkDelay is { } d && d >= TimeSpan.Zero ? d : DefaultShrinkDelay;
    }

    public LiquidGlassCacheTier Evaluate(bool useTightCollapsedCache, TimeSpan now, out bool transitionedToTight)
    {
        transitionedToTight = false;

        if (!useTightCollapsedCache)
        {
            _tightRequestedSince = null;
            CurrentTier = LiquidGlassCacheTier.Expanded;
            return CurrentTier;
        }

        if (CurrentTier == LiquidGlassCacheTier.Tight)
            return CurrentTier;

        _tightRequestedSince ??= now;
        if (now - _tightRequestedSince.Value >= _shrinkDelay)
        {
            CurrentTier = LiquidGlassCacheTier.Tight;
            transitionedToTight = true;
        }

        return CurrentTier;
    }

    public void Reset()
    {
        _tightRequestedSince = null;
        CurrentTier = LiquidGlassCacheTier.Expanded;
    }
}
