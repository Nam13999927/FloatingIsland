using FloatingIsland.Core.Config;

namespace FloatingIsland.Core.Theme;

public readonly record struct ArgbColor(byte A, byte R, byte G, byte B);

public readonly record struct HighContrastSystemColors(
    ArgbColor Window,
    ArgbColor WindowText,
    ArgbColor Control,
    ArgbColor Highlight,
    ArgbColor HighlightText,
    ArgbColor GrayText,
    ArgbColor Border);

public sealed record IslandThemePalette(
    ArgbColor NotchBg,
    ArgbColor ShellRim,
    ArgbColor ArtworkRim,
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
    ArgbColor ShadowLayerFill,
    ArgbColor ToolTipBg,
    ArgbColor ToolTipBorder,
    ArgbColor TextPrimary,
    ArgbColor TextSecondary,
    ArgbColor TextMuted,
    ArgbColor SelectionFg,
    ArgbColor AccentPrimary,
    ArgbColor FocusRing,
    ArgbColor FocusRingInner,
    ArgbColor PrimaryActionBg,
    ArgbColor PrimaryActionFg,
    ArgbColor AccentPrimaryFg,
    ArgbColor ToggleTrackChecked,
    ArgbColor ToggleTrackUnchecked,
    ArgbColor ToggleThumb);

public static class ThemePaletteBuilder
{
    public static readonly ArgbColor DefaultAccentTint = new(0xFF, 0x4F, 0x7C, 0xFF);

    private static readonly IslandThemePalette ObsidianPalette = new(
        NotchBg: new(0xFF, 0x0C, 0x0C, 0x0F),
        ShellRim: new(0x14, 0xFF, 0xFF, 0xFF),
        ArtworkRim: new(0x2E, 0xFF, 0xFF, 0xFF),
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
        ShadowLayerFill: new(0xFF, 0x0C, 0x0C, 0x0F),
        ToolTipBg: new(0xFF, 0x1A, 0x1A, 0x21),
        ToolTipBorder: new(0xFF, 0x36, 0x36, 0x42),
        TextPrimary: new(0xFF, 0xFF, 0xFF, 0xFF),
        TextSecondary: new(0x99, 0xFF, 0xFF, 0xFF),
        TextMuted: new(0x85, 0xFF, 0xFF, 0xFF),
        SelectionFg: new(0xFF, 0xFF, 0xFF, 0xFF),
        AccentPrimary: new(0xFF, 0x4F, 0x7C, 0xFF),
        FocusRing: new(0xFF, 0xFF, 0xFF, 0xFF),
        FocusRingInner: new(0xFF, 0x0C, 0x0C, 0x0F),
        PrimaryActionBg: new(0xFF, 0xFF, 0xFF, 0xFF),
        PrimaryActionFg: new(0xFF, 0x0C, 0x0C, 0x0F),
        AccentPrimaryFg: new(0xFF, 0xFF, 0xFF, 0xFF),
        ToggleTrackChecked: new(0xFF, 0x4F, 0x7C, 0xFF),
        ToggleTrackUnchecked: new(0xFF, 0x2A, 0x2C, 0x36),
        ToggleThumb: new(0xFF, 0xFF, 0xFF, 0xFF));

    private static readonly IslandThemePalette MidnightGlassPalette = new(
        NotchBg: new(0xE0, 0x12, 0x12, 0x1A),
        ShellRim: new(0x29, 0xFF, 0xFF, 0xFF),
        ArtworkRim: new(0x33, 0xFF, 0xFF, 0xFF),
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
        ShadowLayerFill: new(0x38, 0x00, 0x00, 0x00),
        ToolTipBg: new(0xFF, 0x1E, 0x1E, 0x28),
        ToolTipBorder: new(0xFF, 0x38, 0x38, 0x48),
        TextPrimary: new(0xFF, 0xFF, 0xFF, 0xFF),
        TextSecondary: new(0x99, 0xFF, 0xFF, 0xFF),
        TextMuted: new(0x85, 0xFF, 0xFF, 0xFF),
        SelectionFg: new(0xFF, 0xFF, 0xFF, 0xFF),
        AccentPrimary: new(0xFF, 0x4F, 0x7C, 0xFF),
        FocusRing: new(0xFF, 0xFF, 0xFF, 0xFF),
        FocusRingInner: new(0xFF, 0x0C, 0x0C, 0x0F),
        PrimaryActionBg: new(0xFF, 0xFF, 0xFF, 0xFF),
        PrimaryActionFg: new(0xFF, 0x0C, 0x0C, 0x0F),
        AccentPrimaryFg: new(0xFF, 0xFF, 0xFF, 0xFF),
        ToggleTrackChecked: new(0xFF, 0x4F, 0x7C, 0xFF),
        ToggleTrackUnchecked: new(0xFF, 0x2A, 0x2C, 0x36),
        ToggleThumb: new(0xFF, 0xFF, 0xFF, 0xFF));

    private static readonly IslandThemePalette MidnightGlassOpaquePalette = MidnightGlassPalette with
    {
        NotchBg = Opaque(MidnightGlassPalette.NotchBg),
        ShellRim = new(0xFF, 0x3A, 0x3A, 0x48),
        ArtworkRim = new(0xFF, 0x46, 0x46, 0x56),
        SidebarBg = Opaque(MidnightGlassPalette.SidebarBg),
        CardBg = Opaque(MidnightGlassPalette.CardBg),
        MediaCardBg = Opaque(MidnightGlassPalette.MediaCardBg),
        CardHoverBg = Opaque(MidnightGlassPalette.CardHoverBg),
        CardSelectedBg = Opaque(MidnightGlassPalette.CardSelectedBg),
        NavTrackBg = Opaque(MidnightGlassPalette.NavTrackBg),
        NavHoverBg = Opaque(MidnightGlassPalette.NavHoverBg),
        NavActiveBg = Opaque(MidnightGlassPalette.NavActiveBg),
        UtilityCircleBg = Opaque(MidnightGlassPalette.UtilityCircleBg),
        UtilityCircleHoverBg = Opaque(MidnightGlassPalette.UtilityCircleHoverBg),
        InputBg = Opaque(MidnightGlassPalette.InputBg),
        Hairline = new(0xFF, 0x2E, 0x2E, 0x3A),
        ShadowLayerFill = Opaque(MidnightGlassPalette.NotchBg)
    };

    private static readonly IslandThemePalette LiquidGlassPalette = new(
        NotchBg: new(0xD8, 0x10, 0x12, 0x18),
        ShellRim: new(0x42, 0xFF, 0xFF, 0xFF),
        ArtworkRim: new(0x38, 0xFF, 0xFF, 0xFF),
        SidebarBg: new(0x66, 0x0C, 0x10, 0x18),
        CardBg: new(0x66, 0x0E, 0x12, 0x1B),
        MediaCardBg: new(0x70, 0x10, 0x14, 0x1E),
        CardHoverBg: new(0x80, 0x18, 0x1E, 0x2B),
        CardSelectedBg: new(0x94, 0x1E, 0x26, 0x36),
        NavTrackBg: new(0x66, 0x0C, 0x10, 0x18),
        NavHoverBg: new(0x7A, 0x18, 0x1E, 0x2B),
        NavActiveBg: new(0xA8, 0x22, 0x2A, 0x3C),
        UtilityCircleBg: new(0x75, 0x12, 0x16, 0x22),
        UtilityCircleHoverBg: new(0x94, 0x1E, 0x26, 0x36),
        InputBg: new(0x78, 0x0A, 0x0C, 0x12),
        SettingsBg: new(0xFF, 0x10, 0x12, 0x18),
        SettingsSidebar: new(0xFF, 0x16, 0x19, 0x22),
        SettingsCard: new(0xFF, 0x1D, 0x21, 0x2C),
        Hairline: new(0x2D, 0xFF, 0xFF, 0xFF),
        ShadowLayerFill: new(0x36, 0x00, 0x00, 0x00),
        ToolTipBg: new(0xFF, 0x18, 0x1B, 0x24),
        ToolTipBorder: new(0xFF, 0x42, 0x48, 0x58),
        TextPrimary: new(0xFF, 0xFF, 0xFF, 0xFF),
        TextSecondary: new(0xE0, 0xFF, 0xFF, 0xFF),
        TextMuted: new(0xC7, 0xFF, 0xFF, 0xFF),
        SelectionFg: new(0xFF, 0xFF, 0xFF, 0xFF),
        AccentPrimary: new(0xFF, 0x5E, 0x9C, 0xFF),
        FocusRing: new(0xFF, 0xFF, 0xFF, 0xFF),
        FocusRingInner: new(0xFF, 0x0C, 0x0C, 0x0F),
        PrimaryActionBg: new(0xFF, 0xFF, 0xFF, 0xFF),
        PrimaryActionFg: new(0xFF, 0x0C, 0x0E, 0x14),
        AccentPrimaryFg: new(0xFF, 0x0C, 0x0E, 0x14),
        ToggleTrackChecked: new(0xFF, 0x5E, 0x9C, 0xFF),
        ToggleTrackUnchecked: new(0xFF, 0x2C, 0x31, 0x3E),
        ToggleThumb: new(0xFF, 0xFF, 0xFF, 0xFF));

    private static readonly IslandThemePalette LiquidGlassFallbackPalette = LiquidGlassPalette with
    {
        NotchBg = Opaque(LiquidGlassPalette.NotchBg),
        ShellRim = new(0xFF, 0x44, 0x4A, 0x5A),
        ArtworkRim = new(0xFF, 0x4C, 0x52, 0x62),
        SidebarBg = new(0xFF, 0x16, 0x19, 0x22),
        CardBg = new(0xFF, 0x1D, 0x21, 0x2C),
        MediaCardBg = new(0xFF, 0x20, 0x24, 0x30),
        CardHoverBg = new(0xFF, 0x26, 0x2B, 0x38),
        CardSelectedBg = new(0xFF, 0x2E, 0x34, 0x44),
        NavTrackBg = new(0xFF, 0x17, 0x1A, 0x24),
        NavHoverBg = new(0xFF, 0x22, 0x26, 0x32),
        NavActiveBg = new(0xFF, 0x36, 0x3C, 0x4E),
        UtilityCircleBg = new(0xFF, 0x20, 0x24, 0x30),
        UtilityCircleHoverBg = new(0xFF, 0x2E, 0x34, 0x44),
        InputBg = Opaque(LiquidGlassPalette.InputBg),
        Hairline = new(0xFF, 0x30, 0x36, 0x46),
        ShadowLayerFill = Opaque(LiquidGlassPalette.NotchBg)
    };

    public static IslandThemePalette Build(
        IslandTheme theme,
        ArgbColor? tintSource = null,
        bool reduceTransparency = false) => theme switch
    {
        IslandTheme.MidnightGlass => reduceTransparency ? MidnightGlassOpaquePalette : MidnightGlassPalette,
        IslandTheme.LiquidGlass => reduceTransparency ? LiquidGlassFallbackPalette : LiquidGlassPalette,
        IslandTheme.AdaptiveTint => BuildAdaptiveTint(tintSource ?? DefaultAccentTint),
        _ => ObsidianPalette
    };

    public static IslandThemePalette BuildHighContrast(HighContrastSystemColors sys)
    {
        var window = Opaque(sys.Window);
        var windowText = Opaque(sys.WindowText);
        var control = Opaque(sys.Control);
        var highlight = Opaque(sys.Highlight);
        var highlightText = Opaque(sys.HighlightText);
        var grayText = Opaque(sys.GrayText);
        var border = Opaque(sys.Border);
        var rim = border == window ? windowText : border;
        var focusRing = highlight == window ? windowText : highlight;

        return new IslandThemePalette(
            NotchBg: window,
            ShellRim: rim,
            ArtworkRim: rim,
            SidebarBg: window,
            CardBg: window,
            MediaCardBg: window,
            CardHoverBg: control,
            CardSelectedBg: control,
            NavTrackBg: window,
            NavHoverBg: control,
            NavActiveBg: highlight,
            UtilityCircleBg: control,
            UtilityCircleHoverBg: control,
            InputBg: window,
            SettingsBg: window,
            SettingsSidebar: window,
            SettingsCard: window,
            Hairline: rim,
            ShadowLayerFill: window,
            ToolTipBg: window,
            ToolTipBorder: rim,
            TextPrimary: windowText,
            TextSecondary: windowText,
            TextMuted: grayText,
            SelectionFg: highlightText,
            AccentPrimary: highlight,
            FocusRing: focusRing,
            FocusRingInner: window,
            PrimaryActionBg: highlight,
            PrimaryActionFg: highlightText,
            AccentPrimaryFg: highlightText,
            ToggleTrackChecked: highlight,
            ToggleTrackUnchecked: control,
            ToggleThumb: windowText);
    }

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
        ShadowLayerFill = Blend(ObsidianPalette.NotchBg, tint, 0.07),
        ToolTipBg = ObsidianPalette.ToolTipBg,
        ToolTipBorder = ObsidianPalette.ToolTipBorder
    };

    public static ArgbColor Blend(ArgbColor baseColor, ArgbColor tint, double ratio)
    {
        double t = Math.Clamp(ratio, 0.0, 1.0);
        byte r = LerpChannel(baseColor.R, tint.R, t);
        byte g = LerpChannel(baseColor.G, tint.G, t);
        byte b = LerpChannel(baseColor.B, tint.B, t);
        return new ArgbColor(baseColor.A, r, g, b);
    }

    private static ArgbColor Opaque(ArgbColor c) => new(0xFF, c.R, c.G, c.B);

    private static byte LerpChannel(byte from, byte to, double t) =>
        (byte)Math.Clamp((int)Math.Round(from + (to - from) * t), 0, 255);
}
