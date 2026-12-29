using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using FloatingIsland.App.Controls;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Theme;
using Xunit.Abstractions;

namespace FloatingIsland.Tests.Theme;

public sealed class ClockFaceTextWpfTests
{
    private static readonly object AppInitLock = new();
    private readonly ITestOutputHelper _output;

    public ClockFaceTextWpfTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void AllEightStyles_RenderSolidAndGlassOnPill36AndUltraThin24WithoutError()
    {
        RunOnStaThread(() =>
        {
            EnsureWpfApplicationPackUriSupport();

            int combinationCount = 0;
            foreach (var spec in ClockFaceCatalog.Styles)
            {
                foreach (var material in new[] { ClockFaceMaterial.Solid, ClockFaceMaterial.Glass })
                {
                    foreach (var surface in new[] { ClockFaceSurfaceKind.Pill36, ClockFaceSurfaceKind.UltraThin24 })
                    {
                        var control = new ClockFaceText
                        {
                            Text = "08:30",
                            ClockStyle = spec.Style,
                            WeightStep = 0,
                            SurfaceKind = surface,
                            ColorHex = "#7DD3FC",
                            ColorShade = 0.75,
                            Material = material,
                            IslandTheme = IslandTheme.Obsidian,
                            IsHighContrast = false,
                            ReduceTransparency = false
                        };

                        var visual = RenderControl(control);

                        Assert.True(control.DesiredSize.Width > 0.0, $"{spec.DisplayName}/{material}/{surface} width must be > 0.");
                        Assert.True(control.DesiredSize.Height > 0.0, $"{spec.DisplayName}/{material}/{surface} height must be > 0.");
                        Assert.Null(control.Effect);
                        Assert.Null(control.CacheMode);
                        Assert.NotNull(visual.Drawing);
                        Assert.True(visual.Drawing!.Bounds.Width > 0.0 && visual.Drawing.Bounds.Height > 0.0,
                            $"{spec.DisplayName}/{material}/{surface} rendered empty drawing bounds.");
                        Assert.Equal(1, control.CacheEntryCount);
                        Assert.NotNull(control.LastResolvedAppearance);
                        Assert.Equal(material, control.LastResolvedAppearance!.EffectiveMaterial);
                        combinationCount++;
                    }
                }
            }

            Assert.Equal(32, combinationCount);
            _output.WriteLine($"Rendered all {combinationCount} style/material/surface combinations successfully.");
        });
    }

    [Fact]
    public void NonTabularFonts_LockDigitAdvanceAndOuterWidth()
    {
        RunOnStaThread(() =>
        {
            EnsureWpfApplicationPackUriSupport();

            var stylesToVerify = new[]
            {
                ClockFaceStyle.Stencil,
                ClockFaceStyle.Rails,
                ClockFaceStyle.Rounded,
                ClockFaceStyle.Slab,
                ClockFaceStyle.Condensed
            };

            foreach (var style in stylesToVerify)
            {
                foreach (var surface in new[] { ClockFaceSurfaceKind.Pill36, ClockFaceSurfaceKind.UltraThin24 })
                {
                    VerifyLockedPair(style, surface, "11:11", "08:08");
                    VerifyLockedPair(style, surface, "11:11:11", "08:08:08");
                }
            }
        });
    }

    [Fact]
    public void Cache_RemainsSingleSlotAcross120MinuteTicks()
    {
        RunOnStaThread(() =>
        {
            EnsureWpfApplicationPackUriSupport();

            var control = new ClockFaceText
            {
                ClockStyle = ClockFaceStyle.Default,
                SurfaceKind = ClockFaceSurfaceKind.Pill36,
                Material = ClockFaceMaterial.Glass,
                ColorHex = "#D8B4FE",
                IslandTheme = IslandTheme.MidnightGlass
            };

            for (int totalMinutes = 0; totalMinutes < 120; totalMinutes++)
            {
                int hour = totalMinutes / 60;
                int minute = totalMinutes % 60;
                control.Text = $"{hour:D2}:{minute:D2}";
                _ = RenderControl(control);
                Assert.Equal(1, control.CacheEntryCount);
            }
        });
    }

    [Fact]
    public void AccessibilityFallbacks_HighContrastAndReduceTransparency()
    {
        RunOnStaThread(() =>
        {
            EnsureWpfApplicationPackUriSupport();

            var highContrastControl = new ClockFaceText
            {
                Text = "12:34",
                ClockStyle = ClockFaceStyle.Serif,
                SurfaceKind = ClockFaceSurfaceKind.Pill36,
                ColorHex = "#7DD3FC",
                Material = ClockFaceMaterial.Glass,
                IslandTheme = IslandTheme.Obsidian,
                IsHighContrast = true,
                ReduceTransparency = false
            };

            _ = RenderControl(highContrastControl);
            Assert.NotNull(highContrastControl.LastResolvedAppearance);
            Assert.Equal(ClockFaceMaterial.Solid, highContrastControl.LastResolvedAppearance!.EffectiveMaterial);
            Assert.True(highContrastControl.LastResolvedAppearance.UsesHighContrastSystemBrush);
            Assert.Null(highContrastControl.LastResolvedAppearance.GlassSpec);
            Assert.Equal(SystemColors.WindowTextBrush.Color, ((SolidColorBrush)highContrastControl.LastSolidBrush!).Color);
            Assert.Same(SystemColors.WindowTextBrush, highContrastControl.LastSolidBrush);

            var reduceTransparencyControl = new ClockFaceText
            {
                Text = "12:34",
                ClockStyle = ClockFaceStyle.Default,
                SurfaceKind = ClockFaceSurfaceKind.Pill36,
                ColorHex = "#7DD3FC",
                Material = ClockFaceMaterial.Glass,
                IslandTheme = IslandTheme.Obsidian,
                IsHighContrast = false,
                ReduceTransparency = true
            };

            _ = RenderControl(reduceTransparencyControl);
            Assert.NotNull(reduceTransparencyControl.LastResolvedAppearance);
            Assert.Equal(ClockFaceMaterial.Glass, reduceTransparencyControl.LastResolvedAppearance!.EffectiveMaterial);
            Assert.NotNull(reduceTransparencyControl.LastResolvedAppearance.GlassSpec);
            Assert.True(reduceTransparencyControl.LastResolvedAppearance.GlassSpec!.BodyOpacityTop >= 0.92);
        });
    }

    [Fact]
    public void RailsWith12HourVietnameseMeridiem_RendersNumericVectorPlusInterSuffix()
    {
        RunOnStaThread(() =>
        {
            EnsureWpfApplicationPackUriSupport();

            foreach (var surface in new[] { ClockFaceSurfaceKind.Pill36, ClockFaceSurfaceKind.UltraThin24 })
            {
                var numericOnly = new ClockFaceText
                {
                    Text = "08:30",
                    ClockStyle = ClockFaceStyle.Rails,
                    SurfaceKind = surface,
                    Material = ClockFaceMaterial.Glass
                };

                var withMeridiem = new ClockFaceText
                {
                    Text = "08:30 CH",
                    ClockStyle = ClockFaceStyle.Rails,
                    SurfaceKind = surface,
                    Material = ClockFaceMaterial.Glass
                };

                var visualNumeric = RenderControl(numericOnly);
                var visualMeridiem = RenderControl(withMeridiem);

                Assert.True(withMeridiem.LastRenderedWidth > numericOnly.LastRenderedWidth,
                    $"Rails {surface} '08:30 CH' ({withMeridiem.LastRenderedWidth:F2}) should be wider than '08:30' ({numericOnly.LastRenderedWidth:F2}).");
                Assert.True(visualMeridiem.Drawing!.Bounds.Width > visualNumeric.Drawing!.Bounds.Width);
                Assert.True(withMeridiem.DesiredSize.Width > numericOnly.DesiredSize.Width);
                _output.WriteLine($"Rails {surface}: '08:30'={numericOnly.LastRenderedWidth:F2}, '08:30 CH'={withMeridiem.LastRenderedWidth:F2}");
            }
        });
    }

    [Fact]
    public void RailsGlass_UsesHairlineRimAndSkipsInnerHighlightToPreserveRailGaps()
    {
        RunOnStaThread(() =>
        {
            EnsureWpfApplicationPackUriSupport();

            foreach (var surface in new[] { ClockFaceSurfaceKind.Pill36, ClockFaceSurfaceKind.UltraThin24, ClockFaceSurfaceKind.Swatch12 })
            {
                var control = new ClockFaceText
                {
                    Text = "08:41",
                    ClockStyle = ClockFaceStyle.Rails,
                    SurfaceKind = surface,
                    Material = ClockFaceMaterial.Glass,
                    IslandTheme = IslandTheme.LiquidGlass
                };

                _ = RenderControl(control);

                Assert.NotNull(control.LastRimPen);
                Assert.True(control.LastRimPen!.Thickness <= 0.30,
                    $"Rails {surface} rim thickness {control.LastRimPen.Thickness:F2} is too thick and blurs rail gaps.");
                Assert.Null(control.LastInnerHighlightPen);
                Assert.Null(control.LastGroundingBrush);
            }
        });
    }

    [Fact]
    public void TextOnlyTick_ReusesBrushesAndPens_AndGlassToSolidClearsGlassResources()
    {
        RunOnStaThread(() =>
        {
            EnsureWpfApplicationPackUriSupport();

            var solid = new ClockFaceText
            {
                Text = "12:00",
                ClockStyle = ClockFaceStyle.Default,
                SurfaceKind = ClockFaceSurfaceKind.Pill36,
                Material = ClockFaceMaterial.Solid,
                ColorHex = "#7DD3FC",
                IslandTheme = IslandTheme.Obsidian
            };
            _ = RenderControl(solid);
            var initialSolidBrush = solid.LastSolidBrush;
            Assert.NotNull(initialSolidBrush);

            solid.Text = "12:01";
            _ = RenderControl(solid);
            Assert.Same(initialSolidBrush, solid.LastSolidBrush);

            var glass = new ClockFaceText
            {
                Text = "12:00",
                ClockStyle = ClockFaceStyle.Default,
                SurfaceKind = ClockFaceSurfaceKind.Pill36,
                Material = ClockFaceMaterial.Glass,
                ColorHex = "#7DD3FC",
                IslandTheme = IslandTheme.Obsidian
            };
            _ = RenderControl(glass);
            var initialBodyBrush = glass.LastBodyBrush;
            var initialRimPen = glass.LastRimPen;
            Assert.NotNull(initialBodyBrush);
            Assert.NotNull(initialRimPen);

            glass.Text = "12:01";
            _ = RenderControl(glass);
            Assert.Same(initialBodyBrush, glass.LastBodyBrush);
            Assert.Same(initialRimPen, glass.LastRimPen);

            glass.Material = ClockFaceMaterial.Solid;
            _ = RenderControl(glass);
            Assert.Null(glass.LastGroundingBrush);
            Assert.Null(glass.LastBodyBrush);
            Assert.Null(glass.LastInnerHighlightPen);
            Assert.Null(glass.LastRimPen);
        });
    }

    [Fact]
    public void ClockFaceMeasurer_LockedWidthIsAtLeastAsWideAsLiveTime()
    {
        RunOnStaThread(() =>
        {
            EnsureWpfApplicationPackUriSupport();

            var viCulture = CultureInfo.GetCultureInfo("vi-VN");
            var enCulture = CultureInfo.GetCultureInfo("en-US");

            foreach (var spec in ClockFaceCatalog.Styles)
            {
                foreach (var surface in new[] { ClockFaceSurfaceKind.Pill36, ClockFaceSurfaceKind.UltraThin24 })
                {
                    double locked24 = ClockFaceMeasurer.MeasureLockedClockWidth(
                        use24Hour: true,
                        showSeconds: false,
                        culture: viCulture,
                        style: spec.Style,
                        weightStep: 0,
                        surface: surface,
                        pixelsPerDip: 1.0);

                    foreach (var sample in new[] { "08:08", "11:11" })
                    {
                        var control = new ClockFaceText
                        {
                            Text = sample,
                            ClockStyle = spec.Style,
                            WeightStep = 0,
                            SurfaceKind = surface
                        };
                        _ = RenderControl(control);
                        Assert.True(locked24 >= control.LastRenderedWidth - 0.001,
                            $"{spec.DisplayName}/{surface} locked24={locked24:F3} < '{sample}'={control.LastRenderedWidth:F3}");
                    }

                    double locked12Vi = ClockFaceMeasurer.MeasureLockedClockWidth(
                        use24Hour: false,
                        showSeconds: true,
                        culture: viCulture,
                        style: spec.Style,
                        weightStep: 0,
                        surface: surface,
                        pixelsPerDip: 1.0);

                    double locked12En = ClockFaceMeasurer.MeasureLockedClockWidth(
                        use24Hour: false,
                        showSeconds: true,
                        culture: enCulture,
                        style: spec.Style,
                        weightStep: 0,
                        surface: surface,
                        pixelsPerDip: 1.0);

                    foreach (var sample in new[] { "08:08:08 SA", "08:08:08 CH", "11:11:11 CH" })
                    {
                        var control = new ClockFaceText
                        {
                            Text = sample,
                            ClockStyle = spec.Style,
                            WeightStep = 0,
                            SurfaceKind = surface
                        };
                        _ = RenderControl(control);
                        Assert.True(locked12Vi >= control.LastRenderedWidth - 0.001,
                            $"{spec.DisplayName}/{surface} locked12Vi={locked12Vi:F3} < '{sample}'={control.LastRenderedWidth:F3}");
                    }

                    foreach (var sample in new[] { "08:08:08 AM", "08:08:08 PM", "11:11:11 AM" })
                    {
                        var control = new ClockFaceText
                        {
                            Text = sample,
                            ClockStyle = spec.Style,
                            WeightStep = 0,
                            SurfaceKind = surface
                        };
                        _ = RenderControl(control);
                        Assert.True(locked12En >= control.LastRenderedWidth - 0.001,
                            $"{spec.DisplayName}/{surface} locked12En={locked12En:F3} < '{sample}'={control.LastRenderedWidth:F3}");
                    }
                }
            }
        });
    }

    private void VerifyLockedPair(ClockFaceStyle style, ClockFaceSurfaceKind surface, string narrow, string wide)
    {
        var narrowControl = new ClockFaceText
        {
            Text = narrow,
            ClockStyle = style,
            WeightStep = 0,
            SurfaceKind = surface
        };

        var wideControl = new ClockFaceText
        {
            Text = wide,
            ClockStyle = style,
            WeightStep = 0,
            SurfaceKind = surface
        };

        _ = RenderControl(narrowControl);
        _ = RenderControl(wideControl);

        Assert.Equal(narrowControl.LastRenderedWidth, wideControl.LastRenderedWidth, precision: 6);
        Assert.Equal(narrowControl.LastDigitXOffsets.Count, wideControl.LastDigitXOffsets.Count);
        Assert.Equal(narrow.Length, narrowControl.LastDigitXOffsets.Count);

        for (int i = 0; i < narrowControl.LastDigitXOffsets.Count; i++)
        {
            Assert.Equal(narrowControl.LastDigitXOffsets[i], wideControl.LastDigitXOffsets[i], precision: 6);
        }

        _output.WriteLine($"{style}/{surface} '{narrow}' vs '{wide}': width={wideControl.LastRenderedWidth:F3}, offsets=[{string.Join(", ", wideControl.LastDigitXOffsets.Select(x => x.ToString("F2", CultureInfo.InvariantCulture)))}]");
    }

    private static DrawingVisual RenderControl(ClockFaceText control)
    {
        control.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        control.Arrange(new Rect(control.DesiredSize));

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            control.RenderForTests(dc);
        }

        return visual;
    }

    private static void EnsureWpfApplicationPackUriSupport()
    {
        lock (AppInitLock)
        {
            if (Application.Current is null)
            {
                try
                {
                    _ = new Application();
                }
                catch (InvalidOperationException) when (Application.Current is not null)
                {
                    // Another parallel test fixture initialized WPF Application first.
                }
            }
        }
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
