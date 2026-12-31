using System.Windows;
using System.Windows.Media;

namespace FloatingIsland.App.Controls;

/// <summary>
/// Original horizontal geometric battery glyph (~20×12 DIP inside the 32 DIP top-bar circle).
/// Monochrome white normally; red fill when low; small lightning bolt inside when charging.
/// </summary>
public sealed class BatteryStatusGlyph : FrameworkElement
{
    public static readonly DependencyProperty PercentProperty =
        DependencyProperty.Register(nameof(Percent), typeof(int), typeof(BatteryStatusGlyph),
            new FrameworkPropertyMetadata(100, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsLowProperty =
        DependencyProperty.Register(nameof(IsLow), typeof(bool), typeof(BatteryStatusGlyph),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsChargingProperty =
        DependencyProperty.Register(nameof(IsCharging), typeof(bool), typeof(BatteryStatusGlyph),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty =
        DependencyProperty.Register(nameof(Foreground), typeof(Brush), typeof(BatteryStatusGlyph),
            new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Brush LowRedBrush = CreateFrozenBrush(Color.FromRgb(0xEF, 0x44, 0x44));
    private static readonly Brush BoltOutlineBrush = CreateFrozenBrush(Color.FromArgb(0xF2, 0x10, 0x10, 0x14));
    private static readonly Pen CachedLowOutlinePen = CreateFrozenPen(LowRedBrush, 1.35);
    private static readonly Pen CachedCutoutPen = CreateFrozenPen(BoltOutlineBrush, 2.4);
    private static readonly StreamGeometry CachedBoltGeometry = CreateBoltGeometry();

    private Pen? _cachedOutlinePen;
    private Brush? _cachedOutlineBrush;

    private static Pen CreateFrozenPen(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness) { LineJoin = PenLineJoin.Round };
        pen.Freeze();
        return pen;
    }

    private static StreamGeometry CreateBoltGeometry()
    {
        var bolt = new StreamGeometry();
        using (var ctx = bolt.Open())
        {
            ctx.BeginFigure(new Point(10.2, 0.4), isFilled: true, isClosed: true);
            ctx.LineTo(new Point(6.2, 6.4), true, false);
            ctx.LineTo(new Point(9.2, 6.4), true, false);
            ctx.LineTo(new Point(8.3, 11.6), true, false);
            ctx.LineTo(new Point(12.6, 5.4), true, false);
            ctx.LineTo(new Point(9.5, 5.4), true, false);
        }
        bolt.Freeze();
        return bolt;
    }

    private Pen GetOutlinePen(Brush strokeBrush, bool isLow)
    {
        if (isLow)
            return CachedLowOutlinePen;
        if (_cachedOutlinePen is null || !ReferenceEquals(_cachedOutlineBrush, strokeBrush))
        {
            _cachedOutlineBrush = strokeBrush;
            _cachedOutlinePen = CreateFrozenPen(strokeBrush, 1.35);
        }
        return _cachedOutlinePen;
    }

    public int Percent
    {
        get => (int)GetValue(PercentProperty);
        set => SetValue(PercentProperty, value);
    }

    public bool IsLow
    {
        get => (bool)GetValue(IsLowProperty);
        set => SetValue(IsLowProperty, value);
    }

    public bool IsCharging
    {
        get => (bool)GetValue(IsChargingProperty);
        set => SetValue(IsChargingProperty, value);
    }

    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public BatteryStatusGlyph()
    {
        Width = 21;
        Height = 12;
        SnapsToDevicePixels = true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        var baseBrush = Foreground ?? Brushes.White;
        var fillBrush = IsLow ? LowRedBrush : baseBrush;
        var strokeBrush = IsLow ? LowRedBrush : baseBrush;

        // Body outline (18 x 11) + right terminal nub (2 x 4.5)
        var bodyRect = new Rect(0.75, 0.75, 17.0, 10.5);
        var outlinePen = GetOutlinePen(strokeBrush, IsLow);
        dc.DrawRoundedRectangle(null, outlinePen, bodyRect, 2.6, 2.6);

        var nubRect = new Rect(18.6, 3.85, 1.9, 4.3);
        dc.DrawRoundedRectangle(strokeBrush, null, nubRect, 0.9, 0.9);

        // Proportional inner fill
        double frac = Math.Clamp(Percent, 0, 100) / 100.0;
        const double maxFillW = 13.4;
        double fillW = frac <= 0 ? 0 : Math.Max(1.6, maxFillW * frac);
        if (fillW > 0)
        {
            var fillRect = new Rect(2.55, 2.55, fillW, 6.9);
            dc.DrawRoundedRectangle(fillBrush, null, fillRect, 1.2, 1.2);
        }

        // Minimal high-contrast charging bolt centered in the battery body (cutout halo + crisp fill)
        if (IsCharging)
        {
            dc.DrawGeometry(null, CachedCutoutPen, CachedBoltGeometry);
            dc.DrawGeometry(IsLow ? LowRedBrush : Brushes.White, null, CachedBoltGeometry);
        }
    }

    private static SolidColorBrush CreateFrozenBrush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
