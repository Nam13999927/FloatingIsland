using System.Windows;
using System.Windows.Media;
using FloatingIsland.Core.Theme;

namespace FloatingIsland.App.Controls;

public readonly record struct RailsTimeBuildResult(
    Geometry NumericGeometry,
    double NumericWidth,
    double Height,
    double DigitCellWidth,
    string TrailingMeridiem);

/// <summary>
/// Builds original, resolution-independent vector rail glyphs for digits 0-9 and ':'.
/// Produces closed fillable ribbon geometries (never open centerlines) so glass fills
/// and Fresnel rim strokes render uniformly across both sides of every rail.
/// </summary>
public static class ClockRailsGlyphBuilder
{
    public const double EmBoxWidth = 100.0;
    public const double EmBoxHeight = 140.0;

    private const double BaseDigitAdvanceRatio = 0.68;
    private const double MultiRailTrackingRatio = 0.06;
    private const double TwoRailTrackingRatio = 0.10;
    private const double ColonCellRatio = 0.30;
    private const double ColonCenterX = EmBoxHeight * ColonCellRatio * 0.5; // 21.0
    private const double ColonTopDotY = 42.0;
    private const double ColonBottomDotY = 98.0;

    private const double MultiRailThickness = 4.0;
    private const double MultiRailGap = 8.0;
    private const double TwoRailThickness = 5.6;
    private const double TwoRailGap = 16.8;

    private static readonly double[] MultiRailOffsets = [-12.0, 0.0, 12.0];
    private static readonly double[] TwoRailOffsets = [-11.2, 11.2];

    private static readonly Lazy<IReadOnlyDictionary<char, StreamGeometry>> MultiRailGlyphs =
        new(() => BuildGlyphSet(RailOpticalMode.MultiRail));

    private static readonly Lazy<IReadOnlyDictionary<char, StreamGeometry>> TwoRailGlyphs =
        new(() => BuildGlyphSet(RailOpticalMode.TwoRail));

    private enum RailOpticalMode
    {
        MultiRail,
        TwoRail
    }

    private readonly record struct TrackSegment(
        bool IsArc,
        Point Start,
        Point End,
        Point Center,
        double Radius,
        double StartAngleDeg,
        double SweepAngleDeg)
    {
        public static TrackSegment Line(Point start, Point end) =>
            new(false, start, end, default, 0.0, 0.0, 0.0);

        public static TrackSegment Line(double x0, double y0, double x1, double y1) =>
            Line(new Point(x0, y0), new Point(x1, y1));

        public static TrackSegment Arc(double cx, double cy, double radius, double startAngleDeg, double sweepAngleDeg)
        {
            var center = new Point(cx, cy);
            return new TrackSegment(
                true,
                Polar(center, radius, startAngleDeg),
                Polar(center, radius, startAngleDeg + sweepAngleDeg),
                center,
                radius,
                startAngleDeg,
                sweepAngleDeg);
        }
    }

    public static RailsTimeBuildResult BuildTimeGeometry(
        string text,
        double fontSize,
        ClockFaceSurfaceKind surface,
        double pixelsPerDip)
    {
        var (numeric, meridiem) = SplitNumericAndMeridiem(text);
        if (!double.IsFinite(fontSize) || fontSize <= 0.0)
            return new RailsTimeBuildResult(Geometry.Empty, 0.0, 0.0, 0.0, meridiem);

        double safeDpi = double.IsFinite(pixelsPerDip) && pixelsPerDip > 0.0 ? pixelsPerDip : 1.0;
        var mode = ResolveOpticalMode(surface);
        double digitCellWidth = GetDigitCellWidth(fontSize, mode);
        double colonCellWidth = GetColonCellWidth(fontSize);

        if (numeric.Length == 0)
            return new RailsTimeBuildResult(Geometry.Empty, 0.0, fontSize, digitCellWidth, meridiem);

        var glyphs = mode == RailOpticalMode.TwoRail ? TwoRailGlyphs.Value : MultiRailGlyphs.Value;
        double scale = fontSize / EmBoxHeight;
        double digitInnerOffsetX = (digitCellWidth - EmBoxWidth * scale) * 0.5;

        var rootGroup = new GeometryGroup { FillRule = FillRule.Nonzero };
        double cursorX = 0.0;

        for (int i = 0; i < numeric.Length; i++)
        {
            char ch = numeric[i];
            if (!glyphs.TryGetValue(ch, out var unitGlyph))
                continue;

            bool isColon = ch == ':';
            double advance = isColon ? colonCellWidth : digitCellWidth;
            double glyphX = cursorX + (isColon ? 0.0 : digitInnerOffsetX);
            double snappedX = SnapToDevicePixel(glyphX, safeDpi);

            var transform = new MatrixTransform(new Matrix(scale, 0.0, 0.0, scale, snappedX, 0.0));
            transform.Freeze();

            var placedGlyph = new GeometryGroup
            {
                FillRule = FillRule.Nonzero,
                Transform = transform,
                Children = { unitGlyph }
            };
            placedGlyph.Freeze();
            rootGroup.Children.Add(placedGlyph);

            cursorX += advance;
        }

        if (rootGroup.Children.Count == 0)
            return new RailsTimeBuildResult(Geometry.Empty, 0.0, fontSize, digitCellWidth, meridiem);

        rootGroup.Freeze();
        return new RailsTimeBuildResult(rootGroup, cursorX, fontSize, digitCellWidth, meridiem);
    }

    public static double MeasureNumericWidth(string text, double fontSize, ClockFaceSurfaceKind surface)
    {
        if (!double.IsFinite(fontSize) || fontSize <= 0.0)
            return 0.0;

        var (numeric, _) = SplitNumericAndMeridiem(text);
        if (numeric.Length == 0)
            return 0.0;

        var mode = ResolveOpticalMode(surface);
        double digitCellWidth = GetDigitCellWidth(fontSize, mode);
        double colonCellWidth = GetColonCellWidth(fontSize);

        double width = 0.0;
        for (int i = 0; i < numeric.Length; i++)
        {
            char ch = numeric[i];
            if (ch == ':')
                width += colonCellWidth;
            else if (ch is >= '0' and <= '9')
                width += digitCellWidth;
        }

        return width;
    }

    public static (string Numeric, string Meridiem) SplitNumericAndMeridiem(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return (string.Empty, string.Empty);

        string trimmed = text.Trim();
        int splitIndex = 0;
        while (splitIndex < trimmed.Length && IsTimeNumericChar(trimmed[splitIndex]))
            splitIndex++;

        if (splitIndex >= trimmed.Length)
            return (trimmed, string.Empty);

        string numeric = trimmed[..splitIndex].TrimEnd();
        string meridiem = trimmed[splitIndex..].Trim();
        return (numeric, meridiem);
    }

    private static bool IsTimeNumericChar(char ch) => (ch is >= '0' and <= '9') || ch == ':';

    private static RailOpticalMode ResolveOpticalMode(ClockFaceSurfaceKind surface) => surface switch
    {
        ClockFaceSurfaceKind.UltraThin24 or ClockFaceSurfaceKind.Preview24 => RailOpticalMode.TwoRail,
        _ => RailOpticalMode.MultiRail
    };

    private static double GetDigitCellWidth(double fontSize, RailOpticalMode mode)
    {
        double tracking = mode == RailOpticalMode.TwoRail ? TwoRailTrackingRatio : MultiRailTrackingRatio;
        return (BaseDigitAdvanceRatio + tracking) * fontSize;
    }

    private static double GetColonCellWidth(double fontSize) => ColonCellRatio * fontSize;

    private static double SnapToDevicePixel(double value, double pixelsPerDip) =>
        Math.Round(value * pixelsPerDip) / pixelsPerDip;

    private static IReadOnlyDictionary<char, StreamGeometry> BuildGlyphSet(RailOpticalMode mode)
    {
        double thickness = mode == RailOpticalMode.TwoRail ? TwoRailThickness : MultiRailThickness;
        double gap = mode == RailOpticalMode.TwoRail ? TwoRailGap : MultiRailGap;
        double[] offsets = mode == RailOpticalMode.TwoRail ? TwoRailOffsets : MultiRailOffsets;

        var map = new Dictionary<char, StreamGeometry>(11);
        for (char ch = '0'; ch <= '9'; ch++)
            map[ch] = BuildDigit(ch, mode, offsets, thickness, gap);

        map[':'] = BuildColon(mode);
        return map;
    }

    private static StreamGeometry BuildDigit(
        char digit,
        RailOpticalMode mode,
        double[] offsets,
        double thickness,
        double gap)
    {
        double halfThick = thickness * 0.5;
        var geometry = new StreamGeometry { FillRule = FillRule.Nonzero };

        using (var ctx = geometry.Open())
        {
            switch (digit)
            {
                case '0':
                    EmitDigit0(ctx, offsets, halfThick);
                    break;
                case '1':
                    EmitDigit1(ctx, offsets, halfThick);
                    break;
                case '2':
                    EmitDigit2(ctx, mode, offsets, halfThick);
                    break;
                case '3':
                    EmitDigit3(ctx, mode, halfThick);
                    break;
                case '4':
                    EmitDigit4(ctx, mode, offsets, halfThick, gap);
                    break;
                case '5':
                    EmitDigit5(ctx, offsets, halfThick);
                    break;
                case '6':
                    EmitDigit6(ctx, mode, offsets, halfThick, gap);
                    break;
                case '7':
                    EmitDigit7(ctx, offsets, halfThick, gap);
                    break;
                case '8':
                    EmitDigit8(ctx, mode, halfThick);
                    break;
                case '9':
                    EmitDigit9(ctx, mode, offsets, halfThick, gap);
                    break;
            }
        }

        geometry.Freeze();
        return geometry;
    }

    private static StreamGeometry BuildColon(RailOpticalMode mode)
    {
        var geometry = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var ctx = geometry.Open())
        {
            if (mode == RailOpticalMode.MultiRail)
            {
                // Concentric dual-ring dots with crisp annular separation and open pinholes.
                EmitCircleRing(ctx, ColonCenterX, ColonTopDotY, innerRadius: 12.4, outerRadius: 16.0);
                EmitCircleRing(ctx, ColonCenterX, ColonTopDotY, innerRadius: 3.0, outerRadius: 6.0);

                EmitCircleRing(ctx, ColonCenterX, ColonBottomDotY, innerRadius: 12.4, outerRadius: 16.0);
                EmitCircleRing(ctx, ColonCenterX, ColonBottomDotY, innerRadius: 3.0, outerRadius: 6.0);
            }
            else
            {
                // Single open architectural ring per dot so the bore stays crisp at 13.5 DIP.
                EmitCircleRing(ctx, ColonCenterX, ColonTopDotY, innerRadius: 9.4, outerRadius: 14.8);
                EmitCircleRing(ctx, ColonCenterX, ColonBottomDotY, innerRadius: 9.4, outerRadius: 14.8);
            }
        }

        geometry.Freeze();
        return geometry;
    }

    private static void EmitDigit0(StreamGeometryContext ctx, double[] offsets, double halfThick)
    {
        // Continuous concentric rounded stadium rings filling [4..96] x [2..138].
        foreach (double offset in offsets)
        {
            double innerHalfW = 32.0 + offset - halfThick;
            double outerHalfW = 32.0 + offset + halfThick;
            double innerHalfH = 54.0 + offset - halfThick;
            double outerHalfH = 54.0 + offset + halfThick;
            double innerRadius = 32.0 + offset - halfThick;
            double outerRadius = 32.0 + offset + halfThick;

            EmitClosedRoundedRectRing(
                ctx,
                centerX: 50.0,
                centerY: 70.0,
                outerHalfW,
                outerHalfH,
                outerRadius,
                innerHalfW,
                innerHalfH,
                innerRadius);
        }
    }

    private static void EmitDigit1(StreamGeometryContext ctx, double[] offsets, double halfThick)
    {
        // Angled top beak curving continuously into a centered-right architectural stem.
        TrackSegment[] track =
        [
            TrackSegment.Line(24.79, 28.93, 31.86, 21.86),
            TrackSegment.Arc(46.0, 36.0, 20.0, 225.0, 135.0),
            TrackSegment.Line(66.0, 36.0, 66.0, 138.0)
        ];

        EmitMultiRailTrack(ctx, track, offsets, halfThick);
    }

    private static void EmitDigit2(
        StreamGeometryContext ctx,
        RailOpticalMode mode,
        double[] offsets,
        double halfThick)
    {
        // Continuous top arch and S-waist descending to a clean architectural break above the base bar.
        List<TrackSegment> hook =
        [
            TrackSegment.Arc(44.0, 42.0, 26.0, 180.0, 90.0),
            TrackSegment.Line(44.0, 16.0, 56.0, 16.0),
            TrackSegment.Arc(56.0, 42.0, 26.0, 270.0, 90.0),
            TrackSegment.Line(82.0, 42.0, 82.0, 44.0),
            TrackSegment.Arc(56.0, 44.0, 26.0, 0.0, 90.0),
            TrackSegment.Line(56.0, 70.0, 44.0, 70.0),
            TrackSegment.Arc(44.0, 96.0, 26.0, 270.0, -90.0)
        ];

        if (mode == RailOpticalMode.MultiRail)
            hook.Add(TrackSegment.Line(18.0, 96.0, 18.0, 102.0));

        EmitMultiRailTrack(ctx, hook, offsets, halfThick);
        EmitMultiRailTrack(ctx, [TrackSegment.Line(4.0, 124.0, 96.0, 124.0)], offsets, halfThick);
    }

    private static void EmitDigit3(StreamGeometryContext ctx, RailOpticalMode mode, double halfThick)
    {
        if (mode == RailOpticalMode.MultiRail)
        {
            // Inner pair (R = 15.0)
            EmitSingleRailTrack(ctx, [
                TrackSegment.Line(14.0, 28.0, 55.0, 28.0),
                TrackSegment.Arc(55.0, 43.0, 15.0, 270.0, 180.0),
                TrackSegment.Line(55.0, 58.0, 36.0, 58.0)
            ], 0.0, halfThick);

            EmitSingleRailTrack(ctx, [
                TrackSegment.Line(36.0, 82.0, 55.0, 82.0),
                TrackSegment.Arc(55.0, 97.0, 15.0, 270.0, 180.0),
                TrackSegment.Line(55.0, 112.0, 14.0, 112.0)
            ], 0.0, halfThick);

            // Middle rail (R = 27.0) with centered waist tongue and clean breaks.
            EmitSingleRailTrack(ctx, [
                TrackSegment.Line(14.0, 16.0, 55.0, 16.0),
                TrackSegment.Arc(55.0, 43.0, 27.0, 270.0, 132.0)
            ], 0.0, halfThick);

            EmitSingleRailTrack(ctx, [
                TrackSegment.Line(36.0, 70.0, 64.0, 70.0)
            ], 0.0, halfThick);

            EmitSingleRailTrack(ctx, [
                TrackSegment.Arc(55.0, 97.0, 27.0, 318.0, 132.0),
                TrackSegment.Line(55.0, 124.0, 14.0, 124.0)
            ], 0.0, halfThick);

            // Outer rail (R = 39.0) with symmetric pinch notch at the waist.
            EmitSingleRailTrack(ctx, [
                TrackSegment.Line(14.0, 4.0, 55.0, 4.0),
                TrackSegment.Arc(55.0, 43.0, 39.0, 270.0, 120.0)
            ], 0.0, halfThick);

            EmitSingleRailTrack(ctx, [
                TrackSegment.Arc(55.0, 97.0, 39.0, 330.0, 120.0),
                TrackSegment.Line(55.0, 136.0, 14.0, 136.0)
            ], 0.0, halfThick);
        }
        else
        {
            // TwoRail inner pair (R = 15.8 -> inner counter radius 13.0, waist gap 16.8).
            EmitSingleRailTrack(ctx, [
                TrackSegment.Line(14.0, 27.2, 55.0, 27.2),
                TrackSegment.Arc(55.0, 43.0, 15.8, 270.0, 180.0),
                TrackSegment.Line(55.0, 58.8, 36.0, 58.8)
            ], 0.0, halfThick);

            EmitSingleRailTrack(ctx, [
                TrackSegment.Line(36.0, 81.2, 55.0, 81.2),
                TrackSegment.Arc(55.0, 97.0, 15.8, 270.0, 180.0),
                TrackSegment.Line(55.0, 112.8, 14.0, 112.8)
            ], 0.0, halfThick);

            // TwoRail outer pair (R = 38.2 -> outer edges x = 96, y = 2..138).
            EmitSingleRailTrack(ctx, [
                TrackSegment.Line(14.0, 4.8, 55.0, 4.8),
                TrackSegment.Arc(55.0, 43.0, 38.2, 270.0, 114.0)
            ], 0.0, halfThick);

            EmitSingleRailTrack(ctx, [
                TrackSegment.Arc(55.0, 97.0, 38.2, 336.0, 114.0),
                TrackSegment.Line(55.0, 135.2, 14.0, 135.2)
            ], 0.0, halfThick);
        }
    }

    private static void EmitDigit4(
        StreamGeometryContext ctx,
        RailOpticalMode mode,
        double[] offsets,
        double halfThick,
        double gap)
    {
        // Right vertical stem [68..96] x [2..138].
        EmitMultiRailTrack(ctx, [TrackSegment.Line(82.0, 2.0, 82.0, 138.0)], offsets, halfThick);

        // Horizontal crossbar [4..68-gap] x [80..108].
        EmitMultiRailTrack(ctx, [TrackSegment.Line(4.0, 94.0, 68.0 - gap, 94.0)], offsets, halfThick);

        // Horizontally sheared diagonal from y = 2 to y = 80 - gap, flush left near x = 4
        // and separated from the stem left edge (x = 68) by >= 8.0 units (MultiRail)
        // and >= 12.5 units / >= 1.2 DIP at 13.5px (TwoRail).
        const double yTop = 2.0;
        double yBottom = 80.0 - gap;

        double xTop;
        double xBottom;
        if (mode == RailOpticalMode.TwoRail)
        {
            // At yBottom = 63.2 -> outer top-right = 52.16 (gap = 15.84 units = 1.527 DIP at 13.5px).
            xTop = 37.5;
            xBottom = 18.5;
        }
        else
        {
            // At yBottom = 72.0 -> outer top-right = 59.40 (gap = 8.60 units = 1.136 DIP at 18.5px).
            xTop = 44.5;
            xBottom = 19.0;
        }

        EmitHorizontalShearedDiagonal(ctx, xTop, yTop, xBottom, yBottom, offsets, halfThick);
    }

    private static void EmitDigit5(StreamGeometryContext ctx, double[] offsets, double halfThick)
    {
        // Single continuous C1-tangent rail track from top-right to bottom-left.
        TrackSegment[] track =
        [
            TrackSegment.Line(92.0, 16.0, 34.0, 16.0),
            TrackSegment.Arc(34.0, 32.0, 16.0, 270.0, -90.0),
            TrackSegment.Line(18.0, 32.0, 18.0, 52.0),
            TrackSegment.Arc(34.0, 52.0, 16.0, 180.0, -90.0),
            TrackSegment.Line(34.0, 68.0, 54.0, 68.0),
            TrackSegment.Arc(54.0, 96.0, 28.0, 270.0, 180.0),
            TrackSegment.Line(54.0, 124.0, 12.0, 124.0)
        ];

        EmitMultiRailTrack(ctx, track, offsets, halfThick);
    }

    private static void EmitDigit6(
        StreamGeometryContext ctx,
        RailOpticalMode mode,
        double[] offsets,
        double halfThick,
        double gap)
    {
        List<TrackSegment> track =
        [
            TrackSegment.Line(76.0, 16.0, 50.0, 16.0),
            TrackSegment.Arc(50.0, 48.0, 32.0, 270.0, -90.0),
            TrackSegment.Line(18.0, 48.0, 18.0, 92.0),
            TrackSegment.Arc(50.0, 92.0, 32.0, 180.0, -180.0),
            TrackSegment.Arc(50.0, 92.0, 32.0, 0.0, -90.0)
        ];

        if (mode == RailOpticalMode.MultiRail)
            track.Add(TrackSegment.Line(50.0, 60.0, 32.0 + gap, 60.0));

        EmitMultiRailTrack(ctx, track, offsets, halfThick);
    }

    private static void EmitDigit7(
        StreamGeometryContext ctx,
        double[] offsets,
        double halfThick,
        double gap)
    {
        // Horizontal top bar [4..96] x [2..30].
        EmitMultiRailTrack(ctx, [TrackSegment.Line(4.0, 16.0, 96.0, 16.0)], offsets, halfThick);

        // Horizontally sheared diagonal from y = 30 + gap to y = 138.
        const double xRefTop = 80.0;
        const double yRefTop = 38.0;
        const double xBottom = 34.0;
        const double yBottom = 138.0;

        double yTop = 30.0 + gap;
        double slopeXPerY = (xBottom - xRefTop) / (yBottom - yRefTop);
        double xTop = xRefTop + slopeXPerY * (yTop - yRefTop);

        EmitHorizontalShearedDiagonal(ctx, xTop, yTop, xBottom, yBottom, offsets, halfThick);
    }

    private static void EmitDigit8(StreamGeometryContext ctx, RailOpticalMode mode, double halfThick)
    {
        if (mode == RailOpticalMode.MultiRail)
        {
            // Upper & lower inner closed stadium loops (counter heights 26.0 each, inner corner radius 13.0).
            EmitClosedRoundedRectRing(ctx, 50.0, 43.0, 19.0, 17.0, 17.0, 15.0, 13.0, 13.0);
            EmitClosedRoundedRectRing(ctx, 50.0, 97.0, 22.0, 17.0, 17.0, 18.0, 13.0, 13.0);

            // Middle waist rail centered exactly at y = 70.0 (gap 8.0 above and below).
            EmitSingleRailTrack(ctx, [TrackSegment.Line(24.0, 70.0, 76.0, 70.0)], 0.0, halfThick);

            // Middle arches (R = 27.0) with optical upper narrowing.
            EmitSingleRailTrack(ctx, [
                TrackSegment.Arc(48.0, 43.0, 27.0, 150.0, 120.0),
                TrackSegment.Line(48.0, 16.0, 52.0, 16.0),
                TrackSegment.Arc(52.0, 43.0, 27.0, 270.0, 120.0)
            ], 0.0, halfThick);

            EmitSingleRailTrack(ctx, [
                TrackSegment.Arc(45.0, 97.0, 27.0, 210.0, -120.0),
                TrackSegment.Line(45.0, 124.0, 55.0, 124.0),
                TrackSegment.Arc(55.0, 97.0, 27.0, 90.0, -120.0)
            ], 0.0, halfThick);

            // Outer arches (R = 39.0) reaching y = 2.0 and y = 138.0.
            EmitSingleRailTrack(ctx, [
                TrackSegment.Arc(48.0, 43.0, 39.0, 158.0, 112.0),
                TrackSegment.Line(48.0, 4.0, 52.0, 4.0),
                TrackSegment.Arc(52.0, 43.0, 39.0, 270.0, 112.0)
            ], 0.0, halfThick);

            EmitSingleRailTrack(ctx, [
                TrackSegment.Arc(45.0, 97.0, 39.0, 202.0, -112.0),
                TrackSegment.Line(45.0, 136.0, 55.0, 136.0),
                TrackSegment.Arc(55.0, 97.0, 39.0, 90.0, -112.0)
            ], 0.0, halfThick);
        }
        else
        {
            // TwoRail inner loops (waist gap = 78.4 - 61.6 = 16.8 units -> 1.62 DIP at 13.5px).
            EmitClosedRoundedRectRing(ctx, 50.0, 43.0, 20.6, 18.6, 18.6, 15.0, 13.0, 13.0);
            EmitClosedRoundedRectRing(ctx, 50.0, 97.0, 23.6, 18.6, 18.6, 18.0, 13.0, 13.0);

            // TwoRail outer arches (R = 38.2 -> outer bounds x = 4..96, y = 2..138).
            EmitSingleRailTrack(ctx, [
                TrackSegment.Arc(48.0, 43.0, 38.2, 156.0, 114.0),
                TrackSegment.Line(48.0, 4.8, 52.0, 4.8),
                TrackSegment.Arc(52.0, 43.0, 38.2, 270.0, 114.0)
            ], 0.0, halfThick);

            EmitSingleRailTrack(ctx, [
                TrackSegment.Arc(45.0, 97.0, 38.2, 204.0, -114.0),
                TrackSegment.Line(45.0, 135.2, 55.0, 135.2),
                TrackSegment.Arc(55.0, 97.0, 38.2, 90.0, -114.0)
            ], 0.0, halfThick);
        }
    }

    private static void EmitDigit9(
        StreamGeometryContext ctx,
        RailOpticalMode mode,
        double[] offsets,
        double halfThick,
        double gap)
    {
        // Exact 180-degree rotational twin of '6' around (50, 70).
        List<TrackSegment> track =
        [
            TrackSegment.Line(24.0, 124.0, 50.0, 124.0),
            TrackSegment.Arc(50.0, 92.0, 32.0, 90.0, -90.0),
            TrackSegment.Line(82.0, 92.0, 82.0, 48.0),
            TrackSegment.Arc(50.0, 48.0, 32.0, 0.0, -180.0),
            TrackSegment.Arc(50.0, 48.0, 32.0, 180.0, -90.0)
        ];

        if (mode == RailOpticalMode.MultiRail)
            track.Add(TrackSegment.Line(50.0, 80.0, 68.0 - gap, 80.0));

        EmitMultiRailTrack(ctx, track, offsets, halfThick);
    }

    private static void EmitMultiRailTrack(
        StreamGeometryContext ctx,
        IReadOnlyList<TrackSegment> segments,
        double[] offsets,
        double halfThick)
    {
        foreach (double offset in offsets)
            EmitSingleRailTrack(ctx, segments, offset, halfThick);
    }

    private static void EmitSingleRailTrack(
        StreamGeometryContext ctx,
        IReadOnlyList<TrackSegment> segments,
        double offset,
        double halfThick)
    {
        if (segments.Count == 0)
            return;

        double leftOffset = offset + halfThick;
        double rightOffset = offset - halfThick;

        var startLeft = GetSegmentStartPoint(segments[0], leftOffset);
        ctx.BeginFigure(startLeft, isFilled: true, isClosed: true);

        for (int i = 0; i < segments.Count; i++)
            TraceSegment(ctx, segments[i], leftOffset, reverse: false);

        var endRight = GetSegmentEndPoint(segments[^1], rightOffset);
        ctx.LineTo(endRight, isStroked: true, isSmoothJoin: false);

        for (int i = segments.Count - 1; i >= 0; i--)
            TraceSegment(ctx, segments[i], rightOffset, reverse: true);
    }

    private static void EmitHorizontalShearedDiagonal(
        StreamGeometryContext ctx,
        double xTop,
        double yTop,
        double xBottom,
        double yBottom,
        double[] offsets,
        double halfThick)
    {
        double dx = xBottom - xTop;
        double dy = yBottom - yTop;
        double length = Math.Sqrt(dx * dx + dy * dy);
        double unitY = dy / length; // positive downward

        foreach (double offset in offsets)
        {
            double leftShiftX = (offset + halfThick) / unitY;
            double rightShiftX = (offset - halfThick) / unitY;

            ctx.BeginFigure(new Point(xTop + leftShiftX, yTop), isFilled: true, isClosed: true);
            ctx.LineTo(new Point(xBottom + leftShiftX, yBottom), isStroked: true, isSmoothJoin: false);
            ctx.LineTo(new Point(xBottom + rightShiftX, yBottom), isStroked: true, isSmoothJoin: false);
            ctx.LineTo(new Point(xTop + rightShiftX, yTop), isStroked: true, isSmoothJoin: false);
        }
    }

    private static void EmitClosedRoundedRectRing(
        StreamGeometryContext ctx,
        double centerX,
        double centerY,
        double outerHalfW,
        double outerHalfH,
        double outerRadius,
        double innerHalfW,
        double innerHalfH,
        double innerRadius)
    {
        EmitRoundedRectSubpath(ctx, centerX, centerY, outerHalfW, outerHalfH, outerRadius, clockwise: true);
        EmitRoundedRectSubpath(ctx, centerX, centerY, innerHalfW, innerHalfH, innerRadius, clockwise: false);
    }

    private static void EmitRoundedRectSubpath(
        StreamGeometryContext ctx,
        double cx,
        double cy,
        double halfW,
        double halfH,
        double radius,
        bool clockwise)
    {
        double r = Math.Clamp(radius, 0.0, Math.Min(halfW, halfH));
        double left = cx - halfW;
        double right = cx + halfW;
        double top = cy - halfH;
        double bottom = cy + halfH;
        var arcSize = new Size(r, r);

        if (clockwise)
        {
            ctx.BeginFigure(new Point(left + r, top), isFilled: true, isClosed: true);
            if (right - r > left + r)
                ctx.LineTo(new Point(right - r, top), isStroked: true, isSmoothJoin: true);
            if (r > 0.0)
                ctx.ArcTo(new Point(right, top + r), arcSize, 0.0, false, SweepDirection.Clockwise, true, true);
            if (bottom - r > top + r)
                ctx.LineTo(new Point(right, bottom - r), isStroked: true, isSmoothJoin: true);
            if (r > 0.0)
                ctx.ArcTo(new Point(right - r, bottom), arcSize, 0.0, false, SweepDirection.Clockwise, true, true);
            if (right - r > left + r)
                ctx.LineTo(new Point(left + r, bottom), isStroked: true, isSmoothJoin: true);
            if (r > 0.0)
                ctx.ArcTo(new Point(left, bottom - r), arcSize, 0.0, false, SweepDirection.Clockwise, true, true);
            if (bottom - r > top + r)
                ctx.LineTo(new Point(left, top + r), isStroked: true, isSmoothJoin: true);
            if (r > 0.0)
                ctx.ArcTo(new Point(left + r, top), arcSize, 0.0, false, SweepDirection.Clockwise, true, true);
        }
        else
        {
            ctx.BeginFigure(new Point(left + r, top), isFilled: true, isClosed: true);
            if (r > 0.0)
                ctx.ArcTo(new Point(left, top + r), arcSize, 0.0, false, SweepDirection.Counterclockwise, true, true);
            if (bottom - r > top + r)
                ctx.LineTo(new Point(left, bottom - r), isStroked: true, isSmoothJoin: true);
            if (r > 0.0)
                ctx.ArcTo(new Point(left + r, bottom), arcSize, 0.0, false, SweepDirection.Counterclockwise, true, true);
            if (right - r > left + r)
                ctx.LineTo(new Point(right - r, bottom), isStroked: true, isSmoothJoin: true);
            if (r > 0.0)
                ctx.ArcTo(new Point(right, bottom - r), arcSize, 0.0, false, SweepDirection.Counterclockwise, true, true);
            if (bottom - r > top + r)
                ctx.LineTo(new Point(right, top + r), isStroked: true, isSmoothJoin: true);
            if (r > 0.0)
                ctx.ArcTo(new Point(right - r, top), arcSize, 0.0, false, SweepDirection.Counterclockwise, true, true);
            if (right - r > left + r)
                ctx.LineTo(new Point(left + r, top), isStroked: true, isSmoothJoin: true);
        }
    }

    private static void EmitCircleRing(
        StreamGeometryContext ctx,
        double cx,
        double cy,
        double innerRadius,
        double outerRadius)
    {
        EmitCircleSubpath(ctx, cx, cy, outerRadius, clockwise: true);
        EmitCircleSubpath(ctx, cx, cy, innerRadius, clockwise: false);
    }

    private static void EmitCircleSubpath(
        StreamGeometryContext ctx,
        double cx,
        double cy,
        double radius,
        bool clockwise)
    {
        var size = new Size(radius, radius);
        var sweep = clockwise ? SweepDirection.Clockwise : SweepDirection.Counterclockwise;
        ctx.BeginFigure(new Point(cx + radius, cy), isFilled: true, isClosed: true);
        ctx.ArcTo(new Point(cx - radius, cy), size, 0.0, false, sweep, true, true);
        ctx.ArcTo(new Point(cx + radius, cy), size, 0.0, false, sweep, true, true);
    }

    private static Point GetSegmentStartPoint(TrackSegment segment, double offset)
    {
        if (!segment.IsArc)
        {
            var normal = GetLineLeftNormal(segment.Start, segment.End);
            return new Point(segment.Start.X + normal.X * offset, segment.Start.Y + normal.Y * offset);
        }

        double effectiveRadius = segment.SweepAngleDeg >= 0.0
            ? segment.Radius + offset
            : segment.Radius - offset;
        return Polar(segment.Center, effectiveRadius, segment.StartAngleDeg);
    }

    private static Point GetSegmentEndPoint(TrackSegment segment, double offset)
    {
        if (!segment.IsArc)
        {
            var normal = GetLineLeftNormal(segment.Start, segment.End);
            return new Point(segment.End.X + normal.X * offset, segment.End.Y + normal.Y * offset);
        }

        double effectiveRadius = segment.SweepAngleDeg >= 0.0
            ? segment.Radius + offset
            : segment.Radius - offset;
        return Polar(segment.Center, effectiveRadius, segment.StartAngleDeg + segment.SweepAngleDeg);
    }

    private static void TraceSegment(
        StreamGeometryContext ctx,
        TrackSegment segment,
        double offset,
        bool reverse)
    {
        if (!segment.IsArc)
        {
            var target = reverse
                ? GetSegmentStartPoint(segment, offset)
                : GetSegmentEndPoint(segment, offset);
            ctx.LineTo(target, isStroked: true, isSmoothJoin: true);
            return;
        }

        double effectiveRadius = segment.SweepAngleDeg >= 0.0
            ? segment.Radius + offset
            : segment.Radius - offset;

        double targetAngle = reverse ? segment.StartAngleDeg : segment.StartAngleDeg + segment.SweepAngleDeg;
        var endPoint = Polar(segment.Center, effectiveRadius, targetAngle);
        bool isLargeArc = Math.Abs(segment.SweepAngleDeg) > 180.0;
        var sweep = segment.SweepAngleDeg >= 0.0
            ? (reverse ? SweepDirection.Counterclockwise : SweepDirection.Clockwise)
            : (reverse ? SweepDirection.Clockwise : SweepDirection.Counterclockwise);

        ctx.ArcTo(endPoint, new Size(effectiveRadius, effectiveRadius), 0.0, isLargeArc, sweep, true, true);
    }

    private static Vector GetLineLeftNormal(Point start, Point end)
    {
        double dx = end.X - start.X;
        double dy = end.Y - start.Y;
        double length = Math.Sqrt(dx * dx + dy * dy);
        if (length <= 1e-9)
            return new Vector(0.0, 0.0);

        return new Vector(dy / length, -dx / length);
    }

    private static Point Polar(Point center, double radius, double angleDeg)
    {
        double radians = angleDeg * (Math.PI / 180.0);
        return new Point(
            center.X + radius * Math.Cos(radians),
            center.Y + radius * Math.Sin(radians));
    }
}
