using FloatingIsland.Core.Notch;

namespace FloatingIsland.Tests.Notch;

public sealed class IdleCompactingGcPolicyTests
{
    private static readonly TimeSpan EligibleQuiet = TimeSpan.FromSeconds(45);
    private const long EligibleHeap = IdleCompactingGcPolicy.HeapThresholdBytes + 1;

    [Fact]
    public void Evaluate_ReturnsNone_WhenGuardBlocks()
    {
        var now = TimeSpan.FromMinutes(10);

        Assert.Equal(IdleGcAction.None, IdleCompactingGcPolicy.Evaluate(
            isShuttingDown: true, isBusy: false, isRecording: false, EligibleQuiet, EligibleHeap, now, null));

        Assert.Equal(IdleGcAction.None, IdleCompactingGcPolicy.Evaluate(
            isShuttingDown: false, isBusy: true, isRecording: false, EligibleQuiet, EligibleHeap, now, null));

        Assert.Equal(IdleGcAction.None, IdleCompactingGcPolicy.Evaluate(
            isShuttingDown: false, isBusy: false, isRecording: true, EligibleQuiet, EligibleHeap, now, null));

        Assert.Equal(IdleGcAction.None, IdleCompactingGcPolicy.Evaluate(
            isShuttingDown: false, isBusy: false, isRecording: false, TimeSpan.FromMilliseconds(44999), EligibleHeap, now, null));

        Assert.Equal(IdleGcAction.None, IdleCompactingGcPolicy.Evaluate(
            isShuttingDown: false, isBusy: false, isRecording: false, EligibleQuiet, IdleCompactingGcPolicy.HeapThresholdBytes, now, null));
    }

    [Fact]
    public void Evaluate_FirstEligibleRun_ReturnsCompactingFull()
    {
        var action = IdleCompactingGcPolicy.Evaluate(
            isShuttingDown: false,
            isBusy: false,
            isRecording: false,
            quietDuration: EligibleQuiet,
            totalMemoryBytes: EligibleHeap,
            now: TimeSpan.FromMinutes(2),
            lastCompactingGcElapsed: null);

        Assert.Equal(IdleGcAction.CompactingFull, action);
    }

    [Fact]
    public void Evaluate_Within5MinCooldown_ReturnsOptimizedNonCompacting()
    {
        var last = TimeSpan.FromMinutes(2);
        var now = last + TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59);

        var action = IdleCompactingGcPolicy.Evaluate(
            isShuttingDown: false,
            isBusy: false,
            isRecording: false,
            quietDuration: EligibleQuiet,
            totalMemoryBytes: EligibleHeap,
            now: now,
            lastCompactingGcElapsed: last);

        Assert.Equal(IdleGcAction.OptimizedNonCompacting, action);
    }

    [Fact]
    public void Evaluate_AtOrAfter5MinCooldown_ReturnsCompactingFull()
    {
        var last = TimeSpan.FromMinutes(2);
        var now = last + TimeSpan.FromMinutes(5);

        var action = IdleCompactingGcPolicy.Evaluate(
            isShuttingDown: false,
            isBusy: false,
            isRecording: false,
            quietDuration: EligibleQuiet,
            totalMemoryBytes: EligibleHeap,
            now: now,
            lastCompactingGcElapsed: last);

        Assert.Equal(IdleGcAction.CompactingFull, action);
    }
}
