using System.Windows;
using System.Windows.Media;
using FloatingIsland.Core.Media;

namespace FloatingIsland.App.Controls;

public sealed class SpectrumBars : FrameworkElement
{
    public static readonly DependencyProperty LevelsProperty =
        DependencyProperty.Register(nameof(Levels), typeof(float[]), typeof(SpectrumBars),
            new FrameworkPropertyMetadata(new[] { 0.22f, 0.55f, 0.72f, 0.35f }, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BarBrushProperty =
        DependencyProperty.Register(nameof(BarBrush), typeof(Brush), typeof(SpectrumBars),
            new FrameworkPropertyMetadata(CreateFrozenBrush(Color.FromRgb(0x60, 0xA5, 0xFA)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BarColorsProperty =
        DependencyProperty.Register(nameof(BarColors), typeof(IReadOnlyList<Color>), typeof(SpectrumBars),
            new FrameworkPropertyMetadata(null, OnBarColorsChanged));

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
    private bool _colorLerpActive;

    public SpectrumBars()
    {
        _barBrushes = _currentColors.Select(CreateFrozenBrush).ToArray();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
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

            if (bars.IsLoaded)
                bars.StartColorLerp();
        }
        bars.InvalidateVisual();
    }

    private void RebuildBrushes()
    {
        _barBrushes = _currentColors.Select(CreateFrozenBrush).ToArray();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        for (int i = 0; i < _currentColors.Length && i < _targetColors.Length; i++)
        {
            if (_currentColors[i] != _targetColors[i])
            {
                StartColorLerp();
                return;
            }
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        StopColorLerp();
    }

    private void StartColorLerp()
    {
        if (_colorLerpActive)
            return;

        _colorLerpActive = true;
        CompositionTarget.Rendering += OnColorLerpTick;
    }

    private void StopColorLerp()
    {
        if (!_colorLerpActive)
            return;

        CompositionTarget.Rendering -= OnColorLerpTick;
        _colorLerpActive = false;
    }

    private void OnColorLerpTick(object? sender, EventArgs e)
    {
        bool anyMoving = false;
        const double factor = 0.14; // ~250ms smooth settle at 60Hz

        for (int i = 0; i < _currentColors.Length && i < _targetColors.Length; i++)
        {
            var cur = _currentColors[i];
            var tgt = _targetColors[i];
            if (cur == tgt)
                continue;

            byte nr = AlbumPaletteExtractor.LerpByte(cur.R, tgt.R, factor);
            byte ng = AlbumPaletteExtractor.LerpByte(cur.G, tgt.G, factor);
            byte nb = AlbumPaletteExtractor.LerpByte(cur.B, tgt.B, factor);
            var nextColor = Color.FromRgb(nr, ng, nb);
            if (nextColor != cur)
            {
                _currentColors[i] = nextColor;
                _barBrushes[i] = CreateFrozenBrush(nextColor);
            }
            if (nr != tgt.R || ng != tgt.G || nb != tgt.B)
                anyMoving = true;
        }

        InvalidateVisual();
        if (!anyMoving)
            StopColorLerp();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var levels = Levels;
        if (levels is null || levels.Length == 0 || ActualWidth <= 0 || ActualHeight <= 0)
            return;

        int count = levels.Length;
        double gap = 2.0;
        double barW = Math.Max(2.0, (ActualWidth - gap * (count - 1)) / count);
        bool usePalette = BarColors is { Count: > 0 };

        for (int i = 0; i < count; i++)
        {
            double norm = Math.Clamp(levels[i], 0.16f, 1.0f);
            double barH = Math.Max(3.0, ActualHeight * norm);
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
