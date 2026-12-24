using FloatingIsland.Core.Config;

namespace FloatingIsland.Core.Theme;

public readonly record struct ArgbColor(byte A, byte R, byte G, byte B);

public sealed record IslandThemePalette(
    ArgbColor NotchBg,
    ArgbColor ShellRim,
    ArgbColor SidebarBg,
    ArgbColor CardBg,
    ArgbColor MediaCardBg,
    ArgbColor CardHoverBg,
    ArgbColor CardSelectedBg,
    ArgbColor NavTrackBg,
    ArgbColor NavHoverBg,
    ArgbColor NavActiveBg,
    ArgbColor UtilityCircleBg,
    ArgbColor UtilityCircleHoverBg,
    ArgbColor InputBg,
    ArgbColor SettingsBg,
    ArgbColor SettingsSidebar,
    ArgbColor SettingsCard,
    ArgbColor Hairline,
    ArgbColor ShadowLayerFill);

public static class ThemePaletteBuilder
{
    public static readonly ArgbColor DefaultAccentTint = new(0xFF, 0x4F, 0x7C, 0xFF);

    private static readonly IslandThemePalette ObsidianPalette = new(
        NotchBg: new(0xFF, 0x0C, 0x0C, 0x0F),
        ShellRim: new(0x14, 0xFF, 0xFF, 0xFF),
        SidebarBg: new(0xFF, 0x13, 0x13, 0x18),
        CardBg: new(0xFF, 0x1A, 0x1A, 0x21),
        MediaCardBg: new(0xFF, 0x1A, 0x1A, 0x21),
        CardHoverBg: new(0xFF, 0x22, 0x22, 0x2B),
        CardSelectedBg: new(0xFF, 0x26, 0x28, 0x36),
        NavTrackBg: new(0xFF, 0x18, 0x18, 0x1E),
        NavHoverBg: new(0xFF, 0x20, 0x20, 0x29),
        NavActiveBg: new(0xFF, 0x38, 0x38, 0x44),
        UtilityCircleBg: new(0xFF, 0x1D, 0x1D, 0x22),
        UtilityCircleHoverBg: new(0xFF, 0x2B, 0x2B, 0x33),
        InputBg: new(0xFF, 0x11, 0x11, 0x16),
        SettingsBg: new(0xFF, 0x0C, 0x0C, 0x0F),
        SettingsSidebar: new(0xFF, 0x13, 0x13, 0x18),
        SettingsCard: new(0xFF, 0x1A, 0x1A, 0x21),
        Hairline: new(0x12, 0xFF, 0xFF, 0xFF),
        ShadowLayerFill: new(0xFF, 0x0C, 0x0C, 0x0F));

    private static readonly IslandThemePalette MidnightGlassPalette = new(
        NotchBg: new(0xE0, 0x12, 0x12, 0x1A),
        ShellRim: new(0x29, 0xFF, 0xFF, 0xFF),
        SidebarBg: new(0xB8, 0x18, 0x18, 0x22),
        CardBg: new(0xC4, 0x1E, 0x1E, 0x28),
        MediaCardBg: new(0xC4, 0x1E, 0x1E, 0x28),
        CardHoverBg: new(0xCC, 0x26, 0x26, 0x34),
        CardSelectedBg: new(0xD4, 0x2A, 0x2D, 0x3E),
        NavTrackBg: new(0xC4, 0x18, 0x18, 0x22),
        NavHoverBg: new(0xCC, 0x22, 0x22, 0x2E),
        NavActiveBg: new(0xDE, 0x3A, 0x3A, 0x4A),
        UtilityCircleBg: new(0xC4, 0x1D, 0x1D, 0x26),
        UtilityCircleHoverBg: new(0xD4, 0x2B, 0x2B, 0x38),
        InputBg: new(0xC4, 0x11, 0x11, 0x18),
        SettingsBg: new(0xFF, 0x12, 0x12, 0x1A),
        SettingsSidebar: new(0xFF, 0x18, 0x18, 0x22),
        SettingsCard: new(0xFF, 0x1E, 0x1E, 0x28),
        Hairline: new(0x1C, 0xFF, 0xFF, 0xFF),
        ShadowLayerFill: new(0x38, 0x00, 0x00, 0x00));

    public static IslandThemePalette Build(IslandTheme theme, ArgbColor? tintSource = null) => theme switch
    {
        IslandTheme.MidnightGlass => MidnightGlassPalette,
        IslandTheme.AdaptiveTint => BuildAdaptiveTint(tintSource ?? DefaultAccentTint),
        _ => ObsidianPalette
    };

    private static IslandThemePalette BuildAdaptiveTint(ArgbColor tint) => ObsidianPalette with
    {
        NotchBg = Blend(ObsidianPalette.NotchBg, tint, 0.07),
        SidebarBg = Blend(ObsidianPalette.SidebarBg, tint, 0.07),
        CardBg = Blend(ObsidianPalette.CardBg, tint, 0.07),
        MediaCardBg = Blend(ObsidianPalette.MediaCardBg, tint, 0.07),
        SettingsBg = Blend(ObsidianPalette.SettingsBg, tint, 0.07),
        SettingsSidebar = Blend(ObsidianPalette.SettingsSidebar, tint, 0.07),
        SettingsCard = Blend(ObsidianPalette.SettingsCard, tint, 0.07),
        ShellRim = Blend(ObsidianPalette.ShellRim, tint, 0.18),
        ShadowLayerFill = Blend(ObsidianPalette.NotchBg, tint, 0.07)
    };

    public static ArgbColor Blend(ArgbColor baseColor, ArgbColor tint, double ratio)
    {
        double t = Math.Clamp(ratio, 0.0, 1.0);
        byte r = LerpChannel(baseColor.R, tint.R, t);
        byte g = LerpChannel(baseColor.G, tint.G, t);
        byte b = LerpChannel(baseColor.B, tint.B, t);
        return new ArgbColor(baseColor.A, r, g, b);
    }

    private static byte LerpChannel(byte from, byte to, double t) =>
        (byte)Math.Clamp((int)Math.Round(from + (to - from) * t), 0, 255);
}
