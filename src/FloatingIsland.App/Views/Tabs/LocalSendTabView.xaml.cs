using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using FloatingIsland.App.ViewModels;
using FloatingIsland.Core.LocalSend;

namespace FloatingIsland.App.Views.Tabs;

public sealed class PeerEqualityConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length < 2 || values[0] is not LocalSendPeer rowPeer || values[1] is not LocalSendPeer selectedPeer)
            return false;

        return string.Equals(rowPeer.Fingerprint, selectedPeer.Fingerprint, StringComparison.OrdinalIgnoreCase);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public partial class LocalSendTabView : UserControl
{
    private LocalSendTabViewModel? _subscribedVm;

    public event Action<bool>? InternalDragStateChanged;
    public event Action<bool>? PopupMenuStateChanged;

    public LocalSendTabView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += (_, _) => AttachVm(DataContext as LocalSendTabViewModel);
        Unloaded += (_, _) => DetachVm();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        AttachVm(e.NewValue as LocalSendTabViewModel);
    }

    private void AttachVm(LocalSendTabViewModel? vm)
    {
        DetachVm();
        if (vm is not null)
        {
            _subscribedVm = vm;
            _subscribedVm.PeerPickerRequested += OpenPeerPicker;
        }
    }

    private void DetachVm()
    {
        if (_subscribedVm is not null)
        {
            _subscribedVm.PeerPickerRequested -= OpenPeerPicker;
            _subscribedVm = null;
        }
    }

    private void OpenPeerPicker(Action<LocalSendPeer> onPicked)
    {
        if (_subscribedVm is null || !IsVisible)
            return;

        var menu = new ContextMenu();
        menu.Opened += (_, _) => PopupMenuStateChanged?.Invoke(true);
        menu.Closed += (_, _) => PopupMenuStateChanged?.Invoke(false);

        foreach (var peer in _subscribedVm.Peers)
        {
            var mi = new MenuItem { Header = $"Gửi tới {peer.Alias} ({peer.IpAddress})", Tag = peer };
            mi.Click += (_, _) =>
            {
                if (mi.Tag is LocalSendPeer selected)
                    onPicked(selected);
            };
            menu.Items.Add(mi);
        }

        menu.PlacementTarget = this;
        menu.IsOpen = true;
    }

    private void PeerRow_Click(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is LocalSendTabViewModel vm &&
            sender is FrameworkElement fe &&
            fe.Tag is LocalSendPeer peer)
        {
            vm.SelectPeerCommand.Execute(peer);
            InternalDragStateChanged?.Invoke(false);
        }
    }
}
