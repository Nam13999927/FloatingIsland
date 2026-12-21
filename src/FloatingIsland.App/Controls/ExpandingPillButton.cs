using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace FloatingIsland.App.Controls;

public sealed class ExpandingPillButton : Button
{
    public static readonly DependencyProperty IconGeometryProperty =
        DependencyProperty.Register(nameof(IconGeometry), typeof(Geometry), typeof(ExpandingPillButton));

    public static readonly DependencyProperty LabelProperty =
        DependencyProperty.Register(nameof(Label), typeof(string), typeof(ExpandingPillButton), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty IsActiveProperty =
        DependencyProperty.Register(nameof(IsActive), typeof(bool), typeof(ExpandingPillButton), new PropertyMetadata(false, OnVisualStateChanged));

    public static readonly DependencyProperty ExpandedWidthProperty =
        DependencyProperty.Register(nameof(ExpandedWidth), typeof(double), typeof(ExpandingPillButton), new PropertyMetadata(96.0));

    private Border? _rootBorder;
    private TextBlock? _labelBlock;
    private Path? _iconPath;

    public Geometry? IconGeometry
    {
        get => (Geometry?)GetValue(IconGeometryProperty);
        set => SetValue(IconGeometryProperty, value);
    }

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    public double ExpandedWidth
    {
        get => (double)GetValue(ExpandedWidthProperty);
        set => SetValue(ExpandedWidthProperty, value);
    }

    public ExpandingPillButton()
    {
        Height = 30;
        Width = 30;
        Cursor = Cursors.Hand;
        FocusVisualStyle = null;
        Background = Brushes.Transparent;
        BorderThickness = new Thickness(0);
        Loaded += (_, _) => BuildVisualTree();
        MouseEnter += (_, _) => AnimateWidth(true);
        MouseLeave += (_, _) => AnimateWidth(false);
    }

    private static void OnVisualStateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ExpandingPillButton btn)
            btn.UpdateColors();
    }

    private void BuildVisualTree()
    {
        if (_rootBorder is not null)
            return;

        _iconPath = new Path
        {
            Data = IconGeometry,
            Width = 14,
            Height = 14,
            StrokeThickness = 1.75,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Fill = Brushes.Transparent,
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center
        };

        _labelBlock = new TextBlock
        {
            Text = Label,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(6, 0, 2, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0,
            Visibility = Visibility.Collapsed
        };
        if (Application.Current.TryFindResource("AppFontFamily") is FontFamily ff)
            _labelBlock.FontFamily = ff;

        var stack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(7, 0, 7, 0)
        };
        stack.Children.Add(_iconPath);
        stack.Children.Add(_labelBlock);

        _rootBorder = new Border
        {
            CornerRadius = new CornerRadius(15),
            BorderThickness = new Thickness(1),
            Child = stack
        };

        var template = new ControlTemplate(typeof(ExpandingPillButton));
        Content = _rootBorder;
        template.VisualTree = new FrameworkElementFactory(typeof(ContentPresenter));
        Template = template;

        UpdateColors();
    }

    private void UpdateColors()
    {
        if (_rootBorder is null || _iconPath is null || _labelBlock is null)
            return;

        var activeBg = new SolidColorBrush(Color.FromRgb(0x23, 0x23, 0x2B));
        var idleBg = new SolidColorBrush(Color.FromRgb(0x17, 0x17, 0x1C));
        var border = new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF));
        var primary = new SolidColorBrush(Color.FromRgb(0xF4, 0xF4, 0xF7));
        var muted = new SolidColorBrush(Color.FromRgb(0x98, 0x98, 0xA6));

        _rootBorder.Background = IsActive ? activeBg : idleBg;
        _rootBorder.BorderBrush = border;
        _iconPath.Stroke = IsActive ? primary : muted;
        _labelBlock.Foreground = primary;
    }

    private void AnimateWidth(bool expand)
    {
        if (_labelBlock is null)
            return;

        double targetW = 30.0;
        if (expand && !string.IsNullOrWhiteSpace(Label))
        {
            _labelBlock.Visibility = Visibility.Visible;
            targetW = Math.Max(ExpandedWidth, 34 + Label.Length * 6.5);
        }
        else
        {
            _labelBlock.Visibility = Visibility.Collapsed;
        }

        var anim = new DoubleAnimation(targetW, TimeSpan.FromMilliseconds(190))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        BeginAnimation(WidthProperty, anim);

        var opAnim = new DoubleAnimation(expand ? 1.0 : 0.0, TimeSpan.FromMilliseconds(150));
        _labelBlock.BeginAnimation(OpacityProperty, opAnim);
    }
}
