using System.Globalization;
using System.Windows;
using System.Windows.Media;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Theme;

namespace FloatingIsland.App.Controls;

/// <summary>
/// Unified resolution-independent vector clock face control supporting all 8 clock styles,
/// tabular digit cell locking, Solid and 4-layer Fresnel Glass rendering, and a single-slot
/// frozen resource cache (zero DropShadowEffect, BitmapCache, or RenderTargetBitmap).
/// </summary>
public sealed class ClockFaceText : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text),
        typeof(string),
        typeof(ClockFaceText),
        new FrameworkPropertyMetadata("12:00", FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ClockStyleProperty = DependencyProperty.Register(
        nameof(ClockStyle),
        typeof(ClockFaceStyle),
        typeof(ClockFaceText),
        new FrameworkPropertyMetadata(ClockFaceStyle.Default, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty WeightStepProperty = DependencyProperty.Register(
        nameof(WeightStep),
        typeof(int),
        typeof(ClockFaceText),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SurfaceKindProperty = DependencyProperty.Register(
        nameof(SurfaceKind),
        typeof(ClockFaceSurfaceKind),
        typeof(ClockFaceText),
        new FrameworkPropertyMetadata(ClockFaceSurfaceKind.Pill36, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ColorHexProperty = DependencyProperty.Register(
        nameof(ColorHex),
        typeof(string),
        typeof(ClockFaceText),
        new FrameworkPropertyMetadata(ClockFaceMath.DefaultColorHex, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ColorShadeProperty = DependencyProperty.Register(
        nameof(ColorShade),
        typeof(double),
        typeof(ClockFaceText),
        new FrameworkPropertyMetadata(ClockFaceMath.DefaultShade, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MaterialProperty = DependencyProperty.Register(
        nameof(Material),
        typeof(ClockFaceMaterial),
        typeof(ClockFaceText),
        new FrameworkPropertyMetadata(ClockFaceMaterial.Solid, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IslandThemeProperty = DependencyProperty.Register(
        nameof(IslandTheme),
        typeof(IslandTheme),
        typeof(ClockFaceText),
        new FrameworkPropertyMetadata(IslandTheme.Obsidian, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsHighContrastProperty = DependencyProperty.Register(
        nameof(IsHighContrast),
        typeof(bool),
        typeof(ClockFaceText),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ReduceTransparencyProperty = DependencyProperty.Register(
        nameof(ReduceTransparency),
        typeof(bool),
        typeof(ClockFaceText),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    private readonly record struct AppearanceKey(
        ClockFaceStyle ClockStyle,
        int WeightStep,
        ClockFaceSurfaceKind SurfaceKind,
        string ColorHex,
        double ColorShade,
        ClockFaceMaterial Material,
        IslandTheme IslandTheme,
        bool IsHighContrast,
        bool ReduceTransparency,
        double PixelsPerDip);

    private sealed class CachedRenderData
    {
        public required AppearanceKey AppearanceKey { get; init; }
        public required string Text { get; init; }
        public required ClockFaceResolvedAppearance Appearance { get; init; }
        public ClockFaceMeasurer.FontCellMetrics? FontMetrics { get; init; }
        public required Geometry MainGeometry { get; init; }
        public required double TotalWidth { get; init; }
        public required double Height { get; init; }
        public required IReadOnlyList<double> DigitXOffsets { get; init; }
        public required Brush SolidBrush { get; init; }
        public required ClockFaceGlassLayerSpec? GlassSpec { get; init; }
        public Brush? GroundingBrush { get; init; }
        public TranslateTransform? GroundingTransform { get; init; }
        public Brush? BodyBrush { get; init; }
        public Pen? InnerHighlightPen { get; init; }
        public TranslateTransform? InnerHighlightTransform { get; init; }
        public Pen? RimPen { get; init; }
    }

    private sealed record GlassResources(
        Brush? GroundingBrush,
        TranslateTransform? GroundingTransform,
        Brush BodyBrush,
        Pen? InnerHighlightPen,
        TranslateTransform? InnerHighlightTransform,
        Pen RimPen);

    private CachedRenderData? _cache;

    public ClockFaceText()
    {
        Focusable = false;
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public ClockFaceStyle ClockStyle
    {
        get => (ClockFaceStyle)GetValue(ClockStyleProperty);
        set => SetValue(ClockStyleProperty, value);
    }

    public int WeightStep
    {
        get => (int)GetValue(WeightStepProperty);
        set => SetValue(WeightStepProperty, value);
    }

    public ClockFaceSurfaceKind SurfaceKind
    {
        get => (ClockFaceSurfaceKind)GetValue(SurfaceKindProperty);
        set => SetValue(SurfaceKindProperty, value);
    }

    public string ColorHex
    {
        get => (string)GetValue(ColorHexProperty);
        set => SetValue(ColorHexProperty, value);
    }

    public double ColorShade
    {
        get => (double)GetValue(ColorShadeProperty);
        set => SetValue(ColorShadeProperty, value);
    }

    public ClockFaceMaterial Material
    {
        get => (ClockFaceMaterial)GetValue(MaterialProperty);
        set => SetValue(MaterialProperty, value);
    }

    public IslandTheme IslandTheme
    {
        get => (IslandTheme)GetValue(IslandThemeProperty);
        set => SetValue(IslandThemeProperty, value);
    }

    public bool IsHighContrast
    {
        get => (bool)GetValue(IsHighContrastProperty);
        set => SetValue(IsHighContrastProperty, value);
    }

    public bool ReduceTransparency
    {
        get => (bool)GetValue(ReduceTransparencyProperty);
        set => SetValue(ReduceTransparencyProperty, value);
    }

    internal int CacheEntryCount => _cache is null ? 0 : 1;
    internal ClockFaceResolvedAppearance? LastResolvedAppearance => _cache?.Appearance;
    internal double LastRenderedWidth => _cache?.TotalWidth ?? 0.0;
    internal IReadOnlyList<double> LastDigitXOffsets => _cache?.DigitXOffsets ?? Array.Empty<double>();
    internal Brush? LastSolidBrush => _cache?.SolidBrush;
    internal Brush? LastGroundingBrush => _cache?.GroundingBrush;
    internal Brush? LastBodyBrush => _cache?.BodyBrush;
    internal Pen? LastRimPen => _cache?.RimPen;
    internal Pen? LastInnerHighlightPen => _cache?.InnerHighlightPen;

    internal void RenderForTests(DrawingContext dc) => OnRender(dc);

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (Math.Abs(newDpi.PixelsPerDip - oldDpi.PixelsPerDip) > 0.001)
        {
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        CachedRenderData entry = EnsureCache();
        return new Size(entry.TotalWidth, entry.Height);
    }

    protected override void OnRender(DrawingContext dc)
    {
        CachedRenderData entry = EnsureCache();
        if (entry.MainGeometry.IsEmpty())
            return;

        if (entry.GlassSpec is null)
        {
            dc.DrawGeometry(entry.SolidBrush, null, entry.MainGeometry);
            return;
        }

        // Layer 1: Grounding edge offset downward (replaces DropShadowEffect).
        if (entry.GroundingBrush is not null && entry.GroundingTransform is not null)
        {
            dc.PushTransform(entry.GroundingTransform);
            dc.DrawGeometry(entry.GroundingBrush, null, entry.MainGeometry);
            dc.Pop();
        }

        // Layer 2: Diagonal translucent tinted body.
        if (entry.BodyBrush is not null)
        {
            dc.DrawGeometry(entry.BodyBrush, null, entry.MainGeometry);
        }

        // Layer 3: Clipped inner bevel highlight (skipped on UltraThin24/Preview24 and ReduceTransparency).
        if (entry.InnerHighlightPen is not null)
        {
            dc.PushClip(entry.MainGeometry);
            if (entry.InnerHighlightTransform is not null)
                dc.PushTransform(entry.InnerHighlightTransform);
            dc.DrawGeometry(null, entry.InnerHighlightPen, entry.MainGeometry);
            if (entry.InnerHighlightTransform is not null)
                dc.Pop();
            dc.Pop();
        }

        // Layer 4: Directional Fresnel bevel rim.
        if (entry.RimPen is not null)
        {
            dc.DrawGeometry(null, entry.RimPen, entry.MainGeometry);
        }
    }

    private CachedRenderData EnsureCache()
    {
        string text = Text ?? string.Empty;
        string colorHex = ColorHex ?? ClockFaceMath.DefaultColorHex;
        double pixelsPerDip = GetEffectivePixelsPerDip();

        var appearanceKey = new AppearanceKey(
            ClockStyle: ClockStyle,
            WeightStep: WeightStep,
            SurfaceKind: SurfaceKind,
            ColorHex: colorHex,
            ColorShade: ColorShade,
            Material: Material,
            IslandTheme: IslandTheme,
            IsHighContrast: IsHighContrast,
            ReduceTransparency: ReduceTransparency,
            PixelsPerDip: pixelsPerDip);

        if (_cache is not null && _cache.AppearanceKey.Equals(appearanceKey))
        {
            if (string.Equals(_cache.Text, text, StringComparison.Ordinal))
                return _cache;

            var (tickGeometry, tickWidth, tickHeight, tickOffsets) = _cache.Appearance.Spec.UsesVectorRails
                ? BuildRailsGeometry(text, _cache.Appearance, CultureInfo.CurrentCulture, appearanceKey.PixelsPerDip)
                : BuildFontGeometry(text, _cache.FontMetrics!.Value, CultureInfo.CurrentCulture);

            _cache = new CachedRenderData
            {
                AppearanceKey = appearanceKey,
                Text = text,
                Appearance = _cache.Appearance,
                FontMetrics = _cache.FontMetrics,
                MainGeometry = tickGeometry,
                TotalWidth = tickWidth,
                Height = tickHeight,
                DigitXOffsets = tickOffsets,
                SolidBrush = _cache.SolidBrush,
                GlassSpec = _cache.GlassSpec,
                GroundingBrush = _cache.GroundingBrush,
                GroundingTransform = _cache.GroundingTransform,
                BodyBrush = _cache.BodyBrush,
                InnerHighlightPen = _cache.InnerHighlightPen,
                InnerHighlightTransform = _cache.InnerHighlightTransform,
                RimPen = _cache.RimPen
            };

            return _cache;
        }

        ClockFaceResolvedAppearance appearance = ClockFaceMath.ResolveAppearance(
            style: appearanceKey.ClockStyle,
            weightStep: appearanceKey.WeightStep,
            surface: appearanceKey.SurfaceKind,
            colorHex: appearanceKey.ColorHex,
            shade: appearanceKey.ColorShade,
            material: appearanceKey.Material,
            theme: appearanceKey.IslandTheme,
            isHighContrast: appearanceKey.IsHighContrast,
            reduceTransparency: appearanceKey.ReduceTransparency);

        ClockFaceMeasurer.FontCellMetrics? fontMetrics = appearance.Spec.UsesVectorRails
            ? null
            : ClockFaceMeasurer.MeasureFontCellMetrics(
                appearance.Spec.Style,
                appearance.EffectiveWeight,
                appearance.FontSize,
                CultureInfo.CurrentCulture,
                appearanceKey.PixelsPerDip);

        var (geometry, totalWidth, height, digitOffsets) = appearance.Spec.UsesVectorRails
            ? BuildRailsGeometry(text, appearance, CultureInfo.CurrentCulture, appearanceKey.PixelsPerDip)
            : BuildFontGeometry(text, fontMetrics!.Value, CultureInfo.CurrentCulture);

        Brush solidBrush = appearance.UsesHighContrastSystemBrush
            ? SystemColors.WindowTextBrush
            : CreateFrozenSolidBrush(appearance.SolidColor);

        GlassResources? glassResources = appearance.GlassSpec is not null
            ? CreateGlassResources(
                appearance.Spec.UsesVectorRails
                    ? AdaptGlassSpecForRails(appearance.GlassSpec, appearance.Surface)
                    : appearance.GlassSpec,
                appearance.GlassTintColor)
            : null;

        _cache = new CachedRenderData
        {
            AppearanceKey = appearanceKey,
            Text = text,
            Appearance = appearance,
            FontMetrics = fontMetrics,
            MainGeometry = geometry,
            TotalWidth = totalWidth,
            Height = height,
            DigitXOffsets = digitOffsets,
            SolidBrush = solidBrush,
            GlassSpec = appearance.GlassSpec,
            GroundingBrush = glassResources?.GroundingBrush,
            GroundingTransform = glassResources?.GroundingTransform,
            BodyBrush = glassResources?.BodyBrush,
            InnerHighlightPen = glassResources?.InnerHighlightPen,
            InnerHighlightTransform = glassResources?.InnerHighlightTransform,
            RimPen = glassResources?.RimPen
        };

        return _cache;
    }

    private double GetEffectivePixelsPerDip()
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        return Math.Round(ClockFaceMeasurer.NormalizePixelsPerDip(dpi), 3);
    }

    private static (Geometry Geometry, double TotalWidth, double Height, IReadOnlyList<double> DigitXOffsets)
        BuildRailsGeometry(
            string text,
            ClockFaceResolvedAppearance appearance,
            CultureInfo culture,
            double pixelsPerDip)
    {
        if (string.IsNullOrWhiteSpace(text))
            return (Geometry.Empty, 0.0, appearance.FontSize, Array.Empty<double>());

        RailsTimeBuildResult build = ClockRailsGlyphBuilder.BuildTimeGeometry(
            text,
            appearance.FontSize,
            appearance.Surface,
            pixelsPerDip);

        var (numeric, _) = ClockRailsGlyphBuilder.SplitNumericAndMeridiem(text);
        double colonCellWidth = ClockRailsGlyphBuilder.MeasureNumericWidth(":", appearance.FontSize, appearance.Surface);
        var offsets = new List<double>(numeric.Length + build.TrailingMeridiem.Length);

        double cursorX = 0.0;
        for (int i = 0; i < numeric.Length; i++)
        {
            char ch = numeric[i];
            if (ch == ':')
            {
                offsets.Add(cursorX);
                cursorX += colonCellWidth;
            }
            else if (ch is >= '0' and <= '9')
            {
                offsets.Add(cursorX);
                cursorX += build.DigitCellWidth;
            }
        }

        double totalWidth = build.NumericWidth;
        Geometry finalGeometry = build.NumericGeometry;

        if (!string.IsNullOrEmpty(build.TrailingMeridiem))
        {
            double gap = ClockFaceMeasurer.GetRailsMeridiemGap(appearance.FontSize);
            double meridiemX = build.NumericWidth + gap;
            double meridiemFontSize = appearance.FontSize * ClockFaceMeasurer.RailsMeridiemFontSizeRatio;
            Typeface meridiemTypeface = ClockFaceMeasurer.CreateRailsMeridiemTypeface();

            FormattedText meridiemFt = ClockFaceMeasurer.CreateFormattedText(
                build.TrailingMeridiem,
                meridiemTypeface,
                meridiemFontSize,
                culture,
                pixelsPerDip);

            double baselineY = appearance.FontSize * ClockFaceMeasurer.RailsGlyphBaselineRatio;
            double originY = baselineY - meridiemFt.Baseline;
            Geometry meridiemGeometry = meridiemFt.BuildGeometry(new Point(meridiemX, originY));
            FreezeGeometry(meridiemGeometry);

            totalWidth = meridiemX + meridiemFt.WidthIncludingTrailingWhitespace;
            offsets.Add(meridiemX);

            var combined = new GeometryGroup { FillRule = FillRule.Nonzero };
            if (!build.NumericGeometry.IsEmpty())
                combined.Children.Add(build.NumericGeometry);
            if (!meridiemGeometry.IsEmpty())
                combined.Children.Add(meridiemGeometry);

            if (combined.Children.Count > 0)
            {
                combined.Freeze();
                finalGeometry = combined;
            }
            else
            {
                finalGeometry = Geometry.Empty;
            }
        }

        return (finalGeometry, totalWidth, build.Height, offsets);
    }

    private static (Geometry Geometry, double TotalWidth, double Height, IReadOnlyList<double> DigitXOffsets)
        BuildFontGeometry(
            string text,
            ClockFaceMeasurer.FontCellMetrics metrics,
            CultureInfo culture)
    {
        if (string.IsNullOrEmpty(text))
            return (Geometry.Empty, 0.0, metrics.LineHeight, Array.Empty<double>());

        if (!metrics.UseFixedCells)
        {
            FormattedText full = ClockFaceMeasurer.CreateFormattedText(
                text,
                metrics.Typeface,
                metrics.FontSize,
                culture,
                metrics.PixelsPerDip);

            Geometry geometry = full.BuildGeometry(new Point(0.0, 0.0));
            FreezeGeometry(geometry);

            var offsets = new double[text.Length];
            double runningX = 0.0;
            for (int i = 0; i < text.Length; i++)
            {
                offsets[i] = runningX;
                string chStr = text[i].ToString();
                CultureInfo charCulture = text[i] is (>= '0' and <= '9') or ':'
                    ? CultureInfo.InvariantCulture
                    : culture;
                runningX += ClockFaceMeasurer.MeasureRunAdvance(chStr, metrics.Typeface, metrics.FontSize, charCulture, metrics.PixelsPerDip);
            }

            return (geometry, full.WidthIncludingTrailingWhitespace, full.Height, offsets);
        }

        var group = new GeometryGroup { FillRule = FillRule.Nonzero };
        var cellOffsets = new List<double>(text.Length);
        double cursorX = 0.0;
        int index = 0;

        while (index < text.Length)
        {
            char ch = text[index];
            if (ch is >= '0' and <= '9')
            {
                string digitStr = ch.ToString();
                FormattedText ft = ClockFaceMeasurer.CreateFormattedText(
                    digitStr,
                    metrics.Typeface,
                    metrics.FontSize,
                    CultureInfo.InvariantCulture,
                    metrics.PixelsPerDip);

                double charX = cursorX + (metrics.MaxDigitAdvance - ft.WidthIncludingTrailingWhitespace) * 0.5;
                Geometry glyph = ft.BuildGeometry(new Point(charX, 0.0));
                if (!glyph.IsEmpty())
                {
                    FreezeGeometry(glyph);
                    group.Children.Add(glyph);
                }

                cellOffsets.Add(cursorX);
                cursorX += metrics.MaxDigitAdvance;
                index++;
            }
            else if (ch == ':')
            {
                FormattedText ft = ClockFaceMeasurer.CreateFormattedText(
                    ":",
                    metrics.Typeface,
                    metrics.FontSize,
                    CultureInfo.InvariantCulture,
                    metrics.PixelsPerDip);

                Geometry glyph = ft.BuildGeometry(new Point(cursorX, 0.0));
                if (!glyph.IsEmpty())
                {
                    FreezeGeometry(glyph);
                    group.Children.Add(glyph);
                }

                cellOffsets.Add(cursorX);
                cursorX += metrics.ColonCellWidth;
                index++;
            }
            else if (char.IsWhiteSpace(ch))
            {
                cellOffsets.Add(cursorX);
                cursorX += metrics.SpaceAdvance;
                index++;
            }
            else
            {
                int start = index;
                while (index < text.Length && !ClockFaceMeasurer.IsCellToken(text[index]))
                    index++;

                string run = text[start..index];
                FormattedText ft = ClockFaceMeasurer.CreateFormattedText(
                    run,
                    metrics.Typeface,
                    metrics.FontSize,
                    culture,
                    metrics.PixelsPerDip);

                Geometry runGeometry = ft.BuildGeometry(new Point(cursorX, 0.0));
                if (!runGeometry.IsEmpty())
                {
                    FreezeGeometry(runGeometry);
                    group.Children.Add(runGeometry);
                }

                double charCursor = cursorX;
                for (int i = 0; i < run.Length; i++)
                {
                    cellOffsets.Add(charCursor);
                    charCursor += ClockFaceMeasurer.MeasureRunAdvance(run[i].ToString(), metrics.Typeface, metrics.FontSize, culture, metrics.PixelsPerDip);
                }

                cursorX += ft.WidthIncludingTrailingWhitespace;
            }
        }

        Geometry resultGeometry = Geometry.Empty;
        if (group.Children.Count > 0)
        {
            group.Freeze();
            resultGeometry = group;
        }

        return (resultGeometry, cursorX, metrics.LineHeight, cellOffsets);
    }

    private static ClockFaceGlassLayerSpec AdaptGlassSpecForRails(
        ClockFaceGlassLayerSpec spec,
        ClockFaceSurfaceKind surface)
    {
        bool isCompact24 = surface is ClockFaceSurfaceKind.UltraThin24 or ClockFaceSurfaceKind.Preview24;
        bool isPill36 = surface == ClockFaceSurfaceKind.Pill36;

        // MultiRail ribbons are ~0.53 DIP thick at 18.5px (TwoRail ~0.54 DIP at 13.5px).
        // Full-font rim/inner-highlight pens balloon across adjacent rail gaps, so use
        // a delicate hairline bevel and drop the inner highlight pass to keep gaps razor sharp.
        double rimThickness = isCompact24 ? 0.14 : (isPill36 ? 0.20 : 0.28);
        double bodyTop = Math.Clamp(spec.BodyOpacityTop + 0.14, 0.0, 0.99);
        double bodyBottom = Math.Clamp(Math.Max(bodyTop, spec.BodyOpacityBottom + 0.14), 0.0, 0.99);

        return spec with
        {
            GroundingAlpha = 0.0,
            GroundingOffsetY = 0.0,
            BodyOpacityTop = bodyTop,
            BodyOpacityBottom = bodyBottom,
            DrawInnerHighlight = false,
            InnerHighlightAlpha = 0.0,
            RimThickness = rimThickness,
            RimTopLeftAlpha = Math.Min(spec.RimTopLeftAlpha, 0.62),
            RimMidAlpha = Math.Min(spec.RimMidAlpha, 0.16),
            RimBottomRightAlpha = Math.Min(spec.RimBottomRightAlpha, 0.38)
        };
    }

    private static GlassResources CreateGlassResources(ClockFaceGlassLayerSpec spec, ArgbColor tint)
    {
        SolidColorBrush? groundingBrush = null;
        TranslateTransform? groundingTransform = null;
        if (spec.GroundingAlpha > 0.0 && spec.GroundingOffsetY > 0.0)
        {
            groundingBrush = new SolidColorBrush(Color.FromArgb(ToAlphaByte(spec.GroundingAlpha), 0, 0, 0));
            groundingBrush.Freeze();

            groundingTransform = new TranslateTransform(0.0, spec.GroundingOffsetY);
            groundingTransform.Freeze();
        }

        var bodyBrush = new LinearGradientBrush
        {
            StartPoint = new Point(0.0, 0.0),
            EndPoint = new Point(1.0, 1.0),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(ToAlphaByte(spec.BodyOpacityTop), tint.R, tint.G, tint.B), 0.0),
                new GradientStop(Color.FromArgb(ToAlphaByte(spec.BodyOpacityBottom), tint.R, tint.G, tint.B), 1.0)
            }
        };
        bodyBrush.Freeze();

        Pen? innerHighlightPen = null;
        TranslateTransform? innerHighlightTransform = null;
        if (spec.DrawInnerHighlight && spec.InnerHighlightAlpha > 0.0)
        {
            var innerBrush = new LinearGradientBrush
            {
                StartPoint = new Point(0.0, 0.0),
                EndPoint = new Point(0.0, 1.0),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(ToAlphaByte(spec.InnerHighlightAlpha), 255, 255, 255), 0.0),
                    new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.55),
                    new GradientStop(Color.FromArgb(ToAlphaByte(spec.InnerHighlightAlpha * 0.5), 255, 255, 255), 1.0)
                }
            };
            innerBrush.Freeze();

            innerHighlightPen = new Pen(innerBrush, Math.Max(0.8, spec.RimThickness * 1.4))
            {
                LineJoin = PenLineJoin.Round,
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            innerHighlightPen.Freeze();

            innerHighlightTransform = new TranslateTransform(0.0, 0.45);
            innerHighlightTransform.Freeze();
        }

        var rimBrush = new LinearGradientBrush
        {
            StartPoint = new Point(0.0, 0.0),
            EndPoint = new Point(1.0, 1.0),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(ToAlphaByte(spec.RimTopLeftAlpha), 255, 255, 255), 0.0),
                new GradientStop(Color.FromArgb(ToAlphaByte(spec.RimMidAlpha), 255, 255, 255), 0.5),
                new GradientStop(Color.FromArgb(ToAlphaByte(spec.RimBottomRightAlpha), 255, 255, 255), 1.0)
            }
        };
        rimBrush.Freeze();

        var rimPen = new Pen(rimBrush, spec.RimThickness)
        {
            LineJoin = PenLineJoin.Round,
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        rimPen.Freeze();

        return new GlassResources(
            GroundingBrush: groundingBrush,
            GroundingTransform: groundingTransform,
            BodyBrush: bodyBrush,
            InnerHighlightPen: innerHighlightPen,
            InnerHighlightTransform: innerHighlightTransform,
            RimPen: rimPen);
    }

    private static SolidColorBrush CreateFrozenSolidBrush(ArgbColor color)
    {
        var brush = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }

    private static void FreezeGeometry(Geometry geometry)
    {
        if (!geometry.IsFrozen && geometry.CanFreeze)
            geometry.Freeze();
    }

    private static byte ToAlphaByte(double opacity) =>
        (byte)Math.Clamp((int)Math.Round(opacity * 255.0), 0, 255);
}
