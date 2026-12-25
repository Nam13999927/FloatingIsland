namespace FloatingIsland.Core.Notch;

public static class PillLayoutMath
{
    public const double HorizontalPaddingTotal = 32.0;
    public const double MorphRevealThreshold = 0.60;
    public const double MicroMorphDeltaThreshold = 12.0;
    public const double DropZoneOuterMargin = 12.0;
    public const double DropTileOuterWidth = 146.0;
    public const double DropTileOuterHeight = 110.0;
    public const double DropScrollbarWidth = 6.0;
    public const double MicIndicatorExtraWidth = 28.0;
    public const double DualPrivacyIndicatorExtraWidth = 44.0;
    public const double NotchInlineActivityExtraWidth = 26.0;
    public const double NotchPrivacyDotExtraWidth = 22.0;
    public const double NotchInlineBothExtraWidth = 44.0;
    public const double PillLyricsWidthWithSpectrum = 372.0;
    public const double PillLyricsWidthWithoutSpectrum = 340.0;
    public const double SatelliteGap = 8.0;
    public const double NotchSatelliteTopGap = 4.0;
    public const double NotchEarRadius = 6.0;
    public const double SatelliteHitHorizontalPad = 4.0;
    public const double SatelliteMaxRight = 684.0;
    public const double AutoHiddenStripHeight = 4.0;
    public const double AutoHiddenMainWidth = 96.0;
    public const double AutoHiddenSatelliteWidth = 24.0;
    public const double AutoHiddenSatelliteMinHitHeight = 8.0;

    public readonly record struct SatelliteLayoutMetrics(
        bool Fits,
        LogicalRect VisualRect,
        LogicalRect HitRect,
        double CornerRadius);

    public static SatelliteLayoutMetrics ComputeSatelliteLayout(
        double canvasWidth,
        double mainTotalWidth,
        double mainHeight,
        double mainTopOffset,
        double mainEarRadius,
        bool isPillShape,
        double satelliteWidth,
        double gap = SatelliteGap,
        double maxRight = SatelliteMaxRight,
        bool isAutoHiddenStrip = false)
    {
        double mainBodyRight = (canvasWidth + Math.Max(0.0, mainTotalWidth)) / 2.0 - Math.Max(0.0, mainEarRadius);
        double satLeft = mainBodyRight + gap;
        double satTop = isAutoHiddenStrip
            ? mainTopOffset
            : (isPillShape ? mainTopOffset : NotchSatelliteTopGap);
        double satHeight = isAutoHiddenStrip
            ? Math.Max(1.0, mainHeight)
            : (isPillShape ? Math.Max(0.0, mainHeight) : Math.Max(1.0, mainHeight - NotchSatelliteTopGap));
        double corner = satHeight / 2.0;
        double effectiveWidth = satelliteWidth > 0.0 && satHeight > 0.0
            ? Math.Max(satelliteWidth, satHeight)
            : satelliteWidth;
        bool fits = effectiveWidth > 0.0 && satHeight > 0.0 && (satLeft + effectiveWidth) <= maxRight;
        if (!fits)
        {
            return new SatelliteLayoutMetrics(
                false,
                new LogicalRect(satLeft, satTop, 0.0, 0.0),
                new LogicalRect(satLeft, 0.0, 0.0, 0.0),
                corner);
        }

        var visual = new LogicalRect(satLeft, satTop, effectiveWidth, satHeight);
        double hitHeight = isAutoHiddenStrip
            ? Math.Max(satTop + satHeight, AutoHiddenSatelliteMinHitHeight)
            : satTop + satHeight;
        var hit = new LogicalRect(
            satLeft - SatelliteHitHorizontalPad,
            0.0,
            effectiveWidth + SatelliteHitHorizontalPad * 2.0,
            hitHeight);
        return new SatelliteLayoutMetrics(true, visual, hit, corner);
    }

    public static (bool Fits, LogicalRect Rect) ComputeSatelliteRect(
        double canvasWidth,
        double mainWidth,
        double satelliteWidth,
        double satelliteHeight,
        double topOffset,
        double gap = SatelliteGap,
        double maxRight = SatelliteMaxRight)
    {
        double mainRight = (canvasWidth + Math.Max(0.0, mainWidth)) / 2.0;
        double left = mainRight + gap;
        double right = left + Math.Max(0.0, satelliteWidth);
        if (satelliteWidth <= 0.0 || satelliteHeight <= 0.0 || right > maxRight)
            return (false, new LogicalRect(left, topOffset, 0.0, 0.0));

        return (true, new LogicalRect(left, topOffset, satelliteWidth, satelliteHeight));
    }

    public static double GetCameraMicSatelliteWidth(bool hasDualDots, bool isUltraThin) =>
        isUltraThin
            ? (hasDualDots ? 40.0 : 24.0)
            : (hasDualDots ? 48.0 : 36.0);

    public static double ComputePillWidth(
        double leadingW,
        double textW,
        double trailingW,
        double gapsW,
        double minW,
        double maxW)
    {
        double raw = Math.Max(0.0, leadingW)
            + Math.Max(0.0, textW)
            + Math.Max(0.0, trailingW)
            + Math.Max(0.0, gapsW)
            + HorizontalPaddingTotal;
        return Math.Clamp(raw, minW, Math.Max(minW, maxW));
    }

    public static double GetMediaPillLyricsWidth(bool enableMusicSpectrum) =>
        enableMusicSpectrum ? PillLyricsWidthWithSpectrum : PillLyricsWidthWithoutSpectrum;

    public static double AddMicIndicatorWidth(double width, bool hasMicIndicator, double maxWidth, bool hasDualPrivacyIcons = false)
    {
        if (!hasMicIndicator)
            return width;

        double extra = hasDualPrivacyIcons ? DualPrivacyIndicatorExtraWidth : MicIndicatorExtraWidth;
        double capExtra = hasDualPrivacyIcons ? (DualPrivacyIndicatorExtraWidth - MicIndicatorExtraWidth) : 0.0;
        double effectiveMax = Math.Max(width, maxWidth + capExtra);
        return Math.Min(effectiveMax, width + extra);
    }

    public static double AddNotchInlineIndicatorsWidth(
        double width,
        bool hasInlineActivity,
        bool hasPrivacyDot,
        double baseMaxWidth)
    {
        double extra = (hasInlineActivity, hasPrivacyDot) switch
        {
            (true, true) => NotchInlineBothExtraWidth,
            (true, false) => NotchInlineActivityExtraWidth,
            (false, true) => NotchPrivacyDotExtraWidth,
            _ => 0.0
        };
        if (extra <= 0.0)
            return width;

        double effectiveMax = Math.Max(width, baseMaxWidth + extra);
        return Math.Min(effectiveMax, width + extra);
    }

    public static double ComputeTrailingHoverGuardExtra(
        bool isNotchShape,
        bool hasInlineActivity,
        bool hasStandalonePrivacy,
        bool hasDualPrivacyIcons,
        bool isUltraThin)
    {
        if (isNotchShape)
        {
            return (hasInlineActivity, hasStandalonePrivacy) switch
            {
                (true, true) => 56.0,   // 16 margin + 14 Slot2 + 4 gap + 18 Slot1 + 4 buffer
                (true, false) => 38.0,  // 16 margin + 18 Slot1 + 4 buffer
                (false, true) => 34.0,  // 16 margin + 14 Slot2 + 4 buffer
                _ => 0.0
            };
        }

        if (!hasStandalonePrivacy)
            return 0.0;

        if (hasDualPrivacyIcons)
            return isUltraThin ? 56.0 : 64.0; // 16 margin + (36 or 44) dual buttons + 4 buffer

        return isUltraThin ? 36.0 : 40.0;     // 16 margin + (16 or 20) single button + 4 buffer
    }

    public static double ComputeMorphProgress(
        double startW,
        double startH,
        double curW,
        double curH,
        double targetW,
        double targetH)
    {
        double deltaW = targetW - startW;
        double deltaH = targetH - startH;
        double totalW = Math.Abs(deltaW);
        double totalH = Math.Abs(deltaH);
        if (Math.Max(totalW, totalH) < MicroMorphDeltaThreshold)
            return 1.0;

        double progW = totalW >= 1.0 ? (curW - startW) / deltaW : 1.0;
        double progH = totalH >= 1.0 ? (curH - startH) / deltaH : 1.0;
        double progress = totalW >= totalH ? progW : progH;
        return Math.Clamp(progress, 0.0, 1.0);
    }

    public static (double Width, double Height) ComputeDropToSendSize(int peerCount)
    {
        if (peerCount <= 1)
            return (480.0, 120.0);

        int tiles = 2 + peerCount; // File Tray + Share QR + peers
        if (tiles <= 4)
        {
            double width = Math.Min(620.0, 24.0 + tiles * 144.0 + (tiles - 1) * 10.0);
            return (width, 136.0);
        }

        return (620.0, 252.0);
    }

    public static (int XPx, int YPx, int WidthPx, int HeightPx) ComputeCanvasWindowBoundsPx(
        int monitorLeftPx,
        int monitorTopPx,
        int monitorWidthPx,
        double dpiScaleX,
        double dpiScaleY,
        double canvasWidthDip,
        double canvasHeightDip)
    {
        double sx = dpiScaleX > 0 ? dpiScaleX : 1.0;
        double sy = dpiScaleY > 0 ? dpiScaleY : 1.0;
        int widthPx = Math.Max(1, (int)Math.Round(canvasWidthDip * sx));
        int heightPx = Math.Max(1, (int)Math.Round(canvasHeightDip * sy));
        int xPx = monitorLeftPx + (monitorWidthPx - widthPx) / 2;
        return (xPx, monitorTopPx, widthPx, heightPx);
    }

    public static bool ShouldSuppressFullPillHoverExpand(
        NotchVisualState visualState,
        OuterPillMode outerMode,
        bool isMicInUse,
        bool isCameraInUse) =>
        visualState == NotchVisualState.FullPill &&
        (outerMode is OuterPillMode.Recording or OuterPillMode.TransientToast ||
         (outerMode is OuterPillMode.Meeting or OuterPillMode.CameraMic && (isMicInUse || isCameraInUse)));
}
