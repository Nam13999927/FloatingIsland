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
        ArgbColor? baseBackground = null,
        bool isKeyboardFocused = false)
    {
        if (!scope.IsEnabled || variant == GlassSurfaceVariant.None)
            return GlassButtonSurfaceSpec.Disabled;

        bool preserveBaseFill = variant == GlassSurfaceVariant.Tinted ||
                                (variant is GlassSurfaceVariant.Secondary or GlassSurfaceVariant.Subtle or GlassSurfaceVariant.Circle &&
                                 HasSemanticBaseFill(baseBackground));

        // Strict Cách 1:
        // - Tracked Tab/Segment render glass ONLY when selected (never on bare hover/focus).
        // - Standalone controls stay flat at rest and light up on hover, press, keyboard focus, or active state.
        if (variant is GlassSurfaceVariant.Tab or GlassSurfaceVariant.Segment)
        {
            if (!isActiveSurface && !preserveBaseFill)
                return GlassButtonSurfaceSpec.Disabled;
        }
        else if (variant is GlassSurfaceVariant.Circle or GlassSurfaceVariant.Secondary or GlassSurfaceVariant.Subtle or GlassSurfaceVariant.Card)
        {
            if (!isHovered && !isPressed && !isKeyboardFocused && !isActiveSurface && !preserveBaseFill)
                return GlassButtonSurfaceSpec.Disabled;
        }

        var (hoverScale, pressScale) = GetScales(variant);
        bool glassTheme = scope.IsLiquidGlassTheme;
        bool opaque = scope.ReduceTransparency;
        bool interactiveLift = isHovered || isKeyboardFocused;

        byte rimTopAlpha = variant == GlassSurfaceVariant.Primary
            ? (isPressed ? (byte)245 : interactiveLift ? (byte)235 : (byte)210)
            : preserveBaseFill
                ? (isPressed ? (byte)180 : interactiveLift ? (byte)160 : (byte)132)
                : (isPressed ? (byte)192 : interactiveLift ? (byte)172 : (byte)148);

        byte rimBottomAlpha = variant == GlassSurfaceVariant.Primary
            ? (isPressed || interactiveLift ? (byte)155 : (byte)120)
            : preserveBaseFill
                ? (isPressed || interactiveLift ? (byte)72 : (byte)48)
                : (isPressed || interactiveLift ? (byte)82 : (byte)58);

        ArgbColor fillTop;
        ArgbColor fillBottom;
        ArgbColor pointerGlowColor = new(0xFF, 0xFF, 0xFF, 0xFF);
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

            pointerGlowOpacity = isPressed ? 0.35 : isHovered ? 0.28 : 0.0;
            pointerGlowRadius = 0.78;
        }
        else if (preserveBaseFill)
        {
            // Preserve vibrant semantic colors directly on dark themes;
            // apply dark backing only on LiquidGlass or ReduceTransparency for contrast safety.
            if (opaque)
            {
                fillTop = new(0xFF, 0x0C, 0x0F, 0x16);
                fillBottom = new(0xFF, 0x08, 0x0B, 0x10);
            }
            else if (glassTheme)
            {
                fillTop = new(0xEE, 0x0C, 0x0F, 0x16);
                fillBottom = new(0xF2, 0x08, 0x0B, 0x10);
            }
            else
            {
                fillTop = new(0x00, 0x00, 0x00, 0x00);
                fillBottom = new(0x00, 0x00, 0x00, 0x00);
            }

            pointerGlowOpacity = isPressed ? 0.05 : isHovered ? 0.04 : 0.0;
            pointerGlowRadius = 0.80;
        }
        else if (opaque)
        {
            // Reduce Transparency: opaque frosted silver-slate (>= 4.8:1 for Card TextSecondary).
            if (variant == GlassSurfaceVariant.Card)
            {
                byte lift = isPressed ? (byte)2 : interactiveLift ? (byte)4 : (byte)0;
                fillTop = new(0xFF, ClampByte(0x30 + lift), ClampByte(0x36 + lift), ClampByte(0x42 + lift));
                fillBottom = new(0xFF, ClampByte(0x28 + lift), ClampByte(0x2D + lift), ClampByte(0x38 + lift));
                pointerGlowOpacity = isPressed ? 0.04 : isHovered ? 0.03 : 0.0;
                pointerGlowRadius = 0.70;
            }
            else
            {
                byte lift = isPressed ? (byte)4 : interactiveLift ? (byte)6 : (byte)0;
                fillTop = new(0xFF, ClampByte(0x3A + lift), ClampByte(0x40 + lift), ClampByte(0x4D + lift));
                fillBottom = new(0xFF, ClampByte(0x2F + lift), ClampByte(0x34 + lift), ClampByte(0x40 + lift));
                pointerGlowOpacity = isPressed ? 0.08 : isHovered ? 0.06 : 0.0;
                pointerGlowRadius = 0.82;
            }
        }
        else if (glassTheme)
        {
            if (variant is GlassSurfaceVariant.Tab or GlassSurfaceVariant.Segment)
            {
                // Tracked pill sits over NavTrackBgBrush (#660C1018) over #6B6B6B worst-case scrim -> RGB(69, 71, 74).
                byte topA = isPressed ? (byte)0x36 : interactiveLift ? (byte)0x32 : (byte)0x2E;
                byte botA = isPressed ? (byte)0x2C : interactiveLift ? (byte)0x28 : (byte)0x24;
                fillTop = new(topA, 0xF4, 0xF7, 0xFC);
                fillBottom = new(botA, 0xEB, 0xF0, 0xF8);
                pointerGlowOpacity = isPressed ? 0.06 : isHovered ? 0.05 : 0.0;
                pointerGlowRadius = 0.85;
            }
            else if (variant == GlassSurfaceVariant.Card)
            {
                // Standalone Card protects #E0FFFFFF TextSecondary over bare #6B6B6B scrim.
                byte topA = isPressed ? (byte)0x32 : (byte)0x2C;
                byte botA = isPressed ? (byte)0x28 : (byte)0x22;
                fillTop = new(topA, 0x26, 0x2C, 0x38);
                fillBottom = new(botA, 0x1E, 0x24, 0x30);
                pointerGlowOpacity = isPressed ? 0.04 : isHovered ? 0.03 : 0.0;
                pointerGlowRadius = 0.70;
            }
            else
            {
                // Option A: lighter neutral-cool translucent wash (~7-8%) on bare #6B6B6B LiquidGlass controls.
                byte topA = isPressed ? (byte)0x14 : (byte)0x12;
                byte botA = isPressed ? (byte)0x10 : (byte)0x0E;
                fillTop = new(topA, 0xD8, 0xE0, 0xEC);
                fillBottom = new(botA, 0xD0, 0xD8, 0xE6);
                pointerGlowOpacity = isPressed ? 0.0 : isHovered ? 0.02 : 0.0;
                pointerGlowRadius = 0.82;
            }
        }
        else
        {
            // Dark themes (Obsidian / MidnightGlass / AdaptiveTint):
            // Authentic iPhone Control Center resting neutral-cool translucent white (~18-20%).
            if (variant is GlassSurfaceVariant.Tab or GlassSurfaceVariant.Segment)
            {
                byte topA = isPressed ? (byte)0x46 : interactiveLift ? (byte)0x3E : (byte)0x34;
                byte botA = isPressed ? (byte)0x38 : interactiveLift ? (byte)0x32 : (byte)0x2A;
                fillTop = new(topA, 0xF4, 0xF7, 0xFC);
                fillBottom = new(botA, 0xEB, 0xF0, 0xF8);
                pointerGlowOpacity = isPressed ? 0.12 : isHovered ? 0.10 : 0.0;
                pointerGlowRadius = 0.85;
            }
            else if (variant == GlassSurfaceVariant.Card)
            {
                byte topA = isPressed ? (byte)0x2C : (byte)0x26;
                byte botA = isPressed ? (byte)0x22 : (byte)0x1E;
                fillTop = new(topA, 0xF4, 0xF7, 0xFC);
                fillBottom = new(botA, 0xEB, 0xF0, 0xF8);
                pointerGlowOpacity = isPressed ? 0.06 : isHovered ? 0.05 : 0.0;
                pointerGlowRadius = 0.68;
            }
            else
            {
                byte topA = isPressed ? (byte)0x40 : interactiveLift ? (byte)0x36 : (byte)0x32;
                byte botA = isPressed ? (byte)0x34 : interactiveLift ? (byte)0x2C : (byte)0x28;
                fillTop = new(topA, 0xF4, 0xF7, 0xFC);
                fillBottom = new(botA, 0xEB, 0xF0, 0xF8);
                pointerGlowOpacity = isPressed ? 0.11 : isHovered ? 0.09 : 0.0;
                pointerGlowRadius = 0.82;
            }
        }

        // Clean 2-layer optics: NO heavy meniscus sheen band, NO inner dark stroke, NO outer drop shadow.
        return new GlassButtonSurfaceSpec(
            ShouldRenderGlass: true,
            PreserveBaseFill: preserveBaseFill,
            FillTop: fillTop,
            FillBottom: fillBottom,
            SheenTop: new(0, 0xFF, 0xFF, 0xFF),
            RimTopLeft: new(rimTopAlpha, 0xFF, 0xFF, 0xFF),
            RimBottomRight: new(rimBottomAlpha, 0xFF, 0xFF, 0xFF),
            InnerDepthStroke: new(0, 0x00, 0x00, 0x00),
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
