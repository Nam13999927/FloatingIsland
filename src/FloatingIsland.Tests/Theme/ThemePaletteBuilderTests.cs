using FloatingIsland.Core.Config;
using FloatingIsland.Core.Theme;

namespace FloatingIsland.Tests.Theme;

public sealed class ThemePaletteBuilderTests
{
    [Fact]
    public void Obsidian_MatchesCanonicalBaseColors()
    {
        var palette = ThemePaletteBuilder.Build(IslandTheme.Obsidian);

        Assert.Equal(new ArgbColor(0xFF, 0x0C, 0x0C, 0x0F), palette.NotchBg);
        Assert.Equal(new ArgbColor(0x14, 0xFF, 0xFF, 0xFF), palette.ShellRim);
        Assert.Equal(new ArgbColor(0xFF, 0x13, 0x13, 0x18), palette.SidebarBg);
        Assert.Equal(new ArgbColor(0xFF, 0x1A, 0x1A, 0x21), palette.CardBg);
        Assert.Equal(new ArgbColor(0xFF, 0x1A, 0x1A, 0x21), palette.MediaCardBg);
        Assert.Equal(new ArgbColor(0xFF, 0x22, 0x22, 0x2B), palette.CardHoverBg);
        Assert.Equal(new ArgbColor(0xFF, 0x26, 0x28, 0x36), palette.CardSelectedBg);
        Assert.Equal(new ArgbColor(0x12, 0xFF, 0xFF, 0xFF), palette.Hairline);
        Assert.Equal(new ArgbColor(0xFF, 0x0C, 0x0C, 0x0F), palette.ShadowLayerFill);
    }

    [Fact]
    public void MidnightGlass_TranslucentIsland_OpaqueSettings()
    {
        var palette = ThemePaletteBuilder.Build(IslandTheme.MidnightGlass);

        Assert.Equal(new ArgbColor(0xE0, 0x12, 0x12, 0x1A), palette.NotchBg);
        Assert.Equal(new ArgbColor(0x29, 0xFF, 0xFF, 0xFF), palette.ShellRim);
        Assert.Equal(new ArgbColor(0xB8, 0x18, 0x18, 0x22), palette.SidebarBg);
        Assert.Equal(new ArgbColor(0xC4, 0x1E, 0x1E, 0x28), palette.CardBg);
        Assert.Equal(new ArgbColor(0xCC, 0x26, 0x26, 0x34), palette.CardHoverBg);
        Assert.Equal(new ArgbColor(0xD4, 0x2A, 0x2D, 0x3E), palette.CardSelectedBg);
        Assert.Equal(new ArgbColor(0x1C, 0xFF, 0xFF, 0xFF), palette.Hairline);
        Assert.Equal(new ArgbColor(0x38, 0x00, 0x00, 0x00), palette.ShadowLayerFill);

        Assert.Equal(0xFF, palette.SettingsBg.A);
        Assert.Equal(0xFF, palette.SettingsSidebar.A);
        Assert.Equal(0xFF, palette.SettingsCard.A);
        Assert.Equal(new ArgbColor(0xFF, 0x12, 0x12, 0x1A), palette.SettingsBg);
        Assert.Equal(new ArgbColor(0xFF, 0x18, 0x18, 0x22), palette.SettingsSidebar);
        Assert.Equal(new ArgbColor(0xFF, 0x1E, 0x1E, 0x28), palette.SettingsCard);
    }

    [Fact]
    public void MidnightGlass_WithReduceTransparency_ReturnsFullyOpaqueSurfacesPreservingRgb()
    {
        var translucent = ThemePaletteBuilder.Build(IslandTheme.MidnightGlass, reduceTransparency: false);
        var opaque = ThemePaletteBuilder.Build(IslandTheme.MidnightGlass, reduceTransparency: true);

        Assert.Equal(0xFF, opaque.NotchBg.A);
        Assert.Equal(0xFF, opaque.SidebarBg.A);
        Assert.Equal(0xFF, opaque.CardBg.A);
        Assert.Equal(0xFF, opaque.MediaCardBg.A);
        Assert.Equal(0xFF, opaque.CardHoverBg.A);
        Assert.Equal(0xFF, opaque.CardSelectedBg.A);
        Assert.Equal(0xFF, opaque.NavTrackBg.A);
        Assert.Equal(0xFF, opaque.NavHoverBg.A);
        Assert.Equal(0xFF, opaque.NavActiveBg.A);
        Assert.Equal(0xFF, opaque.UtilityCircleBg.A);
        Assert.Equal(0xFF, opaque.UtilityCircleHoverBg.A);
        Assert.Equal(0xFF, opaque.InputBg.A);
        Assert.Equal(0xFF, opaque.ShadowLayerFill.A);
        Assert.Equal(0xFF, opaque.ToolTipBg.A);

        Assert.Equal((translucent.NotchBg.R, translucent.NotchBg.G, translucent.NotchBg.B),
            (opaque.NotchBg.R, opaque.NotchBg.G, opaque.NotchBg.B));
        Assert.Equal((translucent.CardBg.R, translucent.CardBg.G, translucent.CardBg.B),
            (opaque.CardBg.R, opaque.CardBg.G, opaque.CardBg.B));
        Assert.Equal((translucent.SidebarBg.R, translucent.SidebarBg.G, translucent.SidebarBg.B),
            (opaque.SidebarBg.R, opaque.SidebarBg.G, opaque.SidebarBg.B));
    }

    [Fact]
    public void AllThemes_ToolTipBgIsOpaque_AndMeetsWcagAAOnWhiteBackground()
    {
        var white = new ArgbColor(0xFF, 0xFF, 0xFF, 0xFF);
        var palettes = new[]
        {
            ThemePaletteBuilder.Build(IslandTheme.Obsidian),
            ThemePaletteBuilder.Build(IslandTheme.MidnightGlass, reduceTransparency: false),
            ThemePaletteBuilder.Build(IslandTheme.MidnightGlass, reduceTransparency: true),
            ThemePaletteBuilder.Build(IslandTheme.AdaptiveTint, new ArgbColor(0xFF, 0xFF, 0x40, 0x80)),
            ThemePaletteBuilder.Build(IslandTheme.LiquidGlass, reduceTransparency: false),
            ThemePaletteBuilder.Build(IslandTheme.LiquidGlass, reduceTransparency: true)
        };

        foreach (var p in palettes)
        {
            Assert.Equal(0xFF, p.ToolTipBg.A);
            var effectiveBg = CompositeOver(p.ToolTipBg, white);
            var effectivePrimary = CompositeOver(p.TextPrimary, effectiveBg);
            var effectiveSecondary = CompositeOver(p.TextSecondary, effectiveBg);
            var effectiveMuted = CompositeOver(p.TextMuted, effectiveBg);

            Assert.True(ContrastRatio(effectivePrimary, effectiveBg) >= 4.5,
                $"Primary tooltip contrast failed for bg {p.ToolTipBg}");
            Assert.True(ContrastRatio(effectiveSecondary, effectiveBg) >= 4.5,
                $"Secondary tooltip contrast failed for bg {p.ToolTipBg}");
            Assert.True(ContrastRatio(effectiveMuted, effectiveBg) >= 4.5,
                $"Muted tooltip contrast failed for bg {p.ToolTipBg}");
        }
    }

    [Fact]
    public void HighContrast_DarkAndLightSystemThemes_MapSystemColorsAndStayOpaque()
    {
        var aquatic = new HighContrastSystemColors(
            Window: new(0xFF, 0x20, 0x20, 0x20),
            WindowText: new(0xFF, 0xFF, 0xFF, 0xFF),
            Control: new(0xFF, 0x2D, 0x2D, 0x2D),
            Highlight: new(0xFF, 0x8E, 0xE3, 0xF0),
            HighlightText: new(0xFF, 0x26, 0x3B, 0x50),
            GrayText: new(0xFF, 0xA6, 0xA6, 0xA6),
            Border: new(0xFF, 0xFF, 0xFF, 0xFF));

        var darkHc = ThemePaletteBuilder.BuildHighContrast(aquatic);
        Assert.Equal(aquatic.Window, darkHc.NotchBg);
        Assert.Equal(aquatic.Window, darkHc.SettingsBg);
        Assert.Equal(aquatic.Window, darkHc.ToolTipBg);
        Assert.Equal(aquatic.WindowText, darkHc.TextPrimary);
        Assert.Equal(aquatic.WindowText, darkHc.TextSecondary);
        Assert.Equal(aquatic.GrayText, darkHc.TextMuted);
        Assert.Equal(aquatic.Control, darkHc.CardSelectedBg);
        Assert.Equal(aquatic.Control, darkHc.UtilityCircleHoverBg);
        Assert.Equal(aquatic.Highlight, darkHc.NavActiveBg);
        Assert.Equal(aquatic.HighlightText, darkHc.SelectionFg);
        Assert.Equal(aquatic.Highlight, darkHc.AccentPrimary);
        Assert.Equal(aquatic.HighlightText, darkHc.AccentPrimaryFg);
        Assert.Equal(aquatic.Highlight, darkHc.PrimaryActionBg);
        Assert.Equal(aquatic.HighlightText, darkHc.PrimaryActionFg);
        Assert.Equal(aquatic.Highlight, darkHc.ToggleTrackChecked);
        Assert.Equal(aquatic.Control, darkHc.ToggleTrackUnchecked);
        Assert.Equal(aquatic.WindowText, darkHc.ToggleThumb);
        Assert.Equal(aquatic.Highlight, darkHc.FocusRing);
        Assert.Equal(aquatic.Window, darkHc.FocusRingInner);

        AssertHighContrastReadability(darkHc, "Aquatic");

        var desert = new HighContrastSystemColors(
            Window: new(0xFF, 0xFF, 0xFA, 0xEF),
            WindowText: new(0xFF, 0x3D, 0x3D, 0x3D),
            Control: new(0xFF, 0xFF, 0xFA, 0xEF),
            Highlight: new(0xFF, 0x90, 0x39, 0x09),
            HighlightText: new(0xFF, 0xFF, 0xF5, 0xE3),
            GrayText: new(0xFF, 0x67, 0x67, 0x67),
            Border: new(0xFF, 0x3D, 0x3D, 0x3D));

        var lightHc = ThemePaletteBuilder.BuildHighContrast(desert);
        Assert.Equal(desert.Window, lightHc.NotchBg);
        Assert.Equal(desert.WindowText, lightHc.TextPrimary);
        Assert.Equal(desert.Control, lightHc.CardSelectedBg);
        Assert.Equal(desert.Control, lightHc.UtilityCircleHoverBg);
        Assert.Equal(desert.Highlight, lightHc.NavActiveBg);
        Assert.Equal(desert.HighlightText, lightHc.SelectionFg);
        Assert.Equal(desert.HighlightText, lightHc.PrimaryActionFg);
        Assert.Equal(0xFF, lightHc.Hairline.A);
        Assert.Equal(0xFF, lightHc.ShellRim.A);
        Assert.Equal(0xFF, lightHc.ToolTipBg.A);

        AssertHighContrastReadability(lightHc, "Desert");

        AssertDualStrokeFocusContrast(ThemePaletteBuilder.Build(IslandTheme.Obsidian), "Obsidian");
        AssertDualStrokeFocusContrast(ThemePaletteBuilder.Build(IslandTheme.MidnightGlass, reduceTransparency: true), "MidnightGlassOpaque");
        AssertDualStrokeFocusContrast(ThemePaletteBuilder.Build(IslandTheme.LiquidGlass, reduceTransparency: false), "LiquidGlass");
        AssertDualStrokeFocusContrast(ThemePaletteBuilder.Build(IslandTheme.LiquidGlass, reduceTransparency: true), "LiquidGlassFallback");
    }

    [Fact]
    public void LiquidGlass_TranslucentAndFallback_PreserveSharedStaticShellAndBrightTextTokens()
    {
        var active = ThemePaletteBuilder.Build(IslandTheme.LiquidGlass, reduceTransparency: false);
        Assert.True(active.NotchBg.A > 0);
        Assert.True(active.ShellRim.A > 0);
        Assert.Equal(new ArgbColor(0xFF, 0xFF, 0xFF, 0xFF), active.TextPrimary);
        Assert.Equal(new ArgbColor(0xE0, 0xFF, 0xFF, 0xFF), active.TextSecondary);
        Assert.Equal(new ArgbColor(0xC7, 0xFF, 0xFF, 0xFF), active.TextMuted);
        Assert.Equal(0xFF, active.SettingsBg.A);
        Assert.Equal(0xFF, active.SettingsSidebar.A);
        Assert.Equal(0xFF, active.SettingsCard.A);
        Assert.Equal(0xFF, active.ToolTipBg.A);
        Assert.True(active.CardBg.A < 0xFF);
        Assert.True(active.NavTrackBg.A < 0xFF);

        // Verify WCAG AA on internal dark-tinted Liquid Glass cards/nav over simulated white backdrop (Crystal scrim 0.58)
        var scrimOnWhite = new ArgbColor(0xFF, 0x6B, 0x6B, 0x6B); // 1 - 0.58 = 0.42 -> 107
        var cardOnWhite = CompositeOver(active.CardBg, scrimOnWhite);
        var navActiveOnWhite = CompositeOver(active.NavActiveBg, scrimOnWhite);
        Assert.True(ContrastRatio(CompositeOver(active.TextPrimary, cardOnWhite), cardOnWhite) >= 4.5);
        Assert.True(ContrastRatio(CompositeOver(active.TextSecondary, cardOnWhite), cardOnWhite) >= 4.5);
        Assert.True(ContrastRatio(CompositeOver(active.SelectionFg, navActiveOnWhite), navActiveOnWhite) >= 4.5);

        var fallback = ThemePaletteBuilder.Build(IslandTheme.LiquidGlass, reduceTransparency: true);
        Assert.Equal(0xFF, fallback.NotchBg.A);
        Assert.Equal(0xFF, fallback.SidebarBg.A);
        Assert.Equal(0xFF, fallback.CardBg.A);
        Assert.Equal(0xFF, fallback.MediaCardBg.A);
        Assert.Equal(0xFF, fallback.NavTrackBg.A);
        Assert.Equal(0xFF, fallback.InputBg.A);
        Assert.Equal(0xFF, fallback.ShadowLayerFill.A);
        Assert.Equal(0xFF, fallback.ToolTipBg.A);
        Assert.Equal((active.NotchBg.R, active.NotchBg.G, active.NotchBg.B),
            (fallback.NotchBg.R, fallback.NotchBg.G, fallback.NotchBg.B));
    }

    private static void AssertHighContrastReadability(IslandThemePalette palette, string name)
    {
        Assert.True(ContrastRatio(palette.SelectionFg, palette.NavActiveBg) >= 4.5, $"{name}: SelectionFg on NavActiveBg");
        Assert.True(ContrastRatio(palette.TextPrimary, palette.NotchBg) >= 4.5, $"{name}: TextPrimary on NotchBg");
        Assert.True(ContrastRatio(palette.TextPrimary, palette.CardBg) >= 4.5, $"{name}: TextPrimary on CardBg");
        Assert.True(ContrastRatio(palette.TextPrimary, palette.CardSelectedBg) >= 4.5, $"{name}: TextPrimary on CardSelectedBg");
        Assert.True(ContrastRatio(palette.TextPrimary, palette.UtilityCircleHoverBg) >= 4.5, $"{name}: TextPrimary on UtilityCircleHoverBg");
        Assert.True(ContrastRatio(palette.PrimaryActionFg, palette.PrimaryActionBg) >= 4.5, $"{name}: PrimaryActionFg on PrimaryActionBg");
        AssertDualStrokeFocusContrast(palette, name);
    }

    private static void AssertDualStrokeFocusContrast(IslandThemePalette palette, string name)
    {
        var baseBg = new ArgbColor(0xFF, 0x0C, 0x0C, 0x0F);
        foreach (var (surfaceName, surface) in new[]
                 {
                     ("NotchBg", CompositeOver(palette.NotchBg, baseBg)),
                     ("NavActiveBg", CompositeOver(palette.NavActiveBg, baseBg)),
                     ("PrimaryActionBg", CompositeOver(palette.PrimaryActionBg, baseBg))
                 })
        {
            double best = Math.Max(
                ContrastRatio(palette.FocusRing, surface),
                ContrastRatio(palette.FocusRingInner, surface));
            Assert.True(best >= 3.0, $"{name}: dual-stroke focus contrast {best:F2} < 3.0 on {surfaceName}");
        }
    }

    [Fact]
    public void AdaptiveTint_BlendsSurface7PercentAndRim18Percent()
    {
        var obsidian = ThemePaletteBuilder.Build(IslandTheme.Obsidian);
        var tint = new ArgbColor(0xFF, 0xFF, 0x00, 0x00);

        var palette = ThemePaletteBuilder.Build(IslandTheme.AdaptiveTint, tint);

        var expectedNotch = ThemePaletteBuilder.Blend(obsidian.NotchBg, tint, 0.07);
        var expectedRim = ThemePaletteBuilder.Blend(obsidian.ShellRim, tint, 0.18);
        Assert.Equal(expectedNotch, palette.NotchBg);
        Assert.Equal(0xFF, palette.NotchBg.A);
        Assert.Equal(expectedRim, palette.ShellRim);
        Assert.Equal(obsidian.ShellRim.A, palette.ShellRim.A);
        Assert.Equal(ThemePaletteBuilder.Blend(obsidian.SidebarBg, tint, 0.07), palette.SidebarBg);
        Assert.Equal(ThemePaletteBuilder.Blend(obsidian.CardBg, tint, 0.07), palette.CardBg);
        Assert.Equal(ThemePaletteBuilder.Blend(obsidian.SettingsBg, tint, 0.07), palette.SettingsBg);

        var fallbackTint = new ArgbColor(0xFF, 0x4F, 0x7C, 0xFF);
        var fallbackPalette = ThemePaletteBuilder.Build(IslandTheme.AdaptiveTint, null);
        Assert.Equal(ThemePaletteBuilder.Blend(obsidian.NotchBg, fallbackTint, 0.07), fallbackPalette.NotchBg);
        Assert.Equal(ThemePaletteBuilder.Blend(obsidian.ShellRim, fallbackTint, 0.18), fallbackPalette.ShellRim);
    }

    [Fact]
    public void ArtworkRim_IsDefinedAcrossAllThemesAndHighContrast()
    {
        var obsidian = ThemePaletteBuilder.Build(IslandTheme.Obsidian);
        var midnight = ThemePaletteBuilder.Build(IslandTheme.MidnightGlass, reduceTransparency: false);
        var midnightOpaque = ThemePaletteBuilder.Build(IslandTheme.MidnightGlass, reduceTransparency: true);
        var liquid = ThemePaletteBuilder.Build(IslandTheme.LiquidGlass, reduceTransparency: false);
        var liquidOpaque = ThemePaletteBuilder.Build(IslandTheme.LiquidGlass, reduceTransparency: true);
        var adaptive = ThemePaletteBuilder.Build(IslandTheme.AdaptiveTint, new ArgbColor(0xFF, 0xFF, 0x00, 0x00));

        Assert.True(obsidian.ArtworkRim.A > 0);
        Assert.True(midnight.ArtworkRim.A > 0);
        Assert.Equal(0xFF, midnightOpaque.ArtworkRim.A);
        Assert.True(liquid.ArtworkRim.A > 0);
        Assert.Equal(0xFF, liquidOpaque.ArtworkRim.A);
        Assert.Equal(obsidian.ArtworkRim, adaptive.ArtworkRim);

        var hc = ThemePaletteBuilder.BuildHighContrast(new HighContrastSystemColors(
            Window: new(0xFF, 0x00, 0x00, 0x00),
            WindowText: new(0xFF, 0xFF, 0xFF, 0xFF),
            Control: new(0xFF, 0x1A, 0x1A, 0x1A),
            Highlight: new(0xFF, 0x1A, 0xEB, 0xFF),
            HighlightText: new(0xFF, 0x00, 0x00, 0x00),
            GrayText: new(0xFF, 0xA0, 0xA0, 0xA0),
            Border: new(0xFF, 0xFF, 0xFF, 0xFF)));
        Assert.Equal(0xFF, hc.ArtworkRim.A);
        Assert.Equal(hc.ShellRim, hc.ArtworkRim);
    }

    private static ArgbColor CompositeOver(ArgbColor fg, ArgbColor bg)
    {
        double a = fg.A / 255.0;
        byte r = (byte)Math.Round(fg.R * a + bg.R * (1.0 - a));
        byte g = (byte)Math.Round(fg.G * a + bg.G * (1.0 - a));
        byte b = (byte)Math.Round(fg.B * a + bg.B * (1.0 - a));
        return new ArgbColor(0xFF, r, g, b);
    }

    private static double ContrastRatio(ArgbColor c1, ArgbColor c2)
    {
        double l1 = RelativeLuminance(c1);
        double l2 = RelativeLuminance(c2);
        double lighter = Math.Max(l1, l2);
        double darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double RelativeLuminance(ArgbColor c) =>
        0.2126 * Linearize(c.R) + 0.7152 * Linearize(c.G) + 0.0722 * Linearize(c.B);

    private static double Linearize(byte channel)
    {
        double v = channel / 255.0;
        return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    }
}
