using FloatingIsland.Core.Animation;
using FloatingIsland.Core.Config;

namespace FloatingIsland.Core.Theme;

public readonly record struct RectPx(int Left, int Top, int Width, int Height)
{
    public static readonly RectPx Empty = new(0, 0, 0, 0);

    public int Right => Left + Width;
    public int Bottom => Top + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public bool Intersects(RectPx other)
    {
        if (IsEmpty || other.IsEmpty)
            return false;
        return Left < other.Right && Right > other.Left && Top < other.Bottom && Bottom > other.Top;
    }

    public bool Contains(RectPx other)
    {
        if (IsEmpty || other.IsEmpty)
            return false;
        return other.Left >= Left && other.Right <= Right && other.Top >= Top && other.Bottom <= Bottom;
    }
}

public static class LiquidGlassMath
{
    public const int DefaultRoiMarginDip = 24;
    public const int DefaultShadowMarginDip = 36;
    public const double MaxMorphRadiusDip = 22.0;
    public const double DefaultRestingGapDip = 8.0;

    public const double CrystalMinScrim = 0.02;
    public const double CrystalMaxScrim = 0.58;
    public const double SmokyMinScrim = 0.18;
    public const double SmokyMaxScrim = 0.65;

    public static RectPx ComputeCropRoiPx(
        RectPx monitorBoundsPx,
        RectPx mainScreenPx,
        RectPx? satScreenPx,
        double dpiScale,
        int marginDip = DefaultRoiMarginDip)
    {
        if (monitorBoundsPx.IsEmpty || mainScreenPx.IsEmpty)
            return RectPx.Empty;

        double scale = double.IsFinite(dpiScale) && dpiScale > 0.0 ? dpiScale : 1.0;
        int marginPx = Math.Max(0, (int)Math.Round(marginDip * scale));

        int unionLeft = mainScreenPx.Left;
        int unionTop = mainScreenPx.Top;
        int unionRight = mainScreenPx.Right;
        int unionBottom = mainScreenPx.Bottom;

        if (satScreenPx is { IsEmpty: false } sat)
        {
            unionLeft = Math.Min(unionLeft, sat.Left);
            unionTop = Math.Min(unionTop, sat.Top);
            unionRight = Math.Max(unionRight, sat.Right);
            unionBottom = Math.Max(unionBottom, sat.Bottom);
        }

        int localLeft = unionLeft - monitorBoundsPx.Left - marginPx;
        int localTop = unionTop - monitorBoundsPx.Top - marginPx;
        int localRight = unionRight - monitorBoundsPx.Left + marginPx;
        int localBottom = unionBottom - monitorBoundsPx.Top + marginPx;

        int clampedLeft = Math.Clamp(localLeft, 0, monitorBoundsPx.Width);
        int clampedTop = Math.Clamp(localTop, 0, monitorBoundsPx.Height);
        int clampedRight = Math.Clamp(localRight, 0, monitorBoundsPx.Width);
        int clampedBottom = Math.Clamp(localBottom, 0, monitorBoundsPx.Height);

        int w = clampedRight - clampedLeft;
        int h = clampedBottom - clampedTop;
        return w > 0 && h > 0 ? new RectPx(clampedLeft, clampedTop, w, h) : RectPx.Empty;
    }

    public static RectPx ComputeDirtyCanvasRectPx(
        RectPx currentCanvasRect,
        RectPx previousCanvasRect,
        int canvasWidthPx,
        int canvasHeightPx,
        double dpiScale)
    {
        if (canvasWidthPx <= 0 || canvasHeightPx <= 0)
            return RectPx.Empty;

        double scale = double.IsFinite(dpiScale) && dpiScale > 0.0 ? dpiScale : 1.0;
        int extraPx = Math.Max(0, (int)Math.Ceiling((DefaultShadowMarginDip - DefaultRoiMarginDip) * scale));

        RectPx expandedCurrent = RectPx.Empty;
        if (!currentCanvasRect.IsEmpty)
        {
            int l = Math.Clamp(currentCanvasRect.Left - extraPx, 0, canvasWidthPx);
            int t = Math.Clamp(currentCanvasRect.Top - extraPx, 0, canvasHeightPx);
            int r = Math.Clamp(currentCanvasRect.Right + extraPx, 0, canvasWidthPx);
            int b = Math.Clamp(currentCanvasRect.Bottom + extraPx, 0, canvasHeightPx);
            if (r > l && b > t)
                expandedCurrent = new RectPx(l, t, r - l, b - t);
        }

        if (!expandedCurrent.IsEmpty && !previousCanvasRect.IsEmpty)
        {
            int uL = Math.Clamp(Math.Min(expandedCurrent.Left, previousCanvasRect.Left), 0, canvasWidthPx);
            int uT = Math.Clamp(Math.Min(expandedCurrent.Top, previousCanvasRect.Top), 0, canvasHeightPx);
            int uR = Math.Clamp(Math.Max(expandedCurrent.Right, previousCanvasRect.Right), 0, canvasWidthPx);
            int uB = Math.Clamp(Math.Max(expandedCurrent.Bottom, previousCanvasRect.Bottom), 0, canvasHeightPx);
            return uR > uL && uB > uT ? new RectPx(uL, uT, uR - uL, uB - uT) : new RectPx(0, 0, canvasWidthPx, canvasHeightPx);
        }

        return !expandedCurrent.IsEmpty
            ? expandedCurrent
            : !previousCanvasRect.IsEmpty
                ? previousCanvasRect
                : new RectPx(0, 0, canvasWidthPx, canvasHeightPx);
    }

    public static double ComputeAdaptiveScrim(LiquidGlassStyle style, double luminance)
    {
        double l = double.IsFinite(luminance) ? Math.Clamp(luminance, 0.0, 1.0) : 0.0;
        double curved = Math.Pow(l, 1.35);
        return style switch
        {
            LiquidGlassStyle.Smoky => SmokyMinScrim + (SmokyMaxScrim - SmokyMinScrim) * curved,
            _ => CrystalMinScrim + (CrystalMaxScrim - CrystalMinScrim) * curved
        };
    }

    public static double SmoothLuminance(double current, double target, double dtSeconds, double tauSeconds = 0.15)
    {
        double c = double.IsFinite(current) ? Math.Clamp(current, 0.0, 1.0) : 0.0;
        double t = double.IsFinite(target) ? Math.Clamp(target, 0.0, 1.0) : c;
        if (!double.IsFinite(dtSeconds) || dtSeconds <= 0.0)
            return c;
        if (!double.IsFinite(tauSeconds) || tauSeconds <= 0.0)
            return t;

        double alpha = 1.0 - Math.Exp(-dtSeconds / tauSeconds);
        return Math.Clamp(c + (t - c) * alpha, 0.0, 1.0);
    }

    public static double ComputeMorphRadiusDip(
        bool morphingEnabled,
        bool reducedMotion,
        IslandShape shape,
        double satOpacity,
        double gapDip,
        double restingGapDip = DefaultRestingGapDip,
        double minHeightDip = 36.0)
    {
        if (!morphingEnabled || reducedMotion || shape != IslandShape.Pill)
            return 0.0;
        if (!double.IsFinite(satOpacity) || satOpacity <= 0.01)
            return 0.0;
        if (!double.IsFinite(gapDip))
            return 0.0;

        double cutoffGap = Math.Max(1.0, restingGapDip - 0.5);
        if (gapDip >= cutoffGap)
            return 0.0;

        double effectiveH = double.IsFinite(minHeightDip) && minHeightDip > 0.0 ? minHeightDip : 36.0;
        double kMax = Math.Clamp(effectiveH * 0.52, 4.0, MaxMorphRadiusDip);

        double envelope;
        if (gapDip >= 0.0)
        {
            double u = Math.Clamp(1.0 - (gapDip / cutoffGap), 0.0, 1.0);
            envelope = u * u * (3.0 - 2.0 * u);
        }
        else
        {
            double overlapFadeSpan = Math.Clamp(effectiveH * 0.70, 8.0, 26.0);
            double u = Math.Clamp(1.0 - (-gapDip / overlapFadeSpan), 0.0, 1.0);
            envelope = u * u * (3.0 - 2.0 * u);
        }

        double opacityFactor = Math.Clamp(satOpacity * 1.4, 0.0, 1.0);
        return kMax * envelope * opacityFactor;
    }

    public static bool ShouldUseDropletMorphTrajectory(
        IslandTheme theme,
        bool morphingEnabled,
        bool reducedMotion,
        IslandShape shape) =>
        theme == IslandTheme.LiquidGlass &&
        morphingEnabled &&
        !reducedMotion &&
        shape == IslandShape.Pill;

    public static double ComputeDropletContractedWidthDip(double satHeightDip, double satWidthDip, double mainWidthDip)
    {
        double safeSatH = double.IsFinite(satHeightDip) ? Math.Max(4.0, satHeightDip) : 36.0;
        double safeSatW = double.IsFinite(satWidthDip) ? Math.Max(12.0, satWidthDip) : Math.Max(12.0, safeSatH);
        double safeMainW = double.IsFinite(mainWidthDip) ? Math.Max(4.0, mainWidthDip) : 180.0;
        return Math.Clamp(safeSatH, 12.0, Math.Max(12.0, Math.Min(safeSatW, safeMainW * 0.65)));
    }

    public static double ComputeDropletExitTargetHeightDip(
        double currentSatHeightDip,
        double mainRawHeightDip,
        double targetMainHeightDip)
    {
        double safeCurSatH = double.IsFinite(currentSatHeightDip) ? Math.Max(4.0, currentSatHeightDip) : 36.0;
        double safeMainRawH = double.IsFinite(mainRawHeightDip) ? Math.Max(4.0, mainRawHeightDip) : safeCurSatH;
        double safeTargetMainH = double.IsFinite(targetMainHeightDip) && targetMainHeightDip > 0.0
            ? Math.Max(4.0, targetMainHeightDip)
            : safeMainRawH;
        double maxH = Math.Min(safeMainRawH, safeTargetMainH);
        return Math.Clamp(safeCurSatH, 4.0, Math.Max(4.0, maxH));
    }

    public static double ComputeDropletExitTargetTopDip(
        double currentSatTopDip,
        double satHeightDip,
        double mainTopDip,
        double mainHeightDip)
    {
        double safeMainTop = double.IsFinite(mainTopDip) ? mainTopDip : 0.0;
        double safeMainH = double.IsFinite(mainHeightDip) ? Math.Max(0.0, mainHeightDip) : 0.0;
        double safeSatH = double.IsFinite(satHeightDip) ? Math.Max(0.0, satHeightDip) : safeMainH;
        double safeCurSatTop = double.IsFinite(currentSatTopDip) ? currentSatTopDip : safeMainTop;

        if (safeSatH > safeMainH)
            return safeMainTop + (safeMainH - safeSatH) * 0.5;

        double maxTop = safeMainTop + Math.Max(0.0, safeMainH - safeSatH);
        return Math.Clamp(safeCurSatTop, safeMainTop, Math.Max(safeMainTop, maxTop));
    }

    public static double ComputeSatelliteMorphSpawnX(
        double mainRightDip,
        double dropletWidthDip,
        double mainWidthDip = 180.0,
        double mainCornerDip = 18.0) =>
        ComputeDropletTuckedLeftX(mainRightDip, dropletWidthDip, mainWidthDip, mainCornerDip);

    public static double ComputeSatelliteMorphExitX(
        double mainRightDip,
        double dropletWidthDip,
        double mainWidthDip = 180.0,
        double mainCornerDip = 18.0) =>
        ComputeDropletTuckedLeftX(mainRightDip, dropletWidthDip, mainWidthDip, mainCornerDip);

    private static double ComputeDropletTuckedLeftX(
        double mainRightDip,
        double dropletWidthDip,
        double mainWidthDip,
        double mainCornerDip)
    {
        double safeMainRight = double.IsFinite(mainRightDip) ? mainRightDip : 0.0;
        double safeMainW = double.IsFinite(mainWidthDip) ? Math.Max(4.0, mainWidthDip) : 180.0;
        double safeDropletW = double.IsFinite(dropletWidthDip) ? Math.Max(4.0, dropletWidthDip) : 36.0;
        double safeCorner = double.IsFinite(mainCornerDip) ? Math.Max(0.0, mainCornerDip) : 0.0;
        double inset = Math.Min(safeMainW * 0.5, Math.Max(safeDropletW * 0.55, safeCorner));
        double left = safeMainRight - inset - safeDropletW * 0.5;
        double minLeft = safeMainRight - safeMainW;
        double maxLeft = safeMainRight - Math.Min(safeDropletW, safeMainW * 0.5);
        return Math.Clamp(left, minLeft, Math.Max(minLeft, maxLeft));
    }

    public static double ComputeDropletContentVisibility(double gapDip, double satScaledWidthDip)
    {
        if (!double.IsFinite(gapDip))
            return 0.0;

        double safeW = Math.Max(12.0, double.IsFinite(satScaledWidthDip) ? satScaledWidthDip : 36.0);
        double startGap = -safeW * 0.35;
        const double endGap = 2.0;
        double t = Math.Clamp((gapDip - startGap) / Math.Max(1.0, endGap - startGap), 0.0, 1.0);
        return t * t * (3.0 - 2.0 * t);
    }

    public static bool IsSatelliteAbsorbedInMain(
        double mainLeft,
        double mainTop,
        double mainRight,
        double mainBottom,
        double satLeft,
        double satTop,
        double satRight,
        double satBottom,
        double tolerance = 0.75) =>
        satLeft >= mainLeft - tolerance &&
        satRight <= mainRight + tolerance &&
        satTop >= mainTop - tolerance &&
        satBottom <= mainBottom + tolerance;
}

public sealed class LiquidGlassFrameScheduler
{
    public static readonly TimeSpan PassiveVideoFrameInterval = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / 30);

    private TimeSpan? _lastRenderElapsed;
    private DateTimeOffset? _dateTimeOriginUtc;

    public int MonitorRefreshRateHz { get; private set; }
    public int RefreshRateHz { get; private set; }
    public TimeSpan ActiveFrameInterval { get; private set; }

    public LiquidGlassFrameScheduler(int refreshRateHz = DisplayRefreshMath.DefaultHz, int? maxHzCap = null)
    {
        SetRefreshRate(refreshRateHz, maxHzCap);
    }

    public void SetRefreshRate(int refreshRateHz, int? maxHzCap = null)
    {
        int monitorHz = DisplayRefreshMath.NormalizeDisplayHz(refreshRateHz);
        MonitorRefreshRateHz = monitorHz;
        int? normalizedCap = maxHzCap.HasValue ? DisplayRefreshMath.NormalizeDisplayHz(maxHzCap.Value) : null;
        bool isSubNativeCap = normalizedCap.HasValue && normalizedCap.Value < monitorHz;
        RefreshRateHz = isSubNativeCap ? normalizedCap!.Value : monitorHz;
        ActiveFrameInterval = DisplayRefreshMath.ComputeActiveFrameInterval(RefreshRateHz, isSubNativeCap);
    }

    public bool ShouldRenderFrame(
        TimeSpan elapsedNow,
        bool isAnimating,
        bool isHoveredOrExpanded,
        bool hasIntersectingDirtyRect,
        bool isLuminanceSettled)
    {
        bool needsActive = isAnimating || isHoveredOrExpanded || !isLuminanceSettled;
        bool needsAny = needsActive || hasIntersectingDirtyRect;
        if (!needsAny)
            return false;

        if (_lastRenderElapsed is null)
            return true;

        var elapsed = elapsedNow - _lastRenderElapsed.Value;
        if (elapsed < TimeSpan.Zero)
            return true;

        var required = needsActive ? ActiveFrameInterval : PassiveVideoFrameInterval;
        return elapsed >= required;
    }

    public void MarkRendered(TimeSpan elapsedNow) => _lastRenderElapsed = elapsedNow;

    public bool ShouldRenderFrame(
        DateTimeOffset nowUtc,
        bool isAnimating,
        bool isHoveredOrExpanded,
        bool hasIntersectingDirtyRect,
        bool isLuminanceSettled)
    {
        _dateTimeOriginUtc ??= nowUtc;
        return ShouldRenderFrame(nowUtc - _dateTimeOriginUtc.Value, isAnimating, isHoveredOrExpanded, hasIntersectingDirtyRect, isLuminanceSettled);
    }

    public void MarkRendered(DateTimeOffset nowUtc)
    {
        _dateTimeOriginUtc ??= nowUtc;
        MarkRendered(nowUtc - _dateTimeOriginUtc.Value);
    }

    public void Reset()
    {
        _lastRenderElapsed = null;
        _dateTimeOriginUtc = null;
    }
}
