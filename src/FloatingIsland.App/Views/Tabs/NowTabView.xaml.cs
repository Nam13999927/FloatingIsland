using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FloatingIsland.App.ViewModels;

namespace FloatingIsland.App.Views.Tabs;

public partial class NowTabView : UserControl
{
    private NowTabViewModel? _subscribedVm;

    public event Action? LyricsCacheReleased;

    public NowTabView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        LyricsCanvas.LineClicked += OnLyricLineClicked;
        LyricsCanvas.ManualScrollStateChanged += OnManualScrollStateChanged;
        LyricsCanvas.CacheReleased += OnLyricsCacheReleased;
        LyricsCanvas.PositionProvider = GetCurrentLyricPosition;

        Loaded += (_, _) =>
        {
            if (!_subscribedSystemParams)
            {
                SystemParameters.StaticPropertyChanged += OnSystemParametersStaticPropertyChanged;
                _subscribedSystemParams = true;
            }
            LyricsCanvas.ReducedMotion = !SystemParameters.ClientAreaAnimation;
            AttachVm(DataContext as NowTabViewModel);
        };
        Unloaded += (_, _) =>
        {
            if (_subscribedSystemParams)
            {
                SystemParameters.StaticPropertyChanged -= OnSystemParametersStaticPropertyChanged;
                _subscribedSystemParams = false;
            }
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
            _subscribedVm.LyricsDataReset += OnLyricsDataReset;
            _subscribedVm.LyricsPositionJumped += OnLyricsPositionJumped;
        }
    }

    private void DetachVm()
    {
        if (_subscribedVm is not null)
        {
            _subscribedVm.LyricsDataReset -= OnLyricsDataReset;
            _subscribedVm.LyricsPositionJumped -= OnLyricsPositionJumped;
            _subscribedVm = null;
        }
    }

    private void OnSystemParametersStaticPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.ClientAreaAnimation))
            Dispatcher.BeginInvoke(() => LyricsCanvas.ReducedMotion = !SystemParameters.ClientAreaAnimation);
    }

    private TimeSpan GetCurrentLyricPosition() =>
        _subscribedVm?.GetCurrentLyricPosition() ?? TimeSpan.Zero;

    private void OnLyricsDataReset()
    {
        LyricsCanvas.ResetForNewTrack();
        SyncLyricsButton.Visibility = Visibility.Collapsed;
    }

    private void OnLyricsPositionJumped()
    {
        LyricsCanvas.NotifyPositionJumped();
    }

    private void OnLyricsCacheReleased()
    {
        LyricsCacheReleased?.Invoke();
    }

    private void OnManualScrollStateChanged(bool isManual)
    {
        SyncLyricsButton.Visibility = isManual ? Visibility.Visible : Visibility.Collapsed;
    }

    private bool _subscribedSystemParams;

    private async void OnLyricLineClicked(TimeSpan timestamp)
    {
        try
        {
            if (_subscribedVm is not null)
                await _subscribedVm.SeekToLyricLineAsync(timestamp);
        }
        catch
        {
            // Ignore transient seek failures
        }
    }

    private void SyncLyricsButton_Click(object sender, RoutedEventArgs e)
    {
        LyricsCanvas.ResumeAutoScroll();
        e.Handled = true;
    }

    private void MediaHeader_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is NowTabViewModel vm)
            vm.FocusMediaAppCommand.Execute(null);
    }
}
