using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using FloatingIsland.App.Controls;
using FloatingIsland.Core.Theme;
using Xunit.Abstractions;

namespace FloatingIsland.Tests.Theme;

public sealed class ClockRailsGlyphBuilderWpfTests
{
    private readonly ITestOutputHelper _output;

    public ClockRailsGlyphBuilderWpfTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void BuildTimeGeometry_ProducesFrozenNonEmptyGeometryForAllDigitsAndColon()
    {
        RunOnStaThread(() =>
        {
            const string sample = "0123456789:";

            var pillResult = ClockRailsGlyphBuilder.BuildTimeGeometry(
                sample,
                fontSize: 18.5,
                ClockFaceSurfaceKind.Pill36,
                pixelsPerDip: 1.0);

            var ultraThinResult = ClockRailsGlyphBuilder.BuildTimeGeometry(
                sample,
                fontSize: 13.5,
                ClockFaceSurfaceKind.UltraThin24,
                pixelsPerDip: 1.0);

            Assert.False(pillResult.NumericGeometry.IsEmpty());
            Assert.True(pillResult.NumericGeometry.IsFrozen);
            Assert.True(pillResult.NumericGeometry.GetArea() > 0.0);
            Assert.Equal(18.5, pillResult.Height, precision: 3);
            Assert.Equal(string.Empty, pillResult.TrailingMeridiem);

            Assert.False(ultraThinResult.NumericGeometry.IsEmpty());
            Assert.True(ultraThinResult.NumericGeometry.IsFrozen);
            Assert.True(ultraThinResult.NumericGeometry.GetArea() > 0.0);
            Assert.Equal(13.5, ultraThinResult.Height, precision: 3);
            Assert.Equal(string.Empty, ultraThinResult.TrailingMeridiem);

            // Every individual digit '0'..'9' and ':' must be a non-empty, frozen, fillable area geometry.
            foreach (char ch in sample)
            {
                string single = ch.ToString();
                var p = ClockRailsGlyphBuilder.BuildTimeGeometry(single, 18.5, ClockFaceSurfaceKind.Pill36, 1.0);
                var u = ClockRailsGlyphBuilder.BuildTimeGeometry(single, 13.5, ClockFaceSurfaceKind.UltraThin24, 1.0);

                Assert.True(p.NumericGeometry.IsFrozen && !p.NumericGeometry.IsEmpty(), $"Pill36 glyph '{ch}' must be non-empty and frozen.");
                Assert.True(p.NumericGeometry.GetArea() > 0.0, $"Pill36 glyph '{ch}' must be fillable area geometry.");
                Assert.True(u.NumericGeometry.IsFrozen && !u.NumericGeometry.IsEmpty(), $"UltraThin24 glyph '{ch}' must be non-empty and frozen.");
                Assert.True(u.NumericGeometry.GetArea() > 0.0, $"UltraThin24 glyph '{ch}' must be fillable area geometry.");
            }
        });
    }

    [Fact]
    public void BuildTimeGeometry_EnforcesIdenticalWidthForNarrowAndWideDigits()
    {
        RunOnStaThread(() =>
        {
            foreach (var (surface, fontSize) in new[]
            {
                (ClockFaceSurfaceKind.Pill36, 18.5),
                (ClockFaceSurfaceKind.UltraThin24, 13.5)
            })
            {
                var narrow4 = ClockRailsGlyphBuilder.BuildTimeGeometry("11:11", fontSize, surface, 1.0);
                var wide4 = ClockRailsGlyphBuilder.BuildTimeGeometry("08:08", fontSize, surface, 1.0);
                Assert.Equal(narrow4.NumericWidth, wide4.NumericWidth);
                Assert.Equal(narrow4.DigitCellWidth, wide4.DigitCellWidth);
                Assert.Equal(narrow4.NumericWidth, ClockRailsGlyphBuilder.MeasureNumericWidth("11:11", fontSize, surface));
                Assert.Equal(wide4.NumericWidth, ClockRailsGlyphBuilder.MeasureNumericWidth("08:08", fontSize, surface));

                var narrow6 = ClockRailsGlyphBuilder.BuildTimeGeometry("11:11:11", fontSize, surface, 1.0);
                var wide6 = ClockRailsGlyphBuilder.BuildTimeGeometry("08:08:08", fontSize, surface, 1.0);
                Assert.Equal(narrow6.NumericWidth, wide6.NumericWidth);
                Assert.Equal(narrow6.DigitCellWidth, wide6.DigitCellWidth);
                Assert.Equal(narrow6.NumericWidth, ClockRailsGlyphBuilder.MeasureNumericWidth("11:11:11", fontSize, surface));
                Assert.Equal(wide6.NumericWidth, ClockRailsGlyphBuilder.MeasureNumericWidth("08:08:08", fontSize, surface));
            }
        });
    }

    [Fact]
    public void SplitNumericAndMeridiem_HandlesVietnameseAndEnglish12h()
    {
        Assert.Equal(("08:30", "CH"), ClockRailsGlyphBuilder.SplitNumericAndMeridiem("08:30 CH"));
        Assert.Equal(("12:00:59", "AM"), ClockRailsGlyphBuilder.SplitNumericAndMeridiem("12:00:59 AM"));
        Assert.Equal(("23:59", string.Empty), ClockRailsGlyphBuilder.SplitNumericAndMeridiem("23:59"));
        Assert.Equal(("07:15", "SA"), ClockRailsGlyphBuilder.SplitNumericAndMeridiem(" 07:15 SA "));
        Assert.Equal(("09:45", "PM"), ClockRailsGlyphBuilder.SplitNumericAndMeridiem("09:45PM"));
        Assert.Equal((string.Empty, string.Empty), ClockRailsGlyphBuilder.SplitNumericAndMeridiem(string.Empty));
    }

    [Fact]
    public void UltraThin24_UsesWideGapTwoRailModeDistinctFromPill36()
    {
        RunOnStaThread(() =>
        {
            // Compare both modes at the exact same font size to prove optical outline differs (3-rail vs 2-rail).
            var multiSameSize = ClockRailsGlyphBuilder.BuildTimeGeometry("08:08", 18.5, ClockFaceSurfaceKind.Pill36, 1.0);
            var twoSameSize = ClockRailsGlyphBuilder.BuildTimeGeometry("08:08", 18.5, ClockFaceSurfaceKind.UltraThin24, 1.0);

            Assert.NotEqual(multiSameSize.NumericGeometry.Bounds, twoSameSize.NumericGeometry.Bounds);
            Assert.NotEqual(multiSameSize.NumericGeometry.GetArea(), twoSameSize.NumericGeometry.GetArea());

            // Also verify production sizes (Pill36 = 18.5, UltraThin24 = 13.5) and measure actual rail counts/gaps.
            var pillOne = ClockRailsGlyphBuilder.BuildTimeGeometry("1", 18.5, ClockFaceSurfaceKind.Pill36, 1.0);
            var ultraOne = ClockRailsGlyphBuilder.BuildTimeGeometry("1", 13.5, ClockFaceSurfaceKind.UltraThin24, 1.0);

            var pillSpans = MeasureHorizontalFilledSpans(pillOne.NumericGeometry, y: pillOne.Height * 0.65);
            var ultraSpans = MeasureHorizontalFilledSpans(ultraOne.NumericGeometry, y: ultraOne.Height * 0.65);

            Assert.Equal(3, pillSpans.Count);
            Assert.Equal(2, ultraSpans.Count);

            double pillRailWidth = pillSpans[0].End - pillSpans[0].Start;
            double pillGap1 = pillSpans[1].Start - pillSpans[0].End;
            double pillGap2 = pillSpans[2].Start - pillSpans[1].End;

            double ultraRailWidth = ultraSpans[0].End - ultraSpans[0].Start;
            double ultraGap = ultraSpans[1].Start - ultraSpans[0].End;

            _output.WriteLine($"Pill36 (18.5px MultiRail): railWidth={pillRailWidth:F3} DIP, gaps=({pillGap1:F3}, {pillGap2:F3}) DIP");
            _output.WriteLine($"UltraThin24 (13.5px TwoRail): railWidth={ultraRailWidth:F3} DIP, innerGap={ultraGap:F3} DIP");

            Assert.True(ultraGap >= 1.2, $"Expected UltraThin24 TwoRail inner gap >= 1.2 DIP at 96 DPI, got {ultraGap:F3} DIP.");
            Assert.True(pillGap1 >= 0.85 && pillGap2 >= 0.85, $"Expected Pill36 MultiRail inner gaps >= 0.85 DIP, got ({pillGap1:F3}, {pillGap2:F3}).");

            // Ensure every glyph fits inside its vertical em-box [0..height] with balanced horizontal proportions.
            var pillZero = ClockRailsGlyphBuilder.BuildTimeGeometry("0", 18.5, ClockFaceSurfaceKind.Pill36, 1.0);
            var ultraZero = ClockRailsGlyphBuilder.BuildTimeGeometry("0", 13.5, ClockFaceSurfaceKind.UltraThin24, 1.0);
            Assert.False(pillZero.NumericGeometry.FillContains(new Point(pillZero.NumericGeometry.Bounds.Left + pillZero.NumericGeometry.Bounds.Width * 0.5, pillZero.Height * 0.5), 0.001, ToleranceType.Absolute));
            Assert.False(ultraZero.NumericGeometry.FillContains(new Point(ultraZero.NumericGeometry.Bounds.Left + ultraZero.NumericGeometry.Bounds.Width * 0.5, ultraZero.Height * 0.5), 0.001, ToleranceType.Absolute));

            foreach (char ch in "0123456789:")
            {
                var p = ClockRailsGlyphBuilder.BuildTimeGeometry(ch.ToString(), 18.5, ClockFaceSurfaceKind.Pill36, 1.0);
                var u = ClockRailsGlyphBuilder.BuildTimeGeometry(ch.ToString(), 13.5, ClockFaceSurfaceKind.UltraThin24, 1.0);
                Assert.True(p.NumericGeometry.Bounds.Top >= -0.01 && p.NumericGeometry.Bounds.Bottom <= p.Height + 0.01, $"Pill36 '{ch}' exceeds em-box height: {p.NumericGeometry.Bounds}");
                Assert.True(u.NumericGeometry.Bounds.Top >= -0.01 && u.NumericGeometry.Bounds.Bottom <= u.Height + 0.01, $"UltraThin24 '{ch}' exceeds em-box height: {u.NumericGeometry.Bounds}");
            }

            // Verify colon keeps distinct upper and lower open-center rings in both modes.
            var pillColon = ClockRailsGlyphBuilder.BuildTimeGeometry(":", 18.5, ClockFaceSurfaceKind.Pill36, 1.0);
            var ultraColon = ClockRailsGlyphBuilder.BuildTimeGeometry(":", 13.5, ClockFaceSurfaceKind.UltraThin24, 1.0);
            var pillColonCenterX = pillColon.NumericGeometry.Bounds.Left + pillColon.NumericGeometry.Bounds.Width * 0.5;
            var ultraColonCenterX = ultraColon.NumericGeometry.Bounds.Left + ultraColon.NumericGeometry.Bounds.Width * 0.5;
            Assert.False(pillColon.NumericGeometry.FillContains(new Point(pillColonCenterX, pillColon.Height * 0.5), 0.001, ToleranceType.Absolute));
            Assert.False(ultraColon.NumericGeometry.FillContains(new Point(ultraColonCenterX, ultraColon.Height * 0.5), 0.001, ToleranceType.Absolute));
            // MultiRail colon uses concentric dual-ring dots (3 filled spans across each half -> 4 spans total across dot diameter).
            var pillColonDotSpans = MeasureHorizontalFilledSpans(pillColon.NumericGeometry, y: pillColon.Height * (42.0 / 140.0));
            var ultraColonDotSpans = MeasureHorizontalFilledSpans(ultraColon.NumericGeometry, y: ultraColon.Height * (42.0 / 140.0));
            Assert.Equal(4, pillColonDotSpans.Count);
            Assert.Equal(2, ultraColonDotSpans.Count);

            // Preview24 shares TwoRail; Preview36 and Swatch12 share MultiRail.
            var preview24One = ClockRailsGlyphBuilder.BuildTimeGeometry("1", 13.5, ClockFaceSurfaceKind.Preview24, 1.0);
            var preview36One = ClockRailsGlyphBuilder.BuildTimeGeometry("1", 18.5, ClockFaceSurfaceKind.Preview36, 1.0);
            var swatchOne = ClockRailsGlyphBuilder.BuildTimeGeometry("1", 23.1, ClockFaceSurfaceKind.Swatch12, 1.0);

            Assert.Equal(2, MeasureHorizontalFilledSpans(preview24One.NumericGeometry, preview24One.Height * 0.65).Count);
            Assert.Equal(3, MeasureHorizontalFilledSpans(preview36One.NumericGeometry, preview36One.Height * 0.65).Count);
            Assert.Equal(3, MeasureHorizontalFilledSpans(swatchOne.NumericGeometry, swatchOne.Height * 0.65).Count);
        });
    }

    [Fact]
    public void OpticalClearances_MaintainMinimumGapsAcrossDigitBreakJunctions()
    {
        RunOnStaThread(() =>
        {
            // '4' diagonal-to-stem top apex gap at y = 2.0 (sampled slightly inside the top flat cap).
            var pillFour = ClockRailsGlyphBuilder.BuildTimeGeometry("4", 18.5, ClockFaceSurfaceKind.Pill36, 1.0);
            var ultraFour = ClockRailsGlyphBuilder.BuildTimeGeometry("4", 13.5, ClockFaceSurfaceKind.UltraThin24, 1.0);

            var pillFourTopSpans = MeasureHorizontalFilledSpans(pillFour.NumericGeometry, y: pillFour.Height * (3.0 / 140.0));
            var ultraFourTopSpans = MeasureHorizontalFilledSpans(ultraFour.NumericGeometry, y: ultraFour.Height * (3.0 / 140.0));

            Assert.Equal(6, pillFourTopSpans.Count); // 3 diagonal rails + 3 stem rails
            Assert.Equal(4, ultraFourTopSpans.Count); // 2 diagonal rails + 2 stem rails

            double pillFourApexGap = pillFourTopSpans[3].Start - pillFourTopSpans[2].End;
            double ultraFourApexGap = ultraFourTopSpans[2].Start - ultraFourTopSpans[1].End;
            double pillFourApexGapUnits = pillFourApexGap / (18.5 / 140.0);
            double ultraFourApexGapUnits = ultraFourApexGap / (13.5 / 140.0);

            // '4' crossbar-to-stem horizontal gap along the upper crossbar rail (y = 82.8).
            var ultraFourCrossSpans = MeasureHorizontalFilledSpans(ultraFour.NumericGeometry, y: ultraFour.Height * (82.8 / 140.0));
            Assert.Equal(3, ultraFourCrossSpans.Count); // crossbar upper rail + 2 stem rails
            double ultraFourCrossGap = ultraFourCrossSpans[1].Start - ultraFourCrossSpans[0].End;

            // '2' TwoRail vertical break above the bottom horizontal base bar along the outer left hook rail (x = 6.8).
            var ultraTwo = ClockRailsGlyphBuilder.BuildTimeGeometry("2", 13.5, ClockFaceSurfaceKind.UltraThin24, 1.0);
            double twoBreakX = ultraTwo.NumericGeometry.Bounds.Left + (2.8 / 92.0) * ultraTwo.NumericGeometry.Bounds.Width;
            var ultraTwoVertSpans = MeasureVerticalFilledSpans(ultraTwo.NumericGeometry, x: twoBreakX, yStart: ultraTwo.Height * (85.0 / 140.0), yEnd: ultraTwo.Height * (120.0 / 140.0));
            Assert.True(ultraTwoVertSpans.Count >= 2, $"Expected at least 2 vertical spans across '2' break, got {ultraTwoVertSpans.Count}.");
            double ultraTwoBreakGap = ultraTwoVertSpans[1].Start - ultraTwoVertSpans[0].End;

            // '7' TwoRail vertical break between top horizontal bar (y = 30.0) and diagonal outer-right rail top cap (y = 46.8, x ~ 88.3).
            var ultraSeven = ClockRailsGlyphBuilder.BuildTimeGeometry("7", 13.5, ClockFaceSurfaceKind.UltraThin24, 1.0);
            double sevenBreakX = ultraSeven.NumericGeometry.Bounds.Left + (84.3 / 92.0) * ultraSeven.NumericGeometry.Bounds.Width;
            var ultraSevenVertSpans = MeasureVerticalFilledSpans(ultraSeven.NumericGeometry, x: sevenBreakX, yStart: 0.0, yEnd: ultraSeven.Height * (75.0 / 140.0));
            Assert.True(ultraSevenVertSpans.Count >= 3, $"Expected 2 top bar rails + diagonal across '7' break, got {ultraSevenVertSpans.Count}.");
            double ultraSevenBreakGap = ultraSevenVertSpans[2].Start - ultraSevenVertSpans[1].End;

            // '8' TwoRail central waist vertical gap between upper and lower inner loops.
            var ultraEight = ClockRailsGlyphBuilder.BuildTimeGeometry("8", 13.5, ClockFaceSurfaceKind.UltraThin24, 1.0);
            double eightCenterX = ultraEight.NumericGeometry.Bounds.Left + ultraEight.NumericGeometry.Bounds.Width * 0.5;
            var ultraEightWaistSpans = MeasureVerticalFilledSpans(ultraEight.NumericGeometry, x: eightCenterX, yStart: ultraEight.Height * (50.0 / 140.0), yEnd: ultraEight.Height * (90.0 / 140.0));
            Assert.Equal(2, ultraEightWaistSpans.Count);
            double ultraEightWaistGap = ultraEightWaistSpans[1].Start - ultraEightWaistSpans[0].End;

            _output.WriteLine($"'4' apex gap: Pill36={pillFourApexGap:F3} DIP ({pillFourApexGapUnits:F2} units), UltraThin24={ultraFourApexGap:F3} DIP ({ultraFourApexGapUnits:F2} units)");
            _output.WriteLine($"UltraThin24 clearances: '4' cross={ultraFourCrossGap:F3} DIP, '2' break={ultraTwoBreakGap:F3} DIP, '7' break={ultraSevenBreakGap:F3} DIP, '8' waist={ultraEightWaistGap:F3} DIP");

            Assert.True(pillFourApexGapUnits >= 8.0, $"Expected Pill36 '4' apex gap >= 8.0 units, got {pillFourApexGapUnits:F2} units ({pillFourApexGap:F3} DIP).");
            Assert.True(ultraFourApexGap >= 1.2, $"Expected UltraThin24 '4' apex gap >= 1.2 DIP, got {ultraFourApexGap:F3} DIP ({ultraFourApexGapUnits:F2} units).");
            Assert.True(ultraFourCrossGap >= 1.2, $"Expected UltraThin24 '4' crossbar gap >= 1.2 DIP, got {ultraFourCrossGap:F3} DIP.");
            Assert.True(ultraTwoBreakGap >= 1.2, $"Expected UltraThin24 '2' base break gap >= 1.2 DIP, got {ultraTwoBreakGap:F3} DIP.");
            Assert.True(ultraSevenBreakGap >= 1.2, $"Expected UltraThin24 '7' top-bar break gap >= 1.2 DIP, got {ultraSevenBreakGap:F3} DIP.");
            Assert.True(ultraEightWaistGap >= 1.2, $"Expected UltraThin24 '8' waist gap >= 1.2 DIP, got {ultraEightWaistGap:F3} DIP.");
        });
    }

    private static List<(double Start, double End)> MeasureVerticalFilledSpans(Geometry geometry, double x, double yStart, double yEnd)
    {
        var spans = new List<(double Start, double End)>();
        const double step = 0.005;
        bool inside = false;
        double start = 0.0;

        for (double y = yStart; y <= yEnd; y += step)
        {
            bool hit = geometry.FillContains(new Point(x, y), 0.001, ToleranceType.Absolute);
            if (hit && !inside)
            {
                inside = true;
                start = y;
            }
            else if (!hit && inside)
            {
                inside = false;
                spans.Add((start, y));
            }
        }

        if (inside)
            spans.Add((start, yEnd));

        return spans;
    }

    private static List<(double Start, double End)> MeasureHorizontalFilledSpans(Geometry geometry, double y)
    {
        var bounds = geometry.Bounds;
        var spans = new List<(double Start, double End)>();
        const double step = 0.005;
        bool inside = false;
        double start = 0.0;

        for (double x = bounds.Left - 0.05; x <= bounds.Right + 0.05; x += step)
        {
            bool hit = geometry.FillContains(new Point(x, y), 0.001, ToleranceType.Absolute);
            if (hit && !inside)
            {
                inside = true;
                start = x;
            }
            else if (!hit && inside)
            {
                inside = false;
                spans.Add((start, x));
            }
        }

        if (inside)
            spans.Add((start, bounds.Right + 0.1));

        return spans;
    }

    private static void RunOnStaThread(Action action)
    {
        ExceptionDispatchInfo? captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        captured?.Throw();
    }
}
