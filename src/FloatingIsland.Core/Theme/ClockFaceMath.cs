using System.Globalization;
using FloatingIsland.Core.Config;

namespace FloatingIsland.Core.Theme;

public static class ClockFaceMath
{
    public const string DefaultColorHex = "#FFFFFF";
    public const double DefaultShade = 0.75;
    public const double DarkThemeMinContrast = 4.5;
    public const double LiquidGlassMinContrast = 3.0;

    public static readonly ArgbColor ObsidianBackdrop = new(0xFF, 0x0C, 0x0C, 0x0F);
    public static readonly ArgbColor MidnightGlassBackdrop = new(0xFF, 0x18, 0x1A, 0x24);
    public static readonly ArgbColor AdaptiveTintBackdrop = new(0xFF, 0x18, 0x1A, 0x24);
    public static readonly ArgbColor LiquidGlassWorstCaseBackdrop = new(0xFF, 0x6B, 0x6B, 0x6B);

    private static readonly ArgbColor PastelWhiteTarget = new(0xFF, 0xF5, 0xF7, 0xFB);
    private static readonly ArgbColor SoftMistWhiteTarget = new(0xFF, 0xD8, 0xDC, 0xE6);

    public static int ResolveWeight(ClockFaceStyle style, int weightStep, ClockFaceSurfaceKind surface)
    {
        var spec = ClockFaceCatalog.Get(style);
        if (spec.UsesVectorRails || spec.StaticWeights.Length == 1)
            return spec.StaticWeights[0];

        int step = weightStep <= 0
            ? spec.DefaultWeightStep
            : Math.Clamp(weightStep, 1, spec.StaticWeights.Length);

        bool isCompact24 = surface is ClockFaceSurfaceKind.UltraThin24 or ClockFaceSurfaceKind.Preview24;
        if (isCompact24 && step == 1)
            step = Math.Max(step, spec.UltraThin24MinWeightStep);

        return spec.StaticWeights[step - 1];
    }

    public static bool TryParseHexColor(string? hex, out ArgbColor color)
    {
        color = new ArgbColor(0xFF, 0xFF, 0xFF, 0xFF);
        if (hex is null || hex.Length != 7 || hex[0] != '#')
            return false;

        if (!TryParseHexByte(hex[1], hex[2], out byte r) ||
            !TryParseHexByte(hex[3], hex[4], out byte g) ||
            !TryParseHexByte(hex[5], hex[6], out byte b))
        {
            return false;
        }

        color = new ArgbColor(0xFF, r, g, b);
        return true;
    }

    public static double ComputeContrastRatio(ArgbColor fg, ArgbColor bg)
    {
        var effectiveFg = fg.A < 255 ? CompositeOver(fg, bg) : fg;
        double l1 = ComputeRelativeLuminance(effectiveFg);
        double l2 = ComputeRelativeLuminance(bg);
        double lighter = Math.Max(l1, l2);
        double darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    public static double ComputeRelativeLuminance(ArgbColor c)
    {
        static double Linearize(byte channel)
        {
            double s = channel / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linearize(c.R) + 0.7152 * Linearize(c.G) + 0.0722 * Linearize(c.B);
    }

    public static ArgbColor GetReferenceBackdrop(IslandTheme theme) => theme switch
    {
        IslandTheme.LiquidGlass => LiquidGlassWorstCaseBackdrop,
        IslandTheme.MidnightGlass => MidnightGlassBackdrop,
        IslandTheme.AdaptiveTint => AdaptiveTintBackdrop,
        _ => ObsidianBackdrop
    };

    public static double GetMinimumContrastRatio(IslandTheme theme) =>
        theme == IslandTheme.LiquidGlass ? LiquidGlassMinContrast : DarkThemeMinContrast;

    public static ArgbColor ResolveEffectiveColor(
        string colorHex,
        double shade,
        ClockFaceMaterial material,
        IslandTheme theme,
        out bool wasClamped)
    {
        double safeShade = double.IsFinite(shade) ? Math.Clamp(shade, 0.0, 1.0) : DefaultShade;
        double effectiveAlpha = material == ClockFaceMaterial.Glass && theme != IslandTheme.LiquidGlass
            ? ComputeRepresentativeGlassAlpha(BuildGlassSpec(ClockFaceSurfaceKind.Pill36, safeShade, theme, reduceTransparency: false))
            : 1.0;

        return ResolveEffectiveColorWithAlpha(colorHex, safeShade, theme, effectiveAlpha, out wasClamped);
    }

    private static ArgbColor ResolveEffectiveColorWithAlpha(
        string colorHex,
        double shade,
        IslandTheme theme,
        double effectiveAlpha,
        out bool wasClamped)
    {
        if (!TryParseHexColor(colorHex, out var baseColor))
            baseColor = new ArgbColor(0xFF, 0xFF, 0xFF, 0xFF);

        double safeShade = double.IsFinite(shade) ? Math.Clamp(shade, 0.0, 1.0) : DefaultShade;
        var shaded = ApplyShade(baseColor, safeShade);

        var backdrop = GetReferenceBackdrop(theme);
        double minRatio = GetMinimumContrastRatio(theme);

        return ClampContrast(shaded, backdrop, minRatio, out wasClamped, effectiveAlpha);
    }

    private static double ComputeRepresentativeGlassAlpha(ClockFaceGlassLayerSpec spec) =>
        Math.Clamp((spec.BodyOpacityTop + spec.BodyOpacityBottom) * 0.5, 0.05, 1.0);

    public static ClockFaceGlassLayerSpec BuildGlassSpec(
        ClockFaceSurfaceKind surface,
        double shade,
        IslandTheme theme,
        bool reduceTransparency)
    {
        double safeShade = double.IsFinite(shade) ? Math.Clamp(shade, 0.0, 1.0) : DefaultShade;
        double shadeDelta = safeShade <= DefaultShade
            ? (safeShade - DefaultShade) / DefaultShade * 0.15
            : (safeShade - DefaultShade) / (1.0 - DefaultShade) * 0.15;

        double groundingAlpha;
        double groundingOffsetY;
        double baseTop;
        double baseBottom;
        bool drawInnerHighlight;
        double innerHighlightAlpha;
        double rimThickness;
        double rimTopLeftAlpha;
        double rimMidAlpha;
        double rimBottomRightAlpha;
        double minBodyFloor;

        switch (surface)
        {
            case ClockFaceSurfaceKind.UltraThin24:
            case ClockFaceSurfaceKind.Preview24:
                groundingAlpha = 0.18;
                groundingOffsetY = 0.55;
                baseTop = 0.84;
                baseBottom = 0.90;
                drawInnerHighlight = false;
                innerHighlightAlpha = 0.0;
                rimThickness = 0.40;
                rimTopLeftAlpha = 0.65;
                rimMidAlpha = 0.15;
                rimBottomRightAlpha = 0.35;
                minBodyFloor = 0.78;
                break;

            case ClockFaceSurfaceKind.Pill36:
                groundingAlpha = 0.22;
                groundingOffsetY = 0.75;
                baseTop = 0.62;
                baseBottom = 0.72;
                drawInnerHighlight = true;
                innerHighlightAlpha = 0.20;
                rimThickness = 0.70;
                rimTopLeftAlpha = 0.80;
                rimMidAlpha = 0.22;
                rimBottomRightAlpha = 0.55;
                minBodyFloor = 0.40;
                break;

            default: // Preview36, Swatch12
                groundingAlpha = 0.20;
                groundingOffsetY = 0.75;
                baseTop = 0.52;
                baseBottom = 0.64;
                drawInnerHighlight = true;
                innerHighlightAlpha = 0.22;
                rimThickness = 0.85;
                rimTopLeftAlpha = 0.80;
                rimMidAlpha = 0.22;
                rimBottomRightAlpha = 0.55;
                minBodyFloor = 0.32;
                break;
        }

        double top = baseTop + shadeDelta;
        double bottom = baseBottom + shadeDelta;

        if (theme == IslandTheme.LiquidGlass)
        {
            groundingAlpha = 0.36;
            const double liquidGlassOpacityBoost = 0.12;
            top += liquidGlassOpacityBoost;
            bottom += liquidGlassOpacityBoost;
        }

        top = Math.Clamp(top, minBodyFloor, 0.99);
        bottom = Math.Clamp(bottom, Math.Max(minBodyFloor, top), 0.99);

        if (reduceTransparency)
        {
            top = Math.Max(top, 0.92);
            bottom = Math.Max(bottom, 0.94);
            drawInnerHighlight = false;
            innerHighlightAlpha = 0.0;
            rimThickness = Math.Min(rimThickness, 0.50);
        }

        return new ClockFaceGlassLayerSpec(
            GroundingAlpha: groundingAlpha,
            GroundingOffsetY: groundingOffsetY,
            BodyOpacityTop: top,
            BodyOpacityBottom: bottom,
            DrawInnerHighlight: drawInnerHighlight,
            InnerHighlightAlpha: innerHighlightAlpha,
            RimThickness: rimThickness,
            RimTopLeftAlpha: rimTopLeftAlpha,
            RimMidAlpha: rimMidAlpha,
            RimBottomRightAlpha: rimBottomRightAlpha);
    }

    public static ClockFaceResolvedAppearance ResolveAppearance(
        ClockFaceStyle style,
        int weightStep,
        ClockFaceSurfaceKind surface,
        string colorHex,
        double shade,
        ClockFaceMaterial material,
        IslandTheme theme,
        bool isHighContrast,
        bool reduceTransparency)
    {
        var spec = ClockFaceCatalog.Get(style);
        double fontSize = surface switch
        {
            ClockFaceSurfaceKind.UltraThin24 or ClockFaceSurfaceKind.Preview24 => spec.UltraThin24FontSize,
            ClockFaceSurfaceKind.Swatch12 => Math.Round(spec.Pill36FontSize * 1.25, 1),
            _ => spec.Pill36FontSize
        };

        int effectiveWeight = ResolveWeight(style, weightStep, surface);
        var normalizedMaterial = Enum.IsDefined(material) ? material : ClockFaceMaterial.Solid;
        var effectiveMaterial = isHighContrast ? ClockFaceMaterial.Solid : normalizedMaterial;

        var glassSpec = effectiveMaterial == ClockFaceMaterial.Glass
            ? BuildGlassSpec(surface, shade, theme, reduceTransparency)
            : null;

        var solidColor = ResolveEffectiveColor(colorHex, shade, ClockFaceMaterial.Solid, theme, out bool solidClamped);
        bool glassClamped;
        var glassTintColor = glassSpec is not null && theme != IslandTheme.LiquidGlass
            ? ResolveEffectiveColorWithAlpha(colorHex, shade, theme, ComputeRepresentativeGlassAlpha(glassSpec), out glassClamped)
            : ResolveEffectiveColor(colorHex, shade, ClockFaceMaterial.Glass, theme, out glassClamped);
        bool wasClamped = effectiveMaterial == ClockFaceMaterial.Glass ? glassClamped : solidClamped;

        return new ClockFaceResolvedAppearance(
            Spec: spec,
            Surface: surface,
            FontSize: fontSize,
            EffectiveWeight: effectiveWeight,
            EffectiveMaterial: effectiveMaterial,
            SolidColor: solidColor,
            GlassTintColor: glassTintColor,
            WasContrastClamped: wasClamped,
            UsesHighContrastSystemBrush: isHighContrast,
            GlassSpec: glassSpec);
    }

    public static string BuildWidestTimeSample(bool use24Hour, bool showSeconds, CultureInfo culture)
    {
        string digits = showSeconds ? "88:88:88" : "88:88";
        if (use24Hour)
            return digits;

        var format = culture.DateTimeFormat;
        string am = format.AMDesignator ?? string.Empty;
        string pm = format.PMDesignator ?? string.Empty;
        string designator = am.Length > pm.Length ? am : pm;

        return string.IsNullOrEmpty(designator) ? digits : $"{digits} {designator}";
    }

    private static ArgbColor ApplyShade(ArgbColor baseColor, double shade)
    {
        var opaque = new ArgbColor(0xFF, baseColor.R, baseColor.G, baseColor.B);
        if (Math.Abs(shade - DefaultShade) < 1e-9)
            return opaque;

        RgbToHsl(opaque, out double h, out double s, out double l);
        bool isAchromatic = s < 0.05;

        if (shade < DefaultShade)
        {
            double t = (DefaultShade - shade) / DefaultShade; // 0 at 0.75 -> 1 at 0.0
            return isAchromatic
                ? BlendOpaque(opaque, SoftMistWhiteTarget, t * 0.25)
                : BlendOpaque(opaque, PastelWhiteTarget, t * 0.55);
        }
        else
        {
            double t = (shade - DefaultShade) / (1.0 - DefaultShade); // 0 at 0.75 -> 1 at 1.0
            if (isAchromatic)
                return opaque;

            double richerS = Math.Clamp(s + 0.12 * t, 0.0, 1.0);
            double deeperL = Math.Clamp(l - 0.14 * t, 0.0, 1.0);
            return HslToRgb(h, richerS, deeperL);
        }
    }

    private static ArgbColor ClampContrast(
        ArgbColor color,
        ArgbColor backdrop,
        double minRatio,
        out bool wasClamped,
        double effectiveAlpha = 1.0)
    {
        double bgLum = ComputeRelativeLuminance(backdrop);
        byte alphaByte = (byte)Math.Clamp((int)Math.Round(effectiveAlpha * 255.0), 0, 255);
        ArgbColor WithAlpha(ArgbColor c) => alphaByte < 255 ? new ArgbColor(alphaByte, c.R, c.G, c.B) : c;

        var initial = WithAlpha(color);
        var effectiveFg = initial.A < 255 ? CompositeOver(initial, backdrop) : initial;
        if (ComputeRelativeLuminance(effectiveFg) > bgLum &&
            ComputeContrastRatio(initial, backdrop) >= minRatio)
        {
            wasClamped = false;
            return new ArgbColor(0xFF, color.R, color.G, color.B);
        }

        wasClamped = true;
        RgbToHsl(color, out double h, out double s, out double l);

        double lo = l;
        double hi = 1.0;
        var best = new ArgbColor(0xFF, 0xFF, 0xFF, 0xFF);

        for (int i = 0; i < 24; i++)
        {
            double mid = (lo + hi) * 0.5;
            var candidate = HslToRgb(h, s, mid);
            var candidateWithAlpha = WithAlpha(candidate);
            var effectiveCandidate = candidateWithAlpha.A < 255 ? CompositeOver(candidateWithAlpha, backdrop) : candidateWithAlpha;
            if (ComputeRelativeLuminance(effectiveCandidate) > bgLum &&
                ComputeContrastRatio(candidateWithAlpha, backdrop) >= minRatio)
            {
                best = candidate;
                hi = mid;
            }
            else
            {
                lo = mid;
            }
        }

        var bestWithAlpha = WithAlpha(best);
        var effectiveBest = bestWithAlpha.A < 255 ? CompositeOver(bestWithAlpha, backdrop) : bestWithAlpha;
        if (ComputeRelativeLuminance(effectiveBest) <= bgLum ||
            ComputeContrastRatio(bestWithAlpha, backdrop) < minRatio)
        {
            byte r = best.R, g = best.G, b = best.B;
            while (r < 255 || g < 255 || b < 255)
            {
                var cand = new ArgbColor(0xFF, r, g, b);
                var candWithAlpha = WithAlpha(cand);
                var effectiveCand = candWithAlpha.A < 255 ? CompositeOver(candWithAlpha, backdrop) : candWithAlpha;
                if (ComputeRelativeLuminance(effectiveCand) > bgLum &&
                    ComputeContrastRatio(candWithAlpha, backdrop) >= minRatio)
                    break;
                if (r < 255) r++;
                if (g < 255) g++;
                if (b < 255) b++;
            }
            best = new ArgbColor(0xFF, r, g, b);
        }

        return new ArgbColor(0xFF, best.R, best.G, best.B);
    }

    private static ArgbColor CompositeOver(ArgbColor fg, ArgbColor bg)
    {
        double a = fg.A / 255.0;
        double inv = 1.0 - a;
        byte r = (byte)Math.Clamp((int)Math.Round(fg.R * a + bg.R * inv), 0, 255);
        byte g = (byte)Math.Clamp((int)Math.Round(fg.G * a + bg.G * inv), 0, 255);
        byte b = (byte)Math.Clamp((int)Math.Round(fg.B * a + bg.B * inv), 0, 255);
        return new ArgbColor(0xFF, r, g, b);
    }

    private static ArgbColor BlendOpaque(ArgbColor from, ArgbColor to, double t)
    {
        double c = Math.Clamp(t, 0.0, 1.0);
        byte r = (byte)Math.Clamp((int)Math.Round(from.R + (to.R - from.R) * c), 0, 255);
        byte g = (byte)Math.Clamp((int)Math.Round(from.G + (to.G - from.G) * c), 0, 255);
        byte b = (byte)Math.Clamp((int)Math.Round(from.B + (to.B - from.B) * c), 0, 255);
        return new ArgbColor(0xFF, r, g, b);
    }

    private static void RgbToHsl(ArgbColor c, out double h, out double s, out double l)
    {
        double r = c.R / 255.0;
        double g = c.G / 255.0;
        double b = c.B / 255.0;

        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;

        l = (max + min) * 0.5;
        if (delta < 1e-6)
        {
            h = 0.0;
            s = 0.0;
            return;
        }

        s = l > 0.5 ? delta / (2.0 - max - min) : delta / (max + min);

        if (max == r)
            h = ((g - b) / delta) + (g < b ? 6.0 : 0.0);
        else if (max == g)
            h = ((b - r) / delta) + 2.0;
        else
            h = ((r - g) / delta) + 4.0;

        h /= 6.0;
    }

    private static ArgbColor HslToRgb(double h, double s, double l)
    {
        if (s <= 1e-6)
        {
            byte gray = (byte)Math.Clamp((int)Math.Round(l * 255.0), 0, 255);
            return new ArgbColor(0xFF, gray, gray, gray);
        }

        double q = l < 0.5 ? l * (1.0 + s) : l + s - l * s;
        double p = 2.0 * l - q;

        byte r = (byte)Math.Clamp((int)Math.Round(HueToChannel(p, q, h + 1.0 / 3.0) * 255.0), 0, 255);
        byte g = (byte)Math.Clamp((int)Math.Round(HueToChannel(p, q, h) * 255.0), 0, 255);
        byte b = (byte)Math.Clamp((int)Math.Round(HueToChannel(p, q, h - 1.0 / 3.0) * 255.0), 0, 255);
        return new ArgbColor(0xFF, r, g, b);
    }

    private static double HueToChannel(double p, double q, double t)
    {
        if (t < 0.0) t += 1.0;
        if (t > 1.0) t -= 1.0;
        if (t < 1.0 / 6.0) return p + (q - p) * 6.0 * t;
        if (t < 0.5) return q;
        if (t < 2.0 / 3.0) return p + (q - p) * (2.0 / 3.0 - t) * 6.0;
        return p;
    }

    private static bool TryParseHexByte(char hi, char lo, out byte value)
    {
        int h = HexNibble(hi);
        int l = HexNibble(lo);
        if (h < 0 || l < 0)
        {
            value = 0;
            return false;
        }

        value = (byte)((h << 4) | l);
        return true;
    }

    private static int HexNibble(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'a' and <= 'f' => c - 'a' + 10,
        >= 'A' and <= 'F' => c - 'A' + 10,
        _ => -1
    };
}
