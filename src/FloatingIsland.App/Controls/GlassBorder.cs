using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using FloatingIsland.Core.Theme;

namespace FloatingIsland.App.Controls;

public sealed class GlassBorder : Border
{
    public static readonly DependencyProperty VariantProperty =
        DependencyProperty.Register(
            nameof(Variant),
            typeof(GlassSurfaceVariant),
            typeof(GlassBorder),
            new FrameworkPropertyMetadata(
                GlassSurfaceVariant.None,
                FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsActiveSurfaceProperty =
        DependencyProperty.Register(
            nameof(IsActiveSurface),
            typeof(bool),
            typeof(GlassBorder),
            new FrameworkPropertyMetadata(
                false,
                FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly TimeSpan ScaleAnimDuration = TimeSpan.FromMilliseconds(120);
    private static readonly CubicEase ScaleEase = CreateFrozenEase();

    private UIElement? _host;
    private ScaleTransform? _glassScaleTransform;
    private bool _isHovered;
    private bool _isPressed;
    private double _pointerU = 0.5;
    private double _pointerV = 0.5;
    private double _lastAppliedScale = 1.0;

    public GlassSurfaceVariant Variant
    {
        get => (GlassSurfaceVariant)GetValue(VariantProperty);
        set => SetValue(VariantProperty, value);
    }

    public bool IsActiveSurface
    {
        get => (bool)GetValue(IsActiveSurfaceProperty);
        set => SetValue(IsActiveSurfaceProperty, value);
    }

    public GlassBorder()
    {
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        IsVisibleChanged += OnIsVisibleChanged;
    }

    private static CubicEase CreateFrozenEase()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ease.Freeze();
        return ease;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        AttachHost(TemplatedParent as UIElement ?? this);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        DetachHost();
        ResetInteractionState(snapScale: true);
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false)
            ResetInteractionState(snapScale: true);
    }

    private void AttachHost(UIElement target)
    {
        if (ReferenceEquals(_host, target))
            return;

        DetachHost();
        _host = target;
        _host.MouseEnter += OnHostMouseEnter;
        _host.MouseMove += OnHostMouseMove;
        _host.MouseLeave += OnHostMouseLeave;
        _host.PreviewMouseLeftButtonDown += OnHostPreviewMouseLeftButtonDown;
        _host.PreviewMouseLeftButtonUp += OnHostPreviewMouseLeftButtonUp;
        _host.LostMouseCapture += OnHostLostMouseCapture;
        _host.IsEnabledChanged += OnHostIsEnabledChanged;

        // Sync initial hover/enabled state if pointer was already over when loaded.
        if (_host.IsEnabled && _host.IsMouseOver)
        {
            _isHovered = true;
            UpdatePointerFromEvent(Mouse.GetPosition(_host), _host);
        }
    }

    private void DetachHost()
    {
        if (_host is null)
            return;

        _host.MouseEnter -= OnHostMouseEnter;
        _host.MouseMove -= OnHostMouseMove;
        _host.MouseLeave -= OnHostMouseLeave;
        _host.PreviewMouseLeftButtonDown -= OnHostPreviewMouseLeftButtonDown;
        _host.PreviewMouseLeftButtonUp -= OnHostPreviewMouseLeftButtonUp;
        _host.LostMouseCapture -= OnHostLostMouseCapture;
        _host.IsEnabledChanged -= OnHostIsEnabledChanged;
        _host = null;
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        if (e.Property == GlassButtonChrome.IsScopeEnabledProperty)
        {
            if (e.NewValue is not true)
            {
                ResetInteractionState(snapScale: true);
            }
            else
            {
                if (_host is { IsEnabled: true, IsMouseOver: true })
                {
                    _isHovered = true;
                    UpdatePointerFromEvent(Mouse.GetPosition(_host), _host);
                    UpdateElasticScale();
                }
                InvalidateVisual();
            }
        }
        else if (e.Property == GlassButtonChrome.IsLiquidGlassThemeProperty ||
                 e.Property == GlassButtonChrome.ReduceTransparencyProperty ||
                 e.Property == VariantProperty ||
                 e.Property == IsActiveSurfaceProperty ||
                 e.Property == BackgroundProperty)
        {
            if (e.Property == VariantProperty && Variant == GlassSurfaceVariant.None)
                ResetInteractionState(snapScale: true);
            else
                InvalidateVisual();
        }
    }

    private void OnHostMouseEnter(object sender, MouseEventArgs e)
    {
        if (!IsGlassActive() || _host is null || !_host.IsEnabled)
            return;

        _isHovered = true;
        UpdatePointerFromEvent(e.GetPosition(_host), _host);
        UpdateElasticScale();
        InvalidateVisual();
    }

    private void OnHostMouseMove(object sender, MouseEventArgs e)
    {
        if (!IsGlassActive() || _host is null || !_host.IsEnabled)
            return;

        bool hoverChanged = false;
        if (!_isHovered)
        {
            _isHovered = true;
            hoverChanged = true;
        }

        double prevU = _pointerU;
        double prevV = _pointerV;
        UpdatePointerFromEvent(e.GetPosition(_host), _host);
        if (!hoverChanged &&
            Math.Abs(_pointerU - prevU) < 0.005 &&
            Math.Abs(_pointerV - prevV) < 0.005)
        {
            return;
        }

        InvalidateVisual();
    }

    private void OnHostMouseLeave(object sender, MouseEventArgs e)
    {
        if (!_isHovered && !_isPressed)
            return;

        _isHovered = false;
        _isPressed = false;
        UpdateElasticScale();
        InvalidateVisual();
    }

    private void OnHostPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!IsGlassActive() || _host is null || !_host.IsEnabled)
            return;

        _isHovered = true;
        _isPressed = true;
        UpdatePointerFromEvent(e.GetPosition(_host), _host);
        UpdateElasticScale();
        InvalidateVisual();
    }

    private void OnHostPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isPressed)
            return;

        _isPressed = false;
        _isHovered = _host?.IsMouseOver == true;
        UpdateElasticScale();
        InvalidateVisual();
    }

    private void OnHostLostMouseCapture(object sender, MouseEventArgs e)
    {
        if (!_isPressed)
            return;

        _isPressed = false;
        _isHovered = _host?.IsMouseOver == true;
        UpdateElasticScale();
        InvalidateVisual();
    }

    private void OnHostIsEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not true)
            ResetInteractionState(snapScale: true);
    }

    private bool IsGlassActive() =>
        GlassButtonChrome.GetIsScopeEnabled(this) && Variant != GlassSurfaceVariant.None;

    private bool IsHostEnabled() => _host?.IsEnabled ?? IsEnabled;

    private void UpdatePointerFromEvent(Point pt, UIElement relativeTo)
    {
        double w = relativeTo.RenderSize.Width;
        double h = relativeTo.RenderSize.Height;
        var (u, v) = LiquidGlassButtonStyleMath.NormalizePointer(pt.X, pt.Y, w, h);
        _pointerU = u;
        _pointerV = v;
    }

    private void ResetInteractionState(bool snapScale)
    {
        bool hadState = _isHovered || _isPressed || Math.Abs(_lastAppliedScale - 1.0) > 0.0001;
        _isHovered = false;
        _isPressed = false;
        _pointerU = 0.5;
        _pointerV = 0.5;

        if (snapScale)
            SnapScaleToIdentity();
        else
            UpdateElasticScale();

        if (hadState)
            InvalidateVisual();
    }

    private void SnapScaleToIdentity()
    {
        _lastAppliedScale = 1.0;
        if (_glassScaleTransform is not null)
        {
            _glassScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _glassScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            _glassScaleTransform.ScaleX = 1.0;
            _glassScaleTransform.ScaleY = 1.0;
        }
    }

    private void UpdateElasticScale()
    {
        bool enabled = IsGlassActive() && IsHostEnabled();
        double target = enabled
            ? LiquidGlassButtonStyleMath.ComputeTargetScale(Variant, _isHovered, _isPressed, SystemParameters.ClientAreaAnimation)
            : 1.0;

        if (Math.Abs(target - _lastAppliedScale) < 0.0001)
            return;

        // Avoid mutating a custom RenderTransform placed by a caller.
        if (RenderTransform is not null &&
            !ReferenceEquals(RenderTransform, Transform.Identity) &&
            !ReferenceEquals(RenderTransform, _glassScaleTransform))
        {
            _lastAppliedScale = target;
            return;
        }

        if (_glassScaleTransform is null)
        {
            if (Math.Abs(target - 1.0) < 0.0001)
            {
                _lastAppliedScale = 1.0;
                return;
            }

            _glassScaleTransform = new ScaleTransform(1.0, 1.0);
            RenderTransformOrigin = new Point(0.5, 0.5);
            RenderTransform = _glassScaleTransform;
        }

        _lastAppliedScale = target;

        if (!SystemParameters.ClientAreaAnimation)
        {
            _glassScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _glassScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            _glassScaleTransform.ScaleX = target;
            _glassScaleTransform.ScaleY = target;
            return;
        }

        var anim = new DoubleAnimation(target, ScaleAnimDuration) { EasingFunction = ScaleEase };
        _glassScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, anim, HandoffBehavior.SnapshotAndReplace);
        _glassScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, anim, HandoffBehavior.SnapshotAndReplace);
    }

    protected override void OnRender(DrawingContext dc)
    {
        bool scopeEnabled = GlassButtonChrome.GetIsScopeEnabled(this);
        if (!scopeEnabled || Variant == GlassSurfaceVariant.None)
        {
            base.OnRender(dc);
            return;
        }

        double w = ActualWidth;
        double h = ActualHeight;
        if (!double.IsFinite(w) || !double.IsFinite(h) || w <= 0.0 || h <= 0.0)
            return;

        bool hostEnabled = IsHostEnabled();
        var scope = new GlassButtonScopeState(
            IsEnabled: true,
            IsLiquidGlassTheme: GlassButtonChrome.GetIsLiquidGlassTheme(this),
            ReduceTransparency: GlassButtonChrome.GetReduceTransparency(this));

        ArgbColor? baseBg = Background is SolidColorBrush scb
            ? new ArgbColor(scb.Color.A, scb.Color.R, scb.Color.G, scb.Color.B)
            : null;

        bool hovered = _isHovered && hostEnabled;
        bool pressed = _isPressed && hostEnabled;

        var spec = LiquidGlassButtonStyleMath.ResolveSurface(
            Variant, scope, hovered, pressed, IsActiveSurface, baseBg);

        if (!spec.ShouldRenderGlass)
        {
            base.OnRender(dc);
            return;
        }

        var bounds = new Rect(0.0, 0.0, w, h);
        var clipGeom = BuildRoundedRectGeometry(bounds, CornerRadius);

        if (spec.PreserveBaseFill)
        {
            if (scope.ReduceTransparency || baseBg is null || baseBg.Value.A < 0xD0)
            {
                // Ensure low-alpha semantic fills (e.g. #264F7CFF, #26F59E0B, #26EF4444) always sit on a dark glass backing
                // (fully opaque under Reduce Transparency, high-alpha dark glass otherwise).
                dc.PushClip(clipGeom);
                try
                {
                    Brush backingBrush = scope.ReduceTransparency
                        ? new SolidColorBrush(ToWpfColor(spec.FillTop))
                        : new LinearGradientBrush(
                            ToWpfColor(spec.FillTop),
                            ToWpfColor(spec.FillBottom),
                            new Point(0.5, 0.0),
                            new Point(0.5, 1.0));
                    backingBrush.Freeze();
                    dc.DrawRectangle(backingBrush, null, bounds);
                }
                finally
                {
                    dc.Pop();
                }
            }
            base.OnRender(dc);
        }

        dc.PushClip(clipGeom);
        try
        {
            // 1. Layered vertical translucent glass fill (skipped for semantic/tinted buttons).
            if (!spec.PreserveBaseFill)
            {
                var bodyBrush = new LinearGradientBrush(
                    ToWpfColor(spec.FillTop),
                    ToWpfColor(spec.FillBottom),
                    new Point(0.5, 0.0),
                    new Point(0.5, 1.0));
                bodyBrush.Freeze();
                dc.DrawRectangle(bodyBrush, null, bounds);
            }

            // 2. Top meniscus inner sheen band.
            var sheenBrush = new LinearGradientBrush(
                ToWpfColor(spec.SheenTop),
                Color.FromArgb(0, spec.SheenTop.R, spec.SheenTop.G, spec.SheenTop.B),
                new Point(0.5, 0.0),
                new Point(0.5, 1.0));
            sheenBrush.Freeze();
            dc.DrawRectangle(sheenBrush, null, new Rect(0.0, 0.0, w, h * 0.48));

            // 3. Pointer-tracking radial specular spotlight on hover/press.
            if ((hovered || pressed) && spec.PointerGlowOpacity > 0.001)
            {
                var center = new Point(_pointerU, _pointerV);
                byte glowA = (byte)Math.Clamp(Math.Round(spec.PointerGlowOpacity * 255.0), 0, 255);
                var glowColor = Color.FromArgb(glowA, spec.PointerGlowColor.R, spec.PointerGlowColor.G, spec.PointerGlowColor.B);
                var transparent = Color.FromArgb(0, spec.PointerGlowColor.R, spec.PointerGlowColor.G, spec.PointerGlowColor.B);
                var radial = new RadialGradientBrush(glowColor, transparent)
                {
                    MappingMode = BrushMappingMode.RelativeToBoundingBox,
                    Center = center,
                    GradientOrigin = center,
                    RadiusX = spec.PointerGlowRadiusRatio,
                    RadiusY = Math.Max(spec.PointerGlowRadiusRatio * (w / Math.Max(h, 1.0)) * 0.72, 0.65)
                };
                radial.Freeze();
                dc.DrawRectangle(radial, null, bounds);
            }

            // 4. Inner 1px depth stroke inside the glass rim.
            if (w > 2.0 && h > 2.0 && spec.InnerDepthStroke.A > 0)
            {
                var innerRect = new Rect(1.0, 1.0, w - 2.0, h - 2.0);
                var innerGeom = BuildRoundedRectGeometry(innerRect, InsetCornerRadius(CornerRadius, 1.0));
                var innerBrush = new SolidColorBrush(ToWpfColor(spec.InnerDepthStroke));
                innerBrush.Freeze();
                var innerPen = new Pen(innerBrush, 1.0);
                innerPen.Freeze();
                dc.DrawGeometry(null, innerPen, innerGeom);
            }
        }
        finally
        {
            dc.Pop();
        }

        // 5. Outer directional Fresnel rim — preserve semantic BorderBrush indicators (e.g., AccentRed armed card, AccentPrimary hover ring).
        if (w > 1.0 && h > 1.0)
        {
            var rimRect = new Rect(0.5, 0.5, w - 1.0, h - 1.0);
            var rimGeom = BuildRoundedRectGeometry(rimRect, InsetCornerRadius(CornerRadius, 0.5));

            bool hasSemanticRim = false;
            if (BorderBrush is SolidColorBrush borderScb &&
                BorderThickness.Left > 0.0)
            {
                var bArgb = new ArgbColor(borderScb.Color.A, borderScb.Color.R, borderScb.Color.G, borderScb.Color.B);
                if (LiquidGlassButtonStyleMath.HasSemanticBaseFill(bArgb))
                {
                    hasSemanticRim = true;
                    var semBrush = new SolidColorBrush(borderScb.Color);
                    semBrush.Freeze();
                    var semPen = new Pen(semBrush, Math.Max(BorderThickness.Left, 1.25));
                    semPen.Freeze();
                    dc.DrawGeometry(null, semPen, rimGeom);

                    // Subtle top-left Fresnel catchlight so the semantic border still feels glossy.
                    var catchBrush = new LinearGradientBrush(
                        Color.FromArgb(Math.Min(spec.RimTopLeft.A, (byte)96), 0xFF, 0xFF, 0xFF),
                        Color.FromArgb(0, 0xFF, 0xFF, 0xFF),
                        new Point(0.0, 0.0),
                        new Point(0.85, 0.85));
                    catchBrush.Freeze();
                    var catchPen = new Pen(catchBrush, 1.0);
                    catchPen.Freeze();
                    dc.DrawGeometry(null, catchPen, rimGeom);
                }
            }

            if (!hasSemanticRim)
            {
                var rimBrush = new LinearGradientBrush
                {
                    StartPoint = new Point(0.0, 0.0),
                    EndPoint = new Point(1.0, 1.0)
                };
                rimBrush.GradientStops.Add(new GradientStop(ToWpfColor(spec.RimTopLeft), 0.0));
                rimBrush.GradientStops.Add(new GradientStop(
                    Color.FromArgb(
                        (byte)((spec.RimTopLeft.A + spec.RimBottomRight.A) / 3),
                        0xFF, 0xFF, 0xFF),
                    0.48));
                rimBrush.GradientStops.Add(new GradientStop(ToWpfColor(spec.RimBottomRight), 1.0));
                rimBrush.Freeze();
                var rimPen = new Pen(rimBrush, 1.0);
                rimPen.Freeze();
                dc.DrawGeometry(null, rimPen, rimGeom);
            }

            // Subtle pointer-proximity rim highlight on hover/press.
            if (hovered || pressed)
            {
                var pCenter = new Point(_pointerU, _pointerV);
                byte rimGlowA = pressed ? (byte)220 : (byte)185;
                var rimGlow = new RadialGradientBrush(
                    Color.FromArgb(rimGlowA, 0xFF, 0xFF, 0xFF),
                    Color.FromArgb(0, 0xFF, 0xFF, 0xFF))
                {
                    MappingMode = BrushMappingMode.RelativeToBoundingBox,
                    Center = pCenter,
                    GradientOrigin = pCenter,
                    RadiusX = 0.55,
                    RadiusY = 0.90
                };
                rimGlow.Freeze();
                var glowPen = new Pen(rimGlow, 1.0);
                glowPen.Freeze();
                dc.DrawGeometry(null, glowPen, rimGeom);
            }
        }
    }

    private static Color ToWpfColor(ArgbColor c) => Color.FromArgb(c.A, c.R, c.G, c.B);

    private static CornerRadius InsetCornerRadius(CornerRadius cr, double inset) => new(
        Math.Max(0.0, cr.TopLeft - inset),
        Math.Max(0.0, cr.TopRight - inset),
        Math.Max(0.0, cr.BottomRight - inset),
        Math.Max(0.0, cr.BottomLeft - inset));

    private static Geometry BuildRoundedRectGeometry(Rect rect, CornerRadius cr)
    {
        double maxR = Math.Min(rect.Width, rect.Height) * 0.5;
        double tl = Math.Clamp(cr.TopLeft, 0.0, maxR);
        double tr = Math.Clamp(cr.TopRight, 0.0, maxR);
        double br = Math.Clamp(cr.BottomRight, 0.0, maxR);
        double bl = Math.Clamp(cr.BottomLeft, 0.0, maxR);

        if (Math.Abs(tl - tr) < 0.01 && Math.Abs(tl - br) < 0.01 && Math.Abs(tl - bl) < 0.01)
        {
            var rg = new RectangleGeometry(rect, tl, tl);
            rg.Freeze();
            return rg;
        }

        var sg = new StreamGeometry();
        using (var ctx = sg.Open())
        {
            double l = rect.Left, t = rect.Top, r = rect.Right, b = rect.Bottom;
            ctx.BeginFigure(new Point(l + tl, t), isFilled: true, isClosed: true);
            ctx.LineTo(new Point(r - tr, t), isStroked: true, isSmoothJoin: false);
            if (tr > 0.0) ctx.ArcTo(new Point(r, t + tr), new Size(tr, tr), 0, false, SweepDirection.Clockwise, true, false);
            ctx.LineTo(new Point(r, b - br), isStroked: true, isSmoothJoin: false);
            if (br > 0.0) ctx.ArcTo(new Point(r - br, b), new Size(br, br), 0, false, SweepDirection.Clockwise, true, false);
            ctx.LineTo(new Point(l + bl, b), isStroked: true, isSmoothJoin: false);
            if (bl > 0.0) ctx.ArcTo(new Point(l, b - bl), new Size(bl, bl), 0, false, SweepDirection.Clockwise, true, false);
            ctx.LineTo(new Point(l, t + tl), isStroked: true, isSmoothJoin: false);
            if (tl > 0.0) ctx.ArcTo(new Point(l + tl, t), new Size(tl, tl), 0, false, SweepDirection.Clockwise, true, false);
        }
        sg.Freeze();
        return sg;
    }
}
