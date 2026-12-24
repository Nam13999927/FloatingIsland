namespace FloatingIsland.Core.Notch;

public readonly record struct IslandScaleProfile(double CollapsedScale, double PanelScale);

public static class IslandScaleCalculator
{
    public const double MinScale = 0.75;
    public const double MaxScale = 1.00;
    public const double BaseLayoutWidthDip = 700.0;
    public const double BaseLayoutHeightDip = 460.0;
    public const double CanvasWidthDip = 720.0;
    public const double CanvasHeightDip = 490.0;
    public const double ReferenceCollapsedHeightDip = 1014.0;
    public const double ReferencePanelHeightDip = 1080.0;
    public const double ReferencePanelWidthRatio = 0.36;
    public const double ReferenceExpandedWidthDip = 620.0;
    public const double BaseTopDragStripWidthDip = 220.0;
    public const double MinTopDragStripHeightDip = 3.0;
    public const double SatelliteExitOffsetDip = 12.0;
    public const double SatelliteFadeBandDip = 16.0;

    public static IslandScaleProfile ComputeAutoScales(int monitorWidthPx, int monitorHeightPx, double dpiScale)
    {
        if (monitorWidthPx <= 0 || monitorHeightPx <= 0 || !double.IsFinite(dpiScale) || dpiScale <= 0.0)
            return new IslandScaleProfile(1.0, 1.0);

        double logicalWidth = monitorWidthPx / dpiScale;
        double logicalHeight = monitorHeightPx / dpiScale;

        double collapsed = Math.Clamp(logicalHeight / ReferenceCollapsedHeightDip, MinScale, MaxScale);
        double panelByHeight = logicalHeight / ReferencePanelHeightDip;
        double panelByWidth = (ReferencePanelWidthRatio * logicalWidth) / ReferenceExpandedWidthDip;
        double panel = Math.Clamp(Math.Min(panelByHeight, panelByWidth), MinScale, MaxScale);

        return new IslandScaleProfile(collapsed, panel);
    }

    public static IslandScaleProfile ResolveScales(
        bool autoIslandScale,
        double manualIslandScale,
        int monitorWidthPx,
        int monitorHeightPx,
        double dpiScale)
    {
        if (autoIslandScale)
            return ComputeAutoScales(monitorWidthPx, monitorHeightPx, dpiScale);

        double clamped = double.IsFinite(manualIslandScale)
            ? Math.Clamp(manualIslandScale, MinScale, MaxScale)
            : MaxScale;
        return new IslandScaleProfile(clamped, clamped);
    }

    public static bool UsesPanelScale(NotchVisualState state) =>
        state is NotchVisualState.Expanded or NotchVisualState.DropToSend;

    public static double GetTargetScaleForState(NotchVisualState state, IslandScaleProfile profile) =>
        UsesPanelScale(state) ? profile.PanelScale : profile.CollapsedScale;

    public static bool IsCollapsedDragStripState(NotchVisualState state) =>
        state is NotchVisualState.AutoHidden or NotchVisualState.UltraThinStrip or NotchVisualState.FullPill;

    public static LogicalRect ScaleRectAroundTopCenter(
        LogicalRect rawRect,
        double scale,
        double baseLayoutWidthDip = BaseLayoutWidthDip,
        double canvasWidthDip = CanvasWidthDip)
    {
        double s = double.IsFinite(scale) && scale > 0.0 ? scale : 1.0;
        double baseCenterX = baseLayoutWidthDip / 2.0;
        double canvasCenterX = canvasWidthDip / 2.0;

        double left = canvasCenterX + (rawRect.Left - baseCenterX) * s;
        double top = rawRect.Top * s;
        double width = rawRect.Width * s;
        double height = rawRect.Height * s;
        return new LogicalRect(left, top, width, height);
    }

    public static LogicalRect ComputeTopDragCatchStripRect(
        double collapsedScale,
        double canvasWidthDip = CanvasWidthDip,
        double minHeightDip = MinTopDragStripHeightDip)
    {
        double s = double.IsFinite(collapsedScale) && collapsedScale > 0.0 ? collapsedScale : 1.0;
        double width = BaseTopDragStripWidthDip * s;
        double height = Math.Max(minHeightDip, minHeightDip * s);
        double left = (canvasWidthDip - width) / 2.0;
        return new LogicalRect(left, 0.0, width, height);
    }

    public static double ComputeSatelliteClearanceDip(
        double mainWidthRaw,
        double mainScale,
        double satLeftRaw,
        double collapsedScale,
        double baseLayoutWidthDip = BaseLayoutWidthDip,
        double canvasWidthDip = CanvasWidthDip)
    {
        double baseCenterX = baseLayoutWidthDip / 2.0;
        double canvasCenterX = canvasWidthDip / 2.0;
        double mainScaledRight = canvasCenterX + (Math.Max(0.0, mainWidthRaw) / 2.0) * mainScale;
        double satScaledLeft = canvasCenterX + (satLeftRaw - baseCenterX) * collapsedScale;
        return satScaledLeft - mainScaledRight;
    }

    public static double ComputeSatelliteExitOpacityCap(double clearanceDip, double collapsedScale)
    {
        if (clearanceDip <= 0.0)
            return 0.0;

        double s = double.IsFinite(collapsedScale) && collapsedScale > 0.0 ? collapsedScale : 1.0;
        double fadeBand = SatelliteFadeBandDip * s;
        if (fadeBand <= 0.0 || clearanceDip >= fadeBand)
            return 1.0;

        return Math.Clamp(clearanceDip / fadeBand, 0.0, 1.0);
    }

    public static bool CanRevealSatelliteAfterCollapse(
        double mainWidthRaw,
        double mainScale,
        double satTargetLeftRaw,
        double collapsedScale,
        double gapRaw = PillLayoutMath.SatelliteGap,
        double baseLayoutWidthDip = BaseLayoutWidthDip,
        double canvasWidthDip = CanvasWidthDip)
    {
        double s = double.IsFinite(collapsedScale) && collapsedScale > 0.0 ? collapsedScale : 1.0;
        double clearance = ComputeSatelliteClearanceDip(
            mainWidthRaw, mainScale, satTargetLeftRaw, s, baseLayoutWidthDip, canvasWidthDip);
        return clearance >= gapRaw * 0.5 * s;
    }
}
