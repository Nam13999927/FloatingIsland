namespace FloatingIsland.Core.Notch;

public enum BatteryPopoverClickAction
{
    None,
    ToggleButton,
    CloseAndPassThrough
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

    public static LogicalRect ComputeCombinedKeepOpenRect(
        LogicalRect shellRect,
        LogicalRect popoverRect,
        LogicalRect batteryButtonRect)
    {
        var bridge = new LogicalRect(
            Left: Math.Min(batteryButtonRect.Left, popoverRect.Left),
            Top: Math.Min(batteryButtonRect.Bottom, popoverRect.Top),
            Width: Math.Max(batteryButtonRect.Right, popoverRect.Right) - Math.Min(batteryButtonRect.Left, popoverRect.Left),
            Height: Math.Max(0.0, Math.Max(batteryButtonRect.Bottom, popoverRect.Top) - Math.Min(batteryButtonRect.Bottom, popoverRect.Top)));

        var combined = shellRect.Union(popoverRect).Union(batteryButtonRect);
        if (bridge.Width > 0 && bridge.Height > 0)
            combined = combined.Union(bridge);
        return combined;
    }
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
