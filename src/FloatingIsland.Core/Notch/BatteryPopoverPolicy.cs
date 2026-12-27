namespace FloatingIsland.Core.Notch;

public enum BatteryPopoverClickAction
{
    None,
    ToggleButton,
    CloseAndPassThrough
}

public readonly record struct BatteryPopoverKeepOpenRegion(
    LogicalRect ShellRect,
    LogicalRect PopoverRect,
    LogicalRect BridgeRect)
{
    public bool Contains(double x, double y) =>
        ShellRect.Contains(x, y)
        || PopoverRect.Contains(x, y)
        || (BridgeRect.Width > 0 && BridgeRect.Height > 0 && BridgeRect.Contains(x, y));

    public LogicalRect BoundingRect
    {
        get
        {
            var combined = ShellRect.Union(PopoverRect);
            if (BridgeRect.Width > 0 && BridgeRect.Height > 0)
                combined = combined.Union(BridgeRect);
            return combined;
        }
    }
}

public static class BatteryPopoverPolicy
{
    public static readonly TimeSpan DefaultHoverGraceDelay = TimeSpan.FromMilliseconds(400);

    public static BatteryPopoverClickAction EvaluateIslandClickDismiss(
        bool isPopoverOpen,
        bool hitInsidePopover,
        bool hitBatteryButton)
    {
        if (!isPopoverOpen || hitInsidePopover)
            return BatteryPopoverClickAction.None;

        return hitBatteryButton
            ? BatteryPopoverClickAction.ToggleButton
            : BatteryPopoverClickAction.CloseAndPassThrough;
    }

    public static BatteryPopoverKeepOpenRegion ComputeKeepOpenRegion(
        LogicalRect shellRect,
        LogicalRect popoverRect,
        LogicalRect batteryButtonRect)
    {
        double left = Math.Min(batteryButtonRect.Left, popoverRect.Left);
        double right = Math.Max(batteryButtonRect.Right, popoverRect.Right);
        double top = Math.Min(batteryButtonRect.Bottom, popoverRect.Top);
        double bottom = Math.Max(batteryButtonRect.Bottom, popoverRect.Top);
        var bridge = new LogicalRect(
            Left: left,
            Top: top,
            Width: Math.Max(0.0, right - left),
            Height: Math.Max(0.0, bottom - top));

        return new BatteryPopoverKeepOpenRegion(shellRect.Union(batteryButtonRect), popoverRect, bridge);
    }

    public static LogicalRect ComputeCombinedKeepOpenRect(
        LogicalRect shellRect,
        LogicalRect popoverRect,
        LogicalRect batteryButtonRect) =>
        ComputeKeepOpenRegion(shellRect, popoverRect, batteryButtonRect).BoundingRect;
}

public sealed class BatteryPopoverHoverGraceTracker
{
    private readonly TimeSpan _graceDelay;
    private DateTimeOffset? _leftBoundsAtUtc;

    public BatteryPopoverHoverGraceTracker(TimeSpan? graceDelay = null)
    {
        _graceDelay = graceDelay ?? BatteryPopoverPolicy.DefaultHoverGraceDelay;
    }

    public void Reset() => _leftBoundsAtUtc = null;

    public bool Evaluate(bool isInsideCombinedBounds, DateTimeOffset now)
    {
        if (isInsideCombinedBounds)
        {
            _leftBoundsAtUtc = null;
            return false;
        }

        _leftBoundsAtUtc ??= now;
        return (now - _leftBoundsAtUtc.Value) >= _graceDelay;
    }
}
