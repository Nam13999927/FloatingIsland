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
}
