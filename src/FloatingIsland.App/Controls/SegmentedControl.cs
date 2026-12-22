using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace FloatingIsland.App.Controls;

public sealed record SegmentOption(string Label, object Value);

public sealed class SegmentedControl : ContentControl
{
    public static readonly DependencyProperty OptionsProperty =
        DependencyProperty.Register(nameof(Options), typeof(IReadOnlyList<SegmentOption>), typeof(SegmentedControl),
            new PropertyMetadata(Array.Empty<SegmentOption>(), OnStateChanged));

    public static readonly DependencyProperty SelectedValueProperty =
        DependencyProperty.Register(nameof(SelectedValue), typeof(object), typeof(SegmentedControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnStateChanged));

    private static readonly SolidColorBrush TrackBg = CreateFrozen(0x18, 0x18, 0x1E);
    private static readonly SolidColorBrush TrackRim = CreateFrozen(0x14, 0xFF, 0xFF, 0xFF);
    private static readonly SolidColorBrush ActiveBg = CreateFrozen(0x36, 0x36, 0x3F);
    private static readonly SolidColorBrush HoverBg = CreateFrozen(0x23, 0x23, 0x2C);
    private static readonly SolidColorBrush ActiveFg = CreateFrozen(0xF4, 0xF4, 0xF7);
    private static readonly SolidColorBrush IdleFg = CreateFrozen(0x9A, 0x9A, 0xA8);

    private readonly UniformGrid _grid;
    private readonly Border _rootBorder;

    public IReadOnlyList<SegmentOption> Options
    {
        get => (IReadOnlyList<SegmentOption>)GetValue(OptionsProperty);
        set => SetValue(OptionsProperty, value);
    }

    public object? SelectedValue
    {
        get => GetValue(SelectedValueProperty);
        set => SetValue(SelectedValueProperty, value);
    }

    public SegmentedControl()
    {
        FocusVisualStyle = null;
        Background = Brushes.Transparent;
        BorderThickness = new Thickness(0);
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Center;

        _grid = new UniformGrid { Rows = 1, VerticalAlignment = VerticalAlignment.Center };
        _rootBorder = new Border
        {
            Height = 32,
            Background = TrackBg,
            BorderBrush = TrackRim,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(3),
            SnapsToDevicePixels = true,
            UseLayoutRounding = true,
            Child = _grid
        };

        Content = _rootBorder;
        Loaded += (_, _) => RebuildItems();
    }

    private static void OnStateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SegmentedControl sc)
            sc.RebuildItems();
    }

    private void RebuildItems()
    {
        _grid.Children.Clear();
        var options = Options;
        if (options is null || options.Count == 0)
        {
            _grid.Columns = 1;
            return;
        }

        _grid.Columns = options.Count;
        var font = Application.Current?.TryFindResource("AppFontFamily") as FontFamily;

        foreach (var opt in options)
        {
            bool isSelected = Equals(opt.Value, SelectedValue);
            var text = new TextBlock
            {
                Text = opt.Label,
                FontSize = 11.5,
                FontWeight = isSelected ? FontWeights.SemiBold : FontWeights.Medium,
                Foreground = isSelected ? ActiveFg : IdleFg,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            if (font is not null)
                text.FontFamily = font;

            var bd = new Border
            {
                Height = 24,
                Background = isSelected ? ActiveBg : Brushes.Transparent,
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12, 0, 12, 0),
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                Child = text
            };

            if (!isSelected)
            {
                bd.MouseEnter += (_, _) =>
                {
                    bd.Background = HoverBg;
                    text.Foreground = ActiveFg;
                };
                bd.MouseLeave += (_, _) =>
                {
                    bd.Background = Brushes.Transparent;
                    text.Foreground = IdleFg;
                };
            }

            var captured = opt.Value;
            bd.MouseLeftButtonUp += (_, _) => SetCurrentValue(SelectedValueProperty, captured);
            _grid.Children.Add(bd);
        }
    }

    private static SolidColorBrush CreateFrozen(byte r, byte g, byte b) => CreateFrozen(0xFF, r, g, b);
    private static SolidColorBrush CreateFrozen(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}
