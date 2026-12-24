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

public sealed class PeerTrustBadgeConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length < 2 || values[0] is not LocalSendPeer peer || values[1] is not LocalSendTabViewModel vm)
            return string.Empty;
        return vm.GetPeerTrustState(peer).BadgeText;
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
            var mi = new MenuItem { Header = $"Send to {peer.Alias} ({peer.IpAddress})", Tag = peer };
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

    private void DropZone_DragEnter(object sender, DragEventArgs e) => UpdateDropZoneHighlight(e, entering: true);

    private void DropZone_DragOver(object sender, DragEventArgs e) => UpdateDropZoneHighlight(e, entering: true);

    private void DropZone_DragLeave(object sender, DragEventArgs e)
    {
        if (TryFindResource("DashedBorderBrush") is System.Windows.Media.Brush normal)
            SendDropRect.Stroke = normal;
    }

    private void DropZone_Drop(object sender, DragEventArgs e)
    {
        if (TryFindResource("DashedBorderBrush") is System.Windows.Media.Brush normal)
            SendDropRect.Stroke = normal;

        if (DataContext is LocalSendTabViewModel vm &&
            e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] files &&
            files.Length > 0)
        {
            vm.HandleDroppedFilesForSend(files);
        }
        e.Handled = true;
    }

    private void UpdateDropZoneHighlight(DragEventArgs e, bool entering)
    {
        bool hasFiles = e.Data.GetDataPresent(DataFormats.FileDrop);
        e.Effects = hasFiles ? DragDropEffects.Copy : DragDropEffects.None;
        if (entering && hasFiles && TryFindResource("AccentPrimaryBrush") is System.Windows.Media.Brush accent)
            SendDropRect.Stroke = accent;
        e.Handled = true;
    }

    private void PeerContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is ContextMenu menu &&
            DataContext is LocalSendTabViewModel vm &&
            (menu.PlacementTarget as FrameworkElement)?.Tag is LocalSendPeer peer)
        {
            var state = vm.GetPeerTrustState(peer);
            bool showAnyTrust = state.CanTrustFromTab || state.CanUntrustFromTab;
            foreach (var item in menu.Items)
            {
                if (item is FrameworkElement fe)
                {
                    if (fe.Name == "TrustSeparator")
                        fe.Visibility = showAnyTrust ? Visibility.Visible : Visibility.Collapsed;
                    else if (fe.Name == "TrustPeerMenuItem")
                        fe.Visibility = state.CanTrustFromTab ? Visibility.Visible : Visibility.Collapsed;
                    else if (fe.Name == "UntrustPeerMenuItem")
                        fe.Visibility = state.CanUntrustFromTab ? Visibility.Visible : Visibility.Collapsed;
                }
            }
        }
        PopupMenuStateChanged?.Invoke(true);
    }

    private void PeerContextMenu_Closed(object sender, RoutedEventArgs e) => PopupMenuStateChanged?.Invoke(false);

    private void ContextSendTray_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is LocalSendTabViewModel vm && sender is MenuItem { Tag: LocalSendPeer peer })
            vm.SendTrayToPeerCommand.Execute(peer);
    }

    private void ContextSendFolder_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is LocalSendTabViewModel vm && sender is MenuItem { Tag: LocalSendPeer peer })
            vm.SendFolderToPeerCommand.Execute(peer);
    }

    private void ContextTrustPeer_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is LocalSendTabViewModel vm && sender is MenuItem { Tag: LocalSendPeer peer })
            vm.TrustPeerCommand.Execute(peer);
    }

    private void ContextUntrustPeer_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is LocalSendTabViewModel vm && sender is MenuItem { Tag: LocalSendPeer peer })
            vm.UntrustPeerCommand.Execute(peer);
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
