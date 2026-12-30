using System.Windows;
using System.Windows.Media;

namespace FloatingIsland.App.Controls;

internal readonly record struct RoundedArtworkGeometry(
    Rect OuterRect,
    double ClampedRadius,
    bool HasRim,
    Rect RimRect,
    double RimRadius);

/// <summary>
/// Renders rounded artwork using DrawingContext.DrawRoundedRectangle so corners
/// are genuinely anti-aliased and clipped at the GPU level (unlike Border.ClipToBounds),
/// with an optional concentric translucent inner rim and centered fallback vector icon.
/// </summary>
public sealed class RoundedArtwork : FrameworkElement
{
    public static readonly DependencyProperty SourceProperty =
        DependencyProperty.Register(nameof(Source), typeof(ImageSource), typeof(RoundedArtwork),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnSourceChanged));

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(double), typeof(RoundedArtwork),
            new FrameworkPropertyMetadata(8.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BackgroundProperty =
        DependencyProperty.Register(nameof(Background), typeof(Brush), typeof(RoundedArtwork),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty RimBrushProperty =
        DependencyProperty.Register(nameof(RimBrush), typeof(Brush), typeof(RoundedArtwork),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnRimChanged));

    public static readonly DependencyProperty RimThicknessProperty =
        DependencyProperty.Register(nameof(RimThickness), typeof(double), typeof(RoundedArtwork),
            new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender, OnRimChanged));

    public static readonly DependencyProperty FallbackIconGeometryProperty =
        DependencyProperty.Register(nameof(FallbackIconGeometry), typeof(Geometry), typeof(RoundedArtwork),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FallbackIconBrushProperty =
        DependencyProperty.Register(nameof(FallbackIconBrush), typeof(Brush), typeof(RoundedArtwork),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FallbackIconSizeProperty =
        DependencyProperty.Register(nameof(FallbackIconSize), typeof(double), typeof(RoundedArtwork),
            new FrameworkPropertyMetadata(16.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FallbackIconStrokeThicknessProperty =
        DependencyProperty.Register(nameof(FallbackIconStrokeThickness), typeof(double), typeof(RoundedArtwork),
            new FrameworkPropertyMetadata(1.75, FrameworkPropertyMetadataOptions.AffectsRender));

    private ImageBrush? _cachedImageBrush;
    private ImageSource? _cachedImageSource;
    private Pen? _cachedRimPen;
    private Brush? _cachedRimBrush;
    private double _cachedRimThickness;

    public RoundedArtwork()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    public ImageSource? Source
    {
        get => (ImageSource?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public double CornerRadius
    {
        get => (double)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public Brush? Background
    {
        get => (Brush?)GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    public Brush? RimBrush
    {
        get => (Brush?)GetValue(RimBrushProperty);
        set => SetValue(RimBrushProperty, value);
    }

    public double RimThickness
    {
        get => (double)GetValue(RimThicknessProperty);
        set => SetValue(RimThicknessProperty, value);
    }

    public Geometry? FallbackIconGeometry
    {
        get => (Geometry?)GetValue(FallbackIconGeometryProperty);
        set => SetValue(FallbackIconGeometryProperty, value);
    }

    public Brush? FallbackIconBrush
    {
        get => (Brush?)GetValue(FallbackIconBrushProperty);
        set => SetValue(FallbackIconBrushProperty, value);
    }

    public double FallbackIconSize
    {
        get => (double)GetValue(FallbackIconSizeProperty);
        set => SetValue(FallbackIconSizeProperty, value);
    }

    public double FallbackIconStrokeThickness
    {
        get => (double)GetValue(FallbackIconStrokeThicknessProperty);
        set => SetValue(FallbackIconStrokeThicknessProperty, value);
    }

    internal static RoundedArtworkGeometry ComputeGeometry(
        double width,
        double height,
        double cornerRadius,
        double rimThickness)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0.0 || height <= 0.0)
            return default;

        double maxRadius = Math.Min(width, height) / 2.0;
        double clampedRadius = double.IsFinite(cornerRadius) ? Math.Clamp(cornerRadius, 0.0, maxRadius) : 0.0;
        double safeRim = double.IsFinite(rimThickness) && rimThickness > 0.0 ? rimThickness : 0.0;
        bool hasRim = safeRim > 0.0 && width > safeRim && height > safeRim;

        Rect rimRect = Rect.Empty;
        double rimRadius = 0.0;
        if (hasRim)
        {
            double inset = safeRim / 2.0;
            rimRect = new Rect(inset, inset, width - safeRim, height - safeRim);
            rimRadius = Math.Max(0.0, clampedRadius - inset);
        }

        return new RoundedArtworkGeometry(
            new Rect(0.0, 0.0, width, height),
            clampedRadius,
            hasRim,
            rimRect,
            rimRadius);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        var geom = ComputeGeometry(ActualWidth, ActualHeight, CornerRadius, RimThickness);
        if (geom.OuterRect.IsEmpty || geom.OuterRect.Width <= 0.0 || geom.OuterRect.Height <= 0.0)
            return;

        if (Background is { } bg)
        {
            dc.DrawRoundedRectangle(bg, null, geom.OuterRect, geom.ClampedRadius, geom.ClampedRadius);
        }

        if (Source is { } source)
        {
            var imageBrush = GetOrCreateImageBrush(source);
            dc.DrawRoundedRectangle(imageBrush, null, geom.OuterRect, geom.ClampedRadius, geom.ClampedRadius);
        }
        else if (FallbackIconGeometry is { } iconGeo &&
                 FallbackIconBrush is { } iconBrush &&
                 double.IsFinite(FallbackIconSize) &&
                 FallbackIconSize > 0.0)
        {
            DrawFallbackIcon(dc, geom.OuterRect, iconGeo, iconBrush, FallbackIconSize, FallbackIconStrokeThickness);
        }

        if (geom.HasRim && RimBrush is { } rimBrush)
        {
            var pen = GetOrCreateRimPen(rimBrush, RimThickness);
            dc.DrawRoundedRectangle(null, pen, geom.RimRect, geom.RimRadius, geom.RimRadius);
        }
    }

    private ImageBrush GetOrCreateImageBrush(ImageSource source)
    {
        if (_cachedImageBrush is not null && ReferenceEquals(_cachedImageSource, source))
            return _cachedImageBrush;

        var brush = new ImageBrush(source)
        {
            Stretch = Stretch.UniformToFill,
            AlignmentX = AlignmentX.Center,
            AlignmentY = AlignmentY.Center
        };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
        if (brush.CanFreeze)
            brush.Freeze();

        _cachedImageSource = source;
        _cachedImageBrush = brush;
        return brush;
    }

    private Pen GetOrCreateRimPen(Brush rimBrush, double thickness)
    {
        if (_cachedRimPen is not null &&
            ReferenceEquals(_cachedRimBrush, rimBrush) &&
            _cachedRimThickness.Equals(thickness))
        {
            return _cachedRimPen;
        }

        var pen = new Pen(rimBrush, thickness);
        if (pen.CanFreeze)
            pen.Freeze();

        _cachedRimBrush = rimBrush;
        _cachedRimThickness = thickness;
        _cachedRimPen = pen;
        return pen;
    }

    private static void DrawFallbackIcon(
        DrawingContext dc,
        Rect outerRect,
        Geometry iconGeo,
        Brush iconBrush,
        double iconSize,
        double strokeThickness)
    {
        var iconBounds = iconGeo.Bounds;
        if (iconBounds.IsEmpty || iconBounds.Width <= 0.0 || iconBounds.Height <= 0.0)
            return;

        double stroke = double.IsFinite(strokeThickness) && strokeThickness > 0.0 ? strokeThickness : 1.75;
        double box = Math.Min(iconSize, Math.Min(outerRect.Width, outerRect.Height));
        double targetSpan = Math.Max(1.0, box - stroke);
        double scale = Math.Min(targetSpan / iconBounds.Width, targetSpan / iconBounds.Height);
        if (!double.IsFinite(scale) || scale <= 0.0)
            return;

        double cx = iconBounds.X + iconBounds.Width / 2.0;
        double cy = iconBounds.Y + iconBounds.Height / 2.0;

        var matrix = Matrix.Identity;
        matrix.Translate(-cx, -cy);
        matrix.Scale(scale, scale);
        matrix.Translate(outerRect.Width / 2.0, outerRect.Height / 2.0);

        var pen = new Pen(iconBrush, stroke / scale)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        if (pen.CanFreeze)
            pen.Freeze();

        var transform = new MatrixTransform(matrix);
        if (transform.CanFreeze)
            transform.Freeze();

        dc.PushTransform(transform);
        dc.DrawGeometry(null, pen, iconGeo);
        dc.Pop();
    }

    private static void OnSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var self = (RoundedArtwork)d;
        self._cachedImageBrush = null;
        self._cachedImageSource = null;
    }

    private static void OnRimChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var self = (RoundedArtwork)d;
        self._cachedRimPen = null;
        self._cachedRimBrush = null;
        self._cachedRimThickness = 0.0;
    }
}
