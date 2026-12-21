using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FloatingIsland.App.ViewModels;
using FloatingIsland.Core.LocalSend;

namespace FloatingIsland.App.Views.Tabs;

public partial class LocalSendTabView : UserControl
{
    private Point? _dragStartPoint;

    public event Action<bool>? InternalDragStateChanged;

    public LocalSendTabView()
    {
        InitializeComponent();
    }

    private void FileTray_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void FileTray_Drop(object sender, DragEventArgs e)
    {
        if (DataContext is LocalSendTabViewModel vm &&
            e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            vm.AddPathsToTray(files);
        }
        e.Handled = true;
    }

    private void TrayItem_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (IsInsideButton(e.OriginalSource as DependencyObject))
        {
            _dragStartPoint = null;
            return;
        }
        _dragStartPoint = e.GetPosition(this);
    }

    private void TrayItem_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragStartPoint is null)
            return;

        var currentPos = e.GetPosition(this);
        var diff = currentPos - _dragStartPoint.Value;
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
