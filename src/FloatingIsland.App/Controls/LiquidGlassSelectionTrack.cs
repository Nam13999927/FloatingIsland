using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FloatingIsland.Core.Theme;

namespace FloatingIsland.App.Controls;

public sealed class LiquidGlassSelectionTrack : Decorator
{
    public static readonly DependencyProperty IsItemSelectedProperty =
        DependencyProperty.RegisterAttached(
            "IsItemSelected",
            typeof(bool),
            typeof(LiquidGlassSelectionTrack),
            new FrameworkPropertyMetadata(false, OnIsItemSelectedChanged));

    public static readonly DependencyProperty PillCornerRadiusProperty =
        DependencyProperty.Register(
            nameof(PillCornerRadius),
            typeof(CornerRadius),
            typeof(LiquidGlassSelectionTrack),
            new FrameworkPropertyMetadata(
                new CornerRadius(12),
                FrameworkPropertyMetadataOptions.AffectsRender,
                OnPillCornerRadiusChanged));

    private readonly GlassBorder _indicatorPill;
    private readonly Border _pillTransformHost;
    private readonly TranslateTransform _pillTranslate = new();
    private LiquidGlassPillSpringState _spring;
    private double _targetY;
    private double _targetHeight;
    private double _lastArrangedWidth = double.NaN;
    private double _lastArrangedY = double.NaN;
    private double _lastArrangedHeight = double.NaN;
    private bool _isAnimating;
    private bool _snapOnNextLayout = true;
    private long _lastFrameTicks;
    private TimeSpan _lastRenderingTime = TimeSpan.MinValue;
    private UIElement? _lastActiveItem;
    private bool _isPointerInsidePill;
    private bool _isPointerPressedOnPill;
    private bool _subscribedLayoutUpdated;

    internal bool IsAnimating => _isAnimating;
    internal Rect CurrentPillRect => new(_spring.X, _targetY, Math.Max(0.0, _spring.Width), Math.Max(0.0, _targetHeight));
    internal GlassBorder IndicatorPill => _indicatorPill;
    internal int RenderTickCount { get; private set; }

    public CornerRadius PillCornerRadius
    {
        get => (CornerRadius)GetValue(PillCornerRadiusProperty);
        set => SetValue(PillCornerRadiusProperty, value);
    }

    public static bool GetIsItemSelected(DependencyObject obj) =>
        (bool)obj.GetValue(IsItemSelectedProperty);

    public static void SetIsItemSelected(DependencyObject obj, bool value) =>
        obj.SetValue(IsItemSelectedProperty, value);

    public static void NotifySelectionChanged(DependencyObject? item)
    {
        if (item is null)
            return;

        DependencyObject? current = item;
        while (current is not null)
        {
            if (current is LiquidGlassSelectionTrack track)
            {
                track.OnSelectionChanged();
                return;
            }

            current = current is Visual
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }
    }

    public LiquidGlassSelectionTrack()
    {
        GlassButtonChrome.SetIsInsideSelectionTrack(this, true);

        _indicatorPill = new GlassBorder
        {
            Variant = GlassSurfaceVariant.Tab,
            IsActiveSurface = true,
            IsTrackIndicator = true,
            IsHitTestVisible = false,
            CornerRadius = PillCornerRadius,
            Visibility = Visibility.Collapsed
        };
        _pillTransformHost = new Border
        {
            Child = _indicatorPill,
            IsHitTestVisible = false,
            RenderTransform = _pillTranslate
        };
        AddVisualChild(_pillTransformHost);

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        IsVisibleChanged += OnIsVisibleChanged;
        SizeChanged += OnSizeChanged;
        PreviewMouseMove += OnPreviewMouseMove;
        MouseLeave += OnMouseLeave;
        PreviewMouseLeftButtonDown += OnPreviewMouseLeftButtonDown;
        PreviewMouseLeftButtonUp += OnPreviewMouseLeftButtonUp;
    }

    protected override int VisualChildrenCount => Child is null ? 1 : 2;

    protected override Visual GetVisualChild(int index)
    {
        if (index == 0)
            return _pillTransformHost;
        if (index == 1 && Child is not null)
            return Child;
        throw new ArgumentOutOfRangeException(nameof(index));
    }

    protected override Size MeasureOverride(Size constraint)
    {
        _pillTransformHost.Measure(new Size(Math.Max(0.0, _spring.Width), Math.Max(0.0, _targetHeight)));
        if (Child is null)
            return new Size(0.0, 0.0);

        Child.Measure(constraint);
        return Child.DesiredSize;
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        Child?.Arrange(new Rect(arrangeSize));

        if (_indicatorPill.Visibility == Visibility.Visible && _spring.IsInitialized && _spring.Width > 0.0 && _targetHeight > 0.0)
        {
            _pillTransformHost.Arrange(new Rect(0.0, _targetY, _spring.Width, _targetHeight));
            _pillTranslate.X = _spring.X;
            _lastArrangedWidth = _spring.Width;
            _lastArrangedY = _targetY;
            _lastArrangedHeight = _targetHeight;
        }
        else
        {
            _pillTransformHost.Arrange(new Rect(0.0, 0.0, 0.0, 0.0));
            _pillTranslate.X = 0.0;
            _lastArrangedWidth = double.NaN;
            _lastArrangedY = double.NaN;
            _lastArrangedHeight = double.NaN;
        }

        return arrangeSize;
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == GlassButtonChrome.IsScopeEnabledProperty)
        {
            if (e.NewValue is not true)
            {
                StopAnimation();
                _indicatorPill.Visibility = Visibility.Collapsed;
                _indicatorPill.UpdateExternalPointerState(false, false, default);
                _isPointerInsidePill = false;
                _isPointerPressedOnPill = false;
                _snapOnNextLayout = true;
            }
            else
            {
                _snapOnNextLayout = true;
                SyncPill(allowAnimate: false);
            }
        }
    }

    private static void OnIsItemSelectedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        NotifySelectionChanged(d);
    }

    private static void OnPillCornerRadiusChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is LiquidGlassSelectionTrack track)
            track._indicatorPill.CornerRadius = (CornerRadius)e.NewValue;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_subscribedLayoutUpdated)
        {
            LayoutUpdated += OnLayoutUpdated;
            _subscribedLayoutUpdated = true;
        }
        _snapOnNextLayout = true;
        SyncPill(allowAnimate: false);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_subscribedLayoutUpdated)
        {
            LayoutUpdated -= OnLayoutUpdated;
            _subscribedLayoutUpdated = false;
        }
        StopAnimation();
        _isPointerInsidePill = false;
        _isPointerPressedOnPill = false;
        _indicatorPill.UpdateExternalPointerState(false, false, default);
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
        {
            _snapOnNextLayout = true;
            SyncPill(allowAnimate: false);
        }
        else
        {
            StopAnimation();
            _snapOnNextLayout = true;
            _isPointerInsidePill = false;
            _isPointerPressedOnPill = false;
            _indicatorPill.UpdateExternalPointerState(false, false, default);
        }
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!IsVisible || !GlassButtonChrome.GetIsScopeEnabled(this))
            return;

        if (_snapOnNextLayout)
            SyncPill(allowAnimate: false);
        else
            SyncPill(allowAnimate: SystemParameters.ClientAreaAnimation);
    }

    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        if (_isAnimating || !IsVisible || !GlassButtonChrome.GetIsScopeEnabled(this))
            return;

        var active = FindActiveItem();
        if (active is null)
        {
            if (_indicatorPill.Visibility == Visibility.Visible)
                _indicatorPill.Visibility = Visibility.Collapsed;
            _lastActiveItem = null;
            return;
        }

        if (!TryGetItemBounds(active, out var targetRect))
            return;

        bool selectionSwitched = !ReferenceEquals(active, _lastActiveItem);
        bool boundsShifted = !_spring.IsInitialized ||
                             Math.Abs(targetRect.X - _spring.X) > 0.5 ||
                             Math.Abs(targetRect.Width - _spring.Width) > 0.5 ||
                             Math.Abs(targetRect.Y - _targetY) > 0.5 ||
                             Math.Abs(targetRect.Height - _targetHeight) > 0.5;

        if (!selectionSwitched && !boundsShifted)
            return;

        bool shouldSnap = _snapOnNextLayout || !_spring.IsInitialized || !SystemParameters.ClientAreaAnimation;
        ApplyTarget(active, targetRect, allowAnimate: !shouldSnap);
    }

    private void OnSelectionChanged()
    {
        if (!GlassButtonChrome.GetIsScopeEnabled(this))
            return;

        SyncPill(allowAnimate: IsVisible && !_snapOnNextLayout && _spring.IsInitialized && SystemParameters.ClientAreaAnimation);
    }

    private void SyncPill(bool allowAnimate)
    {
        if (!GlassButtonChrome.GetIsScopeEnabled(this))
        {
            StopAnimation();
            _indicatorPill.Visibility = Visibility.Collapsed;
            return;
        }

        var active = FindActiveItem();
        if (active is null)
        {
            StopAnimation();
            _indicatorPill.Visibility = Visibility.Collapsed;
            _lastActiveItem = null;
            return;
        }

        if (!TryGetItemBounds(active, out var targetRect))
        {
            // Layout not ready yet; LayoutUpdated will snap/sync once measured & arranged.
            _lastActiveItem = active;
            return;
        }

        ApplyTarget(active, targetRect, allowAnimate);
    }

    private void ApplyTarget(UIElement active, Rect targetRect, bool allowAnimate)
    {
        _lastActiveItem = active;
        _targetY = targetRect.Y;
        _targetHeight = targetRect.Height;
        _indicatorPill.Visibility = Visibility.Visible;

        if (!allowAnimate || !_spring.IsInitialized || !SystemParameters.ClientAreaAnimation)
        {
            StopAnimation();
            _spring = LiquidGlassSelectionMath.Snap(targetRect.X, targetRect.Width);
            _snapOnNextLayout = false;
            InvalidateArrange();
            return;
        }

        _snapOnNextLayout = false;
        double dx = Math.Abs(targetRect.X - _spring.X);
        double dw = Math.Abs(targetRect.Width - _spring.Width);
        if (dx <= LiquidGlassSelectionMath.PositionEpsilon && dw <= LiquidGlassSelectionMath.PositionEpsilon)
        {
            StopAnimation();
            _spring = LiquidGlassSelectionMath.Snap(targetRect.X, targetRect.Width);
            InvalidateArrange();
            return;
        }

        StartAnimation();
    }

    private void StartAnimation()
    {
        if (_isAnimating)
            return;

        _isAnimating = true;
        _lastFrameTicks = Stopwatch.GetTimestamp();
        _lastRenderingTime = TimeSpan.MinValue;
        CompositionTarget.Rendering += OnRendering;
    }

    private void StopAnimation()
    {
        if (!_isAnimating)
            return;

        _isAnimating = false;
        _lastRenderingTime = TimeSpan.MinValue;
        CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (e is RenderingEventArgs rea)
        {
            if (rea.RenderingTime == _lastRenderingTime)
                return;
            _lastRenderingTime = rea.RenderingTime;
        }

        RenderTickCount++;

        if (!IsVisible || !GlassButtonChrome.GetIsScopeEnabled(this))
        {
            StopAnimation();
            if (!GlassButtonChrome.GetIsScopeEnabled(this))
                _indicatorPill.Visibility = Visibility.Collapsed;
            return;
        }

        var active = FindActiveItem();
        if (active is null)
        {
            StopAnimation();
            _indicatorPill.Visibility = Visibility.Collapsed;
            _lastActiveItem = null;
            return;
        }

        if (!TryGetItemBounds(active, out var targetRect))
            return;

        long now = Stopwatch.GetTimestamp();
        double dt = (now - _lastFrameTicks) / (double)Stopwatch.Frequency;
        _lastFrameTicks = now;

        var (next, settled) = LiquidGlassSelectionMath.Step(_spring, targetRect.X, targetRect.Width, dt);
        _spring = next;
        _targetY = targetRect.Y;
        _targetHeight = targetRect.Height;
        _lastActiveItem = active;
        if (_indicatorPill.Visibility != Visibility.Visible)
            _indicatorPill.Visibility = Visibility.Visible;

        _pillTranslate.X = _spring.X;
        if (double.IsNaN(_lastArrangedWidth) ||
            Math.Abs(_spring.Width - _lastArrangedWidth) > 0.25 ||
            Math.Abs(_targetY - _lastArrangedY) > 0.25 ||
            Math.Abs(_targetHeight - _lastArrangedHeight) > 0.25)
        {
            _pillTransformHost.Measure(new Size(Math.Max(0.0, _spring.Width), Math.Max(0.0, _targetHeight)));
            _pillTransformHost.Arrange(new Rect(0.0, _targetY, _spring.Width, _targetHeight));
            _lastArrangedWidth = _spring.Width;
            _lastArrangedY = _targetY;
            _lastArrangedHeight = _targetHeight;
        }

        if (settled)
            StopAnimation();
    }

    private UIElement? FindActiveItem()
    {
        if (Child is null)
            return null;

        if (Child is Panel panel)
        {
            foreach (UIElement child in panel.Children)
            {
                if (child.Visibility != Visibility.Visible)
                    continue;

                if (child is ExpandingNavTabButton navTab && navTab.IsActive)
                    return navTab;

                if (GetIsItemSelected(child))
                    return child;
            }
            return null;
        }

        if (Child.Visibility == Visibility.Visible)
        {
            if (Child is ExpandingNavTabButton navTab && navTab.IsActive)
                return navTab;
            if (GetIsItemSelected(Child))
                return Child;
        }

        return null;
    }

    private bool TryGetItemBounds(UIElement item, out Rect bounds)
    {
        bounds = default;
        var size = item is FrameworkElement fe
            ? new Size(fe.ActualWidth, fe.ActualHeight)
            : item.RenderSize;
        if (!item.IsVisible || size.Width <= 0.0 || size.Height <= 0.0)
            return false;

        try
        {
            if (!item.IsDescendantOf(this))
                return false;

            var transform = item.TransformToAncestor(this);
            bounds = transform.TransformBounds(new Rect(0.0, 0.0, size.Width, size.Height));
            return double.IsFinite(bounds.X) && double.IsFinite(bounds.Y) &&
                   double.IsFinite(bounds.Width) && double.IsFinite(bounds.Height) &&
                   bounds.Width > 0.0 && bounds.Height > 0.0;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private void OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!GlassButtonChrome.GetIsScopeEnabled(this) || _indicatorPill.Visibility != Visibility.Visible)
            return;

        UpdatePointerForwarding(e.GetPosition(this), _isPointerPressedOnPill);
    }

    private void OnMouseLeave(object sender, MouseEventArgs e)
    {
        if (!_isPointerInsidePill && !_isPointerPressedOnPill)
            return;

        _isPointerInsidePill = false;
        _isPointerPressedOnPill = false;
        _indicatorPill.UpdateExternalPointerState(false, false, default);
    }

    private void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!GlassButtonChrome.GetIsScopeEnabled(this) || _indicatorPill.Visibility != Visibility.Visible)
            return;

        var pt = e.GetPosition(this);
        if (CurrentPillRect.Contains(pt))
        {
            _isPointerPressedOnPill = true;
            UpdatePointerForwarding(pt, isPressed: true);
        }
    }

    private void OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isPointerPressedOnPill)
            return;

        _isPointerPressedOnPill = false;
        UpdatePointerForwarding(e.GetPosition(this), isPressed: false);
    }

    private void UpdatePointerForwarding(Point ptInTrack, bool isPressed)
    {
        var rect = CurrentPillRect;
        bool inside = rect.Contains(ptInTrack);
        _isPointerInsidePill = inside;
        if (inside || isPressed)
        {
            var local = new Point(ptInTrack.X - rect.X, ptInTrack.Y - rect.Y);
            _indicatorPill.UpdateExternalPointerState(inside, isPressed, local);
        }
        else
        {
            _indicatorPill.UpdateExternalPointerState(false, false, default);
        }
    }
}
