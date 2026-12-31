using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace FloatingIsland.App.Controls;

/// <summary>
/// 68 DIP circular battery gauge (6.5 DIP stroke) with one-shot ease-out sweep on open.
/// Zero continuous pulsing or looping animations.
/// </summary>
public sealed class BatteryRingControl : FrameworkElement
{
    public static readonly DependencyProperty PercentProperty =
        DependencyProperty.Register(nameof(Percent), typeof(int), typeof(BatteryRingControl),
            new FrameworkPropertyMetadata(0, OnPercentChanged));

    public static readonly DependencyProperty AnimatedPercentProperty =
        DependencyProperty.Register(nameof(AnimatedPercent), typeof(double), typeof(BatteryRingControl),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsLowProperty =
        DependencyProperty.Register(nameof(IsLow), typeof(bool), typeof(BatteryRingControl),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsChargingProperty =
        DependencyProperty.Register(nameof(IsCharging), typeof(bool), typeof(BatteryRingControl),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IconDataProperty =
        DependencyProperty.Register(nameof(IconData), typeof(Geometry), typeof(BatteryRingControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IconResourceKeyProperty =
        DependencyProperty.Register(nameof(IconResourceKey), typeof(string), typeof(BatteryRingControl),
            new FrameworkPropertyMetadata(null, OnIconResourceKeyChanged));

    public static readonly DependencyProperty ReducedMotionProperty =
        DependencyProperty.Register(nameof(ReducedMotion), typeof(bool), typeof(BatteryRingControl),
            new FrameworkPropertyMetadata(false));

    public static readonly DependencyProperty IconBrushProperty =
        DependencyProperty.Register(nameof(IconBrush), typeof(Brush), typeof(BatteryRingControl),
            new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Brush TrackBrush = CreateFrozenBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF));
    private static readonly Brush NormalGreenBrush = CreateFrozenBrush(Color.FromRgb(0x30, 0xD1, 0x58));
    private static readonly Brush LowRedBrush = CreateFrozenBrush(Color.FromRgb(0xEF, 0x44, 0x44));
    private static readonly Brush BoltBgBrush = CreateFrozenBrush(Color.FromArgb(0xF0, 0x16, 0x16, 0x1A));
    private static readonly Pen BoltBorderPen = CreateFrozenPen(Color.FromArgb(0x45, 0xFF, 0xFF, 0xFF), 1.0);

    private const double RingDiameter = 68.0;
    private const double StrokeThickness = 6.5;

    public int Percent
    {
        get => (int)GetValue(PercentProperty);
        set => SetValue(PercentProperty, value);
    }

    public double AnimatedPercent
    {
        get => (double)GetValue(AnimatedPercentProperty);
        set => SetValue(AnimatedPercentProperty, value);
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

    public Geometry? IconData
    {
        get => (Geometry?)GetValue(IconDataProperty);
        set => SetValue(IconDataProperty, value);
    }

    public string? IconResourceKey
    {
        get => (string?)GetValue(IconResourceKeyProperty);
        set => SetValue(IconResourceKeyProperty, value);
    }

    public bool ReducedMotion
    {
        get => (bool)GetValue(ReducedMotionProperty);
        set => SetValue(ReducedMotionProperty, value);
    }

    public Brush IconBrush
    {
        get => (Brush)GetValue(IconBrushProperty);
        set => SetValue(IconBrushProperty, value);
    }

    public BatteryRingControl()
    {
        Width = RingDiameter;
        Height = RingDiameter;
        Loaded += (_, _) => ResolveIconFromResourceKey();
    }

    private static void OnIconResourceKeyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((BatteryRingControl)d).ResolveIconFromResourceKey();
    }

    private void ResolveIconFromResourceKey()
    {
        if (!string.IsNullOrEmpty(IconResourceKey) && TryFindResource(IconResourceKey) is Geometry geo)
            IconData = geo;
    }

    public void TriggerSweepAnimation()
    {
        double target = Math.Clamp(Percent, 0, 100);
        if (ReducedMotion)
        {
            BeginAnimation(AnimatedPercentProperty, null);
            AnimatedPercent = target;
            return;
        }

        var anim = new DoubleAnimation(0.0, target, TimeSpan.FromMilliseconds(260))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        BeginAnimation(AnimatedPercentProperty, anim, HandoffBehavior.SnapshotAndReplace);
    }

    private static void OnPercentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctrl = (BatteryRingControl)d;
        double target = Math.Clamp((int)e.NewValue, 0, 100);
        ctrl.BeginAnimation(AnimatedPercentProperty, null);
        ctrl.AnimatedPercent = target;
    }

    private static readonly Pen CachedTrackPen = CreateFrozenPen(TrackBrush, StrokeThickness, roundCap: false);
    private static readonly Pen CachedNormalArcPen = CreateFrozenPen(NormalGreenBrush, StrokeThickness, roundCap: true);
    private static readonly Pen CachedLowArcPen = CreateFrozenPen(LowRedBrush, StrokeThickness, roundCap: true);
    private static readonly Transform CachedIconTranslate = CreateFrozenTranslate((RingDiameter / 2.0) - 11.5, (RingDiameter / 2.0) - 11.5);
    private static readonly Transform CachedIconScale = CreateFrozenScale(23.0 / 24.0, 23.0 / 24.0);
    private static readonly StreamGeometry CachedBoltGeometry = CreateBoltGeometry(new Point(RingDiameter - 11.0, RingDiameter - 11.0));

    private Pen? _cachedIconPen;
    private Brush? _cachedIconBrush;

    private static Pen CreateFrozenPen(Brush brush, double thickness, bool roundCap)
    {
        var pen = new Pen(brush, thickness);
        if (roundCap)
        {
            pen.StartLineCap = PenLineCap.Round;
            pen.EndLineCap = PenLineCap.Round;
        }
        pen.Freeze();
        return pen;
    }

    private static Transform CreateFrozenTranslate(double dx, double dy)
    {
        var t = new TranslateTransform(dx, dy);
        t.Freeze();
        return t;
    }

    private static Transform CreateFrozenScale(double sx, double sy)
    {
        var s = new ScaleTransform(sx, sy);
        s.Freeze();
        return s;
    }

    private static StreamGeometry CreateBoltGeometry(Point badgeCenter)
    {
        var bolt = new StreamGeometry();
        using (var ctx = bolt.Open())
        {
            ctx.BeginFigure(new Point(badgeCenter.X + 1.0, badgeCenter.Y - 5.2), true, true);
            ctx.LineTo(new Point(badgeCenter.X - 3.2, badgeCenter.Y + 0.6), true, false);
            ctx.LineTo(new Point(badgeCenter.X - 0.1, badgeCenter.Y + 0.6), true, false);
            ctx.LineTo(new Point(badgeCenter.X - 1.1, badgeCenter.Y + 5.2), true, false);
            ctx.LineTo(new Point(badgeCenter.X + 3.2, badgeCenter.Y - 0.6), true, false);
            ctx.LineTo(new Point(badgeCenter.X + 0.1, badgeCenter.Y - 0.6), true, false);
        }
        bolt.Freeze();
        return bolt;
    }

    private Pen GetIconPen()
    {
        var brush = IconBrush ?? Brushes.White;
        if (_cachedIconPen is null || !ReferenceEquals(_cachedIconBrush, brush))
        {
            _cachedIconBrush = brush;
            var pen = new Pen(brush, 1.8)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };
            pen.Freeze();
            _cachedIconPen = pen;
        }
        return _cachedIconPen;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        var center = new Point(RingDiameter / 2.0, RingDiameter / 2.0);
        double radius = (RingDiameter - StrokeThickness) / 2.0;

        // Subtle track ring
        dc.DrawEllipse(null, CachedTrackPen, center, radius, radius);

        // Progress arc starting from 12 o'clock clockwise
        double pct = Math.Clamp(AnimatedPercent, 0.0, 100.0);
        if (pct > 0.01)
        {
            var arcPen = IsLow ? CachedLowArcPen : CachedNormalArcPen;

            if (pct >= 99.9)
            {
                dc.DrawEllipse(null, arcPen, center, radius, radius);
            }
            else
            {
                double angleRad = (pct / 100.0) * Math.PI * 2.0;
                double startRad = -Math.PI / 2.0;
                double endRad = startRad + angleRad;

                var startPt = new Point(center.X + radius * Math.Cos(startRad), center.Y + radius * Math.Sin(startRad));
                var endPt = new Point(center.X + radius * Math.Cos(endRad), center.Y + radius * Math.Sin(endRad));

                var geo = new StreamGeometry();
                using (var ctx = geo.Open())
                {
                    ctx.BeginFigure(startPt, isFilled: false, isClosed: false);
                    ctx.ArcTo(
                        endPt,
                        new Size(radius, radius),
                        rotationAngle: 0,
                        isLargeArc: angleRad > Math.PI,
                        sweepDirection: SweepDirection.Clockwise,
                        isStroked: true,
                        isSmoothJoin: true);
                }
                geo.Freeze();
                dc.DrawGeometry(null, arcPen, geo);
            }
        }

        // Centered monochrome device icon (~24 DIP box scaled smoothly from 24x24 viewBox)
        if (IconData is not null)
        {
            dc.PushTransform(CachedIconTranslate);
            dc.PushTransform(CachedIconScale);
            dc.DrawGeometry(null, GetIconPen(), IconData);
            dc.Pop();
            dc.Pop();
        }

        // Small charging bolt badge anchored at bottom-right of ring when charging
        if (IsCharging)
        {
            var badgeCenter = new Point(RingDiameter - 11.0, RingDiameter - 11.0);
            dc.DrawEllipse(BoltBgBrush, BoltBorderPen, badgeCenter, 9.5, 9.5);
            dc.DrawGeometry(NormalGreenBrush, null, CachedBoltGeometry);
        }
    }

    private static SolidColorBrush CreateFrozenBrush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Pen CreateFrozenPen(Color c, double thickness)
    {
        var p = new Pen(CreateFrozenBrush(c), thickness);
        p.Freeze();
        return p;
    }
}
