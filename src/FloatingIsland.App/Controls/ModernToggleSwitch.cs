using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace FloatingIsland.App.Controls;

public sealed class ModernToggleSwitch : ToggleButton
{
    private static readonly SolidColorBrush CheckedTrackBrush = CreateFrozen(0x4F, 0x7C, 0xFF);
    private static readonly SolidColorBrush UncheckedTrackBrush = CreateFrozen(0x2A, 0x2C, 0x36);
    private static readonly SolidColorBrush ThumbBrush = CreateFrozen(0xF4, 0xF4, 0xF7);

    private Border? _track;
    private TranslateTransform? _thumbShift;

    public ModernToggleSwitch()
    {
        Width = 38;
        Height = 21;
        Cursor = Cursors.Hand;
        FocusVisualStyle = null;
        Background = Brushes.Transparent;
        BorderThickness = new Thickness(0);

        BuildVisualTree();

        Checked += (_, _) => AnimateState(isChecked: true, snap: false);
        Unchecked += (_, _) => AnimateState(isChecked: false, snap: false);
        Loaded += (_, _) => AnimateState(IsChecked == true, snap: true);
    }

    private void BuildVisualTree()
    {
        _thumbShift = new TranslateTransform(0, 0);
        var thumb = new Ellipse
        {
            Width = 15,
            Height = 15,
            Fill = ThumbBrush,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(3, 0, 0, 0),
            RenderTransform = _thumbShift
        };

        _track = new Border
        {
            Width = 38,
            Height = 21,
            CornerRadius = new CornerRadius(10.5),
            Background = UncheckedTrackBrush,
            Child = thumb
        };

        Content = _track;
        var template = new ControlTemplate(typeof(ModernToggleSwitch));
        template.VisualTree = new FrameworkElementFactory(typeof(ContentPresenter));
        Template = template;
    }

    private void AnimateState(bool isChecked, bool snap)
    {
        if (_track is null || _thumbShift is null)
            return;

        _track.Background = isChecked ? CheckedTrackBrush : UncheckedTrackBrush;
        double targetX = isChecked ? 17.0 : 0.0;

        if (snap)
        {
            _thumbShift.BeginAnimation(TranslateTransform.XProperty, null);
            _thumbShift.X = targetX;
        }
        else
        {
            var anim = new DoubleAnimation(targetX, TimeSpan.FromMilliseconds(150))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            _thumbShift.BeginAnimation(TranslateTransform.XProperty, anim);
        }
    }

    private static SolidColorBrush CreateFrozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
