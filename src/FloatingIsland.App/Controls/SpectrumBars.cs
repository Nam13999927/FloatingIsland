using System.Windows;
using System.Windows.Media;

namespace FloatingIsland.App.Controls;

public sealed class SpectrumBars : FrameworkElement
{
    public static readonly DependencyProperty LevelsProperty =
        DependencyProperty.Register(nameof(Levels), typeof(float[]), typeof(SpectrumBars),
            new FrameworkPropertyMetadata(new[] { 0.2f, 0.4f, 0.7f, 0.45f, 0.25f }, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BarBrushProperty =
        DependencyProperty.Register(nameof(BarBrush), typeof(Brush), typeof(SpectrumBars),
            new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E)), FrameworkPropertyMetadataOptions.AffectsRender));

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

    protected override void OnRender(DrawingContext dc)
    {
        var levels = Levels;
        if (levels is null || levels.Length == 0 || ActualWidth <= 0 || ActualHeight <= 0)
            return;

        int count = levels.Length;
        double gap = 2.0;
        double barW = Math.Max(2.0, (ActualWidth - gap * (count - 1)) / count);

        for (int i = 0; i < count; i++)
        {
            double norm = Math.Clamp(levels[i], 0.12f, 1.0f);
            double barH = Math.Max(3.0, ActualHeight * norm);
            double x = i * (barW + gap);
            double y = (ActualHeight - barH) / 2.0;

            dc.DrawRoundedRectangle(BarBrush, null, new Rect(x, y, barW, barH), barW / 2.0, barW / 2.0);
        }
    }
}
