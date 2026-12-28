using System.Windows;
using System.Windows.Media;
using FloatingIsland.Core.Media;

namespace FloatingIsland.App.Controls;

public sealed class SpectrumBars : FrameworkElement
{
    private const double AttackTauSeconds = 0.025;
    private const double ReleaseTauSeconds = 0.085;
    private const float SettleEpsilon = 0.004f;
    // Slight headroom (1/65s = 15.38ms) prevents 60Hz VSync jitter from dropping to 30Hz while capping 120/144/165Hz displays to ~60Hz
    internal const double MinRenderIntervalSeconds = 1.0 / 65.0;
    private const double DefaultPixelThreshold = 0.25;

    public static readonly DependencyProperty LevelsProperty =
        DependencyProperty.Register(nameof(Levels), typeof(float[]), typeof(SpectrumBars),
            new FrameworkPropertyMetadata(new[] { 0.22f, 0.55f, 0.72f, 0.35f }, OnLevelsChanged));

    public static readonly DependencyProperty BarBrushProperty =
        DependencyProperty.Register(nameof(BarBrush), typeof(Brush), typeof(SpectrumBars),
            new FrameworkPropertyMetadata(CreateFrozenBrush(Color.FromRgb(0x60, 0xA5, 0xFA)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BarColorsProperty =
        DependencyProperty.Register(nameof(BarColors), typeof(IReadOnlyList<Color>), typeof(SpectrumBars),
            new FrameworkPropertyMetadata(null, OnBarColorsChanged));

    private float[] _displayLevels = { 0.22f, 0.55f, 0.72f, 0.35f };
    private float[] _targetLevels = { 0.22f, 0.55f, 0.72f, 0.35f };
    private float[] _lastRenderedLevels = { 0.22f, 0.55f, 0.72f, 0.35f };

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
    private SolidColorBrush[] _barBrushes;
    private bool _renderLoopActive;
    private TimeSpan _lastRenderTime = TimeSpan.Zero;

    public SpectrumBars()
    {
        _barBrushes = _currentColors.Select(CreateFrozenBrush).ToArray();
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
                bars._displayLevels = incoming.ToArray();
                bars._lastRenderedLevels = incoming.ToArray();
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
                Array.Copy(bars._targetLevels, bars._displayLevels, incoming.Length);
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
                bars.RebuildBrushes();
            }
            for (int i = 0; i < incoming.Count; i++)
                bars._targetColors[i] = incoming[i];

            if (bars.IsLoaded && bars.IsVisible)
                bars.StartRenderLoop();
        }
        bars.InvalidateVisual();
    }

    private void RebuildBrushes()
    {
        _barBrushes = _currentColors.Select(CreateFrozenBrush).ToArray();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (IsVisible && HasPendingAnimation())
            StartRenderLoop();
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

    private bool HasPendingAnimation()
    {
        for (int i = 0; i < _displayLevels.Length && i < _targetLevels.Length; i++)
        {
            if (Math.Abs(_targetLevels[i] - _displayLevels[i]) > SettleEpsilon)
                return true;
        }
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
            double curNorm = Math.Clamp(currentLevels[i], 0.14f, 1.0f);
            double prevNorm = Math.Clamp(lastRenderedLevels[i], 0.14f, 1.0f);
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

        double alphaAttack = 1.0 - Math.Exp(-dt / AttackTauSeconds);
        double alphaRelease = 1.0 - Math.Exp(-dt / ReleaseTauSeconds);
        bool anyMoving = false;

        for (int i = 0; i < _displayLevels.Length && i < _targetLevels.Length; i++)
        {
            float cur = _displayLevels[i];
            float tgt = _targetLevels[i];
            float diff = tgt - cur;
            if (Math.Abs(diff) <= SettleEpsilon)
            {
                _displayLevels[i] = tgt;
                continue;
            }

            double alpha = diff > 0 ? alphaAttack : alphaRelease;
            _displayLevels[i] = Math.Clamp((float)(cur + diff * alpha), 0f, 1f);
            anyMoving = true;
        }

        bool colorsChanged = false;
        const double colorFactor = 0.14; // ~250ms smooth settle at 60Hz
        for (int i = 0; i < _currentColors.Length && i < _targetColors.Length; i++)
        {
            var cur = _currentColors[i];
            var tgt = _targetColors[i];
            if (cur == tgt)
                continue;

            byte nr = AlbumPaletteExtractor.LerpByte(cur.R, tgt.R, colorFactor);
            byte ng = AlbumPaletteExtractor.LerpByte(cur.G, tgt.G, colorFactor);
            byte nb = AlbumPaletteExtractor.LerpByte(cur.B, tgt.B, colorFactor);
            var nextColor = Color.FromRgb(nr, ng, nb);
            if (nextColor != cur)
            {
                _currentColors[i] = nextColor;
                _barBrushes[i] = CreateFrozenBrush(nextColor);
                colorsChanged = true;
            }
            if (nr != tgt.R || ng != tgt.G || nb != tgt.B)
                anyMoving = true;
        }

        if (!anyMoving || ShouldInvalidateBars(_displayLevels, _lastRenderedLevels, ActualHeight, colorsChanged))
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

        int count = levels.Length;
        double gap = 2.0;
        double barW = Math.Max(2.0, (ActualWidth - gap * (count - 1)) / count);
        bool usePalette = BarColors is { Count: > 0 };

        for (int i = 0; i < count; i++)
        {
            double norm = Math.Clamp(levels[i], 0.14f, 1.0f);
            double barH = Math.Max(2.5, ActualHeight * norm);
            double x = i * (barW + gap);
            double y = (ActualHeight - barH) / 2.0;

            Brush brush = usePalette
                ? _barBrushes[Math.Min(i, _barBrushes.Length - 1)]
                : BarBrush;

            dc.DrawRoundedRectangle(brush, null, new Rect(x, y, barW, barH), barW / 2.0, barW / 2.0);
        }
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
