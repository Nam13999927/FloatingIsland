using System.Windows;
using System.Windows.Media;
using FloatingIsland.Core.Media;

namespace FloatingIsland.App.Controls;

public sealed class SpectrumBars : FrameworkElement
{
    // Slight headroom (1/65s = 15.38ms) prevents 60Hz VSync jitter from dropping to 30Hz while capping 120/144/165Hz displays to ~60Hz
    internal const double MinRenderIntervalSeconds = 1.0 / 65.0;
    private const double DefaultPixelThreshold = 0.25;
    private const double ArtworkCrossfadeDurationSeconds = 0.5;
    private const double ColorLerpFactor = 0.14; // ~250ms smooth settle at 60Hz

    private static readonly float[] DefaultPreviewLevels = { 0.30f, 0.68f, 0.92f, 0.56f, 0.78f, 0.38f };

    public static readonly DependencyProperty LevelsProperty =
        DependencyProperty.Register(nameof(Levels), typeof(float[]), typeof(SpectrumBars),
            new FrameworkPropertyMetadata((float[])DefaultPreviewLevels.Clone(), OnLevelsChanged));

    public static readonly DependencyProperty BarBrushProperty =
        DependencyProperty.Register(nameof(BarBrush), typeof(Brush), typeof(SpectrumBars),
            new FrameworkPropertyMetadata(CreateFrozenBrush(Color.FromRgb(0x60, 0xA5, 0xFA)),
                FrameworkPropertyMetadataOptions.AffectsRender, OnBarBrushChanged));

    public static readonly DependencyProperty BarColorsProperty =
        DependencyProperty.Register(nameof(BarColors), typeof(IReadOnlyList<Color>), typeof(SpectrumBars),
            new FrameworkPropertyMetadata(null, OnBarColorsChanged));

    public static readonly DependencyProperty IsPlayingProperty =
        DependencyProperty.Register(nameof(IsPlaying), typeof(bool), typeof(SpectrumBars),
            new FrameworkPropertyMetadata(true, OnIsPlayingChanged));

    public static readonly DependencyProperty ArtworkSourceProperty =
        DependencyProperty.Register(nameof(ArtworkSource), typeof(ImageSource), typeof(SpectrumBars),
            new FrameworkPropertyMetadata(null, OnArtworkSourceChanged));

    private readonly CapsuleSpringFollower _spring = new(AppleWaveformAnalyzer.BandCount, CapsuleSpringParams.Playing);
    private float[] _displayLevels = (float[])DefaultPreviewLevels.Clone();
    private float[] _targetLevels = (float[])DefaultPreviewLevels.Clone();
    private float[] _lastRenderedLevels = (float[])DefaultPreviewLevels.Clone();
    private float[] _zeroTargets = new float[AppleWaveformAnalyzer.BandCount];

    private Color[] _currentColors =
    {
        Color.FromRgb(0x60, 0xA5, 0xFA),
        Color.FromRgb(0x81, 0x8C, 0xF8),
        Color.FromRgb(0xA7, 0x8B, 0xFA),
        Color.FromRgb(0x34, 0xD3, 0x99)
    };
    private Color[] _targetColors =
    {
        Color.FromRgb(0x60, 0xA5, 0xFA),
        Color.FromRgb(0x81, 0x8C, 0xF8),
        Color.FromRgb(0xA7, 0x8B, 0xFA),
        Color.FromRgb(0x34, 0xD3, 0x99)
    };

    private ImageSource? _previousArtwork;
    private ImageSource? _currentArtwork;
    private double _artworkCrossfadeProgress = 1.0;

    private Brush? _cachedFallbackBrush;
    private double _cachedFallbackWidth;
    private double _cachedFallbackHeight;
    private bool _fallbackBrushDirty = true;

    private ImageBrush? _cachedCurrentArtworkBrush;
    private ImageSource? _cachedCurrentArtworkSource;
    private double _cachedCurrentArtworkWidth;
    private double _cachedCurrentArtworkHeight;

    private ImageBrush? _cachedPreviousArtworkBrush;
    private ImageSource? _cachedPreviousArtworkSource;
    private double _cachedPreviousArtworkWidth;
    private double _cachedPreviousArtworkHeight;

    private bool _renderLoopActive;
    private TimeSpan _lastRenderTime = TimeSpan.Zero;

    public SpectrumBars()
    {
        // Keep floating-point vector geometry crisp for smooth +14.5% capsule width expansion
        SnapsToDevicePixels = false;
        UseLayoutRounding = false;
        for (int i = 0; i < _displayLevels.Length; i++)
        {
            _displayLevels[i] = DefaultPreviewLevels[i];
            _targetLevels[i] = DefaultPreviewLevels[i];
            _lastRenderedLevels[i] = DefaultPreviewLevels[i];
        }
        _spring.SnapTo(_displayLevels);

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        IsVisibleChanged += OnIsVisibleChanged;
    }

    public float[] Levels
    {
        get => (float[])GetValue(LevelsProperty);
        set => SetValue(LevelsProperty, value);
    }

    public Brush BarBrush
    {
        get => (Brush)GetValue(BarBrushProperty);
        set => SetValue(BarBrushProperty, value);
    }

    public IReadOnlyList<Color>? BarColors
    {
        get => (IReadOnlyList<Color>?)GetValue(BarColorsProperty);
        set => SetValue(BarColorsProperty, value);
    }

    public bool IsPlaying
    {
        get => (bool)GetValue(IsPlayingProperty);
        set => SetValue(IsPlayingProperty, value);
    }

    public ImageSource? ArtworkSource
    {
        get => (ImageSource?)GetValue(ArtworkSourceProperty);
        set => SetValue(ArtworkSourceProperty, value);
    }

    private static void OnBarBrushChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SpectrumBars bars)
            bars._fallbackBrushDirty = true;
    }

    private static void OnLevelsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not SpectrumBars bars)
            return;

        if (e.NewValue is float[] incoming && incoming.Length > 0)
        {
            bool sizeChanged = false;
            if (bars._targetLevels.Length != incoming.Length)
            {
                bars._targetLevels = new float[incoming.Length];
                bars._displayLevels = new float[incoming.Length];
                bars._lastRenderedLevels = new float[incoming.Length];
                bars._spring.SetCount(incoming.Length);
                sizeChanged = true;
            }

            for (int i = 0; i < incoming.Length; i++)
                bars._targetLevels[i] = float.IsFinite(incoming[i]) ? Math.Clamp(incoming[i], 0f, 1f) : 0f;

            if (bars.IsLoaded && bars.IsVisible)
            {
                bool wasActive = bars._renderLoopActive;
                bars.StartRenderLoop();
                if (!wasActive || sizeChanged)
                    bars.InvalidateVisual();
            }
            else
            {
                if (bars.IsPlaying)
                {
                    Array.Copy(bars._targetLevels, bars._displayLevels, incoming.Length);
                    bars._spring.SnapTo(bars._displayLevels);
                }
                else
                {
                    bars._spring.Reset(0.0);
                    Array.Clear(bars._displayLevels);
                }
                Array.Copy(bars._displayLevels, bars._lastRenderedLevels, incoming.Length);
                bars.InvalidateVisual();
            }
            return;
        }

        bars.InvalidateVisual();
    }

    private static void OnBarColorsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not SpectrumBars bars)
            return;

        if (e.NewValue is IReadOnlyList<Color> incoming && incoming.Count > 0)
        {
            if (bars._targetColors.Length != incoming.Count)
            {
                bars._targetColors = new Color[incoming.Count];
                bars._currentColors = incoming.ToArray();
            }
            for (int i = 0; i < incoming.Count; i++)
                bars._targetColors[i] = incoming[i];

            bars._fallbackBrushDirty = true;

            if (bars.IsLoaded && bars.IsVisible)
                bars.StartRenderLoop();
        }
        else
        {
            bars._fallbackBrushDirty = true;
        }
        bars.InvalidateVisual();
    }

    private static void OnIsPlayingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not SpectrumBars bars)
            return;

        bool playing = e.NewValue is true;
        bars._spring.Parameters = playing ? CapsuleSpringParams.Playing : CapsuleSpringParams.Paused;

        if (bars.IsLoaded && bars.IsVisible)
        {
            bars.StartRenderLoop();
        }
        else if (playing)
        {
            Array.Copy(bars._targetLevels, bars._displayLevels, bars._targetLevels.Length);
            bars._spring.SnapTo(bars._displayLevels);
            Array.Copy(bars._displayLevels, bars._lastRenderedLevels, bars._displayLevels.Length);
            bars.InvalidateVisual();
        }
        else
        {
            bars._spring.Reset(0.0);
            Array.Clear(bars._displayLevels);
            Array.Clear(bars._lastRenderedLevels);
            bars.InvalidateVisual();
        }
    }

    private static void OnArtworkSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not SpectrumBars bars)
            return;

        var incoming = e.NewValue as ImageSource;
        if (ReferenceEquals(bars._currentArtwork, incoming))
            return;

        bars._previousArtwork = bars._currentArtwork;
        bars._cachedPreviousArtworkBrush = bars._cachedCurrentArtworkBrush;
        bars._cachedPreviousArtworkSource = bars._cachedCurrentArtworkSource;
        bars._cachedPreviousArtworkWidth = bars._cachedCurrentArtworkWidth;
        bars._cachedPreviousArtworkHeight = bars._cachedCurrentArtworkHeight;

        bars._currentArtwork = incoming;
        bars._cachedCurrentArtworkBrush = null;
        bars._cachedCurrentArtworkSource = null;

        if (bars.IsLoaded && bars.IsVisible)
        {
            bars._artworkCrossfadeProgress = 0.0;
            bars.StartRenderLoop();
            bars.InvalidateVisual();
        }
        else
        {
            bars._previousArtwork = null;
            bars._cachedPreviousArtworkBrush = null;
            bars._cachedPreviousArtworkSource = null;
            bars._artworkCrossfadeProgress = 1.0;
            bars.InvalidateVisual();
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _spring.Parameters = IsPlaying ? CapsuleSpringParams.Playing : CapsuleSpringParams.Paused;
        if (IsVisible && HasPendingAnimation())
            StartRenderLoop();
        else if (IsVisible && !IsPlaying)
        {
            _spring.Reset(0.0);
            Array.Clear(_displayLevels);
            Array.Clear(_lastRenderedLevels);
            InvalidateVisual();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        StopRenderLoop();
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible && IsLoaded)
        {
            if (HasPendingAnimation())
                StartRenderLoop();
        }
        else
        {
            StopRenderLoop();
        }
    }

    private ReadOnlySpan<float> GetEffectiveTargets()
    {
        if (IsPlaying)
            return _targetLevels;

        if (_zeroTargets.Length != _targetLevels.Length)
            _zeroTargets = new float[_targetLevels.Length];
        return _zeroTargets;
    }

    private bool HasPendingAnimation()
    {
        if (_artworkCrossfadeProgress < 1.0)
            return true;

        if (!_spring.IsSettled(GetEffectiveTargets()))
            return true;

        for (int i = 0; i < _currentColors.Length && i < _targetColors.Length; i++)
        {
            if (_currentColors[i] != _targetColors[i])
                return true;
        }
        return false;
    }

    private void StartRenderLoop()
    {
        if (_renderLoopActive)
            return;

        _renderLoopActive = true;
        _lastRenderTime = TimeSpan.Zero;
        CompositionTarget.Rendering += OnRenderTick;
    }

    private void StopRenderLoop()
    {
        if (!_renderLoopActive)
            return;

        CompositionTarget.Rendering -= OnRenderTick;
        _renderLoopActive = false;
        _lastRenderTime = TimeSpan.Zero;
    }

    internal static bool ShouldRunRenderTick(TimeSpan elapsedSinceLastRender) =>
        elapsedSinceLastRender.TotalSeconds >= MinRenderIntervalSeconds;

    internal static bool ShouldInvalidateBars(
        ReadOnlySpan<float> currentLevels,
        ReadOnlySpan<float> lastRenderedLevels,
        double barMaxHeightPx,
        bool colorsChanged,
        double pixelThreshold = DefaultPixelThreshold)
    {
        if (colorsChanged)
            return true;

        int count = Math.Min(currentLevels.Length, lastRenderedLevels.Length);
        if (currentLevels.Length != lastRenderedLevels.Length)
            return true;

        double height = Math.Max(1.0, barMaxHeightPx);
        for (int i = 0; i < count; i++)
        {
            double curNorm = Math.Clamp(currentLevels[i], 0.0f, 1.0f);
            double prevNorm = Math.Clamp(lastRenderedLevels[i], 0.0f, 1.0f);
            if (Math.Abs(curNorm - prevNorm) * height >= pixelThreshold)
                return true;
        }
        return false;
    }

    private void OnRenderTick(object? sender, EventArgs e)
    {
        double dt = 1.0 / 60.0;
        if (e is RenderingEventArgs rea)
        {
            if (_lastRenderTime != TimeSpan.Zero)
            {
                var elapsed = rea.RenderingTime - _lastRenderTime;
                if (!ShouldRunRenderTick(elapsed))
                    return;
                dt = Math.Clamp(elapsed.TotalSeconds, 0.001, 0.05);
            }
            _lastRenderTime = rea.RenderingTime;
        }

        ReadOnlySpan<float> effectiveTargets = GetEffectiveTargets();
        _spring.Step(effectiveTargets, dt);
        _spring.CopyPositionsTo(_displayLevels);
        bool springsMoving = !_spring.IsSettled(effectiveTargets);

        bool crossfadeMoving = false;
        bool crossfadeChanged = false;
        if (_artworkCrossfadeProgress < 1.0)
        {
            _artworkCrossfadeProgress = Math.Min(1.0, _artworkCrossfadeProgress + dt / ArtworkCrossfadeDurationSeconds);
            crossfadeChanged = true;
            crossfadeMoving = _artworkCrossfadeProgress < 1.0;
            if (!crossfadeMoving)
            {
                _previousArtwork = null;
                _cachedPreviousArtworkBrush = null;
                _cachedPreviousArtworkSource = null;
            }
        }

        bool colorsChanged = false;
        bool colorsMoving = false;
        for (int i = 0; i < _currentColors.Length && i < _targetColors.Length; i++)
        {
            var cur = _currentColors[i];
            var tgt = _targetColors[i];
            if (cur == tgt)
                continue;

            byte nr = AlbumPaletteExtractor.LerpByte(cur.R, tgt.R, ColorLerpFactor);
            byte ng = AlbumPaletteExtractor.LerpByte(cur.G, tgt.G, ColorLerpFactor);
            byte nb = AlbumPaletteExtractor.LerpByte(cur.B, tgt.B, ColorLerpFactor);
            var nextColor = Color.FromRgb(nr, ng, nb);
            if (nextColor != cur)
            {
                _currentColors[i] = nextColor;
                colorsChanged = true;
            }
            if (nr != tgt.R || ng != tgt.G || nb != tgt.B)
                colorsMoving = true;
        }

        if (colorsChanged)
            _fallbackBrushDirty = true;

        bool anyMoving = springsMoving || crossfadeMoving || colorsMoving;
        if (!anyMoving)
        {
            int copyLen = Math.Min(_displayLevels.Length, effectiveTargets.Length);
            effectiveTargets.Slice(0, copyLen).CopyTo(_displayLevels);
        }

        if (!anyMoving || crossfadeChanged || colorsChanged || ShouldInvalidateBars(_displayLevels, _lastRenderedLevels, ActualHeight, colorsChanged))
        {
            if (_lastRenderedLevels.Length != _displayLevels.Length)
                _lastRenderedLevels = new float[_displayLevels.Length];
            Array.Copy(_displayLevels, _lastRenderedLevels, _displayLevels.Length);
            InvalidateVisual();
        }

        if (!anyMoving)
            StopRenderLoop();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var levels = _displayLevels;
        if (levels is null || levels.Length == 0 || ActualWidth <= 0 || ActualHeight <= 0)
            return;

        var geometry = BuildCapsulesGeometry(levels, ActualWidth, ActualHeight);
        if (geometry is null)
            return;

        if (_artworkCrossfadeProgress < 1.0)
        {
            Brush outgoing = _previousArtwork is not null
                ? GetOrCreatePreviousArtworkBrush(_previousArtwork, ActualWidth, ActualHeight)
                : GetOrCreateFallbackBrush(ActualWidth, ActualHeight);
            Brush incoming = _currentArtwork is not null
                ? GetOrCreateCurrentArtworkBrush(_currentArtwork, ActualWidth, ActualHeight)
                : GetOrCreateFallbackBrush(ActualWidth, ActualHeight);

            dc.DrawGeometry(outgoing, null, geometry);
            dc.PushOpacity(_artworkCrossfadeProgress);
            dc.DrawGeometry(incoming, null, geometry);
            dc.Pop();
            return;
        }

        Brush activeBrush = _currentArtwork is not null
            ? GetOrCreateCurrentArtworkBrush(_currentArtwork, ActualWidth, ActualHeight)
            : GetOrCreateFallbackBrush(ActualWidth, ActualHeight);

        dc.DrawGeometry(activeBrush, null, geometry);
    }

    private static StreamGeometry? BuildCapsulesGeometry(float[] levels, double width, double height)
    {
        int count = levels.Length;
        if (count == 0 || width <= 0.0 || height <= 0.0)
            return null;

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            for (int i = 0; i < count; i++)
            {
                var rect = CapsuleWaveformLayout.ComputeBarRect(i, count, width, height, levels[i]);
                if (rect.Width <= 0.0 || rect.Height <= 0.0)
                    continue;
                AppendCapsule(ctx, rect);
            }
        }
        geometry.Freeze();
        return geometry;
    }

    private static void AppendCapsule(StreamGeometryContext ctx, CapsuleWaveformLayout.CapsuleRect rect)
    {
        double r = Math.Min(rect.CornerRadius, Math.Min(rect.Width * 0.5, rect.Height * 0.5));
        if (rect.Height <= rect.Width + 0.05)
        {
            // Draw resting dot with two 180-degree arcs to avoid degenerate zero-length line segments
            double cx = rect.X + rect.Width * 0.5;
            double cy = rect.Y + rect.Height * 0.5;
            var arcSize = new Size(r, r);
            ctx.BeginFigure(new Point(cx, cy - r), isFilled: true, isClosed: true);
            ctx.ArcTo(new Point(cx, cy + r), arcSize, 0.0, isLargeArc: false, SweepDirection.Clockwise, isStroked: false, isSmoothJoin: false);
            ctx.ArcTo(new Point(cx, cy - r), arcSize, 0.0, isLargeArc: false, SweepDirection.Clockwise, isStroked: false, isSmoothJoin: false);
            return;
        }

        double left = rect.X;
        double right = rect.X + rect.Width;
        double top = rect.Y;
        double bottom = rect.Y + rect.Height;
        var capSize = new Size(r, r);

        ctx.BeginFigure(new Point(left, top + r), isFilled: true, isClosed: true);
        ctx.ArcTo(new Point(right, top + r), capSize, 0.0, isLargeArc: false, SweepDirection.Clockwise, isStroked: false, isSmoothJoin: false);
        ctx.LineTo(new Point(right, bottom - r), isStroked: false, isSmoothJoin: false);
        ctx.ArcTo(new Point(left, bottom - r), capSize, 0.0, isLargeArc: false, SweepDirection.Clockwise, isStroked: false, isSmoothJoin: false);
        ctx.LineTo(new Point(left, top + r), isStroked: false, isSmoothJoin: false);
    }

    private Brush GetOrCreateFallbackBrush(double width, double height)
    {
        if (!_fallbackBrushDirty &&
            _cachedFallbackBrush is not null &&
            _cachedFallbackWidth == width &&
            _cachedFallbackHeight == height)
        {
            return _cachedFallbackBrush;
        }

        _cachedFallbackBrush = BuildFallbackBrush(width, height);
        _cachedFallbackWidth = width;
        _cachedFallbackHeight = height;
        _fallbackBrushDirty = false;
        return _cachedFallbackBrush;
    }

    private ImageBrush GetOrCreateCurrentArtworkBrush(ImageSource artwork, double width, double height)
    {
        if (_cachedCurrentArtworkBrush is not null &&
            ReferenceEquals(_cachedCurrentArtworkSource, artwork) &&
            _cachedCurrentArtworkWidth == width &&
            _cachedCurrentArtworkHeight == height)
        {
            return _cachedCurrentArtworkBrush;
        }

        _cachedCurrentArtworkBrush = CreateArtworkBrush(artwork, width, height);
        _cachedCurrentArtworkSource = artwork;
        _cachedCurrentArtworkWidth = width;
        _cachedCurrentArtworkHeight = height;
        return _cachedCurrentArtworkBrush;
    }

    private ImageBrush GetOrCreatePreviousArtworkBrush(ImageSource artwork, double width, double height)
    {
        if (_cachedPreviousArtworkBrush is not null &&
            ReferenceEquals(_cachedPreviousArtworkSource, artwork) &&
            _cachedPreviousArtworkWidth == width &&
            _cachedPreviousArtworkHeight == height)
        {
            return _cachedPreviousArtworkBrush;
        }

        _cachedPreviousArtworkBrush = CreateArtworkBrush(artwork, width, height);
        _cachedPreviousArtworkSource = artwork;
        _cachedPreviousArtworkWidth = width;
        _cachedPreviousArtworkHeight = height;
        return _cachedPreviousArtworkBrush;
    }

    private Brush BuildFallbackBrush(double width, double height)
    {
        if (BarColors is { Count: > 0 } && _currentColors.Length >= 2)
        {
            var gradient = new LinearGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute,
                StartPoint = new Point(0.0, height * 0.5),
                EndPoint = new Point(width, height * 0.5)
            };
            for (int i = 0; i < _currentColors.Length; i++)
                gradient.GradientStops.Add(new GradientStop(_currentColors[i], (double)i / (_currentColors.Length - 1)));
            gradient.Freeze();
            return gradient;
        }

        return BarBrush;
    }

    private static ImageBrush CreateArtworkBrush(ImageSource artwork, double width, double height)
    {
        var brush = new ImageBrush(artwork)
        {
            Stretch = Stretch.UniformToFill,
            AlignmentX = AlignmentX.Center,
            AlignmentY = AlignmentY.Center,
            Viewbox = new Rect(0.0, 0.0, 1.0, 1.0),
            ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
            Viewport = new Rect(0.0, 0.0, width, height),
            ViewportUnits = BrushMappingMode.Absolute
        };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.Linear);
        brush.Freeze();
        return brush;
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
