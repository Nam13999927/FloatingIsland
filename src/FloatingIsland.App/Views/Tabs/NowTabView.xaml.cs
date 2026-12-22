using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FloatingIsland.App.ViewModels;

namespace FloatingIsland.App.Views.Tabs;

public partial class NowTabView : UserControl
{
    private NowTabViewModel? _subscribedVm;

    public NowTabView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += (_, _) => AttachVm(DataContext as NowTabViewModel);
        Unloaded += (_, _) => DetachVm();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        AttachVm(e.NewValue as NowTabViewModel);
    }

    private void AttachVm(NowTabViewModel? vm)
    {
        DetachVm();
        if (vm is not null)
        {
            _subscribedVm = vm;
            _subscribedVm.PropertyChanged += OnVmPropertyChanged;
        }
    }

    private void DetachVm()
    {
        if (_subscribedVm is not null)
        {
            _subscribedVm.PropertyChanged -= OnVmPropertyChanged;
            _subscribedVm = null;
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(NowTabViewModel.ActiveLyricIndex) && _subscribedVm is not null)
        {
            ScrollLyricIntoCenter(_subscribedVm.ActiveLyricIndex);
        }
    }

    private void ScrollLyricIntoCenter(int index)
    {
        if (index < 0 || !LyricsScrollViewer.IsVisible)
            return;

        Dispatcher.BeginInvoke(() =>
        {
            var container = LyricsItemsControl.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement;
            if (container is null)
                return;

            try
            {
                var pos = container.TranslatePoint(new Point(0, 0), LyricsItemsControl);
                double marginTop = LyricsItemsControl.Margin.Top;
                double targetOffset = marginTop + pos.Y - (LyricsScrollViewer.ViewportHeight - container.ActualHeight) / 2.0;
                targetOffset = Math.Clamp(targetOffset, 0, LyricsScrollViewer.ScrollableHeight);
                LyricsScrollViewer.ScrollToVerticalOffset(targetOffset);
            }
            catch
            {
                // Ignore if container was unloaded mid-transition
            }
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void MediaHeader_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is NowTabViewModel vm)
            vm.FocusMediaAppCommand.Execute(null);
    }
}
