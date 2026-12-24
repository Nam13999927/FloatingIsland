using System.ComponentModel;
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
    private Border? _track;
    private Ellipse? _thumb;
    private TranslateTransform? _thumbShift;
    private bool _subscribedSystemParams;

    public ModernToggleSwitch()
    {
        Width = 40;
        Height = 24;
        Cursor = Cursors.Hand;
        Background = Brushes.Transparent;
        BorderThickness = new Thickness(0);
        SetResourceReference(FocusVisualStyleProperty, "PillFocusVisualStyle");

        BuildVisualTree();

        Checked += (_, _) => AnimateState(isChecked: true, snap: false);
        Unchecked += (_, _) => AnimateState(isChecked: false, snap: false);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_subscribedSystemParams)
        {
            SystemParameters.StaticPropertyChanged += OnSystemParametersPropertyChanged;
            _subscribedSystemParams = true;
        }
        AnimateState(IsChecked == true, snap: true);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_subscribedSystemParams)
        {
            SystemParameters.StaticPropertyChanged -= OnSystemParametersPropertyChanged;
            _subscribedSystemParams = false;
        }
    }

    private void OnSystemParametersPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(SystemParameters.ClientAreaAnimation))
        {
            if (!Dispatcher.CheckAccess())
                Dispatcher.BeginInvoke(() => AnimateState(IsChecked == true, snap: true));
            else
                AnimateState(IsChecked == true, snap: true);
        }
    }

    private void BuildVisualTree()
    {
        _thumbShift = new TranslateTransform(0, 0);
        _thumb = new Ellipse
        {
            Width = 16,
            Height = 16,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(3, 0, 0, 0),
            RenderTransform = _thumbShift
        };
        _thumb.SetResourceReference(Shape.FillProperty, "ToggleThumbBrush");

        _track = new Border
        {
            Width = 40,
            Height = 24,
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            Child = _thumb
        };
        _track.SetResourceReference(Border.BorderBrushProperty, "HairlineBrush");
        _track.SetResourceReference(Border.BackgroundProperty, "ToggleTrackUncheckedBrush");

        Content = _track;
        var template = new ControlTemplate(typeof(ModernToggleSwitch));
        template.VisualTree = new FrameworkElementFactory(typeof(ContentPresenter));
        Template = template;
    }

    private void AnimateState(bool isChecked, bool snap)
    {
        if (_track is null || _thumbShift is null)
            return;

        _track.SetResourceReference(Border.BackgroundProperty, isChecked ? "ToggleTrackCheckedBrush" : "ToggleTrackUncheckedBrush");
        _thumb?.SetResourceReference(Shape.FillProperty, isChecked ? "AccentPrimaryFgBrush" : "ToggleThumbBrush");
        double targetX = isChecked ? 16.0 : 0.0;

        if (snap || !SystemParameters.ClientAreaAnimation)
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
}
