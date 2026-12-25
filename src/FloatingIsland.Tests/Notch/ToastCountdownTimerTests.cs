using FloatingIsland.Core.Notch;

namespace FloatingIsland.Tests.Notch;

public sealed class ToastCountdownTimerTests
{
    [Fact]
    public void Tick_PausesWhileHovered_ThenResumesAndExpiresWithoutSticking()
    {
        var timer = new ToastCountdownTimer();
        var t0 = new DateTimeOffset(2026, 12, 25, 2, 0, 0, TimeSpan.Zero);
        timer.Start(TimeSpan.FromMilliseconds(2500), t0);

        Assert.False(timer.Tick(t0.AddMilliseconds(500), isPaused: false));
        Assert.Equal(TimeSpan.FromMilliseconds(2000), timer.Remaining);

        // Hover starts: deduct slice up to hover start, then freeze
        Assert.False(timer.Tick(t0.AddMilliseconds(1000), isPaused: true));
        Assert.Equal(TimeSpan.FromMilliseconds(1500), timer.Remaining);

        // Long hover: remains frozen
        Assert.False(timer.Tick(t0.AddSeconds(10), isPaused: true));
        Assert.Equal(TimeSpan.FromMilliseconds(1500), timer.Remaining);
        Assert.True(timer.IsActive);

        // Unhover: resumes from frozen remaining duration
        Assert.False(timer.Tick(t0.AddSeconds(10).AddMilliseconds(100), isPaused: false));
        Assert.False(timer.Tick(t0.AddSeconds(11).AddMilliseconds(100), isPaused: false));
        Assert.True(timer.Tick(t0.AddSeconds(11).AddMilliseconds(600), isPaused: false));
        Assert.False(timer.IsActive);
    }

    [Fact]
    public void ToastCoalescer_PendingToastExpiresAfter3SecondsDuringInteraction()
    {
        var coalescer = new ToastCoalescer(TimeSpan.FromMilliseconds(600), TimeSpan.FromSeconds(3));
        var t0 = new DateTimeOffset(2026, 12, 25, 2, 0, 0, TimeSpan.Zero);

        var buffered = coalescer.Push("Copied text", "12 chars", "Copy", TimeSpan.FromSeconds(2.5),
            isInterruptive: false, isUserInteracting: true, t0);
        Assert.True(buffered.Buffered);

        // After > 3s of continuous interaction, pending toast is silently dropped
        Assert.Null(coalescer.TryPromotePending(t0.AddMilliseconds(3500), isUserInteracting: false));
        Assert.False(coalescer.HasPending);
    }

    [Fact]
    public void ShouldSuppressFullPillHoverExpand_SuppressesAllToastsInFullPillOnly()
    {
        Assert.True(PillLayoutMath.ShouldSuppressFullPillHoverExpand(
            NotchVisualState.FullPill, OuterPillMode.TransientToast, isMicInUse: false, isCameraInUse: false));
        Assert.True(PillLayoutMath.ShouldSuppressFullPillHoverExpand(
            NotchVisualState.FullPill, OuterPillMode.Recording, isMicInUse: false, isCameraInUse: false));
        Assert.False(PillLayoutMath.ShouldSuppressFullPillHoverExpand(
            NotchVisualState.Expanded, OuterPillMode.TransientToast, isMicInUse: false, isCameraInUse: false));
        Assert.False(PillLayoutMath.ShouldSuppressFullPillHoverExpand(
            NotchVisualState.FullPill, OuterPillMode.Media, isMicInUse: false, isCameraInUse: false));
    }
}
