using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace FloatingIsland.App.Controls;

public sealed class ExpandingNavTabButton : Button
{
    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(ExpandingNavTabButton),
        new PropertyMetadata(string.Empty, OnVisualStatePropertyChanged));

    public static readonly DependencyProperty IconDataProperty = DependencyProperty.Register(
        nameof(IconData), typeof(Geometry), typeof(ExpandingNavTabButton),
        new PropertyMetadata(null, OnVisualStatePropertyChanged));

    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive), typeof(bool), typeof(ExpandingNavTabButton),
        new PropertyMetadata(false, OnVisualStatePropertyChanged));

    public static readonly DependencyProperty ShowBadgeDotProperty = DependencyProperty.Register(
        nameof(ShowBadgeDot), typeof(bool), typeof(ExpandingNavTabButton),
        new PropertyMetadata(false));

    public static readonly DependencyProperty BadgeDotBrushProperty = DependencyProperty.Register(
        nameof(BadgeDotBrush), typeof(Brush), typeof(ExpandingNavTabButton),
        new PropertyMetadata(null));

    private Border? _labelHost;
    private TextBlock? _labelText;
    private TranslateTransform? _labelSlide;
    private System.Windows.Shapes.Path? _iconPath;
    private Border? _pillBorder;
    private bool _hasSnappedInitial;

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public Geometry? IconData
    {
        get => (Geometry?)GetValue(IconDataProperty);
        set => SetValue(IconDataProperty, value);
    }

    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    public bool ShowBadgeDot
    {
        get => (bool)GetValue(ShowBadgeDotProperty);
        set => SetValue(ShowBadgeDotProperty, value);
    }

    public Brush? BadgeDotBrush
    {
        get => (Brush?)GetValue(BadgeDotBrushProperty);
        set => SetValue(BadgeDotBrushProperty, value);
    }

    static ExpandingNavTabButton()
    {
        DefaultStyleKeyProperty.OverrideMetadata(
            typeof(ExpandingNavTabButton),
            new FrameworkPropertyMetadata(typeof(ExpandingNavTabButton)));
    }

    public ExpandingNavTabButton()
    {
        Loaded += (_, _) =>
        {
            if (BadgeDotBrush is null && TryFindResource("DoneFgBrush") is Brush defaultDot)
                BadgeDotBrush = defaultDot;
            UpdateRevealState(snap: true);
            _hasSnappedInitial = true;
        };
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (BadgeDotBrush is null && TryFindResource("DoneFgBrush") is Brush defaultDot)
            BadgeDotBrush = defaultDot;
        _pillBorder = GetTemplateChild("PART_Pill") as Border;
        _iconPath = GetTemplateChild("PART_Icon") as System.Windows.Shapes.Path;
        _labelHost = GetTemplateChild("PART_LabelHost") as Border;
        _labelText = GetTemplateChild("PART_Label") as TextBlock;
        _labelSlide = GetTemplateChild("PART_LabelSlide") as TranslateTransform;
        UpdateRevealState(snap: true);
        _hasSnappedInitial = true;
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        UpdateHoverChrome();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        UpdateHoverChrome();
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == IsPressedProperty && _pillBorder is not null)
            _pillBorder.Opacity = IsPressed && !GlassButtonChrome.GetIsScopeEnabled(this) ? 0.82 : 1.0;
        else if (e.Property == GlassButtonChrome.IsScopeEnabledProperty ||
                 e.Property == GlassButtonChrome.IsInsideSelectionTrackProperty)
            UpdateHoverChrome();
    }

    private static void OnVisualStatePropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ExpandingNavTabButton btn)
        {
            btn.UpdateRevealState(snap: !btn._hasSnappedInitial);
            if (e.Property == IsActiveProperty)
            {
                LiquidGlassSelectionTrack.NotifySelectionChanged(btn);
                if (UIElementAutomationPeer.FromElement(btn) is ExpandingNavTabButtonAutomationPeer peer)
                    peer.RaiseSelectionChanged((bool)e.OldValue, (bool)e.NewValue);
            }
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() =>
        new ExpandingNavTabButtonAutomationPeer(this);

    private void TriggerAutomationSelect() => OnClick();

    private sealed class ExpandingNavTabButtonAutomationPeer : ButtonAutomationPeer, ISelectionItemProvider
    {
        private readonly ExpandingNavTabButton _owner;

        public ExpandingNavTabButtonAutomationPeer(ExpandingNavTabButton owner) : base(owner)
        {
            _owner = owner;
        }

        protected override AutomationControlType GetAutomationControlTypeCore() =>
            AutomationControlType.TabItem;

        protected override string GetNameCore()
        {
            if (!string.IsNullOrWhiteSpace(_owner.Label))
                return _owner.Label;

            var explicitName = AutomationProperties.GetName(_owner);
            if (!string.IsNullOrWhiteSpace(explicitName))
                return explicitName;

            return base.GetNameCore();
        }

        public override object? GetPattern(PatternInterface patternInterface)
        {
            if (patternInterface == PatternInterface.SelectionItem)
                return this;

            return base.GetPattern(patternInterface);
        }

        public bool IsSelected => _owner.IsActive;

        public IRawElementProviderSimple? SelectionContainer => null;

        public void AddToSelection() => _owner.TriggerAutomationSelect();

        public void RemoveFromSelection() { }

        public void Select() => _owner.TriggerAutomationSelect();

        public void RaiseSelectionChanged(bool oldValue, bool newValue)
        {
            if (oldValue != newValue)
            {
                RaisePropertyChangedEvent(
                    SelectionItemPatternIdentifiers.IsSelectedProperty,
                    oldValue,
                    newValue);
            }
        }
    }

    private void UpdateHoverChrome()
    {
        if (_iconPath is not null)
        {
            _iconPath.SetResourceReference(
                System.Windows.Shapes.Shape.StrokeProperty,
                IsActive ? "SelectionFgBrush" : IsMouseOver ? "TextPrimaryBrush" : "TextSecondaryBrush");
        }

        _labelText?.SetResourceReference(
            TextBlock.ForegroundProperty,
            IsActive ? "SelectionFgBrush" : "TextPrimaryBrush");

        if (_pillBorder is not null)
        {
            bool managedByTrack = GlassButtonChrome.GetIsScopeEnabled(this) &&
                                  GlassButtonChrome.GetIsInsideSelectionTrack(this);
            if (managedByTrack)
                _pillBorder.Background = Brushes.Transparent;
            else if (IsActive)
                _pillBorder.SetResourceReference(Border.BackgroundProperty, "NavActiveBgBrush");
            else if (IsMouseOver)
                _pillBorder.SetResourceReference(Border.BackgroundProperty, "NavHoverBgBrush");
            else
                _pillBorder.Background = Brushes.Transparent;

            _pillBorder.Opacity = IsPressed && !GlassButtonChrome.GetIsScopeEnabled(this) ? 0.82 : 1.0;
        }
    }

    private void UpdateRevealState(bool snap)
    {
        bool showIcon = IconData is not null;
        if (_iconPath is not null)
            _iconPath.Visibility = showIcon ? Visibility.Visible : Visibility.Collapsed;

        UpdateHoverChrome();

        if (_labelHost is null || _labelText is null)
            return;

        _labelText.Margin = showIcon ? new Thickness(8, 0, 4, 0) : new Thickness(4, 0, 4, 0);

        // Zero-shift Apple Tab Bar (Hướng A): only active tab shows label; hover never changes width.
        bool showLabel = IsActive && !string.IsNullOrEmpty(Label);
        double targetWidth = 0.0;
        if (showLabel)
        {
            _labelText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            targetWidth = Math.Ceiling(_labelText.DesiredSize.Width) + 0.5;
        }

        double targetOpacity = showLabel ? 1.0 : 0.0;
        double targetSlideX = showLabel ? 0.0 : -4.0;

        if (snap || !SystemParameters.ClientAreaAnimation)
        {
            _labelHost.BeginAnimation(WidthProperty, null);
            _labelHost.BeginAnimation(OpacityProperty, null);
            _labelHost.Width = targetWidth;
            _labelHost.Opacity = targetOpacity;
            if (_labelSlide is not null)
            {
                _labelSlide.BeginAnimation(TranslateTransform.XProperty, null);
                _labelSlide.X = targetSlideX;
            }
            return;
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var widthAnim = new DoubleAnimation(targetWidth, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease };
        var opacityAnim = new DoubleAnimation(targetOpacity, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease };

        _labelHost.BeginAnimation(WidthProperty, widthAnim, HandoffBehavior.SnapshotAndReplace);
        _labelHost.BeginAnimation(OpacityProperty, opacityAnim, HandoffBehavior.SnapshotAndReplace);
        if (_labelSlide is not null)
        {
            var slideAnim = new DoubleAnimation(targetSlideX, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease };
            _labelSlide.BeginAnimation(TranslateTransform.XProperty, slideAnim, HandoffBehavior.SnapshotAndReplace);
        }
    }
}
