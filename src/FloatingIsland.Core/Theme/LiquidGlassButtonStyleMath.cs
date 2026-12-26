using FloatingIsland.Core.Config;

namespace FloatingIsland.Core.Theme;

public enum GlassSurfaceVariant
{
    None,
    Secondary,
    Primary,
    Subtle,
    Circle,
    Card,
    Tab,
    Segment,
    Tinted
}

public readonly record struct GlassButtonScopeState(
    bool IsEnabled,
    bool IsLiquidGlassTheme,
    bool ReduceTransparency);

public readonly record struct GlassButtonSurfaceSpec(
    bool ShouldRenderGlass,
    bool PreserveBaseFill,
    ArgbColor FillTop,
    ArgbColor FillBottom,
    ArgbColor SheenTop,
    ArgbColor RimTopLeft,
    ArgbColor RimBottomRight,
    ArgbColor InnerDepthStroke,
    ArgbColor PointerGlowColor,
    double PointerGlowOpacity,
    double PointerGlowRadiusRatio,
    double HoverScale,
    double PressScale)
{
    public static readonly GlassButtonSurfaceSpec Disabled = new(
        ShouldRenderGlass: false,
        PreserveBaseFill: false,
        FillTop: new(0, 0, 0, 0),
        FillBottom: new(0, 0, 0, 0),
        SheenTop: new(0, 0, 0, 0),
        RimTopLeft: new(0, 0, 0, 0),
        RimBottomRight: new(0, 0, 0, 0),
        InnerDepthStroke: new(0, 0, 0, 0),
        PointerGlowColor: new(0, 255, 255, 255),
        PointerGlowOpacity: 0.0,
        PointerGlowRadiusRatio: 0.8,
        HoverScale: 1.0,
        PressScale: 1.0);
}

public static class LiquidGlassButtonStyleMath
{
    public const double PillHoverScale = 1.025;
    public const double PillPressScale = 0.955;
    public const double CardHoverScale = 1.012;
    public const double CardPressScale = 0.980;

    public static GlassButtonScopeState ResolveScope(
        bool buttonsEnabled,
        IslandTheme theme,
        bool isHighContrast,
        bool reduceTransparency)
    {
        bool effectiveEnabled = buttonsEnabled && !isHighContrast;
        return new GlassButtonScopeState(
            IsEnabled: effectiveEnabled,
            IsLiquidGlassTheme: theme == IslandTheme.LiquidGlass,
            ReduceTransparency: reduceTransparency);
    }

    public static bool HasSemanticBaseFill(ArgbColor? background)
    {
        if (background is not { } c || c.A < 0x20)
            return false;

        int max = Math.Max(c.R, Math.Max(c.G, c.B));
        int min = Math.Min(c.R, Math.Min(c.G, c.B));
        int chroma = max - min;
        if (chroma >= 36)
            return true;

        return c.A >= 0x70 && RelativeLuminance(c) >= 0.45;
    }

    public static GlassButtonSurfaceSpec ResolveSurface(
        GlassSurfaceVariant variant,
        GlassButtonScopeState scope,
        bool isHovered,
        bool isPressed,
        bool isActiveSurface,
        ArgbColor? baseBackground = null)
    {
        if (!scope.IsEnabled || variant == GlassSurfaceVariant.None)
            return GlassButtonSurfaceSpec.Disabled;

        bool preserveBaseFill = variant == GlassSurfaceVariant.Tinted ||
                                (variant is GlassSurfaceVariant.Secondary or GlassSurfaceVariant.Subtle or GlassSurfaceVariant.Circle &&
                                 HasSemanticBaseFill(baseBackground));

        // Clean at rest: Subtle/Tab/Segment stay flat until hovered, pressed, active, or carrying a semantic tint.
        if (variant is GlassSurfaceVariant.Subtle or GlassSurfaceVariant.Tab or GlassSurfaceVariant.Segment &&
            !isHovered && !isPressed && !isActiveSurface && !preserveBaseFill)
        {
            return GlassButtonSurfaceSpec.Disabled;
        }

        var (hoverScale, pressScale) = GetScales(variant);
        bool glassTheme = scope.IsLiquidGlassTheme;
        bool opaque = scope.ReduceTransparency;

        double stateBoost = isPressed ? 0.14 : isHovered ? 0.08 : isActiveSurface ? 0.06 : 0.0;
        byte rimTopAlpha = ClampByte(variant == GlassSurfaceVariant.Primary
            ? (isPressed ? 245 : isHovered ? 235 : 210)
            : (isPressed ? 205 : isHovered ? 185 : isActiveSurface ? 155 : glassTheme ? 128 : 118));
        byte rimBottomAlpha = ClampByte(variant == GlassSurfaceVariant.Primary
            ? (isHovered || isPressed ? 160 : 120)
            : (isHovered || isPressed ? 82 : 48));
        byte innerStrokeAlpha = ClampByte(variant == GlassSurfaceVariant.Primary ? 96 : isHovered ? 52 : 34);
        byte sheenAlpha = ClampByte(preserveBaseFill
            ? (isPressed ? 12 : isHovered ? 10 : 8)
            : variant == GlassSurfaceVariant.Primary
                ? 110
                : variant == GlassSurfaceVariant.Card
                    ? (isPressed ? 16 : isHovered ? 14 : 12)
                    : (isPressed ? 36 : isHovered ? 32 : isActiveSurface ? 30 : 26));

        ArgbColor fillTop;
        ArgbColor fillBottom;
        ArgbColor pointerGlowColor;
        double pointerGlowOpacity;
        double pointerGlowRadius;

        if (variant == GlassSurfaceVariant.Primary)
        {
            // Luminous Frosted White glass capsule — guarantees >= 7:1 contrast for #0C0E14 foreground.
            if (opaque)
            {
                fillTop = isPressed ? new(0xFF, 0xEC, 0xF1, 0xF7) : new(0xFF, 0xF7, 0xFA, 0xFE);
                fillBottom = isPressed ? new(0xFF, 0xD2, 0xDC, 0xEA) : new(0xFF, 0xDC, 0xE5, 0xF1);
            }
            else if (glassTheme)
            {
                fillTop = isPressed ? new(0xEC, 0xEE, 0xF3, 0xFA) : new(0xF4, 0xFF, 0xFF, 0xFF);
                fillBottom = isPressed ? new(0xDA, 0xD2, 0xDC, 0xEA) : new(0xE0, 0xDC, 0xE6, 0xF2);
            }
            else
            {
                fillTop = isPressed ? new(0xF2, 0xEE, 0xF3, 0xF9) : new(0xFA, 0xFF, 0xFF, 0xFF);
                fillBottom = isPressed ? new(0xE2, 0xD3, 0xDD, 0xEB) : new(0xEA, 0xDF, 0xE7, 0xF3);
            }

            pointerGlowColor = new(0xFF, 0xFF, 0xFF, 0xFF);
            pointerGlowOpacity = isPressed ? 0.45 : isHovered ? 0.38 : 0.0;
            pointerGlowRadius = 0.78;
        }
        else if (preserveBaseFill)
        {
            // Dark glass backing under low-alpha semantic/tinted fills (e.g. HeaderActivityChip)
            // + restrained interior sheen/glow so colored text and fills keep crisp contrast.
            byte backingTopA = opaque ? (byte)0xFF : (byte)0xF2;
            byte backingBotA = opaque ? (byte)0xFF : (byte)0xF6;
            fillTop = new(backingTopA, 0x0C, 0x0F, 0x16);
            fillBottom = new(backingBotA, 0x08, 0x0B, 0x10);

            pointerGlowColor = new(0xFF, 0xFF, 0xFF, 0xFF);
            pointerGlowOpacity = isPressed ? 0.05 : isHovered ? 0.04 : 0.0;
            pointerGlowRadius = 0.80;
        }
        else
        {
            // Dark translucent glass tuned for WCAG AA (>= 4.5:1) with #FFFFFF (and Card TextSecondary) even when SheenTop + PointerGlow stack.
            byte baseTopAlpha = variant switch
            {
                GlassSurfaceVariant.Card => glassTheme ? (byte)0xAA : (byte)0xC8,
                GlassSurfaceVariant.Tab or GlassSurfaceVariant.Segment => glassTheme ? (byte)0x9C : (byte)0xCA,
                GlassSurfaceVariant.Circle => glassTheme ? (byte)0x98 : (byte)0xC6,
                GlassSurfaceVariant.Subtle => glassTheme ? (byte)0x90 : (byte)0xBE,
                _ => glassTheme ? (byte)0x96 : (byte)0xC4
            };
            byte baseBottomAlpha = ClampByte(baseTopAlpha + 22);

            byte topR, topG, topB, botR, botG, botB;
            if (isActiveSurface)
            {
                if (variant == GlassSurfaceVariant.Card)
                {
                    topR = 0x1C; topG = 0x21; topB = 0x2E;
                    botR = 0x14; botG = 0x18; botB = 0x22;
                }
                else
                {
                    topR = 0x22; topG = 0x27; topB = 0x36;
                    botR = 0x16; botG = 0x1A; botB = 0x26;
                }
                baseTopAlpha = ClampByte(baseTopAlpha + 20);
                baseBottomAlpha = ClampByte(baseBottomAlpha + 20);
            }
            else if (variant == GlassSurfaceVariant.Card)
            {
                if (glassTheme)
                {
                    topR = 0x12; topG = 0x16; topB = 0x1F;
                    botR = 0x0C; botG = 0x0F; botB = 0x17;
                }
                else
                {
                    topR = 0x16; topG = 0x19; topB = 0x22;
                    botR = 0x10; botG = 0x13; botB = 0x1B;
                }
            }
            else if (glassTheme)
            {
                topR = 0x16; topG = 0x1A; topB = 0x24;
                botR = 0x0E; botG = 0x12; botB = 0x1C;
            }
            else
            {
                topR = 0x1F; topG = 0x23; topB = 0x2E;
                botR = 0x14; botG = 0x17; botB = 0x20;
            }

            if (isHovered || isPressed)
            {
                byte lift = variant == GlassSurfaceVariant.Card
                    ? (isPressed ? (byte)2 : (byte)3)
                    : (isPressed ? (byte)4 : (byte)6);
                topR = ClampByte(topR + lift);
                topG = ClampByte(topG + lift);
                topB = ClampByte(topB + lift);
            }

            byte finalTopA = opaque ? (byte)0xFF : ClampByte(baseTopAlpha + (int)Math.Round(stateBoost * 70));
            byte finalBotA = opaque ? (byte)0xFF : ClampByte(baseBottomAlpha + (int)Math.Round(stateBoost * 70));

            fillTop = new(finalTopA, topR, topG, topB);
            fillBottom = new(finalBotA, botR, botG, botB);

            pointerGlowColor = new(0xFF, 0xFF, 0xFF, 0xFF);
            pointerGlowOpacity = variant == GlassSurfaceVariant.Card
                ? (isPressed ? 0.07 : isHovered ? 0.06 : 0.0)
                : (isPressed ? 0.15 : isHovered ? 0.13 : 0.0);
            pointerGlowRadius = variant == GlassSurfaceVariant.Card ? 0.65 : 0.85;
        }

        return new GlassButtonSurfaceSpec(
            ShouldRenderGlass: true,
            PreserveBaseFill: preserveBaseFill,
            FillTop: fillTop,
            FillBottom: fillBottom,
            SheenTop: new(sheenAlpha, 0xFF, 0xFF, 0xFF),
            RimTopLeft: new(rimTopAlpha, 0xFF, 0xFF, 0xFF),
            RimBottomRight: new(rimBottomAlpha, 0xFF, 0xFF, 0xFF),
            InnerDepthStroke: new(innerStrokeAlpha, 0x00, 0x00, 0x00),
            PointerGlowColor: pointerGlowColor,
            PointerGlowOpacity: pointerGlowOpacity,
            PointerGlowRadiusRatio: pointerGlowRadius,
            HoverScale: hoverScale,
            PressScale: pressScale);
    }

    public static double ComputeTargetScale(
        GlassSurfaceVariant variant,
        bool isHovered,
        bool isPressed,
        bool clientAreaAnimationEnabled)
    {
        if (!clientAreaAnimationEnabled || variant == GlassSurfaceVariant.None)
            return 1.0;

        var (hoverScale, pressScale) = GetScales(variant);
        if (isPressed)
            return pressScale;
        if (isHovered)
            return hoverScale;
        return 1.0;
    }

    public static (double U, double V) NormalizePointer(double x, double y, double width, double height)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0.0 || height <= 0.0 ||
            !double.IsFinite(x) || !double.IsFinite(y))
        {
            return (0.5, 0.5);
        }

        double u = Math.Clamp(x / width, 0.0, 1.0);
        double v = Math.Clamp(y / height, 0.0, 1.0);
        return (u, v);
    }

    private static (double HoverScale, double PressScale) GetScales(GlassSurfaceVariant variant) => variant switch
    {
        GlassSurfaceVariant.None => (1.0, 1.0),
        GlassSurfaceVariant.Card => (CardHoverScale, CardPressScale),
        _ => (PillHoverScale, PillPressScale)
    };

    private static double RelativeLuminance(ArgbColor c)
    {
        static double Linearize(byte ch)
        {
            double s = ch / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Linearize(c.R) + 0.7152 * Linearize(c.G) + 0.0722 * Linearize(c.B);
    }

    private static byte ClampByte(int value) => (byte)Math.Clamp(value, 0, 255);
}
