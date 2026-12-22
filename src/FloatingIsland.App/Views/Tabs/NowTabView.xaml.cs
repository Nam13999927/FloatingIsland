using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FloatingIsland.App.ViewModels;

namespace FloatingIsland.App.Views.Tabs;

public partial class NowTabView : UserControl
{
    private NowTabViewModel? _subscribedVm;
    private double _targetLyricOffset;
    private bool _isSmoothScrolling;
    private TimeSpan _lastScrollRenderTime = TimeSpan.Zero;

    public NowTabView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        LyricsScrollViewer.IsVisibleChanged += OnLyricsScrollViewerIsVisibleChanged;
        Loaded += (_, _) => AttachVm(DataContext as NowTabViewModel);
        Unloaded += (_, _) =>
        {
            StopSmoothScroll();
            DetachVm();
        };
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

    private void OnLyricsScrollViewerIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (LyricsScrollViewer.IsVisible && _subscribedVm is not null && _subscribedVm.ActiveLyricIndex >= 0)
            ScrollLyricIntoCenter(_subscribedVm.ActiveLyricIndex, snap: true);
    }

    private void ScrollLyricIntoCenter(int index, bool snap = false)
    {
        if (index < 0 || !LyricsScrollViewer.IsVisible)
            return;

        Dispatcher.BeginInvoke(() =>
        {
            if (!LyricsScrollViewer.IsVisible)
                return;

            var container = LyricsItemsControl.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement;
            if (container is null)
                return;

            try
            {
                var pos = container.TranslatePoint(new Point(0, 0), LyricsItemsControl);
                double marginTop = LyricsItemsControl.Margin.Top;
                double targetOffset = marginTop + pos.Y - (LyricsScrollViewer.ViewportHeight - container.ActualHeight) / 2.0;
                _targetLyricOffset = Math.Clamp(targetOffset, 0, LyricsScrollViewer.ScrollableHeight);
                if (snap)
                {
                    StopSmoothScroll();
                    LyricsScrollViewer.ScrollToVerticalOffset(_targetLyricOffset);
                }
                else
                {
                    StartSmoothScroll();
                }
            }
            catch
            {
                // Ignore if container was unloaded mid-transition
            }
        }, System.Windows.Threading.DispatcherPriority.Render);
    }

    private void StartSmoothScroll()
    {
        if (_isSmoothScrolling)
            return;
        _isSmoothScrolling = true;
        _lastScrollRenderTime = TimeSpan.Zero;
        CompositionTarget.Rendering += OnSmoothScrollFrame;
    }

    private void StopSmoothScroll()
    {
        if (!_isSmoothScrolling)
            return;
        _isSmoothScrolling = false;
        _lastScrollRenderTime = TimeSpan.Zero;
        CompositionTarget.Rendering -= OnSmoothScrollFrame;
    }

    private void OnSmoothScrollFrame(object? sender, EventArgs e)
    {
        if (!LyricsScrollViewer.IsVisible || LyricsScrollViewer.ScrollableHeight <= 0)
        {
            StopSmoothScroll();
            return;
        }

        double target = Math.Clamp(_targetLyricOffset, 0, LyricsScrollViewer.ScrollableHeight);
        double current = LyricsScrollViewer.VerticalOffset;
        double delta = target - current;
        if (Math.Abs(delta) < 0.5)
        {
            LyricsScrollViewer.ScrollToVerticalOffset(target);
            StopSmoothScroll();
            return;
        }

        double dt = 1.0 / 60.0;
        if (e is RenderingEventArgs rea)
        {
            if (_lastScrollRenderTime != TimeSpan.Zero)
                dt = Math.Clamp((rea.RenderingTime - _lastScrollRenderTime).TotalSeconds, 0.001, 0.05);
            _lastScrollRenderTime = rea.RenderingTime;
        }

        // Frame-rate-independent exponential ease (~150ms crisp settle)
        double alpha = 1.0 - Math.Exp(-dt / 0.045);
        LyricsScrollViewer.ScrollToVerticalOffset(current + delta * alpha);
        if (Math.Abs(LyricsScrollViewer.VerticalOffset - current) < 0.01)
            StopSmoothScroll();
    }

    private void MediaHeader_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is NowTabViewModel vm)
            vm.FocusMediaAppCommand.Execute(null);
    }
}
