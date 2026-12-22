using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FloatingIsland.App.ViewModels;
using FloatingIsland.Core.LocalSend;

namespace FloatingIsland.App.Views.Tabs;

public partial class ClipboardTabView : UserControl
{
    private Point? _dragStartPoint;
    private ClipboardItemViewModel? _pressedItem;
    private bool _didDrag;

    public event Action<bool>? InternalDragStateChanged;
    public event Action<bool>? PopupMenuStateChanged;

    public ClipboardTabView()
    {
        InitializeComponent();
    }

    private void NewFolderBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not ClipboardTabViewModel vm)
            return;

        if (e.Key == Key.Enter)
        {
            vm.ConfirmAddFolderCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            vm.ToggleAddFolderCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void Item_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (IsInsideButton(e.OriginalSource as DependencyObject))
        {
            _dragStartPoint = null;
            _pressedItem = null;
            return;
        }

        _didDrag = false;
        _dragStartPoint = e.GetPosition(this);
        _pressedItem = (sender as FrameworkElement)?.DataContext as ClipboardItemViewModel;
    }

    private void Item_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragStartPoint is null || _pressedItem is null)
            return;

        var current = e.GetPosition(this);
        var diff = current - _dragStartPoint.Value;
        if (Math.Abs(diff.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(diff.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        if (DataContext is not ClipboardTabViewModel vm || sender is not FrameworkElement fe)
            return;

        var data = vm.PrepareDragDataObject(_pressedItem);
        if (data is null)
            return;

        _didDrag = true;
        InternalDragStateChanged?.Invoke(true);
        try
        {
            DragDrop.DoDragDrop(fe, data, DragDropEffects.Copy);
        }
        finally
        {
            InternalDragStateChanged?.Invoke(false);
            _dragStartPoint = null;
            _pressedItem = null;
        }
    }

    private void Item_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (IsInsideButton(e.OriginalSource as DependencyObject))
            return;

        if (!_didDrag && _pressedItem is not null && DataContext is ClipboardTabViewModel vm)
        {
            vm.CopyItemCommand.Execute(_pressedItem);
        }

        _dragStartPoint = null;
        _pressedItem = null;
        _didDrag = false;
    }

    private async void SendLocalSendButton_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ClipboardTabViewModel vm ||
            sender is not Button btn ||
            btn.Tag is not ClipboardItemViewModel item)
        {
            return;
        }

        e.Handled = true;
        if (vm.Peers.Count == 1)
        {
            await vm.SendItemToPeerAsync(item, vm.Peers[0]);
            return;
        }

        if (vm.Peers.Count == 0)
        {
            vm.ShowBanner("Chưa thấy thiết bị LocalSend trên LAN.");
            return;
        }

        var menu = new ContextMenu();
        menu.Opened += (_, _) => PopupMenuStateChanged?.Invoke(true);
        menu.Closed += (_, _) => PopupMenuStateChanged?.Invoke(false);
        foreach (var peer in vm.Peers)
        {
            var mi = new MenuItem { Header = $"Gửi tới {peer.Alias} ({peer.IpAddress})", Tag = peer };
            mi.Click += async (_, _) =>
            {
                if (mi.Tag is LocalSendPeer selected)
                    await vm.SendItemToPeerAsync(item, selected);
            };
            menu.Items.Add(mi);
        }
        menu.PlacementTarget = btn;
        menu.IsOpen = true;
    }

    private void DeleteFolderMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is ClipboardTabViewModel vm &&
            sender is MenuItem mi &&
            mi.Tag is string folderKey)
        {
            vm.DeleteFolderCommand.Execute(folderKey);
        }
    }

    private void FolderContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        PopupMenuStateChanged?.Invoke(true);
    }

    private void AnyContextMenu_Closed(object sender, RoutedEventArgs e)
    {
        PopupMenuStateChanged?.Invoke(false);
    }

    private void ItemContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        PopupMenuStateChanged?.Invoke(true);
        if (DataContext is not ClipboardTabViewModel vm ||
            sender is not ContextMenu cm ||
            cm.Tag is not ClipboardItemViewModel item)
        {
            return;
        }

        if (cm.Items.OfType<MenuItem>().FirstOrDefault(m => m.Name == "MoveFolderMenu") is { } moveMenu)
        {
            moveMenu.Items.Clear();
            var noneMi = new MenuItem { Header = "(Không thuộc thư mục)" };
            noneMi.Click += (_, _) => vm.MoveItemToFolder(item, null);
            moveMenu.Items.Add(noneMi);

            foreach (var folder in vm.CustomFolders)
            {
                var f = folder;
                var mi = new MenuItem { Header = f };
                mi.Click += (_, _) => vm.MoveItemToFolder(item, f);
                moveMenu.Items.Add(mi);
            }
        }
    }

    private void ContextCopy_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is ClipboardTabViewModel vm && sender is MenuItem { Tag: ClipboardItemViewModel item })
            vm.CopyItemCommand.Execute(item);
    }

    private void ContextPin_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is ClipboardTabViewModel vm && sender is MenuItem { Tag: ClipboardItemViewModel item })
            vm.TogglePinCommand.Execute(item);
    }

    private void ContextDelete_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is ClipboardTabViewModel vm && sender is MenuItem { Tag: ClipboardItemViewModel item })
            vm.DeleteItemCommand.Execute(item);
    }

    private static bool IsInsideButton(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is Button)
                return true;
            source = VisualTreeHelper.GetParent(source);
        }
        return false;
    }
}
