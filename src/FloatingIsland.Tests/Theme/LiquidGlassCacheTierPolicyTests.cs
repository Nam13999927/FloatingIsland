using FloatingIsland.Core.Theme;

namespace FloatingIsland.Tests.Theme;

public sealed class LiquidGlassCacheTierPolicyTests
{
    [Fact]
    public void StartsExpanded_AndWaitsFull5SecondsBeforeShrinkingToTight()
    {
        var policy = new LiquidGlassCacheTierPolicy();
        Assert.Equal(LiquidGlassCacheTier.Expanded, policy.CurrentTier);

        Assert.Equal(LiquidGlassCacheTier.Expanded, policy.Evaluate(true, TimeSpan.Zero, out bool shrunk0));
        Assert.False(shrunk0);

        Assert.Equal(LiquidGlassCacheTier.Expanded, policy.Evaluate(true, TimeSpan.FromMilliseconds(4999), out bool shrunk4999));
        Assert.False(shrunk4999);

        Assert.Equal(LiquidGlassCacheTier.Tight, policy.Evaluate(true, TimeSpan.FromMilliseconds(5000), out bool shrunk5000));
        Assert.True(shrunk5000);
        Assert.Equal(LiquidGlassCacheTier.Tight, policy.CurrentTier);

        Assert.Equal(LiquidGlassCacheTier.Tight, policy.Evaluate(true, TimeSpan.FromMilliseconds(6000), out bool shrunk6000));
        Assert.False(shrunk6000);
    }

    [Fact]
    public void PromoteToExpanded_IsImmediate()
    {
        var policy = new LiquidGlassCacheTierPolicy();
        policy.Evaluate(true, TimeSpan.Zero, out _);
        policy.Evaluate(true, TimeSpan.FromSeconds(5), out bool shrunk);
        Assert.True(shrunk);

        Assert.Equal(LiquidGlassCacheTier.Expanded, policy.Evaluate(false, TimeSpan.FromSeconds(6), out bool shrunkAfter));
        Assert.False(shrunkAfter);
        Assert.Equal(LiquidGlassCacheTier.Expanded, policy.CurrentTier);
    }

    [Fact]
    public void InterruptionBefore5Seconds_ResetsHysteresisTimer()
    {
        var policy = new LiquidGlassCacheTierPolicy();
        Assert.Equal(LiquidGlassCacheTier.Expanded, policy.Evaluate(true, TimeSpan.Zero, out _));
        Assert.Equal(LiquidGlassCacheTier.Expanded, policy.Evaluate(true, TimeSpan.FromSeconds(4), out _));
        Assert.Equal(LiquidGlassCacheTier.Expanded, policy.Evaluate(false, TimeSpan.FromMilliseconds(4500), out _));
        Assert.Equal(LiquidGlassCacheTier.Expanded, policy.Evaluate(true, TimeSpan.FromSeconds(5), out _));
        Assert.Equal(LiquidGlassCacheTier.Expanded, policy.Evaluate(true, TimeSpan.FromMilliseconds(9999), out bool shrunkEarly));
        Assert.False(shrunkEarly);
        Assert.Equal(LiquidGlassCacheTier.Tight, policy.Evaluate(true, TimeSpan.FromSeconds(10), out bool shrunkNow));
        Assert.True(shrunkNow);
    }

    [Fact]
    public void Reset_RestoresExpandedAndClearsTimer()
    {
        var policy = new LiquidGlassCacheTierPolicy();
        policy.Evaluate(true, TimeSpan.Zero, out _);
        policy.Evaluate(true, TimeSpan.FromSeconds(5), out _);
        Assert.Equal(LiquidGlassCacheTier.Tight, policy.CurrentTier);

        policy.Reset();
        Assert.Equal(LiquidGlassCacheTier.Expanded, policy.CurrentTier);
        Assert.Equal(LiquidGlassCacheTier.Expanded, policy.Evaluate(true, TimeSpan.FromSeconds(6), out bool shrunk));
        Assert.False(shrunk);
    }
}
