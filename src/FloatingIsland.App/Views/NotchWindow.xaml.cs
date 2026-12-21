using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using FloatingIsland.App.Animation;
using FloatingIsland.App.ViewModels;
using FloatingIsland.App.Views.Tabs;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.LocalSend;
using FloatingIsland.Core.Notch;
using FloatingIsland.Platform.Windowing;
using Microsoft.Win32;

namespace FloatingIsland.App.Views;

public partial class NotchWindow : Window
{
    private readonly AppSettings _settings;
    private readonly NotchViewModel _viewModel;
    private readonly SpringAnimator _animator = new();
    private readonly DispatcherTimer _tickTimer;

    private readonly NowTabView _nowTabView;
    private readonly LocalSendTabView _localSendTabView;
    private readonly ComingSoonTabView _clipboardPreview;
    private readonly ComingSoonTabView _notesPreview;
    private readonly ComingSoonTabView _screenshotPreview;
    private readonly ComingSoonTabView _recordPreview;

    private NotchVisualState _lastAppliedState = NotchVisualState.FullPill;
    private MonitorBounds _cachedMonitor;
    private IntPtr _hwnd;

    public bool IsInternalDragActive { get; set; }
    public double CurrentNotchHeight => Chrome.Height;
    public event Action<int, int, double>? LayoutPositionUpdated;

    public NotchWindow(AppSettings settings, NotchViewModel viewModel)
    {
        _settings = settings;
        _viewModel = viewModel;
        DataContext = _viewModel;

        InitializeComponent();

        _nowTabView = new NowTabView { DataContext = _viewModel.NowTab };
        _localSendTabView = new LocalSendTabView { DataContext = _viewModel.LocalSendTab };
        _localSendTabView.InternalDragStateChanged += active => IsInternalDragActive = active;
        _clipboardPreview = new ComingSoonTabView("Lịch sử Clipboard (Chặng 2)", "Lưu văn bản, ảnh thumbnail và đường dẫn tệp cục bộ với 1-click gửi sang iPhone.");
        _notesPreview = new ComingSoonTabView("Ghi chú nhanh (Chặng 2)", "Scratchpad cục bộ lưu tự động và gửi nhanh sang iPhone qua LocalSend.");
        _screenshotPreview = new ComingSoonTabView("Chụp màn hình vùng chọn (Chặng 3)", "Kéo chọn vùng màn hình, chú thích nhanh, copy hoặc gửi thẳng LocalSend.");
        _recordPreview = new ComingSoonTabView("Quay màn hình .mp4 (Chặng 3)", "Quay màn hình tăng tốc phần cứng Windows.Graphics.Capture + âm thanh hệ thống.");

        _cachedMonitor = MonitorInfoHelper.GetMonitorOrPrimary(_settings.SelectedMonitorDeviceName);
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;

        _animator.SpeedMultiplier = _settings.AnimationSpeed;
        _animator.Register("Width", 236, v =>
        {
            Chrome.Width = Math.Max(40, v);
            Width = Math.Max(60, v + 28);
            RepositionCenteredOnMonitor();
        });
        _animator.Register("Height", 34, v =>
        {
            Chrome.Height = Math.Max(6, v);
            Height = Math.Max(10, v + 8);
            var (cx, bottom, scale) = GetNotchAnchorPixels();
            LayoutPositionUpdated?.Invoke(cx, bottom, scale);
        });
        _animator.Register("Corner", 17, v => Chrome.CornerRadius = v);
        _animator.Register("Ear", 8, v => Chrome.EarRadius = v);

        _tickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _tickTimer.Tick += OnTick;
        _tickTimer.Start();

        UpdateActiveTabContent();
        ApplyVisualState(NotchVisualState.FullPill, snap: true);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        WindowActivationHelper.SetToolWindowOnly(_hwnd);
        RepositionCenteredOnMonitor();
    }

    public IntPtr GetWindowHandle() => _hwnd != IntPtr.Zero ? _hwnd : new WindowInteropHelper(this).Handle;

    public (int CenterXPx, int BottomPx, double DpiScale) GetNotchAnchorPixels()
    {
        double scale = _cachedMonitor.DpiScale > 0 ? _cachedMonitor.DpiScale : 1.0;
        int widthPx = (int)Math.Round(Width * scale);
        int xPx = _cachedMonitor.Bounds.Left + (_cachedMonitor.Bounds.Width - widthPx) / 2;
        int yPx = _cachedMonitor.Bounds.Top;
        int bottomPx = yPx + (int)Math.Round(Chrome.Height * scale);
        return (xPx + widthPx / 2, bottomPx, scale);
    }

    public void RefreshSettings()
    {
        _cachedMonitor = MonitorInfoHelper.GetMonitorOrPrimary(_settings.SelectedMonitorDeviceName);
        _animator.SpeedMultiplier = _settings.AnimationSpeed;
        _viewModel.NowTab.UpdateClock();
        ApplyVisualState(_viewModel.EvaluateState(), snap: false);
        RepositionCenteredOnMonitor();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _cachedMonitor = MonitorInfoHelper.GetMonitorOrPrimary(_settings.SelectedMonitorDeviceName);
            RepositionCenteredOnMonitor();
        });
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(NotchViewModel.ActiveTab))
            UpdateActiveTabContent();
    }

    public void ApplyWindowStateReading(WindowStateReading reading)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _viewModel.IsExclusiveFullscreen = reading.IsExclusiveFullscreen;
            _viewModel.HasMaximizedWindow = reading.HasMaximizedWindow;
            _viewModel.IsWindowMovingOrResizing = reading.IsWindowMovingOrResizing;

            if (reading.IsWindowMovingOrResizing)
            {
                _viewModel.IsDragOverDropZone = false;
                _viewModel.IsPinnedOpen = false;
            }

            ApplyVisualState(_viewModel.EvaluateState(), snap: false);
        });
    }

    public void ToggleExpand()
    {
        if (_viewModel.VisualState == NotchVisualState.Expanded)
        {
            _viewModel.CollapseNowCommand.Execute(null);
        }
        else
        {
            _viewModel.IsPinnedOpen = true;
            _viewModel.EvaluateState();
        }
        ApplyVisualState(_viewModel.VisualState, snap: false);
    }

    private void OnTick(object? sender, EventArgs e)
    {
        _viewModel.NowTab.UpdateClock();
        var next = _viewModel.EvaluateState();
        if (next != _lastAppliedState)
        {
            ApplyVisualState(next, snap: false);
        }
    }

    private void ApplyVisualState(NotchVisualState state, bool snap)
    {
        _lastAppliedState = state;

        if (state == NotchVisualState.Hidden)
        {
            Visibility = Visibility.Hidden;
            return;
        }

        if (Visibility != Visibility.Visible)
            Visibility = Visibility.Visible;

        UltraThinView.Visibility = state == NotchVisualState.UltraThinStrip ? Visibility.Visible : Visibility.Collapsed;
        FullPillView.Visibility = state == NotchVisualState.FullPill ? Visibility.Visible : Visibility.Collapsed;
        ExpandedView.Visibility = state == NotchVisualState.Expanded ? Visibility.Visible : Visibility.Collapsed;
        DropToSendView.Visibility = state == NotchVisualState.DropToSend ? Visibility.Visible : Visibility.Collapsed;

        (double w, double h, double corner, double ear) = state switch
        {
            NotchVisualState.UltraThinStrip => (130.0, 7.0, 4.0, 4.0),
            NotchVisualState.FullPill => (236.0, 34.0, 17.0, 8.0),
            NotchVisualState.Expanded => (492.0, 278.0, 22.0, 12.0),
            NotchVisualState.DropToSend => (438.0, 184.0, 22.0, 12.0),
            _ => (236.0, 34.0, 17.0, 8.0)
        };

        if (snap)
        {
            _animator.SnapTo("Width", w);
            _animator.SnapTo("Height", h);
            _animator.SnapTo("Corner", corner);
            _animator.SnapTo("Ear", ear);
        }
        else
        {
            _animator.AnimateTo("Width", w);
            _animator.AnimateTo("Height", h);
            _animator.AnimateTo("Corner", corner);
            _animator.AnimateTo("Ear", ear);
        }
    }

    private void RepositionCenteredOnMonitor()
    {
        double scale = _cachedMonitor.DpiScale > 0 ? _cachedMonitor.DpiScale : 1.0;
        int widthPx = (int)Math.Round(Width * scale);
        int xPx = _cachedMonitor.Bounds.Left + (_cachedMonitor.Bounds.Width - widthPx) / 2;
        int yPx = _cachedMonitor.Bounds.Top;

        if (_hwnd != IntPtr.Zero)
        {
            WindowActivationHelper.SetWindowPositionPixels(_hwnd, xPx, yPx);
        }
        else
        {
            Left = xPx / scale;
            Top = yPx / scale;
        }
    }

    private void Window_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _viewModel.IsPointerInsideNotch = true;
        ApplyVisualState(_viewModel.EvaluateState(), snap: false);
    }

    private void Window_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _viewModel.IsPointerInsideNotch = false;
        if (!IsKeyboardFocusWithin)
            _viewModel.IsPinnedOpen = false;
        ApplyVisualState(_viewModel.EvaluateState(), snap: false);
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        _viewModel.IsPinnedOpen = false;
        _viewModel.IsPointerInsideNotch = false;
        ApplyVisualState(_viewModel.EvaluateState(), snap: false);
    }

    private void Window_DragEnter(object sender, DragEventArgs e)
    {
        if (_viewModel.IsWindowMovingOrResizing || IsInternalDragActive)
            return;

        if (_viewModel.VisualState == NotchVisualState.Expanded &&
            _viewModel.ActiveTab == NotchTabKind.LocalSend)
        {
            return;
        }

        if (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText))
        {
            _viewModel.IsDragOverDropZone = true;
            ApplyVisualState(_viewModel.EvaluateState(), snap: false);
        }
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        if (_viewModel.IsWindowMovingOrResizing || IsInternalDragActive)
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        e.Effects = (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText))
            ? DragDropEffects.Copy
            : DragDropEffects.None;
    }

    private void Window_DragLeave(object sender, DragEventArgs e)
    {
        var pt = e.GetPosition(this);
        if (pt.X <= 1 || pt.Y <= 1 || pt.X >= ActualWidth - 1 || pt.Y >= ActualHeight - 1)
        {
            _viewModel.IsDragOverDropZone = false;
            ApplyVisualState(_viewModel.EvaluateState(), snap: false);
        }
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        _viewModel.IsDragOverDropZone = false;
        ApplyVisualState(_viewModel.EvaluateState(), snap: false);
    }

    private void DropTarget_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText))
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void DropToTray_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            _viewModel.LocalSendTab.AddPathsToTray(files);
            _viewModel.SelectTabCommand.Execute(NotchTabKind.LocalSend);
        }
        _viewModel.IsDragOverDropZone = false;
        ApplyVisualState(_viewModel.EvaluateState(), snap: false);
        e.Handled = true;
    }

    private async void DropToPeer_Drop(object sender, DragEventArgs e)
    {
        _viewModel.IsDragOverDropZone = false;
        ApplyVisualState(_viewModel.EvaluateState(), snap: false);

        if (sender is FrameworkElement fe && fe.Tag is LocalSendPeer peer)
        {
            _viewModel.SelectTabCommand.Execute(NotchTabKind.LocalSend);
            ApplyVisualState(_viewModel.VisualState, snap: false);

            if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files)
            {
                await _viewModel.LocalSendTab.SendPathsInternalAsync(peer, files);
            }
            else if (e.Data.GetDataPresent(DataFormats.UnicodeText) && e.Data.GetData(DataFormats.UnicodeText) is string text)
            {
                _viewModel.LocalSendTab.TextToSend = text;
                await _viewModel.LocalSendTab.SendTextToPeerCommand.ExecuteAsync(peer);
            }
        }
        e.Handled = true;
    }

    private void TabButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string tag && Enum.TryParse<NotchTabKind>(tag, out var kind))
        {
            _viewModel.SelectTabCommand.Execute(kind);
            UpdateActiveTabContent();
        }
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.OpenSettingsCommand.Execute(null);
    }

    private void UpdateActiveTabContent()
    {
        BtnNow.IsActive = _viewModel.ActiveTab == NotchTabKind.Now;
        BtnLocalSend.IsActive = _viewModel.ActiveTab == NotchTabKind.LocalSend;
        BtnClipboard.IsActive = _viewModel.ActiveTab == NotchTabKind.Clipboard;
        BtnNotes.IsActive = _viewModel.ActiveTab == NotchTabKind.Notes;
        BtnScreenshot.IsActive = _viewModel.ActiveTab == NotchTabKind.Screenshot;
        BtnRecord.IsActive = _viewModel.ActiveTab == NotchTabKind.Record;

        TabContentHost.Content = _viewModel.ActiveTab switch
        {
            NotchTabKind.Now => _nowTabView,
            NotchTabKind.LocalSend => _localSendTabView,
            NotchTabKind.Clipboard => _clipboardPreview,
            NotchTabKind.Notes => _notesPreview,
            NotchTabKind.Screenshot => _screenshotPreview,
            NotchTabKind.Record => _recordPreview,
            _ => _nowTabView
        };
    }

    protected override void OnClosed(EventArgs e)
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _tickTimer.Stop();
        _animator.Dispose();
        base.OnClosed(e);
    }
}
