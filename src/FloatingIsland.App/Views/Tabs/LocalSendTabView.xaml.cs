using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FloatingIsland.App.ViewModels;
using FloatingIsland.Core.LocalSend;

namespace FloatingIsland.App.Views.Tabs;

public partial class LocalSendTabView : UserControl
{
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

    private void TrayItem_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed &&
            sender is FrameworkElement fe &&
            fe.DataContext is FileTrayItem item)
        {
            var data = new DataObject(DataFormats.FileDrop, new[] { item.FullPath });
            DragDrop.DoDragDrop(fe, data, DragDropEffects.Copy);
        }
    }
}
