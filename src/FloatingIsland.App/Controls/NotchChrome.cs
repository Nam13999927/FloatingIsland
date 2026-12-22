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

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 4 || h <= 2)
            return;

        if (Shape == IslandShape.Pill)
        {
            double r = Math.Clamp(CornerRadius, 1.0, Math.Min(w, h) / 2.0);
            Pen? pen = null;
            if (BorderBrush is not null && h >= 6)
            {
                pen = new Pen(BorderBrush, 1.0);
                pen.Freeze();
            }
            var rect = pen is not null ? new Rect(0.5, 0.5, w - 1.0, h - 1.0) : new Rect(0, 0, w, h);
            dc.DrawRoundedRectangle(Fill, pen, rect, r, r);
            return;
        }

        var fillGeo = CreateClipGeometry(w, h);
        dc.DrawGeometry(Fill, null, fillGeo);

        if (BorderBrush is not null && h >= 6)
        {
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
            var pen = new Pen(BorderBrush, 1.0);
            pen.Freeze();
            dc.DrawGeometry(null, pen, strokeGeo);
        }
    }
}
