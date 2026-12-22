using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using FloatingIsland.App.Animation;
using FloatingIsland.App.Controls;
using FloatingIsland.App.Services;
using FloatingIsland.App.ViewModels;
using FloatingIsland.App.Views.Tabs;
using FloatingIsland.Core.Animation;
using FloatingIsland.Core.Capture;
using FloatingIsland.Core.Clipboard;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.LocalSend;
using FloatingIsland.Core.Notch;
using FloatingIsland.Platform.Capture;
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
    private readonly IslandPointerTracker _pointerTracker = new(TimeSpan.FromMilliseconds(120), TimeSpan.FromMilliseconds(100));
    private readonly DispatcherTimer _pointerTimer;
    private readonly DispatcherTimer _clockTimer;
    private readonly DispatcherTimer _displaySettleTimer;
    private bool _isUpdatingWindowBounds;

    private readonly NowTabView _nowTabView;
    private readonly FileTrayTabView _fileTrayTabView;
    private readonly LocalSendTabView _localSendTabView;
    private readonly FrameworkElement _clipboardTabView;
    private readonly FrameworkElement _notesTabView;
    private readonly FrameworkElement _captureTabView;
    private readonly ExpandingNavTabButton[] _navTabButtons;
    private GlobalHotkeyService? _globalHotkeyService;
    private WpfClipboardMonitor? _clipboardMonitor;
    private DateTimeOffset _lastClipboardTimeRefresh = DateTimeOffset.MinValue;

    private NotchVisualState _lastAppliedState = NotchVisualState.FullPill;
    private OuterPillMode _lastOuterMode = OuterPillMode.Clock;
    private NotchTabKind _lastTab = NotchTabKind.Now;
    private MonitorBounds _cachedMonitor;
    private IntPtr _hwnd;
    private HwndSource? _hwndSource;

    private double _curW = 132.0;
    private double _curH = 36.0;
    private double _curTopOffset;
    private double _targetW = 132.0;
    private double _targetH = 36.0;
    private double _targetTopOffset;
    private double _morphStartW = 132.0;
    private double _morphStartH = 36.0;
    private bool _contentRevealed = true;
    private FrameworkElement? _pendingRevealHost;
    private bool _wasInsideWhilePinned;

    public bool IsInternalDragActive { get; set; }
    public double CurrentNotchHeight => Math.Max(0, _curH);

    public void OnIncomingTransferStarted()
    {
        void Handle()
        {
            Topmost = true;
            ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
        }

        if (Dispatcher.CheckAccess())
            Handle();
        else
            Dispatcher.BeginInvoke(Handle);
    }

    public NotchWindow(AppSettings settings, NotchViewModel viewModel, ClipboardHistoryStore? clipboardStore = null)
    {
        _settings = settings;
        _viewModel = viewModel;
        DataContext = _viewModel;

        InitializeComponent();

        _navTabButtons = [BtnNow, BtnClipboard, BtnLocalSend, BtnFileTray, BtnNotes, BtnCapture];
        foreach (var tab in _navTabButtons)
            tab.HoverStateChanged += OnNavTabHoverStateChanged;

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

        if (_viewModel.CaptureTab is not null)
        {
            _captureTabView = new CaptureTabView { DataContext = _viewModel.CaptureTab };
        }
        else
        {
            _captureTabView = new ComingSoonTabView("Chụp & Quay màn hình", "Kéo chọn vùng màn hình, chú thích nhanh, quay .mp4 và gửi thẳng LocalSend.");
        }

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
        _viewModel.IncomingStateChanged += OnIncomingStateChanged;
        _viewModel.Stage3StateChanged += OnStage3StateChanged;
        _viewModel.IncomingApproval.RequestClosePopup += OnIncomingRequestClose;
        if (_viewModel.CaptureTab is not null)
        {
            _viewModel.CaptureTab.RequestCollapseBeforeCapture += CollapseForCaptureAsync;
            _viewModel.CaptureTab.RequestCloseResultCard += OnIncomingRequestClose;
            _viewModel.CaptureTab.PropertyChanged += OnCaptureTabPropertyChanged;
        }
        _viewModel.NowTab.PropertyChanged += OnNowTabPropertyChanged;
        _viewModel.NowTab.LayoutHeightHintChanged += OnNowTabLayoutHeightHintChanged;
        _viewModel.LocalSendTab.PropertyChanged += OnLocalSendTabPropertyChanged;
        _viewModel.LocalSendTab.Peers.CollectionChanged += OnPeersCollectionChanged;
        _animator.FrameStepped += OnAnimatorFrameStepped;

        RegisterSpringChannels();

        _pointerTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(25) };
        _pointerTimer.Tick += OnPointerTick;
        _pointerTimer.Start();

        _clockTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        _clockTimer.Tick += OnClockTick;
        _clockTimer.Start();

        _displaySettleTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        _displaySettleTimer.Tick += OnDisplaySettleTick;

        SyncShellShape();
        UpdateActiveTabContent();
        RebuildMultiPeerWrapPanel();
        ApplyVisualState(_viewModel.EvaluateState(), snap: true);
    }

    private void RegisterSpringChannels()
    {
        _animator.SpeedMultiplier = _settings.AnimationSpeed;

        // Shell geometry channels (never touch Window.Width/Height or SetWindowPos here!)
        _animator.Register("Width", 132, v =>
        {
            _curW = Math.Max(4, v);
            Chrome.Width = _curW;
            ShadowLayer.Width = _curW;
            ContentHost.Width = _curW;
            UpdateContentClip();
        }, stiffness: SpringScalar.IslandStiffness, damping: SpringScalar.IslandDamping);

        _animator.Register("Height", 36, v =>
        {
            _curH = Math.Max(0, v);
            double renderH = Math.Max(0, _curH);
            Chrome.Height = renderH;
            ShadowLayer.Height = renderH;
            ContentHost.Height = renderH;
            UpdateContentClip();
        }, stiffness: SpringScalar.IslandStiffness, damping: SpringScalar.IslandDamping);

        _animator.Register("TopOffset", 0, v =>
        {
            _curTopOffset = v;
            IslandOffsetTransform.Y = v;
        }, stiffness: SpringScalar.IslandStiffness, damping: SpringScalar.IslandDamping);

        _animator.Register("Corner", 18, v =>
        {
            Chrome.CornerRadius = v;
            ShadowLayer.CornerRadius = v;
            UpdateContentClip();
        }, stiffness: SpringScalar.IslandStiffness, damping: SpringScalar.IslandDamping);

        _animator.Register("Ear", 8, v =>
        {
            Chrome.EarRadius = v;
            ShadowLayer.EarRadius = v;
            UpdateContentClip();
        }, stiffness: SpringScalar.IslandStiffness, damping: SpringScalar.IslandDamping);

        _animator.Register("ShellOpacity", 1.0, v =>
        {
            double op = Math.Clamp(v, 0.0, 1.0);
            Chrome.Opacity = op;
            ContentHost.Opacity = op;
        }, stiffness: 360.0, damping: 32.0);

        _animator.Register("ShadowOpacity", 0.0, v =>
        {
            ShadowLayer.Opacity = Math.Clamp(v, 0.0, 1.0);
        }, stiffness: SpringScalar.IslandStiffness, damping: SpringScalar.IslandDamping);
    }

    private void OnAnimatorFrameStepped()
    {
        if (_contentRevealed || _pendingRevealHost is null)
            return;

        double progress = PillLayoutMath.ComputeMorphProgress(
            _morphStartW, _morphStartH, _curW, _curH, _targetW, _targetH);

        if (progress >= PillLayoutMath.MorphRevealThreshold)
        {
            RevealContentHost(_pendingRevealHost, snap: false);
        }
    }

    private void RevealContentHost(FrameworkElement host, bool snap, bool slideExpanded = true)
    {
        _contentRevealed = true;
        _pendingRevealHost = null;

        if (snap)
        {
            host.BeginAnimation(OpacityProperty, null);
            host.Opacity = 1.0;
            if (host == ExpandedView)
            {
                ContentSlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
                ContentSlideTransform.Y = 0.0;
            }
            return;
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        host.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
        if (host == ExpandedView && slideExpanded)
        {
            ContentSlideTransform.Y = -4.0;
            ContentSlideTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
        }
    }

    private FrameworkElement? GetActiveContentHost(NotchVisualState state) => state switch
    {
        NotchVisualState.UltraThinStrip => UltraThinView,
        NotchVisualState.FullPill => _viewModel.ActiveOuterMode switch
        {
            OuterPillMode.Media => PillMediaHost,
            OuterPillMode.TransientToast => PillToastHost,
            OuterPillMode.AgentWorking => PillAgentHost,
            OuterPillMode.ActiveTransfer => PillTransferHost,
            _ => PillClockHost
        },
        NotchVisualState.Expanded => ExpandedView,
        NotchVisualState.DropToSend => DropToSendView,
        NotchVisualState.IncomingApproval => IncomingApprovalView,
        NotchVisualState.CaptureResult => CaptureResultView,
        _ => null
    };

    private void UpdateContentClip()
    {
        double inset = Chrome.Shape == IslandShape.Notch && _curW > 4.0 && _curH > 2.0
            ? Math.Clamp(Chrome.EarRadius, 0.0, Math.Min(_curW * 0.15, _curH * 0.48))
            : 0.0;
        if (Math.Abs(ContentHost.Padding.Left - inset) > 0.05)
            ContentHost.Padding = new Thickness(inset, 0, inset, 0);

        ContentHost.Clip = Chrome.CreateClipGeometry(_curW, _curH);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        WindowActivationHelper.SetToolWindowOnly(_hwnd);
        WindowAffinityHelper.Apply(_hwnd, _settings.HideIslandFromCapture);
        _hwndSource = HwndSource.FromHwnd(_hwnd);
        _hwndSource?.AddHook(WndProc);
        _globalHotkeyService?.Attach(_hwnd);
        _clipboardMonitor?.Attach(_hwnd);
        PositionFixedCanvasOnMonitor();
        ApplyVisualState(_viewModel.EvaluateState(), snap: true, forceTargetUpdate: true);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_globalHotkeyService?.ProcessWndProcMessage(msg, wParam) == true)
        {
            handled = true;
            return IntPtr.Zero;
        }

        if (msg == WindowActivationHelper.WmNcHitTest)
        {
            int screenX = unchecked((short)(lParam.ToInt64() & 0xFFFF));
            int screenY = unchecked((short)((lParam.ToInt64() >> 16) & 0xFFFF));
            var (scaleX, _) = GetEffectiveDpiScale();
            var (dipX, dipY) = IslandPointerTracker.ScreenPixelsToCanvasDip(
                screenX, screenY,
                _cachedMonitor.Bounds.Left, _cachedMonitor.Bounds.Top,
                _cachedMonitor.Bounds.Width, scaleX,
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

    public void AttachGlobalHotkeyService(GlobalHotkeyService? service)
    {
        _globalHotkeyService = service;
        if (_hwnd != IntPtr.Zero && service is not null)
            service.Attach(_hwnd);
    }

    public async Task CollapseForCaptureAsync()
    {
        await Dispatcher.InvokeAsync(() =>
        {
            _pointerTracker.SuppressHoverUntilExit();
            _viewModel.IsPinnedOpen = false;
            _viewModel.IsPointerInsideNotch = false;
            _viewModel.ResetCollapseDelay();
            ApplyVisualState(_viewModel.EvaluateState(), snap: true, forceTargetUpdate: true);
        });
    }

    public void RefreshSettings()
    {
        _cachedMonitor = MonitorInfoHelper.GetMonitorOrPrimary(_settings.SelectedMonitorDeviceName);
        _animator.SpeedMultiplier = _settings.AnimationSpeed;
        WindowAffinityHelper.Apply(_hwnd, _settings.HideIslandFromCapture);
        _viewModel.SyncVisualSettings();
        _viewModel.CaptureTab?.SyncFromSettings();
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

    private (double ScaleX, double ScaleY) GetEffectiveDpiScale()
    {
        if (_hwnd != IntPtr.Zero)
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            if (dpi.DpiScaleX > 0 && dpi.DpiScaleY > 0)
                return (dpi.DpiScaleX, dpi.DpiScaleY);
        }

        double fallback = _cachedMonitor.DpiScale > 0 ? _cachedMonitor.DpiScale : 1.0;
        return (fallback, fallback);
    }

    private void PositionFixedCanvasOnMonitor()
    {
        if (_isUpdatingWindowBounds)
            return;

        _isUpdatingWindowBounds = true;
        try
        {
            var (scaleX, scaleY) = GetEffectiveDpiScale();
            var (xPx, yPx, widthPx, heightPx) = PillLayoutMath.ComputeCanvasWindowBoundsPx(
                _cachedMonitor.Bounds.Left,
                _cachedMonitor.Bounds.Top,
                _cachedMonitor.Bounds.Width,
                scaleX,
                scaleY,
                FixedCanvasWidth,
                FixedCanvasHeight);

            if (Math.Abs(Width - FixedCanvasWidth) > 0.5)
                Width = FixedCanvasWidth;
            if (Math.Abs(Height - FixedCanvasHeight) > 0.5)
                Height = FixedCanvasHeight;

            if (_hwnd != IntPtr.Zero)
            {
                WindowActivationHelper.SetWindowBoundsPixels(_hwnd, xPx, yPx, widthPx, heightPx);
            }
            else
            {
                Left = xPx / scaleX;
                Top = yPx / scaleY;
            }
        }
        finally
        {
            _isUpdatingWindowBounds = false;
        }
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (_hwnd == IntPtr.Zero)
            return;

        _cachedMonitor = MonitorInfoHelper.GetMonitorOrPrimary(_settings.SelectedMonitorDeviceName);
        PositionFixedCanvasOnMonitor();
        ApplyVisualState(_viewModel.EvaluateState(), snap: true, forceTargetUpdate: true);
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _cachedMonitor = MonitorInfoHelper.GetMonitorOrPrimary(_settings.SelectedMonitorDeviceName);
            PositionFixedCanvasOnMonitor();
            ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);

            // Re-sync once Windows finishes Win+P topology and Per-Monitor DPI transitions
            _displaySettleTimer.Stop();
            _displaySettleTimer.Start();
        });
    }

    private void OnDisplaySettleTick(object? sender, EventArgs e)
    {
        _displaySettleTimer.Stop();
        _cachedMonitor = MonitorInfoHelper.GetMonitorOrPrimary(_settings.SelectedMonitorDeviceName);
        PositionFixedCanvasOnMonitor();
        ApplyVisualState(_viewModel.EvaluateState(), snap: true, forceTargetUpdate: true);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(NotchViewModel.ActiveTab))
        {
            UpdateActiveTabContent();
            UpdateNavTabLabelSuppression();
            if (_viewModel.VisualState == NotchVisualState.Expanded)
                ApplyVisualState(NotchVisualState.Expanded, snap: false, forceTargetUpdate: true);
        }
        else if (e.PropertyName == nameof(NotchViewModel.ActiveOuterMode))
        {
            if (_viewModel.VisualState == NotchVisualState.FullPill && _viewModel.ActiveOuterMode != _lastOuterMode)
                ApplyVisualState(NotchVisualState.FullPill, snap: false, forceTargetUpdate: true);
        }
        else if (e.PropertyName is nameof(NotchViewModel.ToastTitle) or nameof(NotchViewModel.ToastSubtitle) or nameof(NotchViewModel.ShowClockDateOnPill))
        {
            if (_viewModel.VisualState == NotchVisualState.FullPill)
                ApplyVisualState(NotchVisualState.FullPill, snap: false, forceTargetUpdate: true);
        }
    }

    private void OnToastStateChanged()
    {
        Dispatcher.BeginInvoke(() =>
            ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true));
    }

    private void OnIncomingStateChanged()
    {
        Dispatcher.BeginInvoke(() =>
            ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true));
    }

    private void OnStage3StateChanged()
    {
        Dispatcher.BeginInvoke(() =>
            ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true));
    }

    private void OnIncomingRequestClose()
    {
        void Handle()
        {
            _pointerTracker.SuppressHoverUntilExit();
            _viewModel.IsPinnedOpen = false;
            _viewModel.IsPointerInsideNotch = false;
            _viewModel.ResetCollapseDelay();
            ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
        }

        if (Dispatcher.CheckAccess())
            Handle();
        else
            Dispatcher.BeginInvoke(DispatcherPriority.Send, Handle);
    }

    private void OnNowTabLayoutHeightHintChanged()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_viewModel.VisualState == NotchVisualState.Expanded && _viewModel.ActiveTab == NotchTabKind.Now)
                ApplyVisualState(NotchVisualState.Expanded, snap: false, forceTargetUpdate: true);
        });
    }

    private void OnCaptureTabPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CaptureTabViewModel.ActiveCaptureMode) &&
            _viewModel.VisualState == NotchVisualState.Expanded &&
            _viewModel.ActiveTab == NotchTabKind.Capture)
        {
            ApplyVisualState(NotchVisualState.Expanded, snap: false, forceTargetUpdate: true);
        }
    }

    private void OnNowTabPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(NowTabViewModel.IsPlaying) or nameof(NowTabViewModel.HasMedia) or nameof(NowTabViewModel.HasWorkingAgent))
        {
            var next = _viewModel.EvaluateState();
            if (next != _lastAppliedState || next is NotchVisualState.FullPill or NotchVisualState.UltraThinStrip or NotchVisualState.Expanded)
                ApplyVisualState(next, snap: false, forceTargetUpdate: true);
        }
        else if (e.PropertyName is nameof(NowTabViewModel.MediaTitle)
                 or nameof(NowTabViewModel.MediaArtist)
                 or nameof(NowTabViewModel.AgentSummaryText)
                 or nameof(NowTabViewModel.ClockTime)
                 or nameof(NowTabViewModel.ClockDate))
        {
            if (_viewModel.VisualState is NotchVisualState.FullPill or NotchVisualState.UltraThinStrip)
                ApplyVisualState(_viewModel.VisualState, snap: false, forceTargetUpdate: true);
        }
    }

    private void OnLocalSendTabPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LocalSendTabViewModel.IsSending))
        {
            var next = _viewModel.EvaluateState();
            if (next != _lastAppliedState || (next == NotchVisualState.FullPill && _viewModel.ActiveOuterMode != _lastOuterMode))
                ApplyVisualState(next, snap: false, forceTargetUpdate: true);
        }
    }

    private void OnPeersCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RebuildMultiPeerWrapPanel();
        if (_viewModel.VisualState == NotchVisualState.DropToSend)
            ApplyVisualState(NotchVisualState.DropToSend, snap: false, forceTargetUpdate: true);
    }

    private void RebuildMultiPeerWrapPanel()
    {
        MultiPeerWrapPanel.Children.Clear();
        if (_viewModel.LocalSendTab.Peers.Count < 2)
            return;

        MultiPeerWrapPanel.Children.Add(CreateDropTile("Khay file", "IconBookmark", "AccentPrimaryBrush", null, DropToTray_Drop));
        foreach (var peer in _viewModel.LocalSendTab.Peers)
        {
            MultiPeerWrapPanel.Children.Add(CreateDropTile(peer.Alias, "IconSmartphone", "DoneFgBrush", peer, DropToPeer_Drop));
        }
    }

    private Border CreateDropTile(string label, string iconResourceKey, string strokeResourceKey, object? tag, DragEventHandler dropHandler)
    {
        var border = new Border
        {
            Width = 138,
            Height = 102,
            Margin = new Thickness(4),
            Background = (Brush)FindResource("CardBgBrush"),
            BorderBrush = (Brush)FindResource("DashedBorderBrush"),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(12),
            AllowDrop = true,
            Tag = tag
        };
        border.Drop += dropHandler;
        border.DragOver += DropTarget_DragOver;
        border.DragEnter += DropTile_DragEnter;
        border.DragLeave += DropTile_DragLeave;

        var grid = new Grid();
        var dashedRect = new System.Windows.Shapes.Rectangle
        {
            RadiusX = 12,
            RadiusY = 12,
            StrokeThickness = 1.5,
            StrokeDashArray = new DoubleCollection { 4, 3 },
            IsHitTestVisible = false
        };
        dashedRect.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new System.Windows.Data.Binding("BorderBrush") { Source = border });

        var stack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(8)
        };
        var icon = new System.Windows.Shapes.Path
        {
            Data = (Geometry)FindResource(iconResourceKey),
            Style = (Style)FindResource("LucideIconPathStyle"),
            Width = 20,
            Height = 20,
            Stroke = (Brush)FindResource(strokeResourceKey),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var text = new TextBlock
        {
            Text = label,
            Style = (Style)FindResource("BaseTextStyle"),
            FontSize = 12,
            FontWeight = FontWeights.Medium,
            Margin = new Thickness(0, 8, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        stack.Children.Add(icon);
        stack.Children.Add(text);
        grid.Children.Add(dashedRect);
        grid.Children.Add(stack);
        border.Child = grid;
        return border;
    }

    public void ApplyWindowStateReading(WindowStateReading reading)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _viewModel.IsExclusiveFullscreen = reading.IsExclusiveFullscreen;
            _viewModel.HasMaximizedWindow = reading.HasMaximizedWindow;
            _viewModel.IsWindowMovingOrResizing = reading.IsWindowMovingOrResizing;

            TopDragCatchStrip.IsHitTestVisible = !reading.IsWindowMovingOrResizing && _viewModel.VisualState != NotchVisualState.Hidden;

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
        else if (_viewModel.VisualState != NotchVisualState.IncomingApproval && _viewModel.VisualState != NotchVisualState.CaptureResult)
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

        var (scaleX, _) = GetEffectiveDpiScale();
        var (dipX, dipY) = IslandPointerTracker.ScreenPixelsToCanvasDip(
            cx, cy,
            _cachedMonitor.Bounds.Left, _cachedMonitor.Bounds.Top,
            _cachedMonitor.Bounds.Width, scaleX,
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

        _viewModel.IncomingApproval.IsPointerHovering = isInside && _viewModel.VisualState == NotchVisualState.IncomingApproval;
        if (_viewModel.CaptureTab is not null)
            _viewModel.CaptureTab.IsResultCardHovering = isInside && _viewModel.VisualState == NotchVisualState.CaptureResult;

        bool isInteractiveToast = _viewModel.HasActionableToast || _viewModel.HasDismissibleToast;
        bool suppressFullPillHoverExpand = _viewModel.VisualState == NotchVisualState.FullPill &&
            (_viewModel.ActiveOuterMode == OuterPillMode.Recording ||
             (_viewModel.ActiveOuterMode == OuterPillMode.TransientToast && isInteractiveToast));

        _viewModel.IsHoveringActionableToast = isInside &&
            _viewModel.VisualState == NotchVisualState.FullPill &&
            _viewModel.ActiveOuterMode == OuterPillMode.TransientToast &&
            isInteractiveToast;

        var currentRect = GetCurrentShellRect();
        double trailingGuard = ContentHost.Padding.Right + 32.0;
        bool isOverMicDotZone = _viewModel.IsMicInUse &&
            _viewModel.VisualState is NotchVisualState.FullPill or NotchVisualState.UltraThinStrip &&
            isInside &&
            dipX >= (currentRect.Left + currentRect.Width - trailingGuard);

        if ((suppressFullPillHoverExpand || isOverMicDotZone) && !_viewModel.IsPinnedOpen)
            isInside = false;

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
        var previousOuterMode = _lastOuterMode;
        _lastAppliedState = state;
        _lastOuterMode = _viewModel.ActiveOuterMode;
        _lastTab = _viewModel.ActiveTab;

        if (previousState == NotchVisualState.Expanded &&
            state is NotchVisualState.FullPill or NotchVisualState.UltraThinStrip or NotchVisualState.AutoHidden or NotchVisualState.IncomingApproval or NotchVisualState.CaptureResult &&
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
        double pillTop = isPill ? 8.0 : 0.0;
        double dpi = GetEffectiveDpiScale().ScaleX;

        UltraThinView.Visibility = state == NotchVisualState.UltraThinStrip ? Visibility.Visible : Visibility.Collapsed;
        FullPillView.Visibility = state == NotchVisualState.FullPill ? Visibility.Visible : Visibility.Collapsed;
        ExpandedView.Visibility = state == NotchVisualState.Expanded ? Visibility.Visible : Visibility.Collapsed;
        DropToSendView.Visibility = state == NotchVisualState.DropToSend ? Visibility.Visible : Visibility.Collapsed;
        IncomingApprovalView.Visibility = state == NotchVisualState.IncomingApproval ? Visibility.Visible : Visibility.Collapsed;
        CaptureResultView.Visibility = state == NotchVisualState.CaptureResult ? Visibility.Visible : Visibility.Collapsed;

        double w, h, topOffset, corner, ear, shellOp, shadowOp;

        switch (state)
        {
            case NotchVisualState.AutoHidden:
                w = 140.0;
                h = 0.0;
                topOffset = isPill ? -12.0 : -10.0;
                corner = 6.0;
                ear = 0.0;
                shellOp = 0.0;
                shadowOp = 0.0;
                break;

            case NotchVisualState.UltraThinStrip:
                if (_viewModel.NowTab.IsPlaying)
                {
                    w = 120.0;
                }
                else
                {
                    double clockW = PillWidthMeasurer.MeasureTextWidth(_viewModel.NowTab.ClockTime, 11.0, FontWeights.Medium, dpi);
                    w = PillLayoutMath.ComputePillWidth(0, clockW, 0, 0, 96.0, 132.0);
                }
                w = PillLayoutMath.AddMicIndicatorWidth(w, _viewModel.IsMicInUse, 160.0);
                h = 24.0;
                topOffset = isPill ? 6.0 : 0.0;
                corner = 12.0;
                ear = isPill ? 0.0 : 6.0;
                shellOp = 1.0;
                shadowOp = isPill ? 0.85 : 0.0;
                break;

            case NotchVisualState.FullPill:
                (w, h, ear) = MeasureFullPillTarget(isPill, dpi);
                topOffset = pillTop;
                corner = h / 2.0;
                shellOp = 1.0;
                shadowOp = isPill ? 1.0 : 0.0;
                break;

            case NotchVisualState.Expanded:
                (w, h) = GetExpandedSizeForTab(_viewModel.ActiveTab);
                topOffset = pillTop;
                corner = 28.0;
                ear = isPill ? 0.0 : 12.0;
                shellOp = 1.0;
                shadowOp = 1.0;
                break;

            case NotchVisualState.DropToSend:
                (w, h) = PillLayoutMath.ComputeDropToSendSize(_viewModel.LocalSendTab.Peers.Count);
                topOffset = pillTop;
                corner = 28.0;
                ear = isPill ? 0.0 : 12.0;
                shellOp = 1.0;
                shadowOp = 1.0;
                break;

            case NotchVisualState.IncomingApproval:
                w = 380.0;
                h = (_viewModel.IncomingApproval.IsAwaitingDecision && _viewModel.IncomingApproval.IsTextOnly) ? 180.0 : 104.0;
                topOffset = pillTop;
                corner = 28.0;
                ear = isPill ? 0.0 : 12.0;
                shellOp = 1.0;
                shadowOp = 1.0;
                break;

            case NotchVisualState.CaptureResult:
                w = 380.0;
                h = 104.0;
                topOffset = pillTop;
                corner = 28.0;
                ear = isPill ? 0.0 : 12.0;
                shellOp = 1.0;
                shadowOp = 1.0;
                break;

            default:
                w = 132.0;
                h = 36.0;
                topOffset = pillTop;
                corner = 18.0;
                ear = isPill ? 0.0 : 8.0;
                shellOp = 1.0;
                shadowOp = isPill ? 1.0 : 0.0;
                break;
        }

        if (ear > 0.0 && w > 0.0)
            w += ear * 2.0;

        _targetW = w;
        _targetH = h;
        _targetTopOffset = topOffset;

        bool stateOrModeChanged = previousState != state || (state == NotchVisualState.FullPill && previousOuterMode != _viewModel.ActiveOuterMode);
        double delta = Math.Max(Math.Abs(w - _curW), Math.Abs(h - _curH));
        var activeHost = GetActiveContentHost(state);

        if (activeHost is null)
        {
            _pendingRevealHost = null;
            _contentRevealed = true;
        }

        if (snap)
        {
            _morphStartW = w;
            _morphStartH = h;
            _animator.SnapTo("Width", w);
            _animator.SnapTo("Height", h);
            _animator.SnapTo("TopOffset", topOffset);
            _animator.SnapTo("Corner", corner);
            _animator.SnapTo("Ear", ear);
            _animator.SnapTo("ShellOpacity", shellOp);
            _animator.SnapTo("ShadowOpacity", shadowOp);
            if (activeHost is not null)
                RevealContentHost(activeHost, snap: true);
        }
        else
        {
            if (activeHost is not null && stateOrModeChanged && delta >= PillLayoutMath.MicroMorphDeltaThreshold)
            {
                _morphStartW = _curW;
                _morphStartH = _curH;
                _contentRevealed = false;
                _pendingRevealHost = activeHost;
                activeHost.BeginAnimation(OpacityProperty, null);
                activeHost.Opacity = 0.0;
            }
            else if (activeHost is not null && (stateOrModeChanged || (_pendingRevealHost is null && activeHost.Opacity < 0.99)))
            {
                RevealContentHost(activeHost, snap: false, slideExpanded: previousState != NotchVisualState.Expanded);
            }

            _animator.AnimateTo("Width", w);
            _animator.AnimateTo("Height", h);
            _animator.AnimateTo("TopOffset", topOffset);
            _animator.AnimateTo("Corner", corner);
            _animator.AnimateTo("Ear", ear);
            _animator.AnimateTo("ShellOpacity", shellOp);
            _animator.AnimateTo("ShadowOpacity", shadowOp);
        }
    }

    private (double Width, double Height, double Ear) MeasureFullPillTarget(bool isPill, double dpi)
    {
        switch (_viewModel.ActiveOuterMode)
        {
            case OuterPillMode.Media:
                {
                    double titleW = Math.Min(148.0, PillWidthMeasurer.MeasureTextWidth(_viewModel.NowTab.MediaTitle, 12.0, FontWeights.SemiBold, dpi));
                    double artistW = _viewModel.NowTab.HasMediaArtist
                        ? Math.Min(76.0, PillWidthMeasurer.MeasureTextWidth(_viewModel.NowTab.MediaArtist, 11.0, FontWeights.Regular, dpi))
                        : 0.0;
                    double gaps = _viewModel.NowTab.HasMediaArtist ? 24.0 : 16.0;
                    double w = PillLayoutMath.ComputePillWidth(24.0, titleW + artistW, 24.0, gaps, 264.0, 320.0);
                    w = PillLayoutMath.AddMicIndicatorWidth(w, _viewModel.IsMicInUse, 348.0);
                    return (w, 36.0, isPill ? 0.0 : 8.0);
                }

            case OuterPillMode.SystemFlyout:
                {
                    double w = PillLayoutMath.AddMicIndicatorWidth(220.0, _viewModel.IsMicInUse, 248.0);
                    return (w, 36.0, isPill ? 0.0 : 8.0);
                }

            case OuterPillMode.Recording:
                {
                    double elapsedW = PillWidthMeasurer.MeasureTextWidth(_viewModel.CaptureTab?.RecordingElapsedText ?? "00:00", 12.0, FontWeights.SemiBold, dpi);
                    double w = PillLayoutMath.ComputePillWidth(16.0, elapsedW, 69.0, 12.0, 196.0, 224.0);
                    w = PillLayoutMath.AddMicIndicatorWidth(w, _viewModel.IsMicInUse, 252.0);
                    return (w, 36.0, isPill ? 0.0 : 8.0);
                }

            case OuterPillMode.TransientToast:
                {
                    double titleW = PillWidthMeasurer.MeasureTextWidth(_viewModel.ToastTitle, 12.0, FontWeights.SemiBold, dpi);
                    double subW = string.IsNullOrEmpty(_viewModel.ToastSubtitle)
                        ? 0.0
                        : Math.Min(180.0, PillWidthMeasurer.MeasureTextWidth(_viewModel.ToastSubtitle, 11.0, FontWeights.Regular, dpi));
                    double gaps = string.IsNullOrEmpty(_viewModel.ToastSubtitle) ? 8.0 : 16.0;
                    double dismissW = _viewModel.HasDismissibleToast ? 28.0 : 0.0;
                    double w = PillLayoutMath.ComputePillWidth(20.0, titleW + subW, dismissW, gaps, 200.0, _viewModel.HasDismissibleToast ? 396.0 : 360.0);
                    w = PillLayoutMath.AddMicIndicatorWidth(w, _viewModel.IsMicInUse, _viewModel.HasDismissibleToast ? 424.0 : 388.0);
                    return (w, 36.0, isPill ? 0.0 : 8.0);
                }

            case OuterPillMode.AgentWorking:
                {
                    double aiW = PillWidthMeasurer.MeasureTextWidth("AI", 12.0, FontWeights.SemiBold, dpi);
                    double badgeW = PillWidthMeasurer.MeasureTextWidth(_viewModel.NowTab.AgentSummaryText, 11.0, FontWeights.SemiBold, dpi) + 16.0;
                    double w = PillLayoutMath.ComputePillWidth(16.0, aiW, badgeW, 16.0, 176.0, 228.0);
                    w = PillLayoutMath.AddMicIndicatorWidth(w, _viewModel.IsMicInUse, 256.0);
                    return (w, 36.0, isPill ? 0.0 : 8.0);
                }

            case OuterPillMode.ActiveTransfer:
                {
                    double labelW = PillWidthMeasurer.MeasureTextWidth("Đang gửi", 12.0, FontWeights.Medium, dpi);
                    double pctW = PillWidthMeasurer.MeasureTextWidth("100%", 12.0, FontWeights.SemiBold, dpi);
                    double w = PillLayoutMath.ComputePillWidth(16.0, labelW, pctW, 16.0, 224.0, 304.0);
                    w = PillLayoutMath.AddMicIndicatorWidth(w, _viewModel.IsMicInUse, 332.0);
                    return (w, 44.0, isPill ? 0.0 : 9.0);
                }

            default: // Clock
                {
                    double clockW = PillWidthMeasurer.MeasureTextWidth(_viewModel.NowTab.ClockTime, 15.0, FontWeights.Medium, dpi);
                    if (_viewModel.ShowClockDateOnPill)
                    {
                        double dateW = PillWidthMeasurer.MeasureTextWidth(_viewModel.NowTab.ClockDate, 11.0, FontWeights.Regular, dpi);
                        double w = PillLayoutMath.ComputePillWidth(0.0, dateW + clockW, 0.0, 8.0, 196.0, 240.0);
                        w = PillLayoutMath.AddMicIndicatorWidth(w, _viewModel.IsMicInUse, 268.0);
                        return (w, 36.0, isPill ? 0.0 : 8.0);
                    }
                    double simpleW = PillLayoutMath.ComputePillWidth(0.0, clockW, 0.0, 0.0, 132.0, 168.0);
                    simpleW = PillLayoutMath.AddMicIndicatorWidth(simpleW, _viewModel.IsMicInUse, 196.0);
                    return (simpleW, 36.0, isPill ? 0.0 : 8.0);
                }
        }
    }

    private (double Width, double Height) GetExpandedSizeForTab(NotchTabKind tab)
    {
        double btExtra = _viewModel.NowTab.HasBluetoothDevices ? 36.0 : 0.0;
        return tab switch
        {
            NotchTabKind.Now => _viewModel.NowTab.HasMedia
                ? (620.0, 280.0 + btExtra)
                : (620.0, 264.0 + btExtra),
            NotchTabKind.Clipboard => (620.0, 320.0),
            NotchTabKind.FileTray => (620.0, 308.0),
            NotchTabKind.Notes => (620.0, 320.0),
            NotchTabKind.LocalSend => (620.0, 380.0),
            NotchTabKind.Capture => CaptureModeHelper.ResolveExpandedHeight(_viewModel.CaptureTab?.ActiveCaptureMode ?? CaptureModeHelper.DefaultMode) is double capH
                ? (620.0, capH)
                : (620.0, 296.0),
            _ => (620.0, 280.0)
        };
    }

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
            bool wasIncoming = _viewModel.VisualState == NotchVisualState.IncomingApproval;
            bool wasCaptureResult = _viewModel.VisualState == NotchVisualState.CaptureResult;
            _viewModel.IsPinnedOpen = false;
            _viewModel.IsPointerInsideNotch = false;
            _viewModel.IsDragOverDropZone = false;
            if (wasIncoming)
            {
                _pointerTracker.SuppressHoverUntilExit();
                _viewModel.ResetCollapseDelay();
                _viewModel.IncomingApproval.DismissCommand.Execute(null);
            }
            else if (wasCaptureResult)
            {
                _pointerTracker.SuppressHoverUntilExit();
                _viewModel.ResetCollapseDelay();
                _viewModel.CaptureTab?.DismissCaptureResultCommand.Execute(null);
            }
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

    private async void DropToLocalSendTile_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (sender is Border bd)
        {
            bd.BorderBrush = (Brush)FindResource("DashedBorderBrush");
            bd.Background = (Brush)FindResource("CardBgBrush");
        }
        _viewModel.IsDragOverDropZone = false;

        if (_viewModel.LocalSendTab.Peers.Count == 1)
        {
            var peer = _viewModel.LocalSendTab.Peers[0];
            _viewModel.SelectTabCommand.Execute(NotchTabKind.LocalSend);
            ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
            await SendDropDataToPeerAsync(peer, e);
        }
        else
        {
            _viewModel.IsPinnedOpen = false;
            _viewModel.IsPointerInsideNotch = false;
            _pointerTracker.SuppressHoverUntilExit();
            if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files)
            {
                _viewModel.LocalSendTab.AddPathsToTray(files);
                _viewModel.ShowTransientToast("Chưa có thiết bị LAN", "Đã giữ tệp ở Khay file", "Check", TimeSpan.FromMilliseconds(2500));
            }
            else if (e.Data.GetDataPresent(DataFormats.UnicodeText))
            {
                _viewModel.ShowTransientToast("Chưa có thiết bị LAN", "Không thể gửi văn bản lúc này", "Copy", TimeSpan.FromMilliseconds(2500));
            }
            ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
        }
    }

    private async void DropToPeer_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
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
            await SendDropDataToPeerAsync(peer, e);
        }
    }

    private async Task SendDropDataToPeerAsync(LocalSendPeer peer, DragEventArgs e)
    {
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

    private void OnNavTabHoverStateChanged(ExpandingNavTabButton _) => UpdateNavTabLabelSuppression();

    private void UpdateNavTabLabelSuppression()
    {
        bool hoveringInactive = false;
        foreach (var tab in _navTabButtons)
        {
            if (tab.IsMouseOver && !tab.IsActive)
            {
                hoveringInactive = true;
                break;
            }
        }

        foreach (var tab in _navTabButtons)
            tab.SuppressActiveLabel = hoveringInactive && tab.IsActive;
    }

    private void TabButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string tag && Enum.TryParse<NotchTabKind>(tag, out var kind))
        {
            _viewModel.SelectTabCommand.Execute(kind);
            UpdateActiveTabContent();
            UpdateNavTabLabelSuppression();
            ApplyVisualState(NotchVisualState.Expanded, snap: false, forceTargetUpdate: true);
        }
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.OpenSettingsCommand.Execute(null);
    }

    private void MicPrivacyButton_Click(object sender, RoutedEventArgs e)
    {
        _pointerTracker.SuppressHoverUntilExit();
        _viewModel.IsPinnedOpen = false;
        _viewModel.IsPointerInsideNotch = false;
        _viewModel.ResetCollapseDelay();
        _viewModel.ToggleMicMuteCommand.Execute(null);
        e.Handled = true;
    }

    private void PillToastHost_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_viewModel.HasActionableToast)
            return;
        _pointerTracker.SuppressHoverUntilExit();
        _viewModel.IsPinnedOpen = false;
        _viewModel.IsPointerInsideNotch = false;
        _viewModel.ResetCollapseDelay();
        _viewModel.InvokeToastClick();
        e.Handled = true;
    }

    private void DismissToastButton_Click(object sender, RoutedEventArgs e)
    {
        _pointerTracker.SuppressHoverUntilExit();
        _viewModel.DismissToast();
        e.Handled = true;
    }

    private void DismissToastButton_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }

    private void RecordingTimer_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_viewModel.CaptureTab is not null)
            _viewModel.CaptureTab.ActiveCaptureMode = CaptureModeHelper.RecordingTimerTargetMode;
        _viewModel.SelectTabCommand.Execute(NotchTabKind.Capture);
        _wasInsideWhilePinned = false;
        _viewModel.IsPinnedOpen = true;
        UpdateActiveTabContent();
        UpdateNavTabLabelSuppression();
        ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
        e.Handled = true;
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
            NotchTabKind.Capture => _captureTabView,
            _ => _nowTabView
        };
    }

    protected override void OnClosed(EventArgs e)
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.ToastStateChanged -= OnToastStateChanged;
        _viewModel.IncomingStateChanged -= OnIncomingStateChanged;
        _viewModel.Stage3StateChanged -= OnStage3StateChanged;
        _viewModel.IncomingApproval.RequestClosePopup -= OnIncomingRequestClose;
        if (_viewModel.CaptureTab is not null)
        {
            _viewModel.CaptureTab.RequestCollapseBeforeCapture -= CollapseForCaptureAsync;
            _viewModel.CaptureTab.RequestCloseResultCard -= OnIncomingRequestClose;
            _viewModel.CaptureTab.PropertyChanged -= OnCaptureTabPropertyChanged;
        }
        _viewModel.NowTab.PropertyChanged -= OnNowTabPropertyChanged;
        _viewModel.NowTab.LayoutHeightHintChanged -= OnNowTabLayoutHeightHintChanged;
        _viewModel.LocalSendTab.PropertyChanged -= OnLocalSendTabPropertyChanged;
        _viewModel.LocalSendTab.Peers.CollectionChanged -= OnPeersCollectionChanged;
        foreach (var tab in _navTabButtons)
            tab.HoverStateChanged -= OnNavTabHoverStateChanged;
        _animator.FrameStepped -= OnAnimatorFrameStepped;
        _hwndSource?.RemoveHook(WndProc);
        _clipboardMonitor?.Dispose();
        _pointerTimer.Stop();
        _clockTimer.Stop();
        _displaySettleTimer.Stop();
        _displaySettleTimer.Tick -= OnDisplaySettleTick;
        _animator.Dispose();
        base.OnClosed(e);
    }
}
