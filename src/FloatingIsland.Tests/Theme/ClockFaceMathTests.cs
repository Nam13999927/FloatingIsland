using System.Globalization;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Theme;

namespace FloatingIsland.Tests.Theme;

public sealed class ClockFaceMathTests
{
    [Fact]
    public void ResolveWeight_EnforcesUltraThin24FloorForStep1Only()
    {
        Assert.Equal(600, ClockFaceMath.ResolveWeight(ClockFaceStyle.Default, 0, ClockFaceSurfaceKind.Pill36));
        Assert.Equal(300, ClockFaceMath.ResolveWeight(ClockFaceStyle.Default, 1, ClockFaceSurfaceKind.Pill36));
        Assert.Equal(400, ClockFaceMath.ResolveWeight(ClockFaceStyle.Default, 1, ClockFaceSurfaceKind.UltraThin24));
        Assert.Equal(400, ClockFaceMath.ResolveWeight(ClockFaceStyle.Default, 2, ClockFaceSurfaceKind.UltraThin24));
        Assert.Equal(500, ClockFaceMath.ResolveWeight(ClockFaceStyle.Default, 3, ClockFaceSurfaceKind.UltraThin24));

        Assert.Equal(700, ClockFaceMath.ResolveWeight(ClockFaceStyle.Rounded, 0, ClockFaceSurfaceKind.Pill36));
        Assert.Equal(400, ClockFaceMath.ResolveWeight(ClockFaceStyle.Rounded, 1, ClockFaceSurfaceKind.Pill36));
        Assert.Equal(600, ClockFaceMath.ResolveWeight(ClockFaceStyle.Rounded, 1, ClockFaceSurfaceKind.UltraThin24));

        Assert.Equal(400, ClockFaceMath.ResolveWeight(ClockFaceStyle.Rails, 0, ClockFaceSurfaceKind.Pill36));
        Assert.Equal(400, ClockFaceMath.ResolveWeight(ClockFaceStyle.Rails, 1, ClockFaceSurfaceKind.UltraThin24));
        Assert.Equal(400, ClockFaceMath.ResolveWeight(ClockFaceStyle.Rails, 5, ClockFaceSurfaceKind.Pill36));
    }

    [Fact]
    public void ResolveEffectiveColor_Shade075IsExactNeutralBaselineInSolid()
    {
        foreach (var preset in ClockFaceCatalog.PresetColors)
        {
            Assert.True(ClockFaceMath.TryParseHexColor(preset.Hex, out var expected));
            var actual = ClockFaceMath.ResolveEffectiveColor(
                preset.Hex,
                0.75,
                ClockFaceMaterial.Solid,
                IslandTheme.Obsidian,
                out bool wasClamped);

            Assert.False(wasClamped);
            Assert.Equal(255, actual.A);
            Assert.Equal(expected, actual);
        }
    }

    [Fact]
    public void ResolveEffectiveColor_SolidAlwaysOpaqueAcrossAllShades()
    {
        double[] shades = { 0.0, 0.25, 0.5, 0.75, 1.0 };
        foreach (var preset in ClockFaceCatalog.PresetColors)
        {
            foreach (var shade in shades)
            {
                var actual = ClockFaceMath.ResolveEffectiveColor(
                    preset.Hex,
                    shade,
                    ClockFaceMaterial.Solid,
                    IslandTheme.Obsidian,
                    out _);

                Assert.Equal(255, actual.A);
            }
        }
    }

    [Fact]
    public void ResolveEffectiveColor_DarkThemesEnforceAtLeast45To1()
    {
        var darkThemes = new[]
        {
            (IslandTheme.Obsidian, new ArgbColor(0xFF, 0x0C, 0x0C, 0x0F)),
            (IslandTheme.MidnightGlass, new ArgbColor(0xFF, 0x18, 0x1A, 0x24)),
            (IslandTheme.AdaptiveTint, new ArgbColor(0xFF, 0x18, 0x1A, 0x24))
        };
        var darkHexes = new[] { "#101018", "#2A0A3D" };

        foreach (var (theme, bg) in darkThemes)
        {
            foreach (var hex in darkHexes)
            {
                var resolved = ClockFaceMath.ResolveEffectiveColor(
                    hex,
                    0.75,
                    ClockFaceMaterial.Solid,
                    theme,
                    out bool wasClamped);

                Assert.True(wasClamped, $"Expected {hex} to be clamped on {theme}");
                Assert.True(ClockFaceMath.ComputeContrastRatio(resolved, bg) >= 4.5,
                    $"Expected contrast >= 4.5 for {hex} on {theme}");
            }
        }
    }

    [Fact]
    public void ResolveEffectiveColor_LiquidGlassEnforcesAtLeast3To1AndBoostsGlassBacking()
    {
        var lgBg = new ArgbColor(0xFF, 0x6B, 0x6B, 0x6B);
        double bgLum = ClockFaceMath.ComputeRelativeLuminance(lgBg);
        var testHexes = new[] { "#101018", "#101014", "#2A0A3D", "#000080", "#4F7CFF", "#005522" };

        foreach (var hex in testHexes)
        {
            Assert.True(ClockFaceMath.TryParseHexColor(hex, out var inputColor));
            var resolved = ClockFaceMath.ResolveEffectiveColor(
                hex,
                0.75,
                ClockFaceMaterial.Glass,
                IslandTheme.LiquidGlass,
                out bool wasClamped);

            if (ClockFaceMath.ComputeRelativeLuminance(inputColor) <= bgLum)
                Assert.True(wasClamped, $"Expected dark color {hex} to be clamped lighter on LiquidGlass");

            Assert.True(ClockFaceMath.ComputeRelativeLuminance(resolved) > bgLum,
                $"Expected resolved luminance for {hex} to exceed LiquidGlass backdrop luminance");
            Assert.True(ClockFaceMath.ComputeContrastRatio(resolved, lgBg) >= 3.0,
                $"Expected contrast >= 3.0 for {hex} on LiquidGlass");
        }

        var obsidianGlass = ClockFaceMath.ResolveAppearance(
            ClockFaceStyle.Default,
            0,
            ClockFaceSurfaceKind.Pill36,
            "#7DD3FC",
            0.75,
            ClockFaceMaterial.Glass,
            IslandTheme.Obsidian,
            isHighContrast: false,
            reduceTransparency: false);

        var liquidGlass = ClockFaceMath.ResolveAppearance(
            ClockFaceStyle.Default,
            0,
            ClockFaceSurfaceKind.Pill36,
            "#7DD3FC",
            0.75,
            ClockFaceMaterial.Glass,
            IslandTheme.LiquidGlass,
            isHighContrast: false,
            reduceTransparency: false);

        Assert.NotNull(obsidianGlass.GlassSpec);
        Assert.NotNull(liquidGlass.GlassSpec);
        Assert.InRange(liquidGlass.GlassSpec!.GroundingAlpha, 0.34, 0.40);
        double boost = liquidGlass.GlassSpec.BodyOpacityTop - obsidianGlass.GlassSpec!.BodyOpacityTop;
        Assert.InRange(boost, 0.10, 0.15);
    }

    [Fact]
    public void ResolveAppearance_DoesNotBreakGlassOpacityDeltaForShade()
    {
        var surfaces = new[] { ClockFaceSurfaceKind.Pill36, ClockFaceSurfaceKind.Preview36 };
        var themes = new[] { IslandTheme.Obsidian, IslandTheme.LiquidGlass };
        double[] shades = { 0.0, 0.25, 0.5, 0.75, 1.0 };

        foreach (var surface in surfaces)
        {
            foreach (var theme in themes)
            {
                double prev = -1.0;
                foreach (var shade in shades)
                {
                    var app = ClockFaceMath.ResolveAppearance(
                        ClockFaceStyle.Default,
                        0,
                        surface,
                        "#FFFFFF",
                        shade,
                        ClockFaceMaterial.Glass,
                        theme,
                        isHighContrast: false,
                        reduceTransparency: false);

                    Assert.NotNull(app.GlassSpec);
                    Assert.True(app.GlassSpec!.BodyOpacityTop > prev,
                        $"Expected BodyOpacityTop strictly increasing on {surface}/{theme} at shade {shade}: {prev} -> {app.GlassSpec.BodyOpacityTop}");
                    prev = app.GlassSpec.BodyOpacityTop;
                }
            }
        }
    }

    [Fact]
    public void ResolveAppearance_HighContrastAndReduceTransparencyFallbacks()
    {
        var hc = ClockFaceMath.ResolveAppearance(
            ClockFaceStyle.Default,
            0,
            ClockFaceSurfaceKind.Pill36,
            "#7DD3FC",
            0.75,
            ClockFaceMaterial.Glass,
            IslandTheme.LiquidGlass,
            isHighContrast: true,
            reduceTransparency: false);

        Assert.Equal(ClockFaceMaterial.Solid, hc.EffectiveMaterial);
        Assert.True(hc.UsesHighContrastSystemBrush);
        Assert.Null(hc.GlassSpec);

        var rt = ClockFaceMath.ResolveAppearance(
            ClockFaceStyle.Default,
            0,
            ClockFaceSurfaceKind.Pill36,
            "#7DD3FC",
            0.0,
            ClockFaceMaterial.Glass,
            IslandTheme.Obsidian,
            isHighContrast: false,
            reduceTransparency: true);

        Assert.Equal(ClockFaceMaterial.Glass, rt.EffectiveMaterial);
        Assert.False(rt.UsesHighContrastSystemBrush);
        Assert.NotNull(rt.GlassSpec);
        Assert.True(rt.GlassSpec!.BodyOpacityTop >= 0.92);
        Assert.True(rt.GlassSpec.BodyOpacityBottom >= 0.92);
    }

    [Fact]
    public void BuildWidestTimeSample_Covers24hAnd12hCultures()
    {
        var enUs = CultureInfo.GetCultureInfo("en-US");
        var viVn = CultureInfo.GetCultureInfo("vi-VN");

        Assert.Equal("88:88", ClockFaceMath.BuildWidestTimeSample(true, false, enUs));
        Assert.Equal("88:88:88", ClockFaceMath.BuildWidestTimeSample(true, true, enUs));

        var en12 = ClockFaceMath.BuildWidestTimeSample(false, false, enUs);
        var en12Sec = ClockFaceMath.BuildWidestTimeSample(false, true, enUs);
        Assert.StartsWith("88:88 ", en12, StringComparison.Ordinal);
        Assert.StartsWith("88:88:88 ", en12Sec, StringComparison.Ordinal);
        Assert.True(en12.EndsWith("PM", StringComparison.Ordinal) || en12.EndsWith("AM", StringComparison.Ordinal));
        Assert.Equal("88:88 PM", en12);
        Assert.Equal("88:88:88 PM", en12Sec);

        var vi12 = ClockFaceMath.BuildWidestTimeSample(false, false, viVn);
        Assert.StartsWith("88:88 ", vi12, StringComparison.Ordinal);
        Assert.True(vi12.EndsWith("CH", StringComparison.Ordinal) || vi12.EndsWith("SA", StringComparison.Ordinal));
        Assert.Equal("88:88 CH", vi12);
    }

    [Theory]
    [InlineData("#FFFFFF", true)]
    [InlineData("#101018", true)]
    [InlineData("#7dd3fc", true)]
    [InlineData("FFFFFF", false)]
    [InlineData("#FFF", false)]
    [InlineData("#12345678", false)]
    [InlineData("#GGGGGG", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void TryParseHexColor_ValidatesStrictRRGGBB(string? hex, bool expected)
    {
        Assert.Equal(expected, ClockFaceMath.TryParseHexColor(hex, out _));
    }

    [Fact]
    public void ResolveAppearance_DarkThemeGlass_EnforcesComposited45To1AndKeepsWhiteUnclamped()
    {
        var midnightBg = ClockFaceMath.GetReferenceBackdrop(IslandTheme.MidnightGlass);
        var dimGlass = ClockFaceMath.ResolveAppearance(
            ClockFaceStyle.Default,
            0,
            ClockFaceSurfaceKind.Pill36,
            "#828282",
            0.75,
            ClockFaceMaterial.Glass,
            IslandTheme.MidnightGlass,
            isHighContrast: false,
            reduceTransparency: false);

        Assert.True(dimGlass.WasContrastClamped);
        Assert.NotNull(dimGlass.GlassSpec);
        double repAlpha = (dimGlass.GlassSpec!.BodyOpacityTop + dimGlass.GlassSpec.BodyOpacityBottom) * 0.5;
        byte alphaByte = (byte)Math.Clamp((int)Math.Round(repAlpha * 255.0), 0, 255);
        var compositedTint = new ArgbColor(alphaByte, dimGlass.GlassTintColor.R, dimGlass.GlassTintColor.G, dimGlass.GlassTintColor.B);
        Assert.True(ClockFaceMath.ComputeContrastRatio(compositedTint, midnightBg) >= 4.5,
            $"Expected composited contrast >= 4.5 for lifted #828282 Glass on MidnightGlass at alpha={alphaByte}/255.");

        var darkThemes = new[] { IslandTheme.Obsidian, IslandTheme.MidnightGlass, IslandTheme.AdaptiveTint };
        foreach (var theme in darkThemes)
        {
            foreach (var shade in new[] { 0.0, 0.75 })
            {
                var whiteGlass = ClockFaceMath.ResolveAppearance(
                    ClockFaceStyle.Default,
                    0,
                    ClockFaceSurfaceKind.Pill36,
                    "#FFFFFF",
                    shade,
                    ClockFaceMaterial.Glass,
                    theme,
                    isHighContrast: false,
                    reduceTransparency: false);

                Assert.False(whiteGlass.WasContrastClamped,
                    $"Expected #FFFFFF Glass at shade {shade} on {theme} to stay unclamped.");
            }
        }
    }
}
