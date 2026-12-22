using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FloatingIsland.App.ViewModels;
using FloatingIsland.Core.LocalSend;

namespace FloatingIsland.App.Views.Tabs;

public partial class FileTrayTabView : UserControl
{
    private Point? _dragStartPoint;
    private LocalSendTabViewModel? _subscribedVm;

    public event Action<bool>? InternalDragStateChanged;
    public event Action<bool>? PopupMenuStateChanged;

    public FileTrayTabView()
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

    private void Root_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Root_Drop(object sender, DragEventArgs e)
    {
        if (DataContext is LocalSendTabViewModel vm &&
            e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            vm.AddPathsToTray(files);
        }
        e.Handled = true;
    }

    private void TrayTile_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (IsInsideButton(e.OriginalSource as DependencyObject))
        {
            _dragStartPoint = null;
            return;
        }
        _dragStartPoint = e.GetPosition(this);
    }

    private void TrayTile_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragStartPoint is null)
            return;

        var diff = e.GetPosition(this) - _dragStartPoint.Value;
        if (Math.Abs(diff.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(diff.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        if (sender is FrameworkElement fe && fe.DataContext is FileTrayItem item)
        {
            var data = new DataObject(DataFormats.FileDrop, new[] { item.FullPath });
            InternalDragStateChanged?.Invoke(true);
            try
            {
                DragDrop.DoDragDrop(fe, data, DragDropEffects.Copy);
            }
            finally
            {
                InternalDragStateChanged?.Invoke(false);
                _dragStartPoint = null;
            }
        }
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
