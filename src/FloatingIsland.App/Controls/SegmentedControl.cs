using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace FloatingIsland.App.Controls;

public sealed record SegmentOption(string Label, object Value);

public sealed class SegmentedControl : Control
{
    public static readonly DependencyProperty OptionsProperty =
        DependencyProperty.Register(nameof(Options), typeof(IReadOnlyList<SegmentOption>), typeof(SegmentedControl),
            new PropertyMetadata(Array.Empty<SegmentOption>(), OnStateChanged));

    public static readonly DependencyProperty SelectedValueProperty =
        DependencyProperty.Register(nameof(SelectedValue), typeof(object), typeof(SegmentedControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnStateChanged));

    private static readonly SolidColorBrush TrackBg = CreateFrozen(0x14, 0x14, 0x1A);
    private static readonly SolidColorBrush TrackRim = CreateFrozen(0x12, 0xFF, 0xFF, 0xFF);
    private static readonly SolidColorBrush ActiveBg = CreateFrozen(0x26, 0x28, 0x36);
    private static readonly SolidColorBrush ActiveFg = CreateFrozen(0xF4, 0xF4, 0xF7);
    private static readonly SolidColorBrush IdleFg = CreateFrozen(0x9A, 0x9A, 0xA8);

    private UniformGrid? _grid;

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
        Loaded += (_, _) => RebuildItems();
    }

    private static void OnStateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SegmentedControl sc)
            sc.RebuildItems();
    }

    private void RebuildItems()
    {
        var options = Options ?? Array.Empty<SegmentOption>();
        if (_grid is null)
        {
            _grid = new UniformGrid { Rows = 1 };
            var root = new Border
            {
                Background = TrackBg,
                BorderBrush = TrackRim,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(3),
                Child = _grid
            };
            var template = new ControlTemplate(typeof(SegmentedControl));
            var host = new FrameworkElementFactory(typeof(ContentPresenter));
            host.SetValue(ContentPresenter.ContentProperty, root);
            template.VisualTree = host;
            Template = template;
        }

        _grid.Children.Clear();
        _grid.Columns = Math.Max(1, options.Count);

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
                VerticalAlignment = VerticalAlignment.Center
            };
            if (font is not null)
                text.FontFamily = font;

            var bd = new Border
            {
                Background = isSelected ? ActiveBg : Brushes.Transparent,
                CornerRadius = new CornerRadius(6.5),
                Padding = new Thickness(12, 5, 12, 5),
                Cursor = Cursors.Hand,
                Child = text
            };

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
