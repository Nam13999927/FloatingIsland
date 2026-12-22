using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using FloatingIsland.App.Animation;
using FloatingIsland.App.Services;
using FloatingIsland.App.ViewModels;
using FloatingIsland.App.Views.Tabs;
using FloatingIsland.Core.Clipboard;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.LocalSend;
using FloatingIsland.Core.Notch;
using FloatingIsland.Platform.Windowing;
using Microsoft.Win32;

namespace FloatingIsland.App.Views;

public partial class NotchWindow : Window
{
    public const double FixedCanvasWidth = 700.0;
    public const double FixedCanvasHeight = 460.0;

    private readonly AppSettings _settings;
    private readonly NotchViewModel _viewModel;
    private readonly SpringAnimator _animator = new();
    private readonly IslandPointerTracker _pointerTracker = new(TimeSpan.FromMilliseconds(120));
    private readonly DispatcherTimer _pointerTimer;
    private readonly DispatcherTimer _clockTimer;

    private readonly NowTabView _nowTabView;
    private readonly FileTrayTabView _fileTrayTabView;
    private readonly LocalSendTabView _localSendTabView;
    private readonly FrameworkElement _clipboardTabView;
    private readonly FrameworkElement _notesTabView;
    private readonly ComingSoonTabView _screenshotPreview;
    private readonly ComingSoonTabView _recordPreview;
    private WpfClipboardMonitor? _clipboardMonitor;
    private DateTimeOffset _lastClipboardTimeRefresh = DateTimeOffset.MinValue;

    private NotchVisualState _lastAppliedState = NotchVisualState.FullPill;
    private OuterPillMode _lastOuterMode = OuterPillMode.Clock;
    private NotchTabKind _lastTab = NotchTabKind.Now;
    private MonitorBounds _cachedMonitor;
    private IntPtr _hwnd;
    private HwndSource? _hwndSource;

    private double _curW = 204.0;
    private double _curH = 32.0;
    private double _curTopOffset;
    private double _targetW = 204.0;
    private double _targetH = 32.0;
    private double _targetTopOffset;
    private bool _wasInsideWhilePinned;

    public bool IsInternalDragActive { get; set; }
    public double CurrentNotchHeight => Math.Max(0, _curH);
    public event Action<int, int, double>? LayoutPositionUpdated;

    public void OnIncomingTransferStarted()
    {
        ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
    }

    public NotchWindow(AppSettings settings, NotchViewModel viewModel, ClipboardHistoryStore? clipboardStore = null)
    {
        _settings = settings;
        _viewModel = viewModel;
        DataContext = _viewModel;

        InitializeComponent();

        _nowTabView = new NowTabView { DataContext = _viewModel.NowTab };
        _fileTrayTabView = new FileTrayTabView { DataContext = _viewModel.LocalSendTab };
        _fileTrayTabView.InternalDragStateChanged += active => IsInternalDragActive = active;
        _fileTrayTabView.PopupMenuStateChanged += open => _viewModel.IsPopupOpen = open;
        _localSendTabView = new LocalSendTabView { DataContext = _viewModel.LocalSendTab };
        _localSendTabView.InternalDragStateChanged += active => IsInternalDragActive = active;
        _localSendTabView.PopupMenuStateChanged += open => _viewModel.IsPopupOpen = open;

        if (_viewModel.ClipboardTab is not null)
        {
            var clipView = new ClipboardTabView { DataContext = _viewModel.ClipboardTab };
            clipView.InternalDragStateChanged += active => IsInternalDragActive = active;
            clipView.PopupMenuStateChanged += open => _viewModel.IsPopupOpen = open;
            _clipboardTabView = clipView;
        }
        else
        {
            _clipboardTabView = new ComingSoonTabView("Lịch sử Clipboard", "Lưu văn bản, ảnh thumbnail và đường dẫn tệp cục bộ.");
        }

        if (_viewModel.NotesTab is not null)
        {
            var notesView = new NotesTabView { DataContext = _viewModel.NotesTab };
            notesView.PopupMenuStateChanged += open => _viewModel.IsPopupOpen = open;
            _notesTabView = notesView;
        }
        else
        {
            _notesTabView = new ComingSoonTabView("Ghi chú nhanh", "Scratchpad cục bộ lưu tự động.");
        }

        _screenshotPreview = new ComingSoonTabView("Chụp màn hình vùng chọn (Chặng 3)", "Kéo chọn vùng màn hình, chú thích nhanh, copy hoặc gửi thẳng LocalSend.");
        _recordPreview = new ComingSoonTabView("Quay màn hình .mp4 (Chặng 3)", "Quay màn hình tăng tốc phần cứng Windows.Graphics.Capture + âm thanh hệ thống.");

        if (clipboardStore is not null)
        {
            _clipboardMonitor = new WpfClipboardMonitor(clipboardStore, Dispatcher);
            _clipboardMonitor.ItemCaptured += payload =>
            {
                if (_settings.ShowCopyToastOnIsland)
                    _viewModel.ShowTransientToast(payload.Title, payload.Subtitle, "Copy");
            };
        }

        _cachedMonitor = MonitorInfoHelper.GetMonitorOrPrimary(_settings.SelectedMonitorDeviceName);
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.ToastStateChanged += OnToastStateChanged;
        _viewModel.NowTab.PropertyChanged += OnNowTabPropertyChanged;
        _viewModel.NowTab.LayoutHeightHintChanged += OnNowTabLayoutHeightHintChanged;

        RegisterSpringChannels();

        _pointerTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(25) };
        _pointerTimer.Tick += OnPointerTick;
        _pointerTimer.Start();

        _clockTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        _clockTimer.Tick += OnClockTick;
        _clockTimer.Start();

        SyncShellShape();
        UpdateActiveTabContent();
        ApplyVisualState(_viewModel.EvaluateState(), snap: true);
    }

    private void RegisterSpringChannels()
    {
        _animator.SpeedMultiplier = _settings.AnimationSpeed;

        // Shell geometry channels (never touch Window.Width/Height or SetWindowPos here!)
        _animator.Register("Width", 204, v =>
        {
            _curW = Math.Max(4, v);
            Chrome.Width = _curW;
            ShadowLayer.Width = _curW;
            ContentHost.Width = _curW;
            UpdateContentClip();
        }, stiffness: 380.0, damping: 30.0);

        _animator.Register("Height", 32, v =>
        {
            _curH = Math.Max(0, v);
            double renderH = Math.Max(0, _curH);
            Chrome.Height = renderH;
            ShadowLayer.Height = renderH;
            ContentHost.Height = renderH;
            UpdateContentClip();
            NotifyAnchorUpdated();
        }, stiffness: 380.0, damping: 30.0);

        _animator.Register("TopOffset", 0, v =>
        {
            _curTopOffset = v;
            IslandOffsetTransform.Y = v;
            NotifyAnchorUpdated();
        }, stiffness: 380.0, damping: 30.0);

        _animator.Register("Corner", 16, v =>
        {
            Chrome.CornerRadius = v;
            ShadowLayer.CornerRadius = v;
            UpdateContentClip();
        }, stiffness: 380.0, damping: 30.0);

        _animator.Register("Ear", 8, v =>
        {
            Chrome.EarRadius = v;
            ShadowLayer.EarRadius = v;
            UpdateContentClip();
        }, stiffness: 380.0, damping: 30.0);

        _animator.Register("ShellOpacity", 1.0, v =>
        {
            double op = Math.Clamp(v, 0.0, 1.0);
            Chrome.Opacity = op;
            ContentHost.Opacity = op;
        }, stiffness: 420.0, damping: 34.0);

        _animator.Register("ShadowOpacity", 0.0, v =>
        {
            ShadowLayer.Opacity = Math.Clamp(v, 0.0, 1.0);
        }, stiffness: 380.0, damping: 32.0);

        // Content crossfade & slide channels
        _animator.Register("ContentOpacity", 0.0, v =>
        {
            ExpandedView.Opacity = Math.Clamp(v, 0.0, 1.0);
            DropToSendView.Opacity = Math.Clamp(v, 0.0, 1.0);
        }, stiffness: 460.0, damping: 36.0);

        _animator.Register("ContentTranslateY", -6.0, v =>
        {
            ContentSlideTransform.Y = v;
        }, stiffness: 460.0, damping: 36.0);
    }

    private void UpdateContentClip()
    {
        ContentHost.Clip = Chrome.CreateClipGeometry(_curW, _curH);
    }

    private void NotifyAnchorUpdated()
    {
        var (cx, bottom, scale) = GetNotchAnchorPixels();
        LayoutPositionUpdated?.Invoke(cx, bottom, scale);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        WindowActivationHelper.SetToolWindowOnly(_hwnd);
        _hwndSource = HwndSource.FromHwnd(_hwnd);
        _hwndSource?.AddHook(WndProc);
        _clipboardMonitor?.Attach(_hwnd);
        PositionFixedCanvasOnMonitor();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WindowActivationHelper.WmNcHitTest)
        {
            int screenX = unchecked((short)(lParam.ToInt64() & 0xFFFF));
            int screenY = unchecked((short)((lParam.ToInt64() >> 16) & 0xFFFF));
            var (dipX, dipY) = IslandPointerTracker.ScreenPixelsToCanvasDip(
                screenX, screenY,
                _cachedMonitor.Bounds.Left, _cachedMonitor.Bounds.Top,
                _cachedMonitor.Bounds.Width, _cachedMonitor.DpiScale,
                FixedCanvasWidth);

            var shellRect = GetCurrentShellRect();
            var dragStrip = new LogicalRect((FixedCanvasWidth - 220.0) / 2.0, 0.0, 220.0, 3.0);

            if (!IslandPointerTracker.IsPointInteractive(dipX, dipY, shellRect, dragStrip, _viewModel.IsWindowMovingOrResizing))
            {
                handled = true;
                return (IntPtr)WindowActivationHelper.HtTransparent;
            }
        }
        return IntPtr.Zero;
    }

    public IntPtr GetWindowHandle() => _hwnd != IntPtr.Zero ? _hwnd : new WindowInteropHelper(this).Handle;

    public (int CenterXPx, int BottomPx, double DpiScale) GetNotchAnchorPixels()
    {
        double scale = _cachedMonitor.DpiScale > 0 ? _cachedMonitor.DpiScale : 1.0;
        int centerXPx = _cachedMonitor.Bounds.Left + _cachedMonitor.Bounds.Width / 2;
        double logicalBottom = Math.Max(12.0, _curTopOffset + _curH);
        int bottomPx = _cachedMonitor.Bounds.Top + (int)Math.Round(logicalBottom * scale);
        return (centerXPx, bottomPx, scale);
    }

    public void RefreshSettings()
    {
        _cachedMonitor = MonitorInfoHelper.GetMonitorOrPrimary(_settings.SelectedMonitorDeviceName);
        _animator.SpeedMultiplier = _settings.AnimationSpeed;
        SyncShellShape();
        _viewModel.NowTab.UpdateClock();
        _viewModel.NowTab.RefreshVisualPreferences();
        PositionFixedCanvasOnMonitor();
        ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
    }

    private void SyncShellShape()
    {
        Chrome.Shape = _settings.IslandShape;
        ShadowLayer.Shape = _settings.IslandShape;
        UpdateContentClip();
    }

    private void PositionFixedCanvasOnMonitor()
    {
        double scale = _cachedMonitor.DpiScale > 0 ? _cachedMonitor.DpiScale : 1.0;
        int widthPx = (int)Math.Round(FixedCanvasWidth * scale);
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

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _cachedMonitor = MonitorInfoHelper.GetMonitorOrPrimary(_settings.SelectedMonitorDeviceName);
            PositionFixedCanvasOnMonitor();
        });
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(NotchViewModel.ActiveTab))
        {
            UpdateActiveTabContent();
            if (_viewModel.VisualState == NotchVisualState.Expanded)
                ApplyVisualState(NotchVisualState.Expanded, snap: false, forceTargetUpdate: true);
        }
        else if (e.PropertyName == nameof(NotchViewModel.ActiveOuterMode))
        {
            if (_viewModel.VisualState == NotchVisualState.FullPill && _viewModel.ActiveOuterMode != _lastOuterMode)
                ApplyVisualState(NotchVisualState.FullPill, snap: false, forceTargetUpdate: true);
        }
    }

    private void OnToastStateChanged()
    {
        Dispatcher.BeginInvoke(() =>
            ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true));
    }

    private void OnNowTabLayoutHeightHintChanged()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_viewModel.VisualState == NotchVisualState.Expanded && _viewModel.ActiveTab == NotchTabKind.Now)
                ApplyVisualState(NotchVisualState.Expanded, snap: false, forceTargetUpdate: true);
        });
    }

    private void OnNowTabPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(NowTabViewModel.IsPlaying) or nameof(NowTabViewModel.HasMedia) or nameof(NowTabViewModel.HasWorkingAgent))
        {
            var next = _viewModel.EvaluateState();
            if (next != _lastAppliedState || next is NotchVisualState.FullPill or NotchVisualState.UltraThinStrip or NotchVisualState.Expanded)
                ApplyVisualState(next, snap: false, forceTargetUpdate: true);
        }
    }

    public void ApplyWindowStateReading(WindowStateReading reading)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _viewModel.IsExclusiveFullscreen = reading.IsExclusiveFullscreen;
            _viewModel.HasMaximizedWindow = reading.HasMaximizedWindow;
            _viewModel.IsWindowMovingOrResizing = reading.IsWindowMovingOrResizing;

            TopDragCatchStrip.IsHitTestVisible = !reading.IsWindowMovingOrResizing;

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
            _wasInsideWhilePinned = false;
            _viewModel.IsPinnedOpen = true;
            _viewModel.EvaluateState();
        }
        ApplyVisualState(_viewModel.VisualState, snap: false, forceTargetUpdate: true);
    }

    private void OnPointerTick(object? sender, EventArgs e)
    {
        if (_viewModel.VisualState == NotchVisualState.Hidden)
            return;

        if (!WindowActivationHelper.TryGetCursorScreenPosition(out int cx, out int cy))
            return;

        var (dipX, dipY) = IslandPointerTracker.ScreenPixelsToCanvasDip(
            cx, cy,
            _cachedMonitor.Bounds.Left, _cachedMonitor.Bounds.Top,
            _cachedMonitor.Bounds.Width, _cachedMonitor.DpiScale,
            FixedCanvasWidth);

        if (_viewModel.IsDragOverDropZone && !WindowActivationHelper.IsAnyMouseButtonDown())
            _viewModel.IsDragOverDropZone = false;

        bool isTypingInTextBox = IsKeyboardFocusWithin && Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase;
        bool keepOpen = isTypingInTextBox || _viewModel.IsPopupOpen || IsInternalDragActive;
        bool isInside = _pointerTracker.Evaluate(
            new IslandPointerInput(
                dipX, dipY,
                FixedCanvasWidth,
                _viewModel.VisualState,
                GetCurrentShellRect(),
                GetTargetShellRect(),
                _viewModel.IsWindowMovingOrResizing,
                keepOpen),
            DateTimeOffset.UtcNow);

        if (_viewModel.IsPinnedOpen)
        {
            if (isInside)
                _wasInsideWhilePinned = true;
            else if (_wasInsideWhilePinned && !keepOpen)
            {
                _viewModel.IsPinnedOpen = false;
                _wasInsideWhilePinned = false;
            }
        }

        if (isInside != _viewModel.IsPointerInsideNotch)
            _viewModel.IsPointerInsideNotch = isInside;

        var next = _viewModel.EvaluateState();
        if (next != _lastAppliedState)
            ApplyVisualState(next, snap: false);
    }

    private void OnClockTick(object? sender, EventArgs e)
    {
        _viewModel.NowTab.UpdateClock();
        if (_viewModel.ClipboardTab is not null &&
            DateTimeOffset.UtcNow - _lastClipboardTimeRefresh >= TimeSpan.FromSeconds(15))
        {
            _lastClipboardTimeRefresh = DateTimeOffset.UtcNow;
            _viewModel.ClipboardTab.RefreshRelativeTimes();
        }

        var next = _viewModel.EvaluateState();
        if (next != _lastAppliedState || _viewModel.ActiveOuterMode != _lastOuterMode)
            ApplyVisualState(next, snap: false);
    }

    private LogicalRect GetCurrentShellRect() =>
        new((FixedCanvasWidth - _curW) / 2.0, _curTopOffset, _curW, _curH);

    private LogicalRect GetTargetShellRect() =>
        new((FixedCanvasWidth - _targetW) / 2.0, _targetTopOffset, _targetW, _targetH);

    private void ApplyVisualState(NotchVisualState state, bool snap, bool forceTargetUpdate = false)
    {
        if (!forceTargetUpdate && state == _lastAppliedState && _viewModel.ActiveOuterMode == _lastOuterMode && _viewModel.ActiveTab == _lastTab)
            return;

        var previousState = _lastAppliedState;
        _lastAppliedState = state;
        _lastOuterMode = _viewModel.ActiveOuterMode;
        _lastTab = _viewModel.ActiveTab;

        if (previousState == NotchVisualState.Expanded &&
            state is NotchVisualState.FullPill or NotchVisualState.UltraThinStrip or NotchVisualState.AutoHidden &&
            IsKeyboardFocusWithin)
        {
            Keyboard.ClearFocus();
        }

        if (state == NotchVisualState.Hidden)
        {
            _viewModel.IsPinnedOpen = false;
            _viewModel.IsPointerInsideNotch = false;
            _viewModel.IsDragOverDropZone = false;
            IsHitTestVisible = false;
            TopDragCatchStrip.IsHitTestVisible = false;
            Visibility = Visibility.Hidden;
            return;
        }

        if (Visibility != Visibility.Visible)
            Visibility = Visibility.Visible;
        if (!IsHitTestVisible)
            IsHitTestVisible = true;
        TopDragCatchStrip.IsHitTestVisible = !_viewModel.IsWindowMovingOrResizing;

        bool isPill = _settings.IslandShape == IslandShape.Pill;
        double scale = Math.Clamp(_settings.IslandScale, 0.70, 1.00);
        FullPillScaleTransform.ScaleX = scale;
        FullPillScaleTransform.ScaleY = scale;
        FullPillView.Margin = new Thickness(18.0 * scale, 0, 18.0 * scale, 0);
        double pillTop = isPill ? 8.0 : 0.0;

        UltraThinView.Visibility = state == NotchVisualState.UltraThinStrip ? Visibility.Visible : Visibility.Collapsed;
        FullPillView.Visibility = state == NotchVisualState.FullPill ? Visibility.Visible : Visibility.Collapsed;
        ExpandedView.Visibility = state == NotchVisualState.Expanded ? Visibility.Visible : Visibility.Collapsed;
        DropToSendView.Visibility = state == NotchVisualState.DropToSend ? Visibility.Visible : Visibility.Collapsed;

        double w, h, topOffset, corner, ear, shellOp, shadowOp, contentOp, contentY;

        switch (state)
        {
            case NotchVisualState.AutoHidden:
                w = 140.0 * scale;
                h = 0.0;
                topOffset = isPill ? -12.0 : -10.0;
                corner = 6.0;
                ear = 0.0;
                shellOp = 0.0;
                shadowOp = 0.0;
                contentOp = 0.0;
                contentY = -6.0;
                break;

            case NotchVisualState.UltraThinStrip:
                double slimScale = Math.Max(0.88, scale);
                double slimBaseW = _viewModel.NowTab.IsPlaying ? 68.0 : 80.0;
                if (_viewModel.NowTab.HasWorkingAgent || _viewModel.LocalSendTab.IsSending || (!_viewModel.NowTab.IsPlaying && _settings.ShowClockSeconds))
                    slimBaseW += 14.0;
                if (!_viewModel.NowTab.IsPlaying && !_settings.Use24HourClock && _settings.ShowClockSeconds)
                    slimBaseW += 16.0;
                w = slimBaseW * slimScale;
                h = 20.0 * slimScale;
                topOffset = isPill ? 5.0 : 0.0;
                corner = h / 2.0;
                ear = isPill ? 0.0 : 5.0;
                shellOp = 1.0;
                shadowOp = isPill ? 0.85 : 0.0;
                contentOp = 0.0;
                contentY = -4.0;
                break;

            case NotchVisualState.FullPill:
                (double baseW, double baseH) = _viewModel.ActiveOuterMode switch
                {
                    OuterPillMode.Media => (296.0, 34.0),
                    OuterPillMode.TransientToast => (ComputeToastWidth(), 32.0),
                    OuterPillMode.AgentWorking => (240.0, 32.0),
                    OuterPillMode.ActiveTransfer => (240.0, 32.0),
                    _ => (isPill ? 196.0 : 204.0, 32.0)
                };
                w = baseW * scale;
                h = baseH * scale;
                topOffset = pillTop;
                corner = h / 2.0;
                ear = isPill ? 0.0 : 8.0 * scale;
                shellOp = 1.0;
                shadowOp = isPill ? 1.0 : 0.0;
                contentOp = 0.0;
                contentY = -6.0;
                break;

            case NotchVisualState.Expanded:
                (w, h) = GetExpandedSizeForTab(_viewModel.ActiveTab);
                topOffset = pillTop;
                corner = 22.0;
                ear = isPill ? 0.0 : 12.0;
                shellOp = 1.0;
                shadowOp = 1.0;
                contentOp = 1.0;
                contentY = 0.0;
                break;

            case NotchVisualState.DropToSend:
                int tileCount = 1 + _viewModel.LocalSendTab.Peers.Count;
                w = 484.0;
                h = tileCount > 3 ? 316.0 : 212.0;
                topOffset = pillTop;
                corner = 22.0;
                ear = isPill ? 0.0 : 12.0;
                shellOp = 1.0;
                shadowOp = 1.0;
                contentOp = 1.0;
                contentY = 0.0;
                break;

            default:
                w = 204.0 * scale;
                h = 32.0 * scale;
                topOffset = pillTop;
                corner = 16.0 * scale;
                ear = isPill ? 0.0 : 8.0 * scale;
                shellOp = 1.0;
                shadowOp = isPill ? 1.0 : 0.0;
                contentOp = 0.0;
                contentY = -6.0;
                break;
        }

        _targetW = w;
        _targetH = h;
        _targetTopOffset = topOffset;

        if (snap)
        {
            _animator.SnapTo("Width", w);
            _animator.SnapTo("Height", h);
            _animator.SnapTo("TopOffset", topOffset);
            _animator.SnapTo("Corner", corner);
            _animator.SnapTo("Ear", ear);
            _animator.SnapTo("ShellOpacity", shellOp);
            _animator.SnapTo("ShadowOpacity", shadowOp);
            _animator.SnapTo("ContentOpacity", contentOp);
            _animator.SnapTo("ContentTranslateY", contentY);
        }
        else
        {
            _animator.AnimateTo("Width", w);
            _animator.AnimateTo("Height", h);
            _animator.AnimateTo("TopOffset", topOffset);
            _animator.AnimateTo("Corner", corner);
            _animator.AnimateTo("Ear", ear);
            _animator.AnimateTo("ShellOpacity", shellOp);
            _animator.AnimateTo("ShadowOpacity", shadowOp);
            _animator.AnimateTo("ContentOpacity", contentOp);
            _animator.AnimateTo("ContentTranslateY", contentY);
        }
    }

    private double ComputeToastWidth()
    {
        int len = (_viewModel.ToastTitle?.Length ?? 0) + (_viewModel.ToastSubtitle?.Length ?? 0);
        return Math.Clamp(120.0 + len * 6.4, 210.0, 296.0);
    }

    private (double Width, double Height) GetExpandedSizeForTab(NotchTabKind tab) => tab switch
    {
        NotchTabKind.Now => _viewModel.NowTab.HasMedia
            ? (576.0, 268.0)
            : (556.0, 236.0),
        NotchTabKind.Clipboard => (560.0, 304.0),
        NotchTabKind.FileTray => (560.0, 292.0),
        NotchTabKind.Notes => (560.0, 304.0),
        NotchTabKind.LocalSend => (560.0, 316.0),
        NotchTabKind.Screenshot => (460.0, 220.0),
        NotchTabKind.Record => (460.0, 220.0),
        _ => (540.0, 276.0)
    };

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (!_viewModel.IsPointerInsideNotch && !_viewModel.IsPopupOpen)
        {
            _viewModel.IsPinnedOpen = false;
            ApplyVisualState(_viewModel.EvaluateState(), snap: false);
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            _viewModel.IsPinnedOpen = false;
            _viewModel.IsPointerInsideNotch = false;
            _viewModel.IsDragOverDropZone = false;
            Keyboard.ClearFocus();
            ApplyVisualState(_viewModel.EvaluateState(), snap: false);
            e.Handled = true;
        }
    }

    private void Window_DragEnter(object sender, DragEventArgs e)
    {
        if (_viewModel.IsGameModeActive || _viewModel.IsWindowMovingOrResizing || IsInternalDragActive)
            return;

        if (_viewModel.VisualState == NotchVisualState.Expanded &&
            _viewModel.ActiveTab == NotchTabKind.FileTray)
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
        if (_viewModel.IsGameModeActive || _viewModel.IsWindowMovingOrResizing || IsInternalDragActive)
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
        var keepOpen = GetCurrentShellRect().Union(GetTargetShellRect()).Expand(18, 0, 18, 18);
        if (!keepOpen.Contains(pt.X, pt.Y))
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

    private void DropTile_DragEnter(object sender, DragEventArgs e)
    {
        if (sender is Border bd)
        {
            bd.BorderBrush = (Brush)FindResource("DashedHoverBrush");
            bd.Background = (Brush)FindResource("CardHoverBgBrush");
        }
    }

    private void DropTile_DragLeave(object sender, DragEventArgs e)
    {
        if (sender is Border bd)
        {
            bd.BorderBrush = (Brush)FindResource("DashedBorderBrush");
            bd.Background = (Brush)FindResource("CardBgBrush");
        }
    }

    private void DropToTray_Drop(object sender, DragEventArgs e)
    {
        if (sender is Border bd)
        {
            bd.BorderBrush = (Brush)FindResource("DashedBorderBrush");
            bd.Background = (Brush)FindResource("CardBgBrush");
        }
        if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            _viewModel.LocalSendTab.AddPathsToTray(files);
            _viewModel.SelectTabCommand.Execute(NotchTabKind.FileTray);
        }
        _viewModel.IsDragOverDropZone = false;
        ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
        e.Handled = true;
    }

    private async void DropToPeer_Drop(object sender, DragEventArgs e)
    {
        if (sender is Border bd)
        {
            bd.BorderBrush = (Brush)FindResource("DashedBorderBrush");
            bd.Background = (Brush)FindResource("CardBgBrush");
        }
        _viewModel.IsDragOverDropZone = false;
        ApplyVisualState(_viewModel.EvaluateState(), snap: false);

        if (sender is FrameworkElement fe && fe.Tag is LocalSendPeer peer)
        {
            _viewModel.SelectTabCommand.Execute(NotchTabKind.LocalSend);
            ApplyVisualState(_viewModel.VisualState, snap: false, forceTargetUpdate: true);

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
            ApplyVisualState(NotchVisualState.Expanded, snap: false, forceTargetUpdate: true);
        }
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.OpenSettingsCommand.Execute(null);
    }

    private void UpdateActiveTabContent()
    {
        TabContentHost.Content = _viewModel.ActiveTab switch
        {
            NotchTabKind.Now => _nowTabView,
            NotchTabKind.Clipboard => _clipboardTabView,
            NotchTabKind.FileTray => _fileTrayTabView,
            NotchTabKind.Notes => _notesTabView,
            NotchTabKind.LocalSend => _localSendTabView,
            NotchTabKind.Screenshot => _screenshotPreview,
            NotchTabKind.Record => _recordPreview,
            _ => _nowTabView
        };
    }

    protected override void OnClosed(EventArgs e)
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.ToastStateChanged -= OnToastStateChanged;
        _viewModel.NowTab.PropertyChanged -= OnNowTabPropertyChanged;
        _viewModel.NowTab.LayoutHeightHintChanged -= OnNowTabLayoutHeightHintChanged;
        _hwndSource?.RemoveHook(WndProc);
        _clipboardMonitor?.Dispose();
        _pointerTimer.Stop();
        _clockTimer.Stop();
        _animator.Dispose();
        base.OnClosed(e);
    }
}
