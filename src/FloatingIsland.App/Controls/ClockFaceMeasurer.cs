using System.Globalization;
using System.Windows;
using System.Windows.Media;
using FloatingIsland.App.Services;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Theme;

namespace FloatingIsland.App.Controls;

/// <summary>
/// Shared width and glyph-cell measurement helper for <see cref="ClockFaceText"/>
/// and NotchWindow so locked pill widths never disagree with rendered clock geometry.
/// </summary>
public static class ClockFaceMeasurer
{
    internal const double RailsMeridiemFontSizeRatio = 0.56;
    internal const double RailsMeridiemGapRatio = 0.22;
    internal const double RailsGlyphBaselineRatio = 138.0 / ClockRailsGlyphBuilder.EmBoxHeight;
    private const double TabularAdvanceTolerance = 0.05;

    internal readonly record struct FontCellMetrics(
        bool UseFixedCells,
        double MaxDigitAdvance,
        double ColonCellWidth,
        double SpaceAdvance,
        double Baseline,
        double LineHeight,
        Typeface Typeface,
        double FontSize,
        double PixelsPerDip);

    public static double MeasureLockedClockWidth(
        bool use24Hour,
        bool showSeconds,
        CultureInfo culture,
        ClockFaceStyle style,
        int weightStep,
        ClockFaceSurfaceKind surface,
        double pixelsPerDip)
    {
        CultureInfo safeCulture = culture ?? CultureInfo.CurrentCulture;
        double safeDpi = NormalizePixelsPerDip(pixelsPerDip);

        ClockFaceResolvedAppearance appearance = ClockFaceMath.ResolveAppearance(
            style: style,
            weightStep: weightStep,
            surface: surface,
            colorHex: ClockFaceMath.DefaultColorHex,
            shade: ClockFaceMath.DefaultShade,
            material: ClockFaceMaterial.Solid,
            theme: IslandTheme.Obsidian,
            isHighContrast: false,
            reduceTransparency: false);

        string widestSample = ClockFaceMath.BuildWidestTimeSample(use24Hour, showSeconds, safeCulture);
        double maxWidth = MeasureTimeWidth(widestSample, appearance, safeCulture, safeDpi);

        if (!use24Hour)
        {
            string digits = showSeconds ? "88:88:88" : "88:88";
            DateTimeFormatInfo format = safeCulture.DateTimeFormat;
            string am = format.AMDesignator ?? string.Empty;
            string pm = format.PMDesignator ?? string.Empty;

            if (!string.IsNullOrEmpty(am))
                maxWidth = Math.Max(maxWidth, MeasureTimeWidth($"{digits} {am}", appearance, safeCulture, safeDpi));
            if (!string.IsNullOrEmpty(pm))
                maxWidth = Math.Max(maxWidth, MeasureTimeWidth($"{digits} {pm}", appearance, safeCulture, safeDpi));
        }

        return Math.Ceiling(maxWidth);
    }

    internal static double NormalizePixelsPerDip(double pixelsPerDip) =>
        double.IsFinite(pixelsPerDip) && pixelsPerDip > 0.0 ? pixelsPerDip : 1.0;

    internal static double GetRailsMeridiemGap(double fontSize) =>
        Math.Round(fontSize * RailsMeridiemGapRatio, 2);

    internal static Typeface CreateClockTypeface(ClockFaceStyle style, int effectiveWeight)
    {
        FontFamily family = ClockFontRegistry.GetFontFamily(style);
        FontStretch stretch = ClockFontRegistry.GetFontStretch(style);
        FontWeight weight = FontWeight.FromOpenTypeWeight(effectiveWeight);
        return new Typeface(family, FontStyles.Normal, weight, stretch);
    }

    internal static Typeface CreateRailsMeridiemTypeface()
    {
        FontFamily family = ClockFontRegistry.GetFontFamily(ClockFaceStyle.Default);
        FontStretch stretch = ClockFontRegistry.GetFontStretch(ClockFaceStyle.Default);
        return new Typeface(family, FontStyles.Normal, FontWeights.SemiBold, stretch);
    }

    internal static FontCellMetrics MeasureFontCellMetrics(
        ClockFaceStyle style,
        int effectiveWeight,
        double fontSize,
        CultureInfo culture,
        double pixelsPerDip)
    {
        double safeDpi = NormalizePixelsPerDip(pixelsPerDip);
        ClockFaceStyleSpec spec = ClockFaceCatalog.Get(style);
        Typeface typeface = CreateClockTypeface(style, effectiveWeight);

        double minDigitAdvance = double.PositiveInfinity;
        double maxDigitAdvance = 0.0;
        double digit1Advance = 0.0;
        double digit8Advance = 0.0;
        double baseline = 0.0;
        double lineHeight = fontSize;

        for (int digit = 0; digit <= 9; digit++)
        {
            var ft = CreateFormattedText(digit.ToString(CultureInfo.InvariantCulture), typeface, fontSize, CultureInfo.InvariantCulture, safeDpi);
            double advance = ft.WidthIncludingTrailingWhitespace;
            if (advance < minDigitAdvance)
                minDigitAdvance = advance;
            if (advance > maxDigitAdvance)
                maxDigitAdvance = advance;

            if (digit == 1)
                digit1Advance = advance;
            else if (digit == 8)
                digit8Advance = advance;
            else if (digit == 0)
            {
                baseline = ft.Baseline;
                lineHeight = ft.Height;
            }
        }

        if (!double.IsFinite(minDigitAdvance))
            minDigitAdvance = 0.0;

        bool useFixedCells =
            !spec.HasNativeTabularDigits ||
            Math.Abs(digit1Advance - digit8Advance) > TabularAdvanceTolerance ||
            (maxDigitAdvance - minDigitAdvance) > TabularAdvanceTolerance;

        double colonCellWidth = MeasureRunAdvance(":", typeface, fontSize, CultureInfo.InvariantCulture, safeDpi);
        double spaceAdvance = MeasureRunAdvance(" ", typeface, fontSize, culture, safeDpi);

        return new FontCellMetrics(
            UseFixedCells: useFixedCells,
            MaxDigitAdvance: maxDigitAdvance,
            ColonCellWidth: colonCellWidth,
            SpaceAdvance: spaceAdvance,
            Baseline: baseline,
            LineHeight: lineHeight,
            Typeface: typeface,
            FontSize: fontSize,
            PixelsPerDip: safeDpi);
    }

    internal static double MeasureRunAdvance(
        string text,
        Typeface typeface,
        double fontSize,
        CultureInfo culture,
        double pixelsPerDip)
    {
        if (string.IsNullOrEmpty(text))
            return 0.0;

        return CreateFormattedText(text, typeface, fontSize, culture, NormalizePixelsPerDip(pixelsPerDip))
            .WidthIncludingTrailingWhitespace;
    }

    internal static FormattedText CreateFormattedText(
        string text,
        Typeface typeface,
        double fontSize,
        CultureInfo culture,
        double pixelsPerDip)
    {
        return new FormattedText(
            text,
            culture,
            FlowDirection.LeftToRight,
            typeface,
            fontSize,
            Brushes.White,
            NormalizePixelsPerDip(pixelsPerDip));
    }

    private static double MeasureTimeWidth(
        string text,
        ClockFaceResolvedAppearance appearance,
        CultureInfo culture,
        double safeDpi)
    {
        if (string.IsNullOrWhiteSpace(text))
            return 0.0;

        if (appearance.Spec.UsesVectorRails)
        {
            var (numeric, meridiem) = ClockRailsGlyphBuilder.SplitNumericAndMeridiem(text);
            double width = ClockRailsGlyphBuilder.MeasureNumericWidth(numeric, appearance.FontSize, appearance.Surface);
            if (!string.IsNullOrEmpty(meridiem))
            {
                width += GetRailsMeridiemGap(appearance.FontSize);
                width += MeasureRunAdvance(
                    meridiem,
                    CreateRailsMeridiemTypeface(),
                    appearance.FontSize * RailsMeridiemFontSizeRatio,
                    culture,
                    safeDpi);
            }

            return width;
        }

        FontCellMetrics metrics = MeasureFontCellMetrics(
            appearance.Spec.Style,
            appearance.EffectiveWeight,
            appearance.FontSize,
            culture,
            safeDpi);

        if (!metrics.UseFixedCells)
            return MeasureRunAdvance(text, metrics.Typeface, metrics.FontSize, culture, safeDpi);

        double totalWidth = 0.0;
        int index = 0;
        while (index < text.Length)
        {
            char ch = text[index];
            if (ch is >= '0' and <= '9')
            {
                totalWidth += metrics.MaxDigitAdvance;
                index++;
            }
            else if (ch == ':')
            {
                totalWidth += metrics.ColonCellWidth;
                index++;
            }
            else if (char.IsWhiteSpace(ch))
            {
                totalWidth += metrics.SpaceAdvance;
                index++;
            }
            else
            {
                int start = index;
                while (index < text.Length && !IsCellToken(text[index]))
                    index++;

                string run = text[start..index];
                totalWidth += MeasureRunAdvance(run, metrics.Typeface, metrics.FontSize, culture, safeDpi);
            }
        }

        return totalWidth;
    }

    internal static bool IsCellToken(char ch) =>
        (ch is >= '0' and <= '9') || ch == ':' || char.IsWhiteSpace(ch);
}
