using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using FloatingIsland.Core.Theme;
using FloatingIsland.Core.UI;

namespace FloatingIsland.App.Controls;

public sealed record SegmentOption(string Label, object Value);

public sealed class SegmentedControl : ContentControl
{
    public static readonly DependencyProperty OptionsProperty =
        DependencyProperty.Register(nameof(Options), typeof(IReadOnlyList<SegmentOption>), typeof(SegmentedControl),
            new PropertyMetadata(Array.Empty<SegmentOption>(), OnOptionsChanged));

    public static readonly DependencyProperty SelectedValueProperty =
        DependencyProperty.Register(nameof(SelectedValue), typeof(object), typeof(SegmentedControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectedValueChanged));

    private readonly string _groupName = $"Seg_{Guid.NewGuid():N}";
    private readonly UniformGrid _grid;
    private readonly Border _rootBorder;
    private readonly List<RadioButton> _items = new();
    private bool _isSyncingSelection;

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
        IsTabStop = false;
        Focusable = false;
        Background = Brushes.Transparent;
        BorderThickness = new Thickness(0);
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Center;

        _grid = new UniformGrid { Rows = 1, VerticalAlignment = VerticalAlignment.Center };
        KeyboardNavigation.SetTabNavigation(_grid, KeyboardNavigationMode.Once);
        KeyboardNavigation.SetDirectionalNavigation(_grid, KeyboardNavigationMode.Contained);

        _rootBorder = new Border
        {
            Height = 32,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(4),
            SnapsToDevicePixels = true,
            UseLayoutRounding = true,
            Child = _grid
        };
        _rootBorder.SetResourceReference(Border.BackgroundProperty, "NavTrackBgBrush");

        Content = _rootBorder;
        PreviewKeyDown += OnSegmentedPreviewKeyDown;
        Loaded += (_, _) => RebuildItems();
    }

    protected override AutomationPeer OnCreateAutomationPeer() =>
        new SegmentedControlAutomationPeer(this);

    private sealed class SegmentedControlAutomationPeer : FrameworkElementAutomationPeer
    {
        public SegmentedControlAutomationPeer(SegmentedControl owner) : base(owner) { }

        protected override AutomationControlType GetAutomationControlTypeCore() =>
            AutomationControlType.Group;

        protected override bool IsControlElementCore() => true;

        protected override bool IsContentElementCore() => true;
    }

    private static void OnOptionsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SegmentedControl sc)
            sc.RebuildItems();
    }

    private static void OnSelectedValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SegmentedControl sc)
            sc.SyncSelectionVisuals();
    }

    private void RebuildItems()
    {
        _grid.Children.Clear();
        _items.Clear();

        var options = Options;
        if (options is null || options.Count == 0)
        {
            _grid.Columns = 1;
            return;
        }

        _grid.Columns = options.Count;
        var font = Application.Current?.TryFindResource("AppFontFamily") as FontFamily;
        var focusVisual = Application.Current?.TryFindResource("PillFocusVisualStyle") as Style;

        foreach (var opt in options)
        {
            var rb = new RadioButton
            {
                GroupName = _groupName,
                Content = opt.Label,
                Tag = opt.Value,
                IsChecked = Equals(opt.Value, SelectedValue),
                Height = 24,
                Padding = new Thickness(12, 0, 12, 0),
                FontSize = 12,
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Template = BuildSegmentTemplate()
            };
            if (font is not null)
                rb.FontFamily = font;
            if (focusVisual is not null)
                rb.FocusVisualStyle = focusVisual;

            AutomationProperties.SetName(rb, opt.Label);

            rb.Checked += OnSegmentChecked;
            _items.Add(rb);
            _grid.Children.Add(rb);
        }

        SyncSelectionVisuals();
    }

    private void SyncSelectionVisuals()
    {
        if (_items.Count == 0)
            return;

        _isSyncingSelection = true;
        try
        {
            var selected = SelectedValue;
            int checkedIndex = -1;
            for (int i = 0; i < _items.Count; i++)
            {
                var rb = _items[i];
                bool shouldCheck = Equals(rb.Tag, selected);
                if (rb.IsChecked != shouldCheck)
                    rb.IsChecked = shouldCheck;
                if (shouldCheck)
                    checkedIndex = i;
            }

            int tabStopIndex = checkedIndex >= 0 ? checkedIndex : 0;
            for (int i = 0; i < _items.Count; i++)
                _items[i].IsTabStop = i == tabStopIndex;
        }
        finally
        {
            _isSyncingSelection = false;
        }
    }

    private void OnSegmentChecked(object sender, RoutedEventArgs e)
    {
        if (_isSyncingSelection || sender is not RadioButton rb)
            return;

        SetCurrentValue(SelectedValueProperty, rb.Tag);
    }

    private void OnSegmentedPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_items.Count == 0)
            return;

        SegmentNavigationKey? navKey = e.Key switch
        {
            Key.Left => SegmentNavigationKey.Previous,
            Key.Right => SegmentNavigationKey.Next,
            Key.Home => SegmentNavigationKey.First,
            Key.End => SegmentNavigationKey.Last,
            _ => null
        };

        if (navKey is null)
            return;

        int currentIndex = _items.FindIndex(rb => rb.IsKeyboardFocused);
        if (currentIndex < 0)
            currentIndex = _items.FindIndex(rb => rb.IsChecked == true);

        int nextIndex = SegmentedNavigationMath.ResolveNextIndex(currentIndex, _items.Count, navKey.Value);
        if (nextIndex < 0 || nextIndex >= _items.Count)
            return;

        var target = _items[nextIndex];
        target.IsChecked = true;
        target.Focus();
        e.Handled = true;
    }

    private static ControlTemplate BuildSegmentTemplate()
    {
        var template = new ControlTemplate(typeof(RadioButton));

        var borderFactory = new FrameworkElementFactory(typeof(GlassBorder)) { Name = "SegBd" };
        borderFactory.SetValue(GlassBorder.VariantProperty, GlassSurfaceVariant.Segment);
        borderFactory.SetValue(Border.HeightProperty, 24.0);
        borderFactory.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
        borderFactory.SetValue(Border.PaddingProperty, new Thickness(12, 0, 12, 0));
        borderFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

        var textFactory = new FrameworkElementFactory(typeof(TextBlock)) { Name = "SegTxt" };
        textFactory.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(ContentControl.Content))
        {
            RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
        });
        textFactory.SetBinding(TextBlock.FontFamilyProperty, new System.Windows.Data.Binding(nameof(Control.FontFamily))
        {
            RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
        });
        textFactory.SetValue(TextBlock.FontSizeProperty, 12.0);
        textFactory.SetValue(TextBlock.FontWeightProperty, FontWeights.Medium);
        textFactory.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        textFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        textFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        textFactory.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);

        borderFactory.AppendChild(textFactory);
        template.VisualTree = borderFactory;

        var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("CardHoverBgBrush"), "SegBd"));
        hoverTrigger.Setters.Add(new Setter(TextBlock.ForegroundProperty, new DynamicResourceExtension("TextPrimaryBrush"), "SegTxt"));
        template.Triggers.Add(hoverTrigger);

        var checkedTrigger = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
        checkedTrigger.Setters.Add(new Setter(GlassBorder.IsActiveSurfaceProperty, true, "SegBd"));
        checkedTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("NavActiveBgBrush"), "SegBd"));
        checkedTrigger.Setters.Add(new Setter(TextBlock.ForegroundProperty, new DynamicResourceExtension("SelectionFgBrush"), "SegTxt"));
        checkedTrigger.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.SemiBold, "SegTxt"));
        template.Triggers.Add(checkedTrigger);

        return template;
    }
}
