using System.Windows;
using System.Windows.Media;
using FloatingIsland.Core.Config;

namespace FloatingIsland.App.Controls;

/// <summary>
/// Renders either the Dynamic Island Notch (concave top ears hugging Y=0)
/// or Floating Pill (4-sided rounded rectangle with rim).
/// Exposes CreateClipGeometry so content clipping stays pixel-aligned per frame.
/// </summary>
public sealed class NotchChrome : FrameworkElement
{
    public static readonly DependencyProperty FillProperty =
        DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(NotchChrome),
            new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BorderBrushProperty =
        DependencyProperty.Register(nameof(BorderBrush), typeof(Brush), typeof(NotchChrome),
            new FrameworkPropertyMetadata(Brushes.Transparent, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(double), typeof(NotchChrome),
            new FrameworkPropertyMetadata(22.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty EarRadiusProperty =
        DependencyProperty.Register(nameof(EarRadius), typeof(double), typeof(NotchChrome),
            new FrameworkPropertyMetadata(10.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShapeProperty =
        DependencyProperty.Register(nameof(Shape), typeof(IslandShape), typeof(NotchChrome),
            new FrameworkPropertyMetadata(IslandShape.Notch, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty VisualWidthProperty =
        DependencyProperty.Register(nameof(VisualWidth), typeof(double), typeof(NotchChrome),
            new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty VisualHeightProperty =
        DependencyProperty.Register(nameof(VisualHeight), typeof(double), typeof(NotchChrome),
            new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));

    public double VisualWidth
    {
        get => (double)GetValue(VisualWidthProperty);
        set => SetValue(VisualWidthProperty, value);
    }

    public double VisualHeight
    {
        get => (double)GetValue(VisualHeightProperty);
        set => SetValue(VisualHeightProperty, value);
    }

    public Brush Fill
    {
        get => (Brush)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public Brush BorderBrush
    {
        get => (Brush)GetValue(BorderBrushProperty);
        set => SetValue(BorderBrushProperty, value);
    }

    public double CornerRadius
    {
        get => (double)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public double EarRadius
    {
        get => (double)GetValue(EarRadiusProperty);
        set => SetValue(EarRadiusProperty, value);
    }

    public IslandShape Shape
    {
        get => (IslandShape)GetValue(ShapeProperty);
        set => SetValue(ShapeProperty, value);
    }

    public Rect GetRenderedBounds()
    {
        double vw = VisualWidth;
        double vh = VisualHeight;
        bool useVisualW = !double.IsNaN(vw) && double.IsFinite(vw);
        bool useVisualH = !double.IsNaN(vh) && double.IsFinite(vh);
        double w = useVisualW ? Math.Max(0.0, vw) : ActualWidth;
        double h = useVisualH ? Math.Max(0.0, vh) : ActualHeight;
        double x = useVisualW ? (ActualWidth - w) / 2.0 : 0.0;
        return new Rect(x, 0.0, w, h);
    }

    public static void UpdatePillClipGeometry(
        RectangleGeometry reusable,
        double canvasWidth,
        double visualWidth,
        double visualHeight,
        double cornerRadius)
    {
        if (visualWidth <= 2 || visualHeight <= 2)
        {
            reusable.Rect = Rect.Empty;
            reusable.RadiusX = 0.0;
            reusable.RadiusY = 0.0;
            return;
        }

        double x = (canvasWidth - visualWidth) / 2.0;
        double r = Math.Clamp(cornerRadius, 1.0, Math.Min(visualWidth, visualHeight) / 2.0);
        reusable.Rect = new Rect(x, 0.0, visualWidth, visualHeight);
        reusable.RadiusX = r;
        reusable.RadiusY = r;
    }

    public Geometry CreateCenteredClipGeometry(double canvasWidth, double visualWidth, double visualHeight)
    {
        if (visualWidth <= 2 || visualHeight <= 2)
            return Geometry.Empty;

        double x = (canvasWidth - visualWidth) / 2.0;
        if (Shape == IslandShape.Pill)
        {
            double r = Math.Clamp(CornerRadius, 1.0, Math.Min(visualWidth, visualHeight) / 2.0);
            var rectGeo = new RectangleGeometry(new Rect(x, 0.0, visualWidth, visualHeight), r, r);
            rectGeo.Freeze();
            return rectGeo;
        }

        double ear = Math.Clamp(EarRadius, 0, Math.Min(visualWidth * 0.15, visualHeight * 0.48));
        double bodyWidth = Math.Max(4, visualWidth - ear * 2);
        double maxBottomRadius = Math.Max(1.0, Math.Min(bodyWidth * 0.48, visualHeight - ear));
        double bottomR = Math.Clamp(CornerRadius, 1.0, maxBottomRadius);

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(x, 0), isFilled: true, isClosed: true);
            ctx.LineTo(new Point(x + visualWidth, 0), false, false);
            if (ear > 0.5)
                ctx.QuadraticBezierTo(new Point(x + visualWidth - ear, 0), new Point(x + visualWidth - ear, ear), false, true);
            ctx.LineTo(new Point(x + visualWidth - ear, visualHeight - bottomR), false, false);
            ctx.QuadraticBezierTo(new Point(x + visualWidth - ear, visualHeight), new Point(x + visualWidth - ear - bottomR, visualHeight), false, true);
            ctx.LineTo(new Point(x + ear + bottomR, visualHeight), false, false);
            ctx.QuadraticBezierTo(new Point(x + ear, visualHeight), new Point(x + ear, visualHeight - bottomR), false, true);
            ctx.LineTo(new Point(x + ear, ear), false, false);
            if (ear > 0.5)
                ctx.QuadraticBezierTo(new Point(x + ear, 0), new Point(x, 0), false, true);
        }
        geo.Freeze();
        return geo;
    }

    public Geometry CreateClipGeometry() => CreateClipGeometry(ActualWidth, ActualHeight);

    public Geometry CreateClipGeometry(double width, double height)
    {
        if (width <= 2 || height <= 2)
            return Geometry.Empty;

        if (Shape == IslandShape.Pill)
        {
            double r = Math.Clamp(CornerRadius, 1.0, Math.Min(width, height) / 2.0);
            var rectGeo = new RectangleGeometry(new Rect(0, 0, width, height), r, r);
            rectGeo.Freeze();
            return rectGeo;
        }

        double ear = Math.Clamp(EarRadius, 0, Math.Min(width * 0.15, height * 0.48));
        double bodyWidth = Math.Max(4, width - ear * 2);
        double maxBottomRadius = Math.Max(1.0, Math.Min(bodyWidth * 0.48, height - ear));
        double bottomR = Math.Clamp(CornerRadius, 1.0, maxBottomRadius);

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(0, 0), isFilled: true, isClosed: true);
            ctx.LineTo(new Point(width, 0), false, false);
            if (ear > 0.5)
                ctx.QuadraticBezierTo(new Point(width - ear, 0), new Point(width - ear, ear), false, true);
            ctx.LineTo(new Point(width - ear, height - bottomR), false, false);
            ctx.QuadraticBezierTo(new Point(width - ear, height), new Point(width - ear - bottomR, height), false, true);
            ctx.LineTo(new Point(ear + bottomR, height), false, false);
            ctx.QuadraticBezierTo(new Point(ear, height), new Point(ear, height - bottomR), false, true);
            ctx.LineTo(new Point(ear, ear), false, false);
            if (ear > 0.5)
                ctx.QuadraticBezierTo(new Point(ear, 0), new Point(0, 0), false, true);
        }
        geo.Freeze();
        return geo;
    }

    private Geometry? _cachedFillGeo;
    private double _cachedFillW = -1, _cachedFillH = -1, _cachedFillCorner = -1, _cachedFillEar = -1;
    private StreamGeometry? _cachedStrokeGeo;
    private double _cachedStrokeW = -1, _cachedStrokeH = -1, _cachedStrokeCorner = -1, _cachedStrokeEar = -1;
    private Pen? _cachedPen;
    private Brush? _cachedPenBrush;
    private TranslateTransform? _cachedShiftTx;
    private double _cachedShiftX = double.NaN;

    private Pen? GetFrozenBorderPen(Brush? brush)
    {
        if (brush is null || brush is SolidColorBrush { Color.A: 0 })
            return null;
        if (!ReferenceEquals(brush, _cachedPenBrush) || _cachedPen is null)
        {
            _cachedPenBrush = brush;
            var pen = new Pen(brush, 1.0);
            pen.Freeze();
            _cachedPen = pen;
        }
        return _cachedPen;
    }

    private TranslateTransform GetShiftTransform(double x)
    {
        if (_cachedShiftTx is null || Math.Abs(_cachedShiftX - x) > 0.001)
        {
            _cachedShiftX = x;
            var tx = new TranslateTransform(x, 0.0);
            tx.Freeze();
            _cachedShiftTx = tx;
        }
        return _cachedShiftTx;
    }

    private Geometry GetCachedFillGeometry(double width, double height)
    {
        if (_cachedFillGeo is not null &&
            Math.Abs(_cachedFillW - width) < 0.05 &&
            Math.Abs(_cachedFillH - height) < 0.05 &&
            Math.Abs(_cachedFillCorner - CornerRadius) < 0.05 &&
            Math.Abs(_cachedFillEar - EarRadius) < 0.05)
        {
            return _cachedFillGeo;
        }

        _cachedFillGeo = CreateClipGeometry(width, height);
        _cachedFillW = width;
        _cachedFillH = height;
        _cachedFillCorner = CornerRadius;
        _cachedFillEar = EarRadius;
        return _cachedFillGeo;
    }

    private StreamGeometry GetCachedNotchStrokeGeometry(double w, double h)
    {
        if (_cachedStrokeGeo is not null &&
            Math.Abs(_cachedStrokeW - w) < 0.05 &&
            Math.Abs(_cachedStrokeH - h) < 0.05 &&
            Math.Abs(_cachedStrokeCorner - CornerRadius) < 0.05 &&
            Math.Abs(_cachedStrokeEar - EarRadius) < 0.05)
        {
            return _cachedStrokeGeo;
        }

        double ear = Math.Clamp(EarRadius, 0, Math.Min(w * 0.15, h * 0.48));
        double bodyWidth = Math.Max(4, w - ear * 2);
        double maxBottomRadius = Math.Max(1.0, Math.Min(bodyWidth * 0.48, h - ear));
        double r = Math.Clamp(CornerRadius, 1.0, maxBottomRadius);
        double sideTopY = Math.Min(Math.Max(0.5, ear), h - r);

        var strokeGeo = new StreamGeometry();
        using (var ctx = strokeGeo.Open())
        {
            ctx.BeginFigure(new Point(ear + 0.5, sideTopY), isFilled: false, isClosed: false);
            ctx.LineTo(new Point(ear + 0.5, h - r), true, false);
            ctx.QuadraticBezierTo(new Point(ear + 0.5, h - 0.5), new Point(ear + r, h - 0.5), true, true);
            ctx.LineTo(new Point(w - ear - r, h - 0.5), true, false);
            ctx.QuadraticBezierTo(new Point(w - ear - 0.5, h - 0.5), new Point(w - ear - 0.5, h - r), true, true);
            ctx.LineTo(new Point(w - ear - 0.5, sideTopY), true, false);
        }
        strokeGeo.Freeze();
        _cachedStrokeGeo = strokeGeo;
        _cachedStrokeW = w;
        _cachedStrokeH = h;
        _cachedStrokeCorner = CornerRadius;
        _cachedStrokeEar = EarRadius;
        return strokeGeo;
    }

    protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters)
    {
        if (!IsHitTestVisible || (Fill is null && BorderBrush is null))
            return null;

        var bounds = GetRenderedBounds();
        if (bounds.Width <= 4 || bounds.Height <= 2)
            return null;

        Point p = hitTestParameters.HitPoint;
        if (!bounds.Contains(p))
            return null;

        var localPoint = new Point(p.X - bounds.X, p.Y);
        var hitGeo = Shape == IslandShape.Pill ? CreateClipGeometry(bounds.Width, bounds.Height) : GetCachedFillGeometry(bounds.Width, bounds.Height);
        return hitGeo.FillContains(localPoint) ? new PointHitTestResult(this, p) : null;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var bounds = GetRenderedBounds();
        double w = bounds.Width;
        double h = bounds.Height;
        if (w <= 4 || h <= 2)
            return;

        bool pushed = false;
        if (Math.Abs(bounds.X) > 0.01)
        {
            dc.PushTransform(GetShiftTransform(bounds.X));
            pushed = true;
        }

        try
        {
            if (Shape == IslandShape.Pill)
            {
                double r = Math.Clamp(CornerRadius, 1.0, Math.Min(w, h) / 2.0);
                Pen? pen = h >= 6 ? GetFrozenBorderPen(BorderBrush) : null;
                var rect = pen is not null ? new Rect(0.5, 0.5, w - 1.0, h - 1.0) : new Rect(0, 0, w, h);
                dc.DrawRoundedRectangle(Fill, pen, rect, r, r);
                return;
            }

            var fillGeo = GetCachedFillGeometry(w, h);
            dc.DrawGeometry(Fill, null, fillGeo);

            if (h >= 6 && GetFrozenBorderPen(BorderBrush) is { } notchPen)
            {
                var strokeGeo = GetCachedNotchStrokeGeometry(w, h);
                dc.DrawGeometry(null, notchPen, strokeGeo);
            }
        }
        finally
        {
            if (pushed)
                dc.Pop();
        }
    }
}
