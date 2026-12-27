using FloatingIsland.Core.Notch;
using Xunit;

namespace FloatingIsland.Tests.Notch;

public sealed class BatteryPopoverPolicyTests
{
    [Fact]
    public void HoverGraceTracker_CancelsCollapseWhenReenteringWithin400ms_CollapsesAfter400ms()
    {
        var tracker = new BatteryPopoverHoverGraceTracker(TimeSpan.FromMilliseconds(400));
        var t0 = new DateTimeOffset(2026, 12, 27, 2, 0, 0, TimeSpan.Zero);

        Assert.False(tracker.Evaluate(isInsideCombinedBounds: true, t0));
        Assert.False(tracker.Evaluate(isInsideCombinedBounds: false, t0.AddMilliseconds(10)));
        Assert.False(tracker.Evaluate(isInsideCombinedBounds: false, t0.AddMilliseconds(350)));

        // Re-entering cancels collapse
        Assert.False(tracker.Evaluate(isInsideCombinedBounds: true, t0.AddMilliseconds(380)));
        Assert.False(tracker.Evaluate(isInsideCombinedBounds: false, t0.AddMilliseconds(400)));
        Assert.False(tracker.Evaluate(isInsideCombinedBounds: false, t0.AddMilliseconds(799)));

        // At 400 ms since latest leave -> collapse
        Assert.True(tracker.Evaluate(isInsideCombinedBounds: false, t0.AddMilliseconds(800)));
    }

    [Fact]
    public void EvaluateIslandClickDismiss_InsidePopoverIsNone_BatteryButtonIsToggle_OtherIsCloseAndPassThrough()
    {
        Assert.Equal(BatteryPopoverClickAction.None,
            BatteryPopoverPolicy.EvaluateIslandClickDismiss(isPopoverOpen: false, hitInsidePopover: false, hitBatteryButton: false));
        Assert.Equal(BatteryPopoverClickAction.None,
            BatteryPopoverPolicy.EvaluateIslandClickDismiss(isPopoverOpen: true, hitInsidePopover: true, hitBatteryButton: false));
        Assert.Equal(BatteryPopoverClickAction.ToggleButton,
            BatteryPopoverPolicy.EvaluateIslandClickDismiss(isPopoverOpen: true, hitInsidePopover: false, hitBatteryButton: true));
        Assert.Equal(BatteryPopoverClickAction.CloseAndPassThrough,
            BatteryPopoverPolicy.EvaluateIslandClickDismiss(isPopoverOpen: true, hitInsidePopover: false, hitBatteryButton: false));
    }

    [Fact]
    public void ComputeCombinedKeepOpenRect_IncludesBridgeGapBetweenButtonAndPopover()
    {
        var shell = new LogicalRect(40, 0, 620, 264);
        var button = new LogicalRect(580, 18, 32, 32);
        var popover = new LogicalRect(252, 62, 392, 180);

        var combined = BatteryPopoverPolicy.ComputeCombinedKeepOpenRect(shell, popover, button);

        // Bridge point halfway between button bottom (50) and popover top (62)
        Assert.True(combined.Contains(596, 56));
        Assert.True(combined.Contains(300, 150));
        Assert.True(combined.Contains(60, 40));
    }

    [Fact]
    public void ComputeKeepOpenRegion_ExcludesEmptyAreaUnderLeftHalfOfNarrowTab()
    {
        var shell = new LogicalRect(40, 0, 620, 264);
        var button = new LogicalRect(580, 18, 32, 32);
        var popover = new LogicalRect(252, 62, 392, 328);

        var region = BatteryPopoverPolicy.ComputeKeepOpenRegion(shell, popover, button);

        Assert.True(region.Contains(60, 40));     // Inside shell
        Assert.True(region.Contains(596, 56));    // Inside bridge
        Assert.True(region.Contains(300, 300));   // Inside popover
        Assert.False(region.Contains(100, 300));  // Empty corner below left half of shell
        Assert.True(region.BoundingRect.Contains(100, 300));
    }
}
