using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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

    private async void ContextSendLocalSend_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ClipboardTabViewModel vm ||
            sender is not MenuItem { Tag: ClipboardItemViewModel item })
        {
            return;
        }

        try
        {
            if (vm.Peers.Count == 1)
            {
                await vm.SendItemToPeerAsync(item, vm.Peers[0]);
            }
            else if (vm.Peers.Count == 0)
            {
                vm.ShowBanner("No LocalSend devices");
            }
        }
        catch (Exception ex)
        {
            vm.ShowBanner($"Send failed: {ex.Message}");
        }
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
        if (sender is ContextMenu cm)
        {
            cm.ClearValue(ContextMenu.PlacementProperty);
            cm.ClearValue(ContextMenu.PlacementTargetProperty);
        }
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

        if (cm.Items.OfType<MenuItem>().FirstOrDefault(m => m.Name == "PinMenuItem") is { } pinMi)
            pinMi.Header = item.IsPinned ? "Unpin" : "Pin";

        if (cm.Items.OfType<MenuItem>().FirstOrDefault(m => m.Name == "MoveFolderMenu") is { } moveMenu)
        {
            moveMenu.Items.Clear();
            var noneMi = new MenuItem { Header = "(No folder)" };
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

        if (cm.Items.OfType<MenuItem>().FirstOrDefault(m => m.Name == "SendLocalSendMenu") is { } sendMenu)
        {
            sendMenu.Items.Clear();
            if (vm.Peers.Count > 1)
            {
                foreach (var peer in vm.Peers)
                {
                    var selected = peer;
                    var mi = new MenuItem { Header = $"Send to {selected.Alias} ({selected.IpAddress})", Tag = selected };
                    mi.Click += async (_, _) =>
                    {
                        try { await vm.SendItemToPeerAsync(item, selected); }
                        catch (Exception ex) { vm.ShowBanner($"Send failed: {ex.Message}"); }
                    };
                    sendMenu.Items.Add(mi);
                }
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

    private void RowMoreButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn)
            return;

        DependencyObject? cur = btn;
        Border? rowCard = null;
        while (cur is not null)
        {
            if (cur is Border b && b.Name == "RowCard")
            {
                rowCard = b;
                break;
            }
            cur = VisualTreeHelper.GetParent(cur);
        }

        if (rowCard?.ContextMenu is { } menu)
        {
            menu.PlacementTarget = btn;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
        e.Handled = true;
    }

    private void Item_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not Border rowCard || rowCard.DataContext is not ClipboardItemViewModel item)
            return;

        if (DataContext is not ClipboardTabViewModel vm)
            return;

        if (e.Key == Key.Enter)
        {
            if (IsInsideButton(e.OriginalSource as DependencyObject))
                return;

            vm.CopyItemCommand.Execute(item);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Apps || (e.Key == Key.F10 && (Keyboard.Modifiers & ModifierKeys.Shift) != 0))
        {
            if (rowCard.ContextMenu is { } menu)
            {
                menu.PlacementTarget = rowCard;
                menu.Placement = PlacementMode.Bottom;
                menu.IsOpen = true;
                e.Handled = true;
            }
            return;
        }

        if (e.Key is Key.Up or Key.Down)
        {
            int index = vm.Items.IndexOf(item);
            int targetIndex = e.Key == Key.Up ? index - 1 : index + 1;
            if (targetIndex >= 0 && targetIndex < vm.Items.Count)
            {
                if (ClipboardItemsControl.ItemContainerGenerator.ContainerFromIndex(targetIndex) is DependencyObject container &&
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
}
