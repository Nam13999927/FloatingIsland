using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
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

    private void PeerContextMenu_Closed(object sender, RoutedEventArgs e)
    {
        if (sender is ContextMenu cm)
        {
            cm.ClearValue(ContextMenu.PlacementProperty);
            cm.ClearValue(ContextMenu.PlacementTargetProperty);
        }
        PopupMenuStateChanged?.Invoke(false);
    }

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
        if (IsInsideButton(e.OriginalSource as DependencyObject))
            return;

        if (DataContext is LocalSendTabViewModel vm &&
            sender is FrameworkElement fe &&
            fe.Tag is LocalSendPeer peer)
        {
            vm.SelectPeerCommand.Execute(peer);
            InternalDragStateChanged?.Invoke(false);
        }
    }

    private void PeerMoreButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn)
            return;

        DependencyObject? cur = btn;
        Border? peerRow = null;
        while (cur is not null)
        {
            if (cur is Border b && b.Name == "PeerRow")
            {
                peerRow = b;
                break;
            }
            cur = VisualTreeHelper.GetParent(cur);
        }

        if (peerRow?.ContextMenu is { } menu)
        {
            menu.PlacementTarget = btn;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
        e.Handled = true;
    }

    private static bool IsInsideButton(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is System.Windows.Controls.Primitives.ButtonBase)
                return true;
            source = VisualTreeHelper.GetParent(source);
        }
        return false;
    }

    private void PeerRow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not Border peerRow || peerRow.Tag is not LocalSendPeer peer)
            return;

        if (DataContext is not LocalSendTabViewModel vm)
            return;

        if (e.Key == Key.Enter)
        {
            if (IsInsideButton(e.OriginalSource as DependencyObject))
                return;

            vm.SelectPeerCommand.Execute(peer);
            InternalDragStateChanged?.Invoke(false);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Apps || (e.Key == Key.F10 && (Keyboard.Modifiers & ModifierKeys.Shift) != 0))
        {
            if (peerRow.ContextMenu is { } menu)
            {
                menu.PlacementTarget = peerRow;
                menu.Placement = PlacementMode.Bottom;
                menu.IsOpen = true;
                e.Handled = true;
            }
            return;
        }

        if (e.Key is Key.Up or Key.Down)
        {
            int index = vm.Peers.IndexOf(peer);
            int targetIndex = e.Key == Key.Up ? index - 1 : index + 1;
            if (targetIndex >= 0 && targetIndex < vm.Peers.Count)
            {
                if (PeersItemsControl.ItemContainerGenerator.ContainerFromIndex(targetIndex) is DependencyObject container &&
                    FindFirstFocusableBorder(container) is { } nextRow)
                {
                    nextRow.Focus();
                    nextRow.BringIntoView();
                }
            }
            e.Handled = true;
        }
    }

    private static Border? FindFirstFocusableBorder(DependencyObject root)
    {
        if (root is Border b && b.Focusable)
            return b;

        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var found = FindFirstFocusableBorder(VisualTreeHelper.GetChild(root, i));
            if (found is not null)
                return found;
        }
        return null;
    }
}
