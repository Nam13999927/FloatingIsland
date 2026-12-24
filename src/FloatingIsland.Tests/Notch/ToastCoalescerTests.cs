using FloatingIsland.Core.Notch;

namespace FloatingIsland.Tests.Notch;

public sealed class ToastCoalescerTests
{
    [Fact]
    public void Push_DuplicateActiveToast_CoalescesWithCountAndNoFlicker()
    {
        var coalescer = new ToastCoalescer();
        var t0 = new DateTimeOffset(2026, 12, 24, 1, 0, 0, TimeSpan.Zero);

        var r1 = coalescer.Push("Copied text", "12 chars", "Copy", TimeSpan.FromSeconds(2.5), false, false, t0);
        Assert.True(r1.Accepted);
        Assert.False(r1.Coalesced);
        Assert.Equal("Copied text", r1.DisplayTitle);

        var r2 = coalescer.Push("Copied text", "24 chars", "Copy", TimeSpan.FromSeconds(2.5), false, false, t0.AddMilliseconds(200));
        Assert.True(r2.Accepted);
        Assert.True(r2.Coalesced);
        Assert.Equal("Copied text (×2)", r2.DisplayTitle);
        Assert.Equal("24 chars", r2.Subtitle);

        var r3 = coalescer.Push("copied text", "40 chars", "Copy", TimeSpan.FromSeconds(2.5), false, false, t0.AddMilliseconds(400));
        Assert.True(r3.Accepted);
        Assert.True(r3.Coalesced);
        Assert.Equal("Copied text (×3)", r3.DisplayTitle);
    }

    [Fact]
    public void Push_DifferentToastBeforeMinDisplay_BuffersAndPromotesAfterFloor()
    {
        var coalescer = new ToastCoalescer(TimeSpan.FromMilliseconds(600));
        var t0 = new DateTimeOffset(2026, 12, 24, 1, 0, 0, TimeSpan.Zero);

        coalescer.Push("First", "a", "Copy", TimeSpan.FromSeconds(2), false, false, t0);

        var buffered = coalescer.Push("Second", "b", "Check", TimeSpan.FromSeconds(2), false, false, t0.AddMilliseconds(150));
        Assert.False(buffered.Accepted);
        Assert.True(buffered.Buffered);

        Assert.Null(coalescer.TryPromotePending(t0.AddMilliseconds(500), isUserInteracting: false));

        var promoted = coalescer.TryPromotePending(t0.AddMilliseconds(650), isUserInteracting: false);
        Assert.NotNull(promoted);
        Assert.True(promoted!.Value.Accepted);
        Assert.Equal("Second", promoted.Value.DisplayTitle);
    }

    [Fact]
    public void Push_InterruptiveToast_BypassesMinDisplayAndInteractionSuppression()
    {
        var coalescer = new ToastCoalescer(TimeSpan.FromMilliseconds(600));
        var t0 = new DateTimeOffset(2026, 12, 24, 1, 0, 0, TimeSpan.Zero);

        coalescer.Push("First", "a", "Copy", TimeSpan.FromSeconds(2), false, false, t0);

        var urgent = coalescer.Push("Screenshot copied", "PNG", "Check", TimeSpan.FromSeconds(2.5), isInterruptive: true, isUserInteracting: true, t0.AddMilliseconds(100));
        Assert.True(urgent.Accepted);
        Assert.Equal("Screenshot copied", urgent.DisplayTitle);
    }

    [Fact]
    public void Push_WhileInteracting_SuppressesAndFlushesWhenInteractionEnds()
    {
        var coalescer = new ToastCoalescer(TimeSpan.FromMilliseconds(600), TimeSpan.FromSeconds(3));
        var t0 = new DateTimeOffset(2026, 12, 24, 1, 0, 0, TimeSpan.Zero);

        var suppressed = coalescer.Push("Copied text", "10 chars", "Copy", TimeSpan.FromSeconds(2), false, isUserInteracting: true, t0);
        Assert.False(suppressed.Accepted);
        Assert.True(suppressed.Buffered);
        Assert.Null(coalescer.TryPromotePending(t0.AddMilliseconds(500), isUserInteracting: true));

        var flushed = coalescer.TryPromotePending(t0.AddMilliseconds(800), isUserInteracting: false);
        Assert.NotNull(flushed);
        Assert.Equal("Copied text", flushed!.Value.DisplayTitle);
    }
}
