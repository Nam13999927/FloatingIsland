using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace FloatingIsland.App.Controls;

public sealed class AccessibleGrid : Grid
{
    public static readonly DependencyProperty ControlTypeProperty = DependencyProperty.Register(
        nameof(ControlType),
        typeof(AutomationControlType),
        typeof(AccessibleGrid),
        new PropertyMetadata(AutomationControlType.Group));

    public AutomationControlType ControlType
    {
        get => (AutomationControlType)GetValue(ControlTypeProperty);
        set => SetValue(ControlTypeProperty, value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new AccessibleGridAutomationPeer(this);

    private sealed class AccessibleGridAutomationPeer : FrameworkElementAutomationPeer
    {
        private readonly AccessibleGrid _owner;

        public AccessibleGridAutomationPeer(AccessibleGrid owner) : base(owner)
        {
            _owner = owner;
        }

        protected override AutomationControlType GetAutomationControlTypeCore() => _owner.ControlType;

        protected override bool IsControlElementCore() => true;

        protected override bool IsContentElementCore() => true;
    }
}

public sealed class AccessibleBorder : Border
{
    public static readonly DependencyProperty ControlTypeProperty = DependencyProperty.Register(
        nameof(ControlType),
        typeof(AutomationControlType),
        typeof(AccessibleBorder),
        new PropertyMetadata(AutomationControlType.ListItem));

    public AutomationControlType ControlType
    {
        get => (AutomationControlType)GetValue(ControlTypeProperty);
        set => SetValue(ControlTypeProperty, value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new AccessibleBorderAutomationPeer(this);

    private sealed class AccessibleBorderAutomationPeer : FrameworkElementAutomationPeer
    {
        private readonly AccessibleBorder _owner;

        public AccessibleBorderAutomationPeer(AccessibleBorder owner) : base(owner)
        {
            _owner = owner;
        }

        protected override AutomationControlType GetAutomationControlTypeCore() => _owner.ControlType;

        protected override bool IsControlElementCore() => true;

        protected override bool IsContentElementCore() => true;
    }
}
