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
        if (background is not { } c || c.A == 0)
            return false;

        int max = Math.Max(c.R, Math.Max(c.G, c.B));
        int min = Math.Min(c.R, Math.Min(c.G, c.B));
        int chroma = max - min;
        if (chroma >= 36)
            return true;

        double luma = RelativeLuminance(c);
        return luma >= 0.45;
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
        byte sheenAlpha = ClampByte(variant == GlassSurfaceVariant.Primary
            ? 110
            : (isPressed ? 74 : isHovered ? 64 : isActiveSurface ? 54 : 38));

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
        else
        {
            // Dark translucent glass tuned for WCAG AA (>= 4.5:1) with #FFFFFF text over both dark and mid-bright scrims.
            byte baseTopAlpha = variant switch
            {
                GlassSurfaceVariant.Card => glassTheme ? (byte)0x78 : (byte)0xB8,
                GlassSurfaceVariant.Tab or GlassSurfaceVariant.Segment => glassTheme ? (byte)0x84 : (byte)0xC2,
                GlassSurfaceVariant.Circle => glassTheme ? (byte)0x7E : (byte)0xBC,
                GlassSurfaceVariant.Subtle => glassTheme ? (byte)0x6E : (byte)0xA4,
                _ => glassTheme ? (byte)0x7A : (byte)0xBA
            };
            byte baseBottomAlpha = ClampByte(baseTopAlpha + 22);

            byte topR, topG, topB, botR, botG, botB;
            if (isActiveSurface)
            {
                topR = 0x30; topG = 0x37; topB = 0x4A;
                botR = 0x1E; botG = 0x24; botB = 0x34;
                baseTopAlpha = ClampByte(baseTopAlpha + 24);
                baseBottomAlpha = ClampByte(baseBottomAlpha + 24);
            }
            else if (glassTheme)
            {
                topR = 0x1D; topG = 0x23; topB = 0x32;
                botR = 0x12; botG = 0x16; botB = 0x22;
            }
            else
            {
                topR = 0x28; topG = 0x2C; topB = 0x38;
                botR = 0x18; botG = 0x1B; botB = 0x24;
            }

            if (isHovered || isPressed)
            {
                byte lift = isPressed ? (byte)10 : (byte)14;
                topR = ClampByte(topR + lift);
                topG = ClampByte(topG + lift);
                topB = ClampByte(topB + lift);
            }

            byte finalTopA = opaque ? (byte)0xFF : ClampByte(baseTopAlpha + (int)Math.Round(stateBoost * 90));
            byte finalBotA = opaque ? (byte)0xFF : ClampByte(baseBottomAlpha + (int)Math.Round(stateBoost * 90));

            fillTop = new(finalTopA, topR, topG, topB);
            fillBottom = new(finalBotA, botR, botG, botB);

            pointerGlowColor = new(0xFF, 0xFF, 0xFF, 0xFF);
            pointerGlowOpacity = preserveBaseFill
                ? (isPressed ? 0.28 : isHovered ? 0.22 : 0.0)
                : (isPressed ? 0.30 : isHovered ? 0.24 : 0.0);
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
