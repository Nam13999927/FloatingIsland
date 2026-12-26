namespace FloatingIsland.Core.Notch;

public readonly record struct LogicalRect(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;

    public bool Contains(double x, double y) =>
        x >= Left && x <= Right && y >= Top && y <= Bottom;

    public LogicalRect Union(LogicalRect other)
    {
        double left = Math.Min(Left, other.Left);
        double top = Math.Min(Top, other.Top);
        double right = Math.Max(Right, other.Right);
        double bottom = Math.Max(Bottom, other.Bottom);
        return new LogicalRect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    public LogicalRect Expand(double left, double top, double right, double bottom) =>
        new(Left - left, Top - top, Math.Max(0, Width + left + right), Math.Max(0, Height + top + bottom));
}

public sealed record IslandPointerInput(
    double CursorCanvasDipX,
    double CursorCanvasDipY,
    double CanvasWidthDip,
    NotchVisualState CurrentState,
    LogicalRect CurrentShellRect,
    LogicalRect TargetShellRect,
    bool IsWindowMovingOrResizing,
    bool IsKeepOpenLocked,
    LogicalRect? SatelliteHitRect = null,
    LogicalRect? TopTriggerStripRect = null,
    LogicalRect? PopoverHitRect = null);

public sealed class IslandPointerTracker
{
    private readonly TimeSpan _autoHiddenDwell;
    private readonly TimeSpan _pillHoverDwell;
    private DateTimeOffset? _autoHiddenEnterUtc;
    private DateTimeOffset? _pillHoverEnterUtc;
    private bool _suppressHoverUntilExit;

    public IslandPointerTracker(TimeSpan? autoHiddenDwell = null, TimeSpan? pillHoverDwell = null)
    {
        _autoHiddenDwell = autoHiddenDwell ?? TimeSpan.FromMilliseconds(120);
        _pillHoverDwell = pillHoverDwell ?? TimeSpan.Zero;
    }

    public void SuppressHoverUntilExit()
    {
        _suppressHoverUntilExit = true;
        _autoHiddenEnterUtc = null;
        _pillHoverEnterUtc = null;
    }

    public bool Evaluate(IslandPointerInput input, DateTimeOffset now)
    {
        if (input.IsWindowMovingOrResizing)
        {
            _autoHiddenEnterUtc = null;
            _pillHoverEnterUtc = null;
            _suppressHoverUntilExit = false;
            return false;
        }

        if (input.IsKeepOpenLocked)
        {
            _autoHiddenEnterUtc = null;
            _pillHoverEnterUtc = null;
            _suppressHoverUntilExit = false;
            return input.CurrentState is NotchVisualState.Expanded
                or NotchVisualState.DropToSend
                or NotchVisualState.IncomingApproval
                or NotchVisualState.QrShare
                or NotchVisualState.CaptureResult;
        }

        double x = input.CursorCanvasDipX;
        double y = input.CursorCanvasDipY;

        if (input.CurrentState == NotchVisualState.AutoHidden)
        {
            _pillHoverEnterUtc = null;
            double centerX = input.CanvasWidthDip / 2.0;
            var triggerStrip = input.TopTriggerStripRect ?? new LogicalRect(centerX - 110.0, 0.0, 220.0, 4.0);
            bool inSatelliteStrip = input.SatelliteHitRect is { Width: > 0, Height: > 0 } sat && sat.Contains(x, y);
            if (!triggerStrip.Contains(x, y) && !inSatelliteStrip)
            {
                _autoHiddenEnterUtc = null;
                _suppressHoverUntilExit = false;
                return false;
            }

            if (_suppressHoverUntilExit)
                return false;

            if (_autoHiddenEnterUtc is null)
            {
                _autoHiddenEnterUtc = now;
                return false;
            }

            return (now - _autoHiddenEnterUtc.Value) >= _autoHiddenDwell;
        }

        _autoHiddenEnterUtc = null;

        if (input.CurrentState is NotchVisualState.Expanded or NotchVisualState.DropToSend or NotchVisualState.IncomingApproval or NotchVisualState.QrShare or NotchVisualState.CaptureResult)
        {
            _pillHoverEnterUtc = null;
            var union = input.CurrentShellRect.Union(input.TargetShellRect);
            if (input.PopoverHitRect is { Width: > 0, Height: > 0 } pop)
                union = union.Union(pop);
            double left = union.Left - 14.0;
            double right = union.Right + 14.0;
            double bottom = union.Bottom + 14.0;
            // Top edge locked to Y = 0 so ceiling hover (including Pill mode TopOffset > 0) never drops out
            var keepOpenRect = new LogicalRect(left, 0.0, Math.Max(0, right - left), Math.Max(0, bottom));
            bool inside = keepOpenRect.Contains(x, y);
            if (_suppressHoverUntilExit)
            {
                if (!inside)
                    _suppressHoverUntilExit = false;
                return false;
            }
            return inside;
        }

        if (input.CurrentState is NotchVisualState.FullPill or NotchVisualState.UltraThinStrip)
        {
            if (input.SatelliteHitRect is { } satRect && satRect.Contains(x, y))
            {
                _pillHoverEnterUtc = null;
                return false;
            }

            var union = input.CurrentShellRect.Union(input.TargetShellRect);
            double left = union.Left - 6.0;
            double right = union.Right + 6.0;
            double bottom = union.Bottom + 6.0;
            // Top edge locked to Y = 0 even when Floating Pill floats below Y = 0
            var triggerRect = new LogicalRect(left, 0.0, Math.Max(0, right - left), Math.Max(0, bottom));
            bool inside = triggerRect.Contains(x, y);
            if (!inside)
            {
                _pillHoverEnterUtc = null;
                _suppressHoverUntilExit = false;
                return false;
            }
            if (_suppressHoverUntilExit)
            {
                _pillHoverEnterUtc = null;
                return false;
            }
            if (_pillHoverDwell <= TimeSpan.Zero)
                return true;

            _pillHoverEnterUtc ??= now;
            return (now - _pillHoverEnterUtc.Value) >= _pillHoverDwell;
        }

        _pillHoverEnterUtc = null;
        return false;
    }

    public static (double CanvasDipX, double CanvasDipY) ScreenPixelsToCanvasDip(
        int cursorPxX,
        int cursorPxY,
        int monitorLeftPx,
        int monitorTopPx,
        int monitorWidthPx,
        double dpiScale,
        double canvasWidthDip)
    {
        double scale = dpiScale > 0 ? dpiScale : 1.0;
        double monitorWidthDip = monitorWidthPx / scale;
        double canvasLeftInMonitorDip = (monitorWidthDip - canvasWidthDip) / 2.0;

        double dipX = (cursorPxX - monitorLeftPx) / scale - canvasLeftInMonitorDip;
        double dipY = (cursorPxY - monitorTopPx) / scale;
        return (dipX, dipY);
    }

    public static bool IsPointInteractive(
        double canvasDipX,
        double canvasDipY,
        LogicalRect shellRect,
        LogicalRect? topDragStripRect,
        bool isWindowMovingOrResizing,
        LogicalRect? satelliteRect = null,
        LogicalRect? popoverRect = null)
    {
        if (shellRect.Height > 1.0 && shellRect.Contains(canvasDipX, canvasDipY))
            return true;

        if (popoverRect is { Height: > 1.0, Width: > 1.0 } pop && pop.Contains(canvasDipX, canvasDipY))
            return true;

        if (satelliteRect is { Height: > 1.0, Width: > 1.0 } sat && sat.Contains(canvasDipX, canvasDipY))
            return true;

        if (!isWindowMovingOrResizing &&
            topDragStripRect is { Width: > 0.0, Height: > 0.0 } strip &&
            strip.Contains(canvasDipX, canvasDipY))
            return true;

        return false;
    }
}
