using System.Windows;
using System.Windows.Media;

namespace FloatingIsland.App.Controls;

/// <summary>
/// Renders the Dynamic Island notch shape with concave top ears hugging Y=0
/// and concentric rounded bottom corners.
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

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 4 || h <= 2)
            return;

        double ear = Math.Clamp(EarRadius, 0, Math.Min(w * 0.15, h * 0.48));
        double bodyWidth = Math.Max(4, w - ear * 2);
        double maxBottomRadius = Math.Max(1.0, Math.Min(bodyWidth * 0.48, h - ear));
        double r = Math.Clamp(CornerRadius, 1.0, maxBottomRadius);

        var fillGeo = new StreamGeometry();
        using (var ctx = fillGeo.Open())
        {
            ctx.BeginFigure(new Point(0, 0), isFilled: true, isClosed: true);
            ctx.LineTo(new Point(w, 0), isStroked: false, isSmoothJoin: false);
            if (ear > 0.5)
            {
                ctx.QuadraticBezierTo(new Point(w - ear, 0), new Point(w - ear, ear), false, true);
            }
            ctx.LineTo(new Point(w - ear, h - r), false, false);
            ctx.QuadraticBezierTo(new Point(w - ear, h), new Point(w - ear - r, h), false, true);
            ctx.LineTo(new Point(ear + r, h), false, false);
            ctx.QuadraticBezierTo(new Point(ear, h), new Point(ear, h - r), false, true);
            ctx.LineTo(new Point(ear, ear), false, false);
            if (ear > 0.5)
            {
                ctx.QuadraticBezierTo(new Point(ear, 0), new Point(0, 0), false, true);
            }
        }
        fillGeo.Freeze();
        dc.DrawGeometry(Fill, null, fillGeo);

        // Draw hairline border along sides & bottom only (open at top screen edge)
        if (BorderBrush is not null && h >= 6)
        {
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
