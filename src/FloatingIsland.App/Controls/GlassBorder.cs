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
    private bool _isKeyboardFocused;
    private double _pointerU = 0.5;
    private double _pointerV = 0.5;
    private double _lastAppliedScale = 1.0;

    // Frozen WPF resource caches to avoid per-render allocations at steady state.
    private double _cachedGeomW = -1;
    private double _cachedGeomH = -1;
    private CornerRadius _cachedCornerRadius;
    private Geometry? _cachedClipGeom;
    private Geometry? _cachedRimGeom;

    private ArgbColor _cachedBodyTop;
    private ArgbColor _cachedBodyBot;
    private Brush? _cachedBodyBrush;

    private ArgbColor _cachedBackingTop;
    private ArgbColor _cachedBackingBot;
    private bool _cachedBackingOpaque;
    private Brush? _cachedBackingBrush;

    private ArgbColor _cachedRimTopLeft;
    private ArgbColor _cachedRimBottomRight;
    private Pen? _cachedRimPen;

    private ArgbColor _cachedSemColor;
    private double _cachedSemThickness = -1;
    private byte _cachedSemCatchAlpha;
    private Pen? _cachedSemPen;
    private Pen? _cachedCatchPen;

    private ArgbColor _cachedSheenTop;
    private Brush? _cachedSheenBrush;

    private double _cachedGlowU = -1;
    private double _cachedGlowV = -1;
    private double _cachedGlowW = -1;
    private double _cachedGlowH = -1;
    private ArgbColor _cachedGlowColor;
    private double _cachedGlowOpacity = -1;
    private double _cachedGlowRadius = -1;
    private bool _cachedGlowPressed;
    private Brush? _cachedPointerBrush;
    private Pen? _cachedRimGlowPen;

    internal bool IsTrackIndicator { get; set; }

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

    internal void UpdateExternalPointerState(bool isHovered, bool isPressed, Point localPoint)
    {
        bool stateChanged = _isHovered != isHovered || _isPressed != isPressed;
        double prevU = _pointerU;
        double prevV = _pointerV;

        _isHovered = isHovered;
        _isPressed = isPressed;

        if (isHovered || isPressed)
        {
            var (u, v) = LiquidGlassButtonStyleMath.NormalizePointer(localPoint.X, localPoint.Y, ActualWidth, ActualHeight);
            _pointerU = u;
            _pointerV = v;
        }
        else
        {
            _pointerU = 0.5;
            _pointerV = 0.5;
        }

        if (!stateChanged &&
            Math.Abs(_pointerU - prevU) < 0.005 &&
            Math.Abs(_pointerV - prevV) < 0.005)
        {
            return;
        }

        InvalidateVisual();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (IsTrackIndicator)
            return;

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
        _host.IsKeyboardFocusedChanged += OnHostKeyboardFocusChanged;
        _host.IsKeyboardFocusWithinChanged += OnHostKeyboardFocusChanged;

        if (_host.IsEnabled)
        {
            if (_host.IsMouseOver)
            {
                _isHovered = true;
                UpdatePointerFromEvent(Mouse.GetPosition(_host), _host);
            }
            _isKeyboardFocused = _host.IsKeyboardFocused || _host.IsKeyboardFocusWithin;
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
        _host.IsKeyboardFocusedChanged -= OnHostKeyboardFocusChanged;
        _host.IsKeyboardFocusWithinChanged -= OnHostKeyboardFocusChanged;
        _host = null;
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        if (e.Property == GlassButtonChrome.IsScopeEnabledProperty ||
            e.Property == GlassButtonChrome.IsInsideSelectionTrackProperty)
        {
            if (!IsGlassActive())
            {
                ResetInteractionState(snapScale: true);
                InvalidateVisual();
            }
            else
            {
                if (_host is { IsEnabled: true })
                {
                    if (_host.IsMouseOver)
                    {
                        _isHovered = true;
                        UpdatePointerFromEvent(Mouse.GetPosition(_host), _host);
                    }
                    _isKeyboardFocused = _host.IsKeyboardFocused || _host.IsKeyboardFocusWithin;
                    UpdateElasticScale();
                }
                InvalidateVisual();
            }
        }
        else if (e.Property == GlassButtonChrome.IsLiquidGlassThemeProperty ||
                 e.Property == GlassButtonChrome.ReduceTransparencyProperty ||
                 e.Property == VariantProperty ||
                 e.Property == IsActiveSurfaceProperty ||
                 e.Property == BackgroundProperty ||
                 e.Property == BorderBrushProperty ||
                 e.Property == BorderThicknessProperty)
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

    private void OnHostKeyboardFocusChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        bool focused = _host is { IsEnabled: true } && (_host.IsKeyboardFocused || _host.IsKeyboardFocusWithin);
        if (_isKeyboardFocused == focused)
            return;

        _isKeyboardFocused = focused;
        if (!IsGlassActive())
            return;

        UpdateElasticScale();
        InvalidateVisual();
    }

    private bool IsGlassActive() =>
        GlassButtonChrome.GetIsScopeEnabled(this) &&
        Variant != GlassSurfaceVariant.None &&
        (IsTrackIndicator || !GlassButtonChrome.GetIsInsideSelectionTrack(this));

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
        bool hadState = _isHovered || _isPressed || _isKeyboardFocused || Math.Abs(_lastAppliedScale - 1.0) > 0.0001;
        _isHovered = false;
        _isPressed = false;
        _isKeyboardFocused = false;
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
        if (IsTrackIndicator)
            return;

        bool enabled = IsGlassActive() && IsHostEnabled();
        double target = enabled
            ? LiquidGlassButtonStyleMath.ComputeTargetScale(Variant, _isHovered || _isKeyboardFocused, _isPressed, SystemParameters.ClientAreaAnimation)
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

        // Prevent double-layered glass or flat NavActiveBgBrush bleed inside a selection track,
        // while preserving full-bounds WPF hit-testing.
        if (!IsTrackIndicator && GlassButtonChrome.GetIsInsideSelectionTrack(this))
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));
            return;
        }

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
        bool focused = _isKeyboardFocused && hostEnabled;

        var spec = LiquidGlassButtonStyleMath.ResolveSurface(
            Variant, scope, hovered, pressed, IsActiveSurface, baseBg, focused);

        if (!spec.ShouldRenderGlass)
        {
            base.OnRender(dc);
            if (Background is null)
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(0.0, 0.0, w, h));
            return;
        }

        EnsureGeometries(w, h);
        var bounds = new Rect(0.0, 0.0, w, h);

        if (spec.PreserveBaseFill)
        {
            if (spec.FillTop.A > 0 && (scope.ReduceTransparency || baseBg is null || baseBg.Value.A < 0xD0))
            {
                dc.PushClip(_cachedClipGeom!);
                try
                {
                    dc.DrawRectangle(GetBackingBrush(spec.FillTop, spec.FillBottom, scope.ReduceTransparency), null, bounds);
                }
                finally
                {
                    dc.Pop();
                }
            }
            base.OnRender(dc);
        }

        bool needsClip = !spec.PreserveBaseFill ||
                         spec.SheenTop.A > 0 ||
                         ((hovered || pressed) && spec.PointerGlowOpacity > 0.001);

        if (needsClip)
        {
            dc.PushClip(_cachedClipGeom!);
            try
            {
                // Layer 1: Clean neutral-cool translucent glass body (or transparent fill to preserve hit-testing).
                if (!spec.PreserveBaseFill)
                {
                    if (spec.FillTop.A > 0 || spec.FillBottom.A > 0)
                        dc.DrawRectangle(GetBodyBrush(spec.FillTop, spec.FillBottom), null, bounds);
                    else
                        dc.DrawRectangle(Brushes.Transparent, null, bounds);
                }

                // Optional meniscus sheen (0 alpha on clean Control Center glass -> skipped).
                if (spec.SheenTop.A > 0)
                    dc.DrawRectangle(GetSheenBrush(spec.SheenTop), null, new Rect(0.0, 0.0, w, h * 0.48));

                // Pointer-tracking radial specular spotlight on mouse hover/press only (never bare keyboard focus).
                if ((hovered || pressed) && spec.PointerGlowOpacity > 0.001)
                {
                    EnsurePointerBrushes(w, h, spec, pressed);
                    dc.DrawRectangle(_cachedPointerBrush!, null, bounds);
                }
            }
            finally
            {
                dc.Pop();
            }
        }

        // Layer 2: Thin 1px directional Fresnel rim (or semantic border + subtle catchlight).
        if (w > 1.0 && h > 1.0 && _cachedRimGeom is not null)
        {
            bool hasSemanticRim = false;
            if (BorderBrush is SolidColorBrush borderScb && BorderThickness.Left > 0.0)
            {
                var bArgb = new ArgbColor(borderScb.Color.A, borderScb.Color.R, borderScb.Color.G, borderScb.Color.B);
                if (LiquidGlassButtonStyleMath.HasSemanticBaseFill(bArgb))
                {
                    hasSemanticRim = true;
                    EnsureSemanticRimPens(bArgb, BorderThickness.Left, Math.Min(spec.RimTopLeft.A, (byte)96));
                    dc.DrawGeometry(null, _cachedSemPen!, _cachedRimGeom);
                    dc.DrawGeometry(null, _cachedCatchPen!, _cachedRimGeom);
                }
            }

            if (!hasSemanticRim)
                dc.DrawGeometry(null, GetRimPen(spec.RimTopLeft, spec.RimBottomRight), _cachedRimGeom);

            if (hovered || pressed)
            {
                EnsurePointerBrushes(w, h, spec, pressed);
                dc.DrawGeometry(null, _cachedRimGlowPen!, _cachedRimGeom);
            }
        }
    }

    private void EnsureGeometries(double w, double h)
    {
        if (_cachedClipGeom is not null &&
            Math.Abs(w - _cachedGeomW) < 0.01 &&
            Math.Abs(h - _cachedGeomH) < 0.01 &&
            CornerRadius == _cachedCornerRadius)
        {
            return;
        }

        _cachedGeomW = w;
        _cachedGeomH = h;
        _cachedCornerRadius = CornerRadius;
        _cachedClipGeom = BuildRoundedRectGeometry(new Rect(0.0, 0.0, w, h), CornerRadius);
        _cachedRimGeom = w > 1.0 && h > 1.0
            ? BuildRoundedRectGeometry(new Rect(0.5, 0.5, w - 1.0, h - 1.0), InsetCornerRadius(CornerRadius, 0.5))
            : null;
    }

    private Brush GetBodyBrush(ArgbColor top, ArgbColor bot)
    {
        if (_cachedBodyBrush is not null && _cachedBodyTop == top && _cachedBodyBot == bot)
            return _cachedBodyBrush;

        _cachedBodyTop = top;
        _cachedBodyBot = bot;
        Brush brush = top == bot
            ? new SolidColorBrush(ToWpfColor(top))
            : new LinearGradientBrush(ToWpfColor(top), ToWpfColor(bot), new Point(0.5, 0.0), new Point(0.5, 1.0));
        brush.Freeze();
        _cachedBodyBrush = brush;
        return brush;
    }

    private Brush GetBackingBrush(ArgbColor top, ArgbColor bot, bool opaque)
    {
        if (_cachedBackingBrush is not null &&
            _cachedBackingTop == top &&
            _cachedBackingBot == bot &&
            _cachedBackingOpaque == opaque)
        {
            return _cachedBackingBrush;
        }

        _cachedBackingTop = top;
        _cachedBackingBot = bot;
        _cachedBackingOpaque = opaque;
        Brush brush = opaque || top == bot
            ? new SolidColorBrush(ToWpfColor(top))
            : new LinearGradientBrush(ToWpfColor(top), ToWpfColor(bot), new Point(0.5, 0.0), new Point(0.5, 1.0));
        brush.Freeze();
        _cachedBackingBrush = brush;
        return brush;
    }

    private Brush GetSheenBrush(ArgbColor sheenTop)
    {
        if (_cachedSheenBrush is not null && _cachedSheenTop == sheenTop)
            return _cachedSheenBrush;

        _cachedSheenTop = sheenTop;
        var brush = new LinearGradientBrush(
            ToWpfColor(sheenTop),
            Color.FromArgb(0, sheenTop.R, sheenTop.G, sheenTop.B),
            new Point(0.5, 0.0),
            new Point(0.5, 1.0));
        brush.Freeze();
        _cachedSheenBrush = brush;
        return brush;
    }

    private Pen GetRimPen(ArgbColor topLeft, ArgbColor bottomRight)
    {
        if (_cachedRimPen is not null && _cachedRimTopLeft == topLeft && _cachedRimBottomRight == bottomRight)
            return _cachedRimPen;

        _cachedRimTopLeft = topLeft;
        _cachedRimBottomRight = bottomRight;
        var rimBrush = new LinearGradientBrush
        {
            StartPoint = new Point(0.0, 0.0),
            EndPoint = new Point(1.0, 1.0)
        };
        rimBrush.GradientStops.Add(new GradientStop(ToWpfColor(topLeft), 0.0));
        rimBrush.GradientStops.Add(new GradientStop(
            Color.FromArgb((byte)((topLeft.A + bottomRight.A) / 3), 0xFF, 0xFF, 0xFF),
            0.48));
        rimBrush.GradientStops.Add(new GradientStop(ToWpfColor(bottomRight), 1.0));
        rimBrush.Freeze();
        var pen = new Pen(rimBrush, 1.0);
        pen.Freeze();
        _cachedRimPen = pen;
        return pen;
    }

    private void EnsureSemanticRimPens(ArgbColor color, double thickness, byte catchAlpha)
    {
        if (_cachedSemPen is not null &&
            _cachedCatchPen is not null &&
            _cachedSemColor == color &&
            Math.Abs(_cachedSemThickness - thickness) < 0.01 &&
            _cachedSemCatchAlpha == catchAlpha)
        {
            return;
        }

        _cachedSemColor = color;
        _cachedSemThickness = thickness;
        _cachedSemCatchAlpha = catchAlpha;

        var semBrush = new SolidColorBrush(ToWpfColor(color));
        semBrush.Freeze();
        var semPen = new Pen(semBrush, Math.Max(thickness, 1.25));
        semPen.Freeze();
        _cachedSemPen = semPen;

        var catchBrush = new LinearGradientBrush(
            Color.FromArgb(catchAlpha, 0xFF, 0xFF, 0xFF),
            Color.FromArgb(0, 0xFF, 0xFF, 0xFF),
            new Point(0.0, 0.0),
            new Point(0.85, 0.85));
        catchBrush.Freeze();
        var catchPen = new Pen(catchBrush, 1.0);
        catchPen.Freeze();
        _cachedCatchPen = catchPen;
    }

    private void EnsurePointerBrushes(double w, double h, GlassButtonSurfaceSpec spec, bool pressed)
    {
        if (_cachedPointerBrush is not null &&
            _cachedRimGlowPen is not null &&
            Math.Abs(_cachedGlowU - _pointerU) < 0.005 &&
            Math.Abs(_cachedGlowV - _pointerV) < 0.005 &&
            Math.Abs(_cachedGlowW - w) < 0.01 &&
            Math.Abs(_cachedGlowH - h) < 0.01 &&
            _cachedGlowColor == spec.PointerGlowColor &&
            Math.Abs(_cachedGlowOpacity - spec.PointerGlowOpacity) < 0.001 &&
            Math.Abs(_cachedGlowRadius - spec.PointerGlowRadiusRatio) < 0.001 &&
            _cachedGlowPressed == pressed)
        {
            return;
        }

        _cachedGlowU = _pointerU;
        _cachedGlowV = _pointerV;
        _cachedGlowW = w;
        _cachedGlowH = h;
        _cachedGlowColor = spec.PointerGlowColor;
        _cachedGlowOpacity = spec.PointerGlowOpacity;
        _cachedGlowRadius = spec.PointerGlowRadiusRatio;
        _cachedGlowPressed = pressed;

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
        _cachedPointerBrush = radial;

        byte rimGlowA = pressed ? (byte)205 : (byte)165;
        var rimGlow = new RadialGradientBrush(
            Color.FromArgb(rimGlowA, 0xFF, 0xFF, 0xFF),
            Color.FromArgb(0, 0xFF, 0xFF, 0xFF))
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            Center = center,
            GradientOrigin = center,
            RadiusX = 0.55,
            RadiusY = 0.90
        };
        rimGlow.Freeze();
        var glowPen = new Pen(rimGlow, 1.0);
        glowPen.Freeze();
        _cachedRimGlowPen = glowPen;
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
