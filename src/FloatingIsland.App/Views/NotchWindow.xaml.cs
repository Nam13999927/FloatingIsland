using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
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
using FloatingIsland.Core.Theme;
using FloatingIsland.Platform.Capture;
using FloatingIsland.Platform.LiquidGlass;
using FloatingIsland.Platform.Windowing;
using Microsoft.Win32;

namespace FloatingIsland.App.Views;

public partial class NotchWindow : Window
{
    public const double BaseLayoutWidth = IslandScaleCalculator.BaseLayoutWidthDip;
    public const double BaseLayoutHeight = IslandScaleCalculator.BaseLayoutHeightDip;
    public const double FixedCanvasWidth = IslandScaleCalculator.CanvasWidthDip;
    public const double FixedCanvasHeight = IslandScaleCalculator.CanvasHeightDip;

    public event Action? MonitorConfigurationChanged;
    public event Action<string?>? LiquidGlassStatusChanged;

    public bool IsLiquidGlassLiveActive => _liquidGlassHost?.IsLiveActive == true;
    public string? LiquidGlassFallbackReason => _liquidGlassFallbackReason;

    private readonly AppSettings _settings;
    private readonly NotchViewModel _viewModel;
    private readonly SpringAnimator _animator = new();
    private readonly IslandPointerTracker _pointerTracker = new(TimeSpan.FromMilliseconds(120), TimeSpan.FromMilliseconds(100));
    private readonly DispatcherTimer _pointerTimer;
    private readonly DispatcherTimer _clockTimer;
    private readonly DispatcherTimer _displaySettleTimer;
    private bool _isUpdatingWindowBounds;
    private bool _pendingRepositionAfterDpi;
    private int _repositionRetryCount;

    private NowTabView? _nowTabView;
    private FileTrayTabView? _fileTrayTabView;
    private LocalSendTabView? _localSendTabView;
    private FrameworkElement? _clipboardTabView;
    private FrameworkElement? _notesTabView;
    private FrameworkElement? _captureTabView;
    private DispatcherTimer? _idleGcTimer;
    private TimeSpan? _idleQuietSinceElapsed;
    private TimeSpan? _lastIdleCompactingGcElapsed;
    private bool _wasMediaPlaying;

    internal const long OptimizedGcHeapThresholdBytes = IdleCompactingGcPolicy.HeapThresholdBytes;

    internal static bool ShouldTriggerOptimizedGc(long totalMemoryBytes, long thresholdBytes = OptimizedGcHeapThresholdBytes) =>
        totalMemoryBytes > thresholdBytes;
    private readonly ExpandingNavTabButton[] _navTabButtons;
    private GlobalHotkeyService? _globalHotkeyService;
    private IslandThemeService? _themeService;
    private WpfClipboardMonitor? _clipboardMonitor;
    private DateTimeOffset _lastClipboardTimeRefresh = DateTimeOffset.MinValue;

    private NotchVisualState _lastAppliedState = NotchVisualState.FullPill;
    private OuterPillMode _lastOuterMode = OuterPillMode.Clock;
    private SatelliteActivityKind _lastSatelliteKind = SatelliteActivityKind.None;
    private SatelliteActivityKind _lastInlineActivityKind = SatelliteActivityKind.None;
    private NotchTabKind _lastTab = NotchTabKind.Now;
    private MonitorBounds _cachedMonitor;
    private IntPtr _hwnd;
    private IntPtr _previousForegroundHwnd;
    private HwndSource? _hwndSource;

    private double _curW = 132.0;
    private double _curH = 36.0;
    private double _curTopOffset;
    private double _targetW = 132.0;
    private double _targetH = 36.0;
    private double _targetTopOffset;
    private double _targetEar = PillLayoutMath.NotchEarRadius;
    private double _morphStartW = 132.0;
    private double _morphStartH = 36.0;
    private double _curSatX = 450.0;
    private double _curSatY = 8.0;
    private double _curSatW = 96.0;
    private double _curSatH = 36.0;
    private double _curSatScale = 0.96;
    private double _curSatOpacity;
    private bool _satHitTestable;
    private bool _satWasVisible;
    private bool _satExiting;
    private bool _pendingSatelliteReveal;
    private double _pendingSatTargetX;
    private double _pendingSatTargetTop;
    private double _pendingSatTargetW;
    private double _pendingSatTargetH;
    private double _pendingSatTargetCorner;
    private bool _pendingSatIsAutoHidden;
    private IslandScaleProfile _scaleProfile = new(1.0, 1.0);
    private double _curMainScale = 1.0;
    private double _targetMainScale = 1.0;
    private int _displaySettlePass;
    private bool _contentRevealed = true;
    private FrameworkElement? _pendingRevealHost;
    private int _revealGeneration;
    private readonly RectangleGeometry _pillClipGeometry = new();
    private double _lastNotchClipW = double.NaN;
    private double _lastNotchClipH = double.NaN;
    private double _lastNotchClipCorner = double.NaN;
    private double _lastNotchClipEar = double.NaN;
    private double _shadowTargetW = 132.0;
    private double _shadowTargetH = 36.0;
    private readonly SatelliteGeometryCoalescer _satelliteGeometryCoalescer = new();
    private double _satShadowTargetW = 96.0;
    private double _satShadowTargetH = 36.0;
    private bool _wasInsideWhilePinned;
    private bool _isApplyingVisualState;
    private string? _lastAnnouncedToastKey;
    private int _openPopupCount;
    private ContextMenu? _activeFocusContextMenu;
    private ContextMenu? _activeBatteryContextMenu;
    private readonly BatteryPopoverDismissGuard _batteryDismissGuard = new();
    private readonly BatteryPopoverHoverGraceTracker _batteryHoverGrace = new();
    private readonly HoldToHideKeyboardGuard _holdToHideGuard = new();
    private volatile bool _isPeekHidden;
    private bool _isWindowClosed;
    private double _curPeekHideOpacity = 1.0;
    private bool _suppressBatteryClickAfterPreview;
    private bool _lastBatteryLowVisible;

    // Liquid Glass GPU host state (allocated ONLY while LiquidGlass live mode is active)
    private static readonly SolidColorBrush HitTestTransparentBrush = CreateFrozenHitTestBrush();
    private LiquidGlassHostController? _liquidGlassHost;
    private bool _isHighContrastActive;
    private bool _isReduceTransparencyActive;
    private bool _liquidGlassChromeOverridden;
    private bool _liquidGlassFallbackLatched;
    private string? _liquidGlassBoundMonitorDevice;
    private FloatingIsland.Core.Theme.RectPx _liquidGlassBoundMonitorBounds;
    private (int WidthPx, int HeightPx) _liquidGlassBoundCanvasPx;
    private (int X, int Y, int W, int H) _lastCanvasBoundsPx;
    private string? _liquidGlassFallbackReason;
    private double _lastCursorCanvasDipX = FixedCanvasWidth / 2.0;
    private double _lastCursorCanvasDipY = 18.0;
    private TimeSpan? _lastCursorMoveElapsed;
    private bool _contentClipDirty;
    private TimeSpan? _lastHoverStepElapsed;
    private double _liquidGlassHoverIntensity;
    private bool _isPointerInsideForGlass;
    private readonly System.Diagnostics.Stopwatch _glassClock = System.Diagnostics.Stopwatch.StartNew();

    private static SolidColorBrush CreateFrozenHitTestBrush()
    {
        var b = new SolidColorBrush(Color.FromArgb(0x01, 0x00, 0x00, 0x00));
        b.Freeze();
        return b;
    }

    private void SetPopupOpen(bool isOpen)
    {
        if (isOpen)
            _openPopupCount++;
        else if (_openPopupCount > 0)
            _openPopupCount--;

        _viewModel.IsPopupOpen = _openPopupCount > 0;
    }

    public bool IsInternalDragActive { get; set; }
    public double CurrentNotchHeight => Math.Max(0, _curH);

    internal bool IsBusyForBackgroundGc =>
        _animator.IsRunning ||
        _satExiting ||
        _pendingSatelliteReveal ||
        _viewModel.VisualState is NotchVisualState.Expanded
            or NotchVisualState.DropToSend
            or NotchVisualState.IncomingApproval
            or NotchVisualState.QrShare
            or NotchVisualState.CaptureResult ||
        _isPointerInsideForGlass;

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

        // Tabs are created lazily on first access in GetOrCreateTabView() to minimize startup RAM and XAML load.

        if (clipboardStore is not null)
        {
            _clipboardMonitor = new WpfClipboardMonitor(clipboardStore, Dispatcher, _settings);
            _clipboardMonitor.ItemCaptured += payload =>
            {
                if (_settings.ShowCopyToastOnIsland)
                    _viewModel.ShowTransientToast(payload.Title, payload.Subtitle, "Copy");
            };
        }

        _cachedMonitor = MonitorInfoHelper.GetMonitorOrPrimary(_settings.SelectedMonitorDeviceName);
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemParameters.StaticPropertyChanged += OnSystemParametersPropertyChanged;
        SyncReducedMotion();
        _wasMediaPlaying = _viewModel.NowTab.IsPlaying;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.ToastStateChanged += OnToastStateChanged;
        _viewModel.IncomingStateChanged += OnIncomingStateChanged;
        _viewModel.QrShareStateChanged += OnIncomingStateChanged;
        if (_viewModel.QrShare is not null)
            _viewModel.QrShare.RequestClosePopup += OnQrShareRequestClose;
        _viewModel.Stage3StateChanged += OnStage3StateChanged;
        _viewModel.IncomingApproval.RequestClosePopup += OnIncomingRequestClose;
        if (_viewModel.CaptureTab is not null)
        {
            _viewModel.CaptureTab.RequestCollapseBeforeCapture += CollapseForCaptureAsync;
            _viewModel.CaptureTab.RequestCloseResultCard += OnCaptureResultRequestClose;
            _viewModel.CaptureTab.PropertyChanged += OnCaptureTabPropertyChanged;
        }
        _viewModel.NowTab.PropertyChanged += OnNowTabPropertyChanged;
        _viewModel.NowTab.LayoutHeightHintChanged += OnNowTabLayoutHeightHintChanged;
        PillLyricStrip.PositionProvider = _viewModel.NowTab.GetCurrentLyricPosition;
        _viewModel.NowTab.LyricsDataReset += OnPillLyricsTrackReset;
        _viewModel.NowTab.LyricsPositionJumped += OnPillLyricsPositionJumped;
        _viewModel.LocalSendTab.PropertyChanged += OnLocalSendTabPropertyChanged;
        _viewModel.LocalSendTab.Peers.CollectionChanged += OnPeersCollectionChanged;
        _viewModel.Battery.OpenRequested += OnBatteryPopoverOpenRequested;
        _viewModel.Battery.CloseRequested += OnBatteryPopoverCloseRequested;
        _viewModel.Battery.PropertyChanged += OnBatteryViewModelPropertyChanged;
        BtnBattery.LostMouseCapture += (_, _) => _suppressBatteryClickAfterPreview = false;
        MainIslandLayer.PreviewMouseDown += MainIslandLayer_PreviewMouseDown;
        _animator.FrameStepped += OnAnimatorFrameStepped;
        _animator.Settled += OnAnimatorSettled;
        Loaded += OnNotchWindowLoaded;
        IsVisibleChanged += OnNotchWindowIsVisibleChanged;
        PreviewMouseMove += OnNotchWindowPreviewMouseMove;

        RegisterSpringChannels();
        _holdToHideGuard.Configure(_settings.HoldToHideKey);
        _holdToHideGuard.HoldStateChanged += OnHoldToHideStateChanged;

        _pointerTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(25) };
        _pointerTimer.Tick += OnPointerTick;
        _pointerTimer.Start();

        _clockTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        _clockTimer.Tick += OnClockTick;
        _clockTimer.Start();

        _displaySettleTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        _displaySettleTimer.Tick += OnDisplaySettleTick;

        RefreshMonitorAndScaleProfile();
        SyncShellShape();
        SyncLiquidGlassButtonScope();
        UpdateActiveTabContent();
        RebuildMultiPeerWrapPanel();
        ApplyVisualState(_viewModel.EvaluateState(), snap: true);
    }

    private void OnSystemParametersPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.ClientAreaAnimation))
            Dispatcher.BeginInvoke(SyncReducedMotion);
    }

    private void OnPillLyricsTrackReset() => PillLyricStrip.ResetForNewTrack();

    private void OnPillLyricsPositionJumped() => PillLyricStrip.NotifyPositionJumped();

    private void SyncReducedMotion()
    {
        _animator.ReducedMotion = !SystemParameters.ClientAreaAnimation;
        _viewModel.IsReducedMotion = _animator.ReducedMotion;
        PillLyricStrip.ReducedMotion = _animator.ReducedMotion;
        if (_animator.ReducedMotion)
        {
            _animator.SnapTo("SatScale", 1.0);
            ClearTemporaryMorphCaches();
        }
    }

    private void RegisterSpringChannels()
    {
        _animator.SpeedMultiplier = _settings.AnimationSpeed;

        // Shell geometry channels (never touch Window.Width/Height, SetWindowPos, or ContentHost layout here!)
        // Mild 1-2% overshoot on main Width only; all other geometry channels are critically damped (0% overshoot).
        _animator.Register("Width", 132, v =>
        {
            _curW = Math.Max(4, v);
            Chrome.VisualWidth = _curW;
            UpdateMainShadowGpuScale();
            _contentClipDirty = true;
        }, stiffness: SpringScalar.IslandStiffness, damping: SpringScalar.IslandWidthDamping);

        _animator.Register("Height", 36, v =>
        {
            _curH = Math.Max(0, v);
            double renderH = Math.Max(0, _curH);
            Chrome.VisualHeight = renderH;
            UpdateMainShadowGpuScale();
            _contentClipDirty = true;
        }, stiffness: SpringScalar.IslandStiffness, damping: SpringScalar.IslandCriticalDamping);

        _animator.Register("TopOffset", 0, v =>
        {
            _curTopOffset = v;
            IslandOffsetTransform.Y = v;
        }, stiffness: SpringScalar.IslandStiffness, damping: SpringScalar.IslandCriticalDamping);

        _animator.Register("Corner", 18, v =>
        {
            Chrome.CornerRadius = v;
            if (ShadowLayer.CacheMode is null)
                ShadowLayer.CornerRadius = v;
            _contentClipDirty = true;
        }, stiffness: SpringScalar.IslandStiffness, damping: SpringScalar.IslandCriticalDamping);

        _animator.Register("Ear", PillLayoutMath.NotchEarRadius, v =>
        {
            Chrome.EarRadius = v;
            if (ShadowLayer.CacheMode is null)
                ShadowLayer.EarRadius = v;
            _contentClipDirty = true;
        }, stiffness: SpringScalar.IslandStiffness, damping: SpringScalar.IslandCriticalDamping);

        _animator.Register("ShellOpacity", 1.0, v =>
        {
            double op = Math.Clamp(v, 0.0, 1.0);
            Chrome.Opacity = op;
            ContentHost.Opacity = op;
        }, stiffness: 360.0, damping: 38.0, settleEpsilon: 0.001, isOpacityChannel: true);

        _animator.Register("ShadowOpacity", 0.0, v =>
        {
            ShadowLayer.Opacity = Math.Clamp(v, 0.0, 1.0);
        }, stiffness: SpringScalar.IslandStiffness, damping: SpringScalar.IslandCriticalDamping, settleEpsilon: 0.001, isOpacityChannel: true);

        _animator.Register("PeekHideOpacity", 1.0, v =>
        {
            _curPeekHideOpacity = Math.Clamp(v, 0.0, 1.0);
            RootGrid.Opacity = _curPeekHideOpacity;
        }, stiffness: 900.0, damping: 60.0, settleEpsilon: 0.002, isOpacityChannel: true);

        // Single-canvas floating satellite pill channels (critically damped, zero overshoot; coalesced 1x/frame)
        _animator.Register("SatX", 450.0, v =>
        {
            _curSatX = v;
            _satelliteGeometryCoalescer.MarkDirty();
        }, stiffness: SpringScalar.IslandStiffness, damping: SpringScalar.IslandCriticalDamping);

        _animator.Register("SatTop", 8.0, v =>
        {
            _curSatY = v;
            _satelliteGeometryCoalescer.MarkDirty();
        }, stiffness: SpringScalar.IslandStiffness, damping: SpringScalar.IslandCriticalDamping);

        _animator.Register("SatWidth", 96.0, v =>
        {
            _curSatW = Math.Max(4, v);
            _satelliteGeometryCoalescer.MarkDirty();
        }, stiffness: SpringScalar.IslandStiffness, damping: SpringScalar.IslandCriticalDamping);

        _animator.Register("SatHeight", 36.0, v =>
        {
            _curSatH = Math.Max(4, v);
            _satelliteGeometryCoalescer.MarkDirty();
        }, stiffness: SpringScalar.IslandStiffness, damping: SpringScalar.IslandCriticalDamping);

        _animator.Register("SatCorner", 18.0, v =>
        {
            SatelliteChrome.CornerRadius = v;
            if (SatelliteShadowLayer.CacheMode is null)
                SatelliteShadowLayer.CornerRadius = v;
        }, stiffness: SpringScalar.IslandStiffness, damping: SpringScalar.IslandCriticalDamping);

        _animator.Register("SatScale", 0.96, v =>
        {
            _curSatScale = Math.Clamp(v, 0.85, 1.05);
            SatelliteScaleTransform.ScaleX = _curSatScale;
            SatelliteScaleTransform.ScaleY = _curSatScale;
        }, stiffness: 360.0, damping: 38.0, settleEpsilon: 0.001);

        _animator.Register("MainScale", _scaleProfile.CollapsedScale, v =>
        {
            _curMainScale = Math.Clamp(v, 0.5, 1.5);
            MainIslandScaleTransform.ScaleX = _curMainScale;
            MainIslandScaleTransform.ScaleY = _curMainScale;
        }, stiffness: SpringScalar.IslandStiffness, damping: SpringScalar.IslandCriticalDamping, settleEpsilon: 0.0005);

        _animator.Register("SatOpacity", 0.0, v =>
        {
            _curSatOpacity = Math.Clamp(v, 0.0, 1.0);
            double displayOpacity = _curSatOpacity;
            if (_satExiting && !ShouldUseDropletMorph())
            {
                double clearance = IslandScaleCalculator.ComputeSatelliteClearanceDip(
                    _curW, _curMainScale, _curSatX, _scaleProfile.CollapsedScale, BaseLayoutWidth, FixedCanvasWidth);
                double cap = IslandScaleCalculator.ComputeSatelliteExitOpacityCap(clearance, _scaleProfile.CollapsedScale);
                displayOpacity = Math.Min(_curSatOpacity, cap);
            }
            SatelliteContainer.Opacity = displayOpacity;
            if (displayOpacity <= 0.01 && !_satHitTestable)
                SatelliteContainer.Visibility = Visibility.Collapsed;
            else if (displayOpacity > 0.01 && SatelliteContainer.Visibility != Visibility.Visible)
                SatelliteContainer.Visibility = Visibility.Visible;
        }, stiffness: 360.0, damping: 38.0, settleEpsilon: 0.001, isOpacityChannel: true);
    }

    private void UpdateSatelliteShadowGpuScale()
    {
        if (SatelliteShadowLayer.CacheMode is null)
            return;
        SatelliteShadowScaleTransform.ScaleX = _satShadowTargetW > 1.0 ? Math.Max(0.01, _curSatW / _satShadowTargetW) : 1.0;
        SatelliteShadowScaleTransform.ScaleY = _satShadowTargetH > 1.0 ? Math.Max(0.01, _curSatH / _satShadowTargetH) : 1.0;
    }

    private void BeginSatelliteShadowMorphCache(double targetW, double targetH, double targetCorner, double dpi)
    {
        if (IsLiquidGlassLiveActive || _animator.ReducedMotion || targetW <= 4.0 || targetH <= 2.0)
        {
            MorphCacheHelper.ResetShadowCache(SatelliteShadowLayer, SatelliteShadowScaleTransform, _curSatW, _curSatH);
            SatelliteShadowLayer.CornerRadius = SatelliteChrome.CornerRadius;
            return;
        }

        _satShadowTargetW = targetW;
        _satShadowTargetH = targetH;
        SatelliteShadowLayer.Width = targetW;
        SatelliteShadowLayer.Height = targetH;
        SatelliteShadowLayer.CornerRadius = targetCorner;
        SatelliteShadowScaleTransform.CenterX = targetW / 2.0;
        SatelliteShadowScaleTransform.CenterY = 0.0;
        MorphCacheHelper.ApplyTemporaryElementCache(SatelliteShadowLayer, dpi, enableClearType: false);
        UpdateSatelliteShadowGpuScale();
    }

    private void SyncSatelliteVisualGeometry()
    {
        // Fixed 320x64 satellite host: zero per-frame layout Width/Height mutations, zero shadow LayoutClip.
        SatelliteTransform.X = MorphCacheHelper.ComputeSatelliteCanvasTranslateX(_curSatX, _curSatW);
        SatelliteTransform.Y = 0.0;

        SatelliteVisualTransform.X = 0.0;
        SatelliteVisualTransform.Y = _curSatY;

        SatelliteScaleTransform.CenterX = MorphCacheHelper.SatelliteCanvasWidth / 2.0;
        SatelliteScaleTransform.CenterY = _curSatH / 2.0;

        SatelliteChrome.VisualWidth = _curSatW;
        SatelliteChrome.VisualHeight = _curSatH;

        if (SatelliteShadowLayer.CacheMode is not null)
        {
            UpdateSatelliteShadowGpuScale();
        }
        else
        {
            if (Math.Abs(SatelliteShadowLayer.Width - _curSatW) > 0.05)
                SatelliteShadowLayer.Width = _curSatW;
            if (Math.Abs(SatelliteShadowLayer.Height - _curSatH) > 0.05)
                SatelliteShadowLayer.Height = _curSatH;
        }
    }

    private void LockSatelliteTargetBounds(double targetW, double targetH, double targetY)
    {
        double hitPad = PillLayoutMath.SatelliteHitHorizontalPad;
        double hitW = Math.Max(4.0, targetW + hitPad * 2.0);
        double hitH = Math.Max(PillLayoutMath.AutoHiddenSatelliteMinHitHeight, targetY + targetH);
        if (Math.Abs(SatelliteHitStrip.Width - hitW) > 0.1)
            SatelliteHitStrip.Width = hitW;
        if (Math.Abs(SatelliteHitStrip.Height - hitH) > 0.1)
            SatelliteHitStrip.Height = hitH;

        if (Math.Abs(SatelliteContentHost.Width - targetW) > 0.1)
            SatelliteContentHost.Width = targetW;
        if (Math.Abs(SatelliteContentHost.Height - targetH) > 0.1)
            SatelliteContentHost.Height = targetH;
    }

    private void OnAnimatorFrameStepped()
    {
        _satelliteGeometryCoalescer.FlushIfDirty(SyncSatelliteVisualGeometry);
        if (_contentClipDirty)
        {
            _contentClipDirty = false;
            UpdateContentClip();
        }

        if (_satExiting)
        {
            if (ShouldUseDropletMorph())
            {
                if (_curSatOpacity <= 0.01)
                {
                    _satExiting = false;
                    _animator.SnapTo("SatOpacity", 0.0);
                    SatelliteContainer.Opacity = 0.0;
                    SatelliteContainer.Visibility = Visibility.Collapsed;
                }
                else
                {
                    SatelliteContainer.Opacity = _curSatOpacity;
                }
            }
            else
            {
                double clearance = IslandScaleCalculator.ComputeSatelliteClearanceDip(
                    _curW, _curMainScale, _curSatX, _scaleProfile.CollapsedScale, BaseLayoutWidth, FixedCanvasWidth);
                double cap = IslandScaleCalculator.ComputeSatelliteExitOpacityCap(clearance, _scaleProfile.CollapsedScale);
                if (cap <= 0.0)
                {
                    _satExiting = false;
                    _animator.SnapTo("SatOpacity", 0.0);
                    SatelliteContainer.Opacity = 0.0;
                    SatelliteContainer.Visibility = Visibility.Collapsed;
                }
                else
                {
                    SatelliteContainer.Opacity = Math.Min(_curSatOpacity, cap);
                }
            }
        }
        else if (_pendingSatelliteReveal &&
                 IslandScaleCalculator.IsCollapsedDragStripState(_lastAppliedState) &&
                 (ShouldUseDropletMorph() ||
                  IslandScaleCalculator.CanRevealSatelliteAfterCollapse(
                      _curW, _curMainScale, _pendingSatTargetX, _scaleProfile.CollapsedScale,
                      PillLayoutMath.SatelliteGap, BaseLayoutWidth, FixedCanvasWidth)))
        {
            _pendingSatelliteReveal = false;
            BeginSatelliteRevealAnimation();
        }

        if (_contentRevealed || _pendingRevealHost is null)
        {
            if (IsLiquidGlassLiveActive && Visibility == Visibility.Visible)
                _liquidGlassHost?.RenderAnimationFrameNow();
            return;
        }

        double progress = PillLayoutMath.ComputeMorphProgress(
            _morphStartW, _morphStartH, _curW, _curH, _targetW, _targetH);

        if (progress >= PillLayoutMath.MorphRevealThreshold)
        {
            RevealContentHost(_pendingRevealHost, snap: false);
        }

        if (IsLiquidGlassLiveActive && Visibility == Visibility.Visible)
            _liquidGlassHost?.RenderAnimationFrameNow();
    }

    private void BeginSatelliteRevealAnimation()
    {
        SatelliteShadowLayer.Opacity = _pendingSatIsAutoHidden ? 0.0 : 1.0;
        SatelliteChrome.Opacity = _pendingSatIsAutoHidden ? 0.0 : 1.0;

        _satHitTestable = true;
        SatelliteContainer.IsHitTestVisible = true;
        SatelliteContainer.Visibility = Visibility.Visible;
        LockSatelliteTargetBounds(_pendingSatTargetW, _pendingSatTargetH, _pendingSatTargetTop);

        _animator.SnapTo("SatX", ShouldUseDropletMorph()
            ? LiquidGlassMath.ComputeSatelliteMorphSpawnX(BaseLayoutWidth / 2.0 + _curW / 2.0, _pendingSatTargetW)
            : _pendingSatTargetX - 4.0);
        _animator.SnapTo("SatTop", _pendingSatTargetTop);
        _animator.SnapTo("SatWidth", _pendingSatTargetW);
        _animator.SnapTo("SatHeight", _pendingSatTargetH);
        _animator.SnapTo("SatCorner", _pendingSatTargetCorner);
        _animator.SnapTo("SatScale", ShouldUseDropletMorph() ? 0.88 : 0.96);

        _animator.AnimateTo("SatX", _pendingSatTargetX);
        _animator.AnimateTo("SatTop", _pendingSatTargetTop);
        _animator.AnimateTo("SatWidth", _pendingSatTargetW);
        _animator.AnimateTo("SatHeight", _pendingSatTargetH);
        _animator.AnimateTo("SatCorner", _pendingSatTargetCorner);
        _animator.AnimateTo("SatScale", 1.0);
        _animator.AnimateTo("SatOpacity", 1.0);
        _satWasVisible = true;
    }

    private void RevealContentHost(FrameworkElement host, bool snap, bool slideExpanded = true)
    {
        _contentRevealed = true;
        _pendingRevealHost = null;

        if (snap)
        {
            _revealGeneration++;
            MorphCacheHelper.ResetElementCache(host);
            host.BeginAnimation(OpacityProperty, null);
            host.Opacity = 1.0;
            if (host == ExpandedView)
            {
                ContentSlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
                ContentSlideTransform.Y = 0.0;
            }
            return;
        }

        int gen = ++_revealGeneration;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        bool reduced = _animator.ReducedMotion;
        var fadeDuration = TimeSpan.FromMilliseconds(reduced ? 80 : 140);
        if (host == ExpandedView && !reduced)
        {
            MorphCacheHelper.ApplyTemporaryElementCache(ExpandedView, GetEffectiveDpiScale().ScaleX, enableClearType: true);
        }
        else
        {
            MorphCacheHelper.ResetElementCache(host);
        }

        var fadeAnim = new DoubleAnimation(1.0, fadeDuration) { EasingFunction = ease };
        if (host == ExpandedView && !reduced)
        {
            fadeAnim.Completed += (_, _) =>
            {
                if (_revealGeneration == gen)
                    MorphCacheHelper.ResetElementCache(ExpandedView);
            };
        }

        host.BeginAnimation(OpacityProperty, fadeAnim, HandoffBehavior.SnapshotAndReplace);
        if (host == ExpandedView)
        {
            if (reduced || !slideExpanded)
            {
                ContentSlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
                ContentSlideTransform.Y = 0.0;
            }
            else
            {
                ContentSlideTransform.Y = -4.0;
                ContentSlideTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
            }
        }
    }

    private FrameworkElement? GetActiveContentHost(NotchVisualState state) => state switch
    {
        NotchVisualState.UltraThinStrip => UltraThinView,
        NotchVisualState.FullPill => _viewModel.ActiveOuterMode switch
        {
            OuterPillMode.SystemFlyout => PillSystemFlyoutHost,
            OuterPillMode.Recording => PillRecordingHost,
            OuterPillMode.Media => PillMediaHost,
            OuterPillMode.TransientToast => PillToastHost,
            OuterPillMode.AgentWorking => PillAgentHost,
            OuterPillMode.ActiveTransfer => PillTransferHost,
            OuterPillMode.Meeting => PillMeetingHost,
            OuterPillMode.CameraMic => PillCameraMicHost,
            _ => PillClockHost
        },
        NotchVisualState.Expanded => ExpandedView,
        NotchVisualState.DropToSend => DropToSendView,
        NotchVisualState.IncomingApproval => IncomingApprovalView,
        NotchVisualState.QrShare => QrShareView,
        NotchVisualState.CaptureResult => CaptureResultView,
        _ => null
    };

    private void UpdateMainShadowGpuScale()
    {
        if (ShadowLayer.CacheMode is null)
            return;
        double sx = _shadowTargetW > 1.0 ? Math.Max(0.01, _curW / _shadowTargetW) : 1.0;
        double sy = _shadowTargetH > 1.0 ? Math.Max(0.01, _curH / _shadowTargetH) : 1.0;
        MainShadowScaleTransform.ScaleX = sx;
        MainShadowScaleTransform.ScaleY = sy;
    }

    private void BeginMainShadowMorphCache(double targetW, double targetH, double targetCorner, double targetEar, double dpi)
    {
        if (IsLiquidGlassLiveActive || _animator.ReducedMotion || targetW <= 4.0 || targetH <= 2.0)
        {
            MorphCacheHelper.ResetShadowCache(ShadowLayer, MainShadowScaleTransform, _curW, _curH);
            ShadowLayer.CornerRadius = Chrome.CornerRadius;
            ShadowLayer.EarRadius = Chrome.EarRadius;
            return;
        }

        _shadowTargetW = targetW;
        _shadowTargetH = targetH;
        ShadowLayer.Width = targetW;
        ShadowLayer.Height = targetH;
        ShadowLayer.CornerRadius = targetCorner;
        ShadowLayer.EarRadius = targetEar;
        MainShadowScaleTransform.CenterX = targetW / 2.0;
        MainShadowScaleTransform.CenterY = 0.0;
        MorphCacheHelper.ApplyTemporaryElementCache(ShadowLayer, dpi, enableClearType: false);
        UpdateMainShadowGpuScale();
    }

    private void OnAnimatorSettled()
    {
        ClearTemporaryMorphCaches();
        _liquidGlassHost?.Invalidate();
    }

    internal void ClearTemporaryMorphCaches()
    {
        _revealGeneration++;
        MorphCacheHelper.ResetElementCache(ExpandedView);
        _shadowTargetW = _curW;
        _shadowTargetH = _curH;
        MainShadowScaleTransform.CenterX = _curW / 2.0;
        MainShadowScaleTransform.CenterY = 0.0;
        MorphCacheHelper.ResetShadowCache(ShadowLayer, MainShadowScaleTransform, _curW, _curH);
        ShadowLayer.CornerRadius = Chrome.CornerRadius;
        ShadowLayer.EarRadius = Chrome.EarRadius;

        _satShadowTargetW = _curSatW;
        _satShadowTargetH = _curSatH;
        SatelliteShadowScaleTransform.CenterX = _curSatW / 2.0;
        SatelliteShadowScaleTransform.CenterY = 0.0;
        MorphCacheHelper.ResetShadowCache(SatelliteShadowLayer, SatelliteShadowScaleTransform, _curSatW, _curSatH);
        SatelliteShadowLayer.CornerRadius = SatelliteChrome.CornerRadius;
    }

    private void LockTargetContentSize(NotchVisualState state, double shellW, double shellH, double earInset)
    {
        var (view, marginX, marginY) = state switch
        {
            NotchVisualState.AutoHidden => ((FrameworkElement?)AutoHiddenStripView, 0.0, 0.0),
            NotchVisualState.UltraThinStrip => (UltraThinView, 32.0, 0.0),
            NotchVisualState.FullPill => (FullPillView, 32.0, 0.0),
            NotchVisualState.Expanded => (ExpandedView, 32.0, 32.0),
            NotchVisualState.DropToSend => (DropToSendView, 24.0, 24.0),
            NotchVisualState.IncomingApproval => (IncomingApprovalView, 32.0, 24.0),
            NotchVisualState.QrShare => (QrShareView, 32.0, 28.0),
            NotchVisualState.CaptureResult => (CaptureResultView, 32.0, 24.0),
            _ => (null, 0.0, 0.0)
        };
        if (view is null)
            return;

        var target = TargetContentSizeCalculator.Compute(shellW, shellH, earInset, marginX, marginY);
        if (double.IsNaN(view.Width) || Math.Abs(view.Width - target.Width) > 0.1)
            view.Width = target.Width;
        if (double.IsNaN(view.Height) || Math.Abs(view.Height - target.Height) > 0.1)
            view.Height = target.Height;
    }

    private void UpdateContentClip()
    {
        if (Chrome.Shape == IslandShape.Pill)
        {
            NotchChrome.UpdatePillClipGeometry(_pillClipGeometry, BaseLayoutWidth, _curW, _curH, Chrome.CornerRadius);
            if (!ReferenceEquals(ContentHost.Clip, _pillClipGeometry))
                ContentHost.Clip = _pillClipGeometry;
            _lastNotchClipW = double.NaN;
            return;
        }

        double corner = Chrome.CornerRadius;
        double ear = Chrome.EarRadius;
        if (!double.IsNaN(_lastNotchClipW) &&
            Math.Abs(_curW - _lastNotchClipW) <= 0.25 &&
            Math.Abs(_curH - _lastNotchClipH) <= 0.25 &&
            Math.Abs(corner - _lastNotchClipCorner) <= 0.25 &&
            Math.Abs(ear - _lastNotchClipEar) <= 0.25)
        {
            return;
        }

        _lastNotchClipW = _curW;
        _lastNotchClipH = _curH;
        _lastNotchClipCorner = corner;
        _lastNotchClipEar = ear;
        ContentHost.Clip = Chrome.CreateCenteredClipGeometry(BaseLayoutWidth, _curW, _curH);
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

    private void OnNotchWindowLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnNotchWindowLoaded;
        SyncLiquidGlassHost(rebuildIfRunning: true);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_globalHotkeyService?.ProcessWndProcMessage(msg, wParam) == true)
        {
            handled = true;
            return IntPtr.Zero;
        }

        if (msg == WindowActivationHelper.WmDisplayChange)
        {
            ScheduleDisplayChangeResync();
            return IntPtr.Zero;
        }

        // WM_WINDOWPOSCHANGED: keep unowned DirectComposition glass HWND anchored immediately behind NotchWindow
        if (msg == 0x0047 && lParam != IntPtr.Zero)
        {
            int wpFlags = System.Runtime.InteropServices.Marshal.ReadInt32(lParam, IntPtr.Size * 2 + 16);
            bool isHiding = (wpFlags & 0x0080) != 0;   // SWP_HIDEWINDOW
            bool noZOrder = (wpFlags & 0x0004) != 0;   // SWP_NOZORDER
            if (!isHiding && !noZOrder && IsLiquidGlassLiveActive && Visibility == Visibility.Visible)
                _liquidGlassHost?.ReanchorBehind(_hwnd);
        }

        if (msg == WindowActivationHelper.WmActivate)
        {
            int state = unchecked((short)(wParam.ToInt64() & 0xFFFF));
            if (state != 0 && lParam != IntPtr.Zero && lParam != _hwnd)
                _previousForegroundHwnd = lParam;
        }

        if (msg == WindowActivationHelper.WmNcHitTest)
        {
            if (_isPeekHidden)
            {
                handled = true;
                return (IntPtr)WindowActivationHelper.HtTransparent;
            }

            int screenX = unchecked((short)(lParam.ToInt64() & 0xFFFF));
            int screenY = unchecked((short)((lParam.ToInt64() >> 16) & 0xFFFF));
            var (scaleX, _) = GetEffectiveDpiScale();
            var (dipX, dipY) = IslandPointerTracker.ScreenPixelsToCanvasDip(
                screenX, screenY,
                _cachedMonitor.Bounds.Left, _cachedMonitor.Bounds.Top,
                _cachedMonitor.Bounds.Width, scaleX,
                FixedCanvasWidth);

            var shellRect = GetCurrentShellRect();
            LogicalRect? dragStrip = IslandScaleCalculator.IsCollapsedDragStripState(_viewModel.VisualState)
                ? IslandScaleCalculator.ComputeTopDragCatchStripRect(_scaleProfile.CollapsedScale, FixedCanvasWidth)
                : null;
            LogicalRect? satRect = GetCurrentSatelliteRect();
            LogicalRect? batPopRect = GetCurrentBatteryPopoverRect();

            if (!IslandPointerTracker.IsPointInteractive(dipX, dipY, shellRect, dragStrip, _viewModel.IsWindowMovingOrResizing, satRect, batPopRect))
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

    public void AttachThemeService(IslandThemeService? themeService)
    {
        if (_themeService is not null)
            _themeService.EnvironmentStateChanged -= OnThemeEnvironmentStateChanged;

        _themeService = themeService;
        if (_themeService is not null)
        {
            _themeService.EnvironmentStateChanged += OnThemeEnvironmentStateChanged;
            SetLiquidGlassEnvironment(_themeService.IsHighContrastActive, _themeService.IsReduceTransparencyActive);
        }
    }

    private void OnThemeEnvironmentStateChanged()
    {
        if (_themeService is null)
            return;

        if (Dispatcher.CheckAccess())
            SetLiquidGlassEnvironment(_themeService.IsHighContrastActive, _themeService.IsReduceTransparencyActive);
        else
            Dispatcher.BeginInvoke(() =>
            {
                if (_themeService is not null)
                    SetLiquidGlassEnvironment(_themeService.IsHighContrastActive, _themeService.IsReduceTransparencyActive);
            });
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
        RefreshMonitorAndScaleProfile();
        _animator.SpeedMultiplier = _settings.AnimationSpeed;
        _holdToHideGuard.Configure(_settings.HoldToHideKey);
        if (!_settings.HoldToHideEnabled)
            _holdToHideGuard.Disarm(forceReleaseIfActive: true);
        SyncReducedMotion();
        _viewModel.SyncVisualSettings();
        _viewModel.CaptureTab?.SyncFromSettings();
        SyncShellShape();
        SyncLiquidGlassButtonScope();
        _viewModel.NowTab.UpdateClock();
        _viewModel.NowTab.RefreshVisualPreferences();
        PositionFixedCanvasOnMonitor();
        ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
        SyncSpectrumVisibility();
        SyncLiquidGlassHost(rebuildIfRunning: false);
        _liquidGlassHost?.Invalidate();
    }

    public void SetLiquidGlassEnvironment(bool isHighContrast, bool reduceTransparency)
    {
        bool changed = _isHighContrastActive != isHighContrast || _isReduceTransparencyActive != reduceTransparency;
        _isHighContrastActive = isHighContrast;
        _isReduceTransparencyActive = reduceTransparency;
        _viewModel.SyncAccessibilityState(isHighContrast, reduceTransparency);
        SyncLiquidGlassButtonScope();
        if (changed)
            _liquidGlassFallbackLatched = false;
        if (changed || _settings.Theme == IslandTheme.LiquidGlass)
            SyncLiquidGlassHost(rebuildIfRunning: changed);
    }

    private void SyncLiquidGlassButtonScope()
    {
        var scope = LiquidGlassButtonStyleMath.ResolveScope(
            _settings.LiquidGlassButtonsEnabled,
            _settings.Theme,
            _isHighContrastActive,
            _isReduceTransparencyActive);
        GlassButtonChrome.ApplyToWindow(this, scope);
    }

    private bool ShouldUseDropletMorph() =>
        IsLiquidGlassLiveActive &&
        LiquidGlassMath.ShouldUseDropletMorphTrajectory(
            _settings.Theme,
            _settings.LiquidGlassMorphingEnabled,
            _animator.ReducedMotion,
            _settings.IslandShape);

    private void SyncLiquidGlassHost(bool rebuildIfRunning)
    {
        if (_hwnd == IntPtr.Zero)
            return;

        bool wantsLive = _settings.Theme == IslandTheme.LiquidGlass &&
                         !_isHighContrastActive &&
                         !_isReduceTransparencyActive;

        if (!wantsLive)
        {
            _liquidGlassFallbackLatched = false;
            _liquidGlassBoundMonitorDevice = null;
            _liquidGlassBoundMonitorBounds = FloatingIsland.Core.Theme.RectPx.Empty;
            _liquidGlassBoundCanvasPx = default;
            if (_liquidGlassHost is not null)
            {
                _liquidGlassHost.StateChanged -= OnLiquidGlassHostStateChanged;
                _liquidGlassHost.PowerResumed -= OnLiquidGlassPowerResumed;
                _liquidGlassHost.Dispose();
                _liquidGlassHost = null;
            }
            ApplyLiquidGlassChromeOverride(active: false);
            WindowAffinityHelper.Apply(_hwnd, _settings.HideIslandFromCapture);

            string? reason = _settings.Theme != IslandTheme.LiquidGlass
                ? null
                : _isHighContrastActive
                    ? "Đang bật High Contrast — dùng giao diện tương phản cao."
                    : _isReduceTransparencyActive
                        ? "Windows đang tắt hiệu ứng trong suốt — dùng nền kính tĩnh."
                        : null;
            UpdateLiquidGlassFallbackReason(reason);
            return;
        }

        var (scaleX, scaleY) = GetEffectiveDpiScale();
        int canvasWPx = Math.Max(16, (int)Math.Round(FixedCanvasWidth * scaleX));
        int canvasHPx = Math.Max(16, (int)Math.Round(FixedCanvasHeight * scaleY));
        var monBounds = new FloatingIsland.Core.Theme.RectPx(
            _cachedMonitor.Bounds.Left,
            _cachedMonitor.Bounds.Top,
            _cachedMonitor.Bounds.Width,
            _cachedMonitor.Bounds.Height);

        bool targetChanged =
            !string.Equals(_liquidGlassBoundMonitorDevice, _cachedMonitor.DeviceName, StringComparison.OrdinalIgnoreCase) ||
            _liquidGlassBoundMonitorBounds != monBounds ||
            _liquidGlassBoundCanvasPx != (canvasWPx, canvasHPx);

        if (targetChanged)
            rebuildIfRunning = true;

        if (rebuildIfRunning)
            _liquidGlassFallbackLatched = false;

        // Avoid re-initializing GPU on every slider drag while in latched fallback mode,
        // but still honor HideIslandFromCapture toggles in Settings.
        if (_liquidGlassFallbackLatched)
        {
            WindowAffinityHelper.Apply(_hwnd, _settings.HideIslandFromCapture);
            return;
        }

        // Enforce self-capture exclusion strictly before starting live backdrop capture
        if (!WindowAffinityHelper.Apply(_hwnd, true))
        {
            _liquidGlassFallbackLatched = true;
            ApplyLiquidGlassChromeOverride(false);
            UpdateLiquidGlassFallbackReason("Không thể ẩn đảo khỏi chụp màn hình (WDA_EXCLUDEFROMCAPTURE) — dùng nền kính tĩnh.");
            return;
        }

        if (_liquidGlassHost is null)
        {
            _liquidGlassHost = new LiquidGlassHostController(
                Dispatcher,
                BuildLiquidGlassFrameInput,
                GetLiquidGlassActivity);
            _liquidGlassHost.StateChanged += OnLiquidGlassHostStateChanged;
            _liquidGlassHost.PowerResumed += OnLiquidGlassPowerResumed;
        }
        _liquidGlassHost.SetRefreshRate(_cachedMonitor.RefreshRateHz);

        var (canvasX, canvasY, resolvedCW, resolvedCH) = PillLayoutMath.ComputeCanvasWindowBoundsPx(
            _cachedMonitor.Bounds.Left,
            _cachedMonitor.Bounds.Top,
            _cachedMonitor.Bounds.Width,
            scaleX,
            scaleY,
            FixedCanvasWidth,
            FixedCanvasHeight);
        _lastCanvasBoundsPx = (canvasX, canvasY, resolvedCW, resolvedCH);

        if (!_liquidGlassHost.IsLiveActive || rebuildIfRunning)
        {
            _liquidGlassBoundMonitorDevice = _cachedMonitor.DeviceName;
            _liquidGlassBoundMonitorBounds = monBounds;
            _liquidGlassBoundCanvasPx = (resolvedCW, resolvedCH);

            bool started = _liquidGlassHost.Start(
                _hwnd,
                _cachedMonitor.DeviceName,
                monBounds,
                canvasX,
                canvasY,
                resolvedCW,
                resolvedCH,
                Visibility == Visibility.Visible);
            ApplyLiquidGlassChromeOverride(started);
            if (!started)
            {
                _liquidGlassFallbackLatched = true;
                WindowAffinityHelper.Apply(_hwnd, _settings.HideIslandFromCapture);
                UpdateLiquidGlassFallbackReason(_liquidGlassHost.FallbackReason);
            }
            else if (Visibility != Visibility.Visible)
            {
                _liquidGlassHost.Pause();
            }
        }
        else if (Visibility != Visibility.Visible)
        {
            _liquidGlassHost.Pause();
        }
        else
        {
            _liquidGlassHost.Resume(_hwnd, canvasX, canvasY, resolvedCW, resolvedCH);
            _liquidGlassHost.Invalidate();
            ApplyLiquidGlassChromeOverride(true);
        }
    }

    private void OnLiquidGlassPowerResumed()
    {
        if (_settings.Theme == IslandTheme.LiquidGlass)
        {
            _liquidGlassFallbackLatched = false;
            RefreshMonitorAndScaleProfile();
            PositionFixedCanvasOnMonitor();
            SyncLiquidGlassHost(rebuildIfRunning: true);
        }
    }

    private void OnLiquidGlassHostStateChanged(string? fallbackReason)
    {
        bool live = _liquidGlassHost?.IsLiveActive == true;
        ApplyLiquidGlassChromeOverride(live);
        if (!live && _hwnd != IntPtr.Zero)
        {
            if (!string.IsNullOrWhiteSpace(fallbackReason))
                _liquidGlassFallbackLatched = true;
            WindowAffinityHelper.Apply(_hwnd, _settings.HideIslandFromCapture);
        }
        UpdateLiquidGlassFallbackReason(fallbackReason);
    }

    private void UpdateLiquidGlassFallbackReason(string? reason)
    {
        if (string.Equals(_liquidGlassFallbackReason, reason, StringComparison.Ordinal))
            return;
        _liquidGlassFallbackReason = reason;
        LiquidGlassStatusChanged?.Invoke(reason);
    }

    private void ApplyLiquidGlassChromeOverride(bool active)
    {
        if (_liquidGlassChromeOverridden == active)
            return;
        _liquidGlassChromeOverridden = active;

        ClearTemporaryMorphCaches();

        if (active)
        {
            Chrome.Fill = HitTestTransparentBrush;
            Chrome.BorderBrush = Brushes.Transparent;
            SatelliteChrome.Fill = HitTestTransparentBrush;
            SatelliteChrome.BorderBrush = Brushes.Transparent;
            ShadowLayer.Visibility = Visibility.Collapsed;
            SatelliteShadowLayer.Visibility = Visibility.Collapsed;
        }
        else
        {
            Chrome.SetResourceReference(NotchChrome.FillProperty, "NotchBgBrush");
            Chrome.SetResourceReference(NotchChrome.BorderBrushProperty, "ShellRimBrush");
            SatelliteChrome.SetResourceReference(NotchChrome.FillProperty, "NotchBgBrush");
            SatelliteChrome.SetResourceReference(NotchChrome.BorderBrushProperty, "ShellRimBrush");
            ShadowLayer.Visibility = Visibility.Visible;
            SatelliteShadowLayer.Visibility = Visibility.Visible;
        }
    }

    private (bool IsAnimating, bool IsHoveredOrExpanded) GetLiquidGlassActivity()
    {
        double targetHover = _isPointerInsideForGlass ? 1.0 : 0.0;
        bool hoverTransitioning = Math.Abs(_liquidGlassHoverIntensity - targetHover) > 0.01;
        bool isAnimating = _animator.IsRunning || _satExiting || _pendingSatelliteReveal || hoverTransitioning;
        bool recentCursorMove = _isPointerInsideForGlass &&
            _lastCursorMoveElapsed.HasValue &&
            (_glassClock.Elapsed - _lastCursorMoveElapsed.Value) < TimeSpan.FromMilliseconds(250);
        return (isAnimating, recentCursorMove);
    }

    internal static bool ShouldUseTightLiquidGlassCache(
        NotchVisualState state,
        bool isAnimating,
        bool isSatExiting,
        bool isPendingSatelliteReveal,
        bool isPointerInside)
    {
        if (isAnimating || isSatExiting || isPendingSatelliteReveal || isPointerInside)
            return false;

        return state is NotchVisualState.FullPill
            or NotchVisualState.UltraThinStrip
            or NotchVisualState.AutoHidden;
    }

    private LiquidGlassFrameInput? BuildLiquidGlassFrameInput()
    {
        if (_hwnd == IntPtr.Zero)
            return null;

        var (scaleX, scaleY) = GetEffectiveDpiScale();
        var (canvasOriginX, canvasOriginY, canvasWPx, canvasHPx) = PillLayoutMath.ComputeCanvasWindowBoundsPx(
            _cachedMonitor.Bounds.Left,
            _cachedMonitor.Bounds.Top,
            _cachedMonitor.Bounds.Width,
            scaleX,
            scaleY,
            FixedCanvasWidth,
            FixedCanvasHeight);

        double mainRawLeft = (BaseLayoutWidth - _curW) / 2.0;
        var mainRawRect = new LogicalRect(mainRawLeft, _curTopOffset, _curW, _curH);
        var mainCanvasDip = IslandScaleCalculator.ScaleRectAroundTopCenter(
            mainRawRect, _curMainScale, BaseLayoutWidth, FixedCanvasWidth);

        double satScale = _scaleProfile.CollapsedScale;
        double satScaledW = _curSatW * _curSatScale;
        double satScaledH = _curSatH * _curSatScale;
        double satRawLeft = _curSatX + (_curSatW - satScaledW) / 2.0;
        double satRawTop = _curSatY + (_curSatH - satScaledH) / 2.0;
        var satCanvasDip = IslandScaleCalculator.ScaleRectAroundTopCenter(
            new LogicalRect(satRawLeft, satRawTop, satScaledW, satScaledH),
            satScale, BaseLayoutWidth, FixedCanvasWidth);

        double satOpacity = SatelliteContainer.Visibility == Visibility.Visible
            ? SatelliteContainer.Opacity * SatelliteChrome.Opacity
            : 0.0;
        double gapDip = (satCanvasDip.Left - (mainCanvasDip.Left + mainCanvasDip.Width)) / Math.Max(0.5, satScale);
        double morphKDip = LiquidGlassMath.ComputeMorphRadiusDip(
            _settings.LiquidGlassMorphingEnabled,
            _animator.ReducedMotion,
            _settings.IslandShape,
            satOpacity,
            gapDip);

        var hoverNow = _glassClock.Elapsed;
        double hoverDt = !_lastHoverStepElapsed.HasValue
            ? 1.0 / Math.Max(30.0, _cachedMonitor.RefreshRateHz)
            : Math.Clamp((hoverNow - _lastHoverStepElapsed.Value).TotalSeconds, 0.001, 0.25);
        _lastHoverStepElapsed = hoverNow;
        double targetHover = _isPointerInsideForGlass ? 1.0 : 0.0;
        double hoverAlpha = 1.0 - Math.Exp(-hoverDt / 0.08);
        _liquidGlassHoverIntensity += (targetHover - _liquidGlassHoverIntensity) * hoverAlpha;
        if (Math.Abs(_liquidGlassHoverIntensity - targetHover) <= 0.01)
            _liquidGlassHoverIntensity = targetHover;

        double peekFactor = _curPeekHideOpacity <= 0.005 ? 0.0 : _curPeekHideOpacity;

        return new LiquidGlassFrameInput
        {
            CanvasWidthPx = canvasWPx,
            CanvasHeightPx = canvasHPx,
            DpiScale = scaleX,
            MonitorBoundsPx = new FloatingIsland.Core.Theme.RectPx(
                _cachedMonitor.Bounds.Left,
                _cachedMonitor.Bounds.Top,
                _cachedMonitor.Bounds.Width,
                _cachedMonitor.Bounds.Height),
            CanvasOriginScreenX = canvasOriginX,
            CanvasOriginScreenY = canvasOriginY,

            MainLeftPx = (float)(mainCanvasDip.Left * scaleX),
            MainTopPx = (float)(mainCanvasDip.Top * scaleY),
            MainWidthPx = (float)(mainCanvasDip.Width * scaleX),
            MainHeightPx = (float)(mainCanvasDip.Height * scaleY),
            MainCornerPx = (float)(Chrome.CornerRadius * _curMainScale * scaleX),
            MainEarPx = (float)(Chrome.EarRadius * _curMainScale * scaleX),
            MainShape = _settings.IslandShape,
            MainOpacity = (float)Math.Clamp(Chrome.Opacity * peekFactor, 0.0, 1.0),

            SatLeftPx = (float)(satCanvasDip.Left * scaleX),
            SatTopPx = (float)(satCanvasDip.Top * scaleY),
            SatWidthPx = (float)(satCanvasDip.Width * scaleX),
            SatHeightPx = (float)(satCanvasDip.Height * scaleY),
            SatCornerPx = (float)(SatelliteChrome.CornerRadius * _curSatScale * satScale * scaleX),
            SatOpacity = (float)Math.Clamp(satOpacity * peekFactor, 0.0, 1.0),

            MorphKPx = (float)(morphKDip * satScale * scaleX),
            Style = _settings.LiquidGlassStyle,
            Refraction = (float)LiquidGlassSettingsClamp.ClampUnit(_settings.LiquidGlassRefraction, LiquidGlassSettingsClamp.DefaultRefraction),
            BlurAmount = (float)LiquidGlassSettingsClamp.ClampUnit(_settings.LiquidGlassBlur, LiquidGlassSettingsClamp.DefaultBlur),
            ReducedMotion = _animator.ReducedMotion,

            CursorPosPxX = (float)(_lastCursorCanvasDipX * scaleX),
            CursorPosPxY = (float)(_lastCursorCanvasDipY * scaleY),
            HoverIntensity = (float)_liquidGlassHoverIntensity,
            ShadowOpacity = (float)Math.Clamp(
                Math.Max(ShadowLayer.Opacity, SatelliteContainer.Visibility == Visibility.Visible ? SatelliteShadowLayer.Opacity : 0.0) * peekFactor,
                0.0,
                1.0),
            TimeSec = (float)_glassClock.Elapsed.TotalSeconds,
            UseTightCollapsedCache = ShouldUseTightLiquidGlassCache(
                _viewModel.VisualState,
                _animator.IsRunning,
                _satExiting,
                _pendingSatelliteReveal,
                _isPointerInsideForGlass)
        };
    }

    private void RefreshMonitorAndScaleProfile()
    {
        _cachedMonitor = MonitorInfoHelper.GetMonitorOrPrimary(_settings.SelectedMonitorDeviceName);
        _animator.TargetRefreshRateHz = _cachedMonitor.RefreshRateHz;
        _liquidGlassHost?.SetRefreshRate(_cachedMonitor.RefreshRateHz);
        _scaleProfile = IslandScaleCalculator.ResolveScales(
            _settings.AutoIslandScale,
            _settings.IslandScale,
            _cachedMonitor.Bounds.Width,
            _cachedMonitor.Bounds.Height,
            _cachedMonitor.DpiScale);

        if (SatelliteLayerScaleTransform is not null)
        {
            SatelliteLayerScaleTransform.ScaleX = _scaleProfile.CollapsedScale;
            SatelliteLayerScaleTransform.ScaleY = _scaleProfile.CollapsedScale;
        }
        if (TopDragCatchStrip is not null)
        {
            var strip = IslandScaleCalculator.ComputeTopDragCatchStripRect(_scaleProfile.CollapsedScale, FixedCanvasWidth);
            TopDragCatchStrip.Width = strip.Width;
            TopDragCatchStrip.Height = strip.Height;
        }
    }

    private void SyncShellShape()
    {
        ClearTemporaryMorphCaches();
        Chrome.Shape = _settings.IslandShape;
        ShadowLayer.Shape = _settings.IslandShape;
        _lastNotchClipW = double.NaN;
        UpdateContentClip();
    }

    private (double ScaleX, double ScaleY) GetEffectiveDpiScale()
    {
        // Always prefer the authoritative DPI of the resolved target monitor so SetWindowPos
        // never computes coordinates from the stale DPI of the previous monitor during cross-DPI moves.
        if (_cachedMonitor.DpiScale > 0 && double.IsFinite(_cachedMonitor.DpiScale))
            return (_cachedMonitor.DpiScale, _cachedMonitor.DpiScale);

        if (_hwnd != IntPtr.Zero)
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            if (dpi.DpiScaleX > 0 && dpi.DpiScaleY > 0)
                return (dpi.DpiScaleX, dpi.DpiScaleY);
        }

        return (1.0, 1.0);
    }

    private void PositionFixedCanvasOnMonitor()
    {
        if (_isUpdatingWindowBounds)
        {
            _pendingRepositionAfterDpi = true;
            return;
        }

        _isUpdatingWindowBounds = true;
        try
        {
            _pendingRepositionAfterDpi = false;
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
                _lastCanvasBoundsPx = (xPx, yPx, widthPx, heightPx);
                WindowActivationHelper.SetWindowBoundsPixels(_hwnd, xPx, yPx, widthPx, heightPx);
                _liquidGlassHost?.SyncWindow(_hwnd, xPx, yPx, widthPx, heightPx, Visibility == Visibility.Visible);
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

        if (_pendingRepositionAfterDpi && _repositionRetryCount < 2)
        {
            _repositionRetryCount++;
            try
            {
                RefreshMonitorAndScaleProfile();
                PositionFixedCanvasOnMonitor();
                if (_settings.Theme == IslandTheme.LiquidGlass)
                    SyncLiquidGlassHost(rebuildIfRunning: true);
            }
            finally
            {
                _repositionRetryCount--;
            }
        }
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (_viewModel.Battery.IsOpen)
            _viewModel.Battery.ClosePopover();
        if (_hwnd == IntPtr.Zero)
            return;

        if (_isUpdatingWindowBounds)
        {
            _pendingRepositionAfterDpi = true;
            return;
        }

        RefreshMonitorAndScaleProfile();
        PositionFixedCanvasOnMonitor();
        ApplyVisualState(_viewModel.EvaluateState(), snap: true, forceTargetUpdate: true);
        SyncLiquidGlassHost(rebuildIfRunning: true);
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        ScheduleDisplayChangeResync();
    }

    private void ScheduleDisplayChangeResync()
    {
        Dispatcher.BeginInvoke(() =>
        {
            RefreshMonitorAndScaleProfile();
            PositionFixedCanvasOnMonitor();
            ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
            MonitorConfigurationChanged?.Invoke();

            // Re-sync in two stages (250ms then 600ms) for Win+P and mixed-DPI transitions
            _displaySettlePass = 1;
            _displaySettleTimer.Interval = TimeSpan.FromMilliseconds(250);
            _displaySettleTimer.Stop();
            _displaySettleTimer.Start();
        });
    }

    private void OnDisplaySettleTick(object? sender, EventArgs e)
    {
        _displaySettleTimer.Stop();
        RefreshMonitorAndScaleProfile();
        PositionFixedCanvasOnMonitor();
        ApplyVisualState(_viewModel.EvaluateState(), snap: true, forceTargetUpdate: true);
        SyncLiquidGlassHost(rebuildIfRunning: true);
        MonitorConfigurationChanged?.Invoke();

        if (_displaySettlePass == 1)
        {
            _displaySettlePass = 2;
            _displaySettleTimer.Interval = TimeSpan.FromMilliseconds(600);
            _displaySettleTimer.Start();
        }
        else
        {
            _displaySettlePass = 0;
        }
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
        else if (e.PropertyName is nameof(NotchViewModel.ToastTitle)
                 or nameof(NotchViewModel.ToastSubtitle)
                 or nameof(NotchViewModel.ShowClockDateOnPill)
                 or nameof(NotchViewModel.ClockStyle)
                 or nameof(NotchViewModel.ClockWeightStep)
                 or nameof(NotchViewModel.ActiveSatelliteKind)
                 or nameof(NotchViewModel.InlineActivityKind)
                 or nameof(NotchViewModel.IsNotchShape)
                 or nameof(NotchViewModel.ShowStandaloneMicDot)
                 or nameof(NotchViewModel.HasDualPrivacyDots)
                 or nameof(NotchViewModel.MeetingAppName)
                 or nameof(NotchViewModel.MeetingElapsedText)
                 or nameof(NotchViewModel.CameraMicLabel)
                 or nameof(NotchViewModel.FocusRemainingText))
        {
            if (_viewModel.VisualState is NotchVisualState.FullPill or NotchVisualState.UltraThinStrip or NotchVisualState.AutoHidden)
                ApplyVisualState(_viewModel.VisualState, snap: false, forceTargetUpdate: true);
        }
    }

    private void OnToastStateChanged()
    {
        Dispatcher.BeginInvoke(() =>
        {
            ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
            TryAnnounceActiveToast();
        });
    }

    private void TryAnnounceActiveToast()
    {
        if (!_viewModel.HasActiveToast)
        {
            _lastAnnouncedToastKey = null;
            return;
        }

        if (_viewModel.VisualState != NotchVisualState.FullPill ||
            _viewModel.ActiveOuterMode != OuterPillMode.TransientToast ||
            !ToastTitleText.IsVisible)
        {
            return;
        }

        var announcement = _viewModel.ToastLiveAnnouncement;
        if (!string.IsNullOrWhiteSpace(announcement) &&
            !string.Equals(announcement, _lastAnnouncedToastKey, StringComparison.Ordinal))
        {
            _lastAnnouncedToastKey = announcement;
            var peer = UIElementAutomationPeer.FromElement(ToastTitleText)
                       ?? UIElementAutomationPeer.CreatePeerForElement(ToastTitleText);
            peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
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
            if (_viewModel.VisualState != NotchVisualState.IncomingApproval)
            {
                ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
                return;
            }
            _pointerTracker.SuppressHoverUntilExit();
            _wasInsideWhilePinned = false;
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

    private void OnQrShareRequestClose()
    {
        void Handle()
        {
            if (_viewModel.VisualState != NotchVisualState.QrShare)
            {
                ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
                return;
            }
            _pointerTracker.SuppressHoverUntilExit();
            _wasInsideWhilePinned = false;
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

    private void OnCaptureResultRequestClose()
    {
        void Handle()
        {
            if (_viewModel.VisualState != NotchVisualState.CaptureResult)
            {
                ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
                return;
            }
            _pointerTracker.SuppressHoverUntilExit();
            _wasInsideWhilePinned = false;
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
        if (_isApplyingVisualState)
            return;
        if (e.PropertyName is nameof(NowTabViewModel.IsPlaying)
            or nameof(NowTabViewModel.HasMedia)
            or nameof(NowTabViewModel.HasWorkingAgent)
            or nameof(NowTabViewModel.HasWaitingApprovalAgent))
        {
            if (e.PropertyName == nameof(NowTabViewModel.IsPlaying))
            {
                bool isPlayingNow = _viewModel.NowTab.IsPlaying;
                bool stoppedPlaying = _wasMediaPlaying && !isPlayingNow;
                _wasMediaPlaying = isPlayingNow;
                if (stoppedPlaying && !IsBusyForBackgroundGc)
                    ScheduleIdleGcIfCollapsed(_viewModel.VisualState, resetQuietClock: true);
            }

            var next = _viewModel.EvaluateState();
            if (next != _lastAppliedState || next is NotchVisualState.FullPill or NotchVisualState.UltraThinStrip or NotchVisualState.AutoHidden or NotchVisualState.Expanded)
                ApplyVisualState(next, snap: false, forceTargetUpdate: true);
        }
        else if (e.PropertyName is nameof(NowTabViewModel.MediaTitle)
                 or nameof(NowTabViewModel.MediaArtist)
                 or nameof(NowTabViewModel.AgentSummaryText)
                 or nameof(NowTabViewModel.PrimaryAgentSession)
                 or nameof(NowTabViewModel.ExtraActiveAgentCount)
                 or nameof(NowTabViewModel.ClockTime)
                 or nameof(NowTabViewModel.ClockDate)
                 or nameof(NowTabViewModel.IsMusicSpectrumEnabled)
                 or nameof(NowTabViewModel.ShowSpectrumOnUltraThin)
                 or nameof(NowTabViewModel.IsPillLyricsActive))
        {
            if (_viewModel.VisualState is NotchVisualState.FullPill or NotchVisualState.UltraThinStrip or NotchVisualState.AutoHidden)
                ApplyVisualState(_viewModel.VisualState, snap: false, forceTargetUpdate: true);
            SyncSpectrumVisibility();
        }
        else if (e.PropertyName is nameof(NowTabViewModel.HasSyncedLyrics)
                 or nameof(NowTabViewModel.HasPlainLyrics)
                 or nameof(NowTabViewModel.IsLyricsPaneSelected))
        {
            SyncSpectrumVisibility();
        }
    }

    private void OnLocalSendTabPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LocalSendTabViewModel.IsSending))
        {
            var next = _viewModel.EvaluateState();
            if (next != _lastAppliedState ||
                (next == NotchVisualState.FullPill && _viewModel.ActiveOuterMode != _lastOuterMode) ||
                next is NotchVisualState.UltraThinStrip or NotchVisualState.AutoHidden ||
                (next == NotchVisualState.Expanded && _viewModel.ActiveTab == NotchTabKind.LocalSend))
                ApplyVisualState(next, snap: false, forceTargetUpdate: true);
        }
        else if (e.PropertyName is nameof(LocalSendTabViewModel.HasStatusNotice)
                     or nameof(LocalSendTabViewModel.HasInputValidationMessage) &&
                 _viewModel.VisualState == NotchVisualState.Expanded &&
                 _viewModel.ActiveTab == NotchTabKind.LocalSend)
        {
            ApplyVisualState(NotchVisualState.Expanded, snap: false, forceTargetUpdate: true);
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

        MultiPeerWrapPanel.Children.Add(CreateDropTile("File Tray", "IconInbox", "AccentPrimaryBrush", null, DropToTray_Drop));
        MultiPeerWrapPanel.Children.Add(CreateDropTile("Share QR", "IconQrCode", "AccentAmberBrush", null, DropToQr_Drop));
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
            BorderBrush = (Brush)FindResource("DashedBorderBrush"),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(12),
            AllowDrop = true,
            Tag = tag
        };
        border.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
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

            TopDragCatchStrip.IsHitTestVisible = !reading.IsWindowMovingOrResizing &&
                IslandScaleCalculator.IsCollapsedDragStripState(_viewModel.VisualState);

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
        var fg = WindowActivationHelper.GetForegroundWindowHandle();
        if (fg != IntPtr.Zero && fg != _hwnd)
            _previousForegroundHwnd = fg;

        if (_viewModel.VisualState == NotchVisualState.Expanded)
        {
            _viewModel.CollapseNowCommand.Execute(null);
        }
        else if (_viewModel.VisualState != NotchVisualState.IncomingApproval &&
                 _viewModel.VisualState != NotchVisualState.QrShare &&
                 _viewModel.VisualState != NotchVisualState.CaptureResult)
        {
            _wasInsideWhilePinned = false;
            _viewModel.IsPinnedOpen = true;
            _viewModel.EvaluateState();
        }
        ApplyVisualState(_viewModel.VisualState, snap: false, forceTargetUpdate: true);
    }

    private static readonly TimeSpan FastPointerInterval = TimeSpan.FromMilliseconds(25);
    private static readonly TimeSpan IdlePointerInterval = TimeSpan.FromMilliseconds(120);
    private static readonly TimeSpan FastClockInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan IdleClockInterval = TimeSpan.FromMilliseconds(1000);
    internal const double PointerApproachMinDipY = -16.0;
    internal const double PointerApproachThresholdDip = 140.0;

    internal static TimeSpan ComputePointerTimerInterval(bool isActiveOrInteractive, double cursorDipY) =>
        isActiveOrInteractive || (cursorDipY >= PointerApproachMinDipY && cursorDipY <= PointerApproachThresholdDip)
            ? FastPointerInterval
            : IdlePointerInterval;

    internal static TimeSpan ComputeClockTimerInterval(
        bool showClockSeconds,
        bool hasActiveFocus,
        bool hasActiveAgent,
        bool hasActiveToastOrFlyout) =>
        showClockSeconds || hasActiveFocus || hasActiveAgent || hasActiveToastOrFlyout
            ? FastClockInterval
            : IdleClockInterval;

    private void SetPointerTimerInterval(TimeSpan next)
    {
        if (_pointerTimer.Interval != next)
            _pointerTimer.Interval = next;
    }

    private void WakePointerTimerFast()
    {
        SetPointerTimerInterval(FastPointerInterval);
    }

    private void SyncClockTimerInterval()
    {
        var next = ComputeClockTimerInterval(
            _settings.ShowClockSeconds,
            _viewModel.NowTab.IsFocusActive,
            _viewModel.NowTab.HasAgentSessions,
            _viewModel.HasActiveToast || _viewModel.ActiveOuterMode == OuterPillMode.SystemFlyout);
        if (_clockTimer.Interval != next)
            _clockTimer.Interval = next;
    }

    private void OnNotchWindowPreviewMouseMove(object sender, MouseEventArgs e)
    {
        WakePointerTimerFast();
        if (!IsLiquidGlassLiveActive || !_isPointerInsideForGlass || Visibility != Visibility.Visible)
            return;

        var pos = e.GetPosition(RootGrid);
        if (Math.Abs(_lastCursorCanvasDipX - pos.X) > 0.5 || Math.Abs(_lastCursorCanvasDipY - pos.Y) > 0.5)
        {
            _lastCursorCanvasDipX = pos.X;
            _lastCursorCanvasDipY = pos.Y;
            _lastCursorMoveElapsed = _glassClock.Elapsed;
            _liquidGlassHost?.Invalidate();
        }
    }

    private void OnHoldToHideStateChanged(bool hidden)
    {
        _isPeekHidden = hidden;
        Dispatcher.BeginInvoke(DispatcherPriority.Send, () => ApplyPeekHideTransition(hidden));
    }

    private void ApplyPeekHideTransition(bool hidden)
    {
        if (_isWindowClosed || _viewModel.VisualState == NotchVisualState.Hidden)
            return;

        if (hidden != _isPeekHidden)
            return;

        WindowActivationHelper.SetClickThrough(_hwnd, hidden);

        if (hidden)
        {
            if (_viewModel.Battery.IsOpen)
                _viewModel.Battery.ClosePopover();

            _pointerTracker.SuppressHoverUntilExit();
            _wasInsideWhilePinned = false;
            _viewModel.IsPinnedOpen = false;
            _viewModel.IsPointerInsideNotch = false;
            _isPointerInsideForGlass = false;
            SetPointerTimerInterval(FastPointerInterval);

            if (_animator.ReducedMotion)
                _animator.SnapTo("PeekHideOpacity", 0.0);
            else
                _animator.AnimateTo("PeekHideOpacity", 0.0);

            _liquidGlassHost?.Invalidate();
            ApplyVisualState(_viewModel.EvaluateState(), snap: false);
        }
        else
        {
            _pointerTracker.SuppressHoverUntilExit();

            if (_animator.ReducedMotion)
                _animator.SnapTo("PeekHideOpacity", 1.0);
            else
                _animator.AnimateTo("PeekHideOpacity", 1.0);

            _liquidGlassHost?.Invalidate();
            ApplyVisualState(_viewModel.EvaluateState(), snap: false);
        }
    }

    private void OnPointerTick(object? sender, EventArgs e)
    {
        if (_viewModel.VisualState == NotchVisualState.Hidden)
        {
            _holdToHideGuard.Disarm(forceReleaseIfActive: true);
            SetPointerTimerInterval(IdlePointerInterval);
            return;
        }

        if (!WindowActivationHelper.TryGetCursorScreenPosition(out int cx, out int cy))
            return;

        var fg = WindowActivationHelper.GetForegroundWindowHandle();
        if (fg != IntPtr.Zero && fg != _hwnd)
            _previousForegroundHwnd = fg;

        var (scaleX, _) = GetEffectiveDpiScale();
        var (dipX, dipY) = IslandPointerTracker.ScreenPixelsToCanvasDip(
            cx, cy,
            _cachedMonitor.Bounds.Left, _cachedMonitor.Bounds.Top,
            _cachedMonitor.Bounds.Width, scaleX,
            FixedCanvasWidth);

        if (Math.Abs(_lastCursorCanvasDipX - dipX) > 0.5 || Math.Abs(_lastCursorCanvasDipY - dipY) > 0.5)
        {
            _lastCursorCanvasDipX = dipX;
            _lastCursorCanvasDipY = dipY;
            _lastCursorMoveElapsed = _glassClock.Elapsed;
        }

        if (_viewModel.IsDragOverDropZone && !WindowActivationHelper.IsAnyMouseButtonDown())
            _viewModel.IsDragOverDropZone = false;

        bool isTypingInTextBox = IsKeyboardFocusWithin && Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase;
        bool keepOpen = isTypingInTextBox || _viewModel.IsPopupOpen || IsInternalDragActive;
        _viewModel.SetUserInteracting(keepOpen);
        var dragStrip = IslandScaleCalculator.ComputeTopDragCatchStripRect(_scaleProfile.CollapsedScale, FixedCanvasWidth);
        var topTriggerStrip = new LogicalRect(dragStrip.Left, 0.0, dragStrip.Width, Math.Max(4.0, 4.0 * _scaleProfile.CollapsedScale));

        LogicalRect? batteryPopoverRect = GetCurrentBatteryPopoverRect();
        bool batteryGraceKeepOpen = false;
        if (_viewModel.Battery.IsOpen)
        {
            if (_batteryDismissGuard.CheckForegroundChanged())
            {
                _viewModel.Battery.ClosePopover();
                batteryPopoverRect = null;
            }
            else if (batteryPopoverRect is { } popRect)
            {
                var btnRect = GetCurrentBatteryButtonRect();
                var region = BatteryPopoverPolicy.ComputeKeepOpenRegion(GetCurrentShellRect(), popRect, btnRect);
                bool insideKeepOpen = region.Contains(dipX, dipY);
                if (!keepOpen && _batteryHoverGrace.Evaluate(insideKeepOpen, DateTimeOffset.UtcNow))
                {
                    _viewModel.Battery.ClosePopover();
                    _viewModel.ResetCollapseDelay();
                    batteryPopoverRect = null;
                }
                else
                {
                    // Hold island expanded during the 400 ms hover-leave grace so NotchStateMachine (300 ms) doesn't preempt it.
                    batteryGraceKeepOpen = true;
                    _batteryDismissGuard.UpdateBounds(CanvasDipToScreenRegion(region));
                }
            }
        }

        if (_isPeekHidden)
            _holdToHideGuard.ReconcilePhysicalKeyState();

        bool hasExternalTextCaret = _settings.HoldToHideEnabled &&
            !isTypingInTextBox &&
            !_holdToHideGuard.IsHoldActive &&
            WindowActivationHelper.HasActiveForegroundCaret(_hwnd);

        bool shouldArmHoldToHide = HoldToHidePolicy.ShouldArmHook(
            _settings.HoldToHideEnabled,
            _viewModel.VisualState,
            isTypingInTextBox,
            _holdToHideGuard.IsHoldActive,
            dipX, dipY,
            GetCurrentShellRect(),
            GetCurrentSatelliteRect(),
            batteryPopoverRect,
            topTriggerStrip,
            hasExternalTextCaret: hasExternalTextCaret);
        if (shouldArmHoldToHide)
            _holdToHideGuard.Arm();
        else
            _holdToHideGuard.Disarm();

        if (_isPeekHidden)
        {
            _isPointerInsideForGlass = false;
            if (_viewModel.IsPointerInsideNotch)
                _viewModel.IsPointerInsideNotch = false;
            SetPointerTimerInterval(FastPointerInterval);
            var hiddenNext = _viewModel.EvaluateState();
            if (hiddenNext != _lastAppliedState)
                ApplyVisualState(hiddenNext, snap: false);
            return;
        }

        bool isInside = _pointerTracker.Evaluate(
            new IslandPointerInput(
                dipX, dipY,
                FixedCanvasWidth,
                _viewModel.VisualState,
                GetCurrentShellRect(),
                GetTargetShellRect(),
                _viewModel.IsWindowMovingOrResizing,
                keepOpen || batteryGraceKeepOpen,
                GetCurrentSatelliteRect(),
                topTriggerStrip,
                batteryPopoverRect),
            DateTimeOffset.UtcNow);

        _viewModel.IncomingApproval.IsPointerHovering = isInside && _viewModel.VisualState == NotchVisualState.IncomingApproval;
        _isPointerInsideForGlass = isInside;
        if (_viewModel.CaptureTab is not null)
            _viewModel.CaptureTab.IsResultCardHovering = isInside && _viewModel.VisualState == NotchVisualState.CaptureResult;

        bool isInteractiveToast = _viewModel.HasActionableToast || _viewModel.HasDismissibleToast;
        bool suppressFullPillHoverExpand = PillLayoutMath.ShouldSuppressFullPillHoverExpand(
            _viewModel.VisualState,
            _viewModel.ActiveOuterMode,
            _viewModel.IsMicInUse,
            _viewModel.IsCameraInUse);

        bool isPointerOverToastShell = _viewModel.VisualState == NotchVisualState.FullPill &&
            _viewModel.ActiveOuterMode == OuterPillMode.TransientToast &&
            (isInside || GetCurrentShellRect().Contains(dipX, dipY));

        _viewModel.IsHoveringToast = isPointerOverToastShell;
        _viewModel.IsHoveringActionableToast = isPointerOverToastShell && isInteractiveToast;

        var currentRect = GetCurrentShellRect();
        bool hasTrailingInteractive = _viewModel.ShowStandaloneMicDot || (_viewModel.IsNotchShape && _viewModel.HasInlineActivity);
        double trailingExtra = PillLayoutMath.ComputeTrailingHoverGuardExtra(
            _viewModel.IsNotchShape,
            _viewModel.HasInlineActivity,
            _viewModel.ShowStandaloneMicDot,
            _viewModel.IsCameraInUse && _viewModel.IsMicInUse,
            _viewModel.VisualState == NotchVisualState.UltraThinStrip);
        double earInset = MorphCacheHelper.ComputeEarInset(Chrome.Shape, _curW, _curH, Chrome.EarRadius);
        double trailingGuard = (earInset + trailingExtra) * _curMainScale;
        bool isOverMicDotZone = hasTrailingInteractive &&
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

        bool isActiveOrInteractive =
            isInside ||
            keepOpen ||
            batteryGraceKeepOpen ||
            _animator.IsRunning ||
            _viewModel.VisualState is NotchVisualState.Expanded
                or NotchVisualState.DropToSend
                or NotchVisualState.IncomingApproval
                or NotchVisualState.QrShare
                or NotchVisualState.CaptureResult ||
            _viewModel.ActiveOuterMode == OuterPillMode.SystemFlyout ||
            isInteractiveToast;
        SetPointerTimerInterval(ComputePointerTimerInterval(isActiveOrInteractive, dipY));

        var next = _viewModel.EvaluateState();
        if (next != _lastAppliedState)
            ApplyVisualState(next, snap: false);
    }

    private void OnClockTick(object? sender, EventArgs e)
    {
        _viewModel.NowTab.UpdateClock();
        SyncClockTimerInterval();
        if (_viewModel.ClipboardTab is { IsTabActive: true } &&
            DateTimeOffset.UtcNow - _lastClipboardTimeRefresh >= TimeSpan.FromSeconds(15))
        {
            _lastClipboardTimeRefresh = DateTimeOffset.UtcNow;
            _viewModel.ClipboardTab.RefreshRelativeTimes();
        }

        var next = _viewModel.EvaluateState();
        if (next != _lastAppliedState || _viewModel.ActiveOuterMode != _lastOuterMode || _viewModel.ActiveSatelliteKind != _lastSatelliteKind || _viewModel.InlineActivityKind != _lastInlineActivityKind)
            ApplyVisualState(next, snap: false);
    }

    private LogicalRect GetCurrentShellRect()
    {
        var raw = new LogicalRect((BaseLayoutWidth - _curW) / 2.0, _curTopOffset, _curW, _curH);
        return IslandScaleCalculator.ScaleRectAroundTopCenter(raw, _curMainScale, BaseLayoutWidth, FixedCanvasWidth);
    }

    private LogicalRect GetTargetShellRect()
    {
        var raw = new LogicalRect((BaseLayoutWidth - _targetW) / 2.0, _targetTopOffset, _targetW, _targetH);
        return IslandScaleCalculator.ScaleRectAroundTopCenter(raw, _targetMainScale, BaseLayoutWidth, FixedCanvasWidth);
    }

    private LogicalRect? GetCurrentSatelliteRect()
    {
        if (!_satHitTestable || _curSatOpacity <= 0.1)
            return null;

        var raw = new LogicalRect(
            _curSatX - PillLayoutMath.SatelliteHitHorizontalPad,
            0.0,
            _curSatW + PillLayoutMath.SatelliteHitHorizontalPad * 2.0,
            Math.Max(_curSatY + _curSatH, _viewModel.VisualState == NotchVisualState.AutoHidden ? PillLayoutMath.AutoHiddenSatelliteMinHitHeight : 0.0));
        return IslandScaleCalculator.ScaleRectAroundTopCenter(raw, _scaleProfile.CollapsedScale, BaseLayoutWidth, FixedCanvasWidth);
    }

    private void ApplyVisualState(NotchVisualState state, bool snap, bool forceTargetUpdate = false)
    {
        if (!forceTargetUpdate && state == _lastAppliedState && _viewModel.ActiveOuterMode == _lastOuterMode && _viewModel.ActiveSatelliteKind == _lastSatelliteKind && _viewModel.InlineActivityKind == _lastInlineActivityKind && _viewModel.ActiveTab == _lastTab)
            return;

        _isApplyingVisualState = true;
        try
        {
            ApplyVisualStateCore(state, snap);
        }
        finally
        {
            _isApplyingVisualState = false;
        }
    }

    private void ApplyVisualStateCore(NotchVisualState state, bool snap)
    {
        var previousState = _lastAppliedState;
        var previousOuterMode = _lastOuterMode;
        _lastAppliedState = state;
        _lastOuterMode = _viewModel.ActiveOuterMode;
        _lastSatelliteKind = _viewModel.ActiveSatelliteKind;
        _lastInlineActivityKind = _viewModel.InlineActivityKind;
        _lastTab = _viewModel.ActiveTab;
        SyncSpectrumVisibility();
        SyncClockTimerInterval();
        ScheduleIdleGcIfCollapsed(state);

        if (state != NotchVisualState.Expanded && _viewModel.Battery.IsOpen)
            _viewModel.Battery.ClosePopover();

        if (previousState == NotchVisualState.Expanded &&
            state is NotchVisualState.FullPill or NotchVisualState.UltraThinStrip or NotchVisualState.AutoHidden or NotchVisualState.IncomingApproval or NotchVisualState.QrShare or NotchVisualState.CaptureResult &&
            IsKeyboardFocusWithin)
        {
            Keyboard.ClearFocus();
        }

        if (state == NotchVisualState.Hidden)
        {
            _isPeekHidden = false;
            WindowActivationHelper.SetClickThrough(_hwnd, false);
            _holdToHideGuard.Disarm(forceReleaseIfActive: true);
            _curPeekHideOpacity = 1.0;
            _animator.SnapTo("PeekHideOpacity", 1.0);
            RootGrid.Opacity = 1.0;
            SetPointerTimerInterval(IdlePointerInterval);
            ClearTemporaryMorphCaches();
            _wasInsideWhilePinned = false;
            _viewModel.IsPinnedOpen = false;
            _viewModel.IsPointerInsideNotch = false;
            _viewModel.IsDragOverDropZone = false;
            IsHitTestVisible = false;
            TopDragCatchStrip.IsHitTestVisible = false;
            _satHitTestable = false;
            SatelliteContainer.IsHitTestVisible = false;
            SatelliteContainer.Visibility = Visibility.Collapsed;
            _animator.SnapTo("SatOpacity", 0.0);
            Visibility = Visibility.Hidden;
            _liquidGlassHost?.Pause();
            _viewModel.NowTab.SetPanelVisibility(isExpanded: false, isNowTabActive: _viewModel.ActiveTab == NotchTabKind.Now);
            _viewModel.ClipboardTab?.SetTabActive(false);
            _viewModel.NowTab.SetPillLyricsVisibility(false);
            return;
        }

        if (Visibility != Visibility.Visible)
        {
            Visibility = Visibility.Visible;
            if (_settings.Theme == IslandTheme.LiquidGlass && !_isHighContrastActive && !_isReduceTransparencyActive && !_liquidGlassFallbackLatched)
            {
                if (!WindowAffinityHelper.Apply(_hwnd, true))
                {
                    _liquidGlassFallbackLatched = true;
                    _liquidGlassHost?.Pause();
                    ApplyLiquidGlassChromeOverride(false);
                    UpdateLiquidGlassFallbackReason("Không thể ẩn đảo khỏi chụp màn hình (WDA_EXCLUDEFROMCAPTURE) — dùng nền kính tĩnh.");
                }
                else
                {
                    var (cx, cy, cw, ch) = _lastCanvasBoundsPx;
                    if (cw <= 0 || ch <= 0)
                    {
                        var (sx, sy) = GetEffectiveDpiScale();
                        (cx, cy, cw, ch) = PillLayoutMath.ComputeCanvasWindowBoundsPx(
                            _cachedMonitor.Bounds.Left,
                            _cachedMonitor.Bounds.Top,
                            _cachedMonitor.Bounds.Width,
                            sx,
                            sy,
                            FixedCanvasWidth,
                            FixedCanvasHeight);
                        _lastCanvasBoundsPx = (cx, cy, cw, ch);
                    }
                    _liquidGlassHost?.Resume(_hwnd, cx, cy, cw, ch);
                    _liquidGlassHost?.Invalidate();
                }
            }
        }
        if (!IsHitTestVisible)
            IsHitTestVisible = true;
        TopDragCatchStrip.IsHitTestVisible = !_viewModel.IsWindowMovingOrResizing &&
            IslandScaleCalculator.IsCollapsedDragStripState(state);

        bool isPill = _settings.IslandShape == IslandShape.Pill;
        double pillTop = isPill ? 8.0 : 0.0;
        double dpi = GetEffectiveDpiScale().ScaleX;

        AutoHiddenStripView.Visibility = state == NotchVisualState.AutoHidden ? Visibility.Visible : Visibility.Collapsed;
        UltraThinView.Visibility = state == NotchVisualState.UltraThinStrip ? Visibility.Visible : Visibility.Collapsed;
        FullPillView.Visibility = state == NotchVisualState.FullPill ? Visibility.Visible : Visibility.Collapsed;
        ExpandedView.Visibility = state == NotchVisualState.Expanded ? Visibility.Visible : Visibility.Collapsed;
        bool isExpandedNow = state == NotchVisualState.Expanded && Visibility == Visibility.Visible;
        if (isExpandedNow)
        {
            var targetView = GetOrCreateTabView(_viewModel.ActiveTab);
            if (!ReferenceEquals(TabContentHost.Content, targetView))
                TabContentHost.Content = targetView;
        }
        _viewModel.ClipboardTab?.SetTabActive(isExpandedNow && _viewModel.ActiveTab == NotchTabKind.Clipboard);
        _viewModel.NowTab.SetPanelVisibility(
            isExpanded: isExpandedNow,
            isNowTabActive: _viewModel.ActiveTab == NotchTabKind.Now);
        _viewModel.NowTab.SetPillLyricsVisibility(
            state == NotchVisualState.FullPill &&
            _viewModel.ActiveOuterMode == OuterPillMode.Media &&
            Visibility == Visibility.Visible);
        DropToSendView.Visibility = state == NotchVisualState.DropToSend ? Visibility.Visible : Visibility.Collapsed;
        IncomingApprovalView.Visibility = state == NotchVisualState.IncomingApproval ? Visibility.Visible : Visibility.Collapsed;
        QrShareView.Visibility = state == NotchVisualState.QrShare ? Visibility.Visible : Visibility.Collapsed;
        CaptureResultView.Visibility = state == NotchVisualState.CaptureResult ? Visibility.Visible : Visibility.Collapsed;

        double w, h, topOffset, corner, ear, shellOp, shadowOp;

        switch (state)
        {
            case NotchVisualState.AutoHidden:
                w = PillLayoutMath.AutoHiddenMainWidth;
                h = PillLayoutMath.AutoHiddenStripHeight;
                topOffset = isPill ? 2.0 : 0.0;
                corner = 2.0;
                ear = 0.0;
                shellOp = 0.55;
                shadowOp = 0.0;
                break;

            case NotchVisualState.UltraThinStrip:
                if (_viewModel.NowTab.ShowSpectrumOnUltraThin)
                {
                    w = 120.0;
                }
                else
                {
                    w = ComputeLockedClockPillWidth(
                        isUltraThin: true,
                        showDate: false,
                        dateText: null,
                        use24Hour: _settings.Use24HourClock,
                        showSeconds: _settings.ShowClockSeconds,
                        culture: CultureInfo.CurrentCulture,
                        style: _viewModel.ClockStyle,
                        weightStep: _viewModel.ClockWeightStep,
                        pixelsPerDip: dpi);
                }
                w = isPill
                    ? PillLayoutMath.AddMicIndicatorWidth(w, _viewModel.ShowStandaloneMicDot, 160.0 + PillLayoutMath.MicIndicatorExtraWidth, _viewModel.HasDualPrivacyDots)
                    : PillLayoutMath.AddNotchInlineIndicatorsWidth(w, _viewModel.HasInlineActivity, _viewModel.ShowStandaloneMicDot, 160.0);
                h = 24.0;
                topOffset = isPill ? 6.0 : 0.0;
                corner = 12.0;
                ear = isPill ? 0.0 : PillLayoutMath.NotchEarRadius;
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
                h = (_viewModel.IncomingApproval.ShowPreviewBox ? 196.0 : 120.0)
                    + (_viewModel.IncomingApproval.ShowPublicWifiBadge && _viewModel.IncomingApproval.ShowUnverifiedTlsBadge ? 16.0 : 0.0)
                    + (_viewModel.IncomingApproval.ShowSecurityWarningBanner ? 34.0 : 0.0);
                topOffset = pillTop;
                corner = 28.0;
                ear = isPill ? 0.0 : 12.0;
                shellOp = 1.0;
                shadowOp = 1.0;
                break;

            case NotchVisualState.QrShare:
                w = 380.0;
                h = 216.0;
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
                ear = isPill ? 0.0 : PillLayoutMath.NotchEarRadius;
                shellOp = 1.0;
                shadowOp = isPill ? 1.0 : 0.0;
                break;
        }

        if (ear > 0.0 && w > 0.0)
            w += ear * 2.0;

        _targetW = w;
        _targetH = h;
        _targetTopOffset = topOffset;
        _targetEar = ear;
        _targetMainScale = IslandScaleCalculator.GetTargetScaleForState(state, _scaleProfile);

        LockTargetContentSize(state, w, h, ear);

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
            _animator.SnapTo("MainScale", _targetMainScale);
            ClearTemporaryMorphCaches();
            if (_contentClipDirty)
            {
                _contentClipDirty = false;
                UpdateContentClip();
            }
            if (activeHost is not null)
                RevealContentHost(activeHost, snap: true);

            ApplySatelliteState(state, snap, dpi);
        }
        else
        {
            if (stateOrModeChanged)
                ClearTemporaryMorphCaches();

            if (delta >= PillLayoutMath.MicroMorphDeltaThreshold)
                BeginMainShadowMorphCache(w, h, corner, ear, dpi);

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

            using (_animator.BeginBatch())
            {
                _animator.AnimateTo("Width", w);
                _animator.AnimateTo("Height", h);
                _animator.AnimateTo("TopOffset", topOffset);
                _animator.AnimateTo("Corner", corner);
                _animator.AnimateTo("Ear", ear);
                _animator.AnimateTo("ShellOpacity", shellOp);
                _animator.AnimateTo("ShadowOpacity", shadowOp);
                _animator.AnimateTo("MainScale", _targetMainScale);

                ApplySatelliteState(state, snap, dpi);
            }
        }

        if (state == NotchVisualState.FullPill && _viewModel.HasActiveToast)
            TryAnnounceActiveToast();
    }

    private void ApplySatelliteState(NotchVisualState state, bool snap, double dpi)
    {
        var kind = _viewModel.ActiveSatelliteKind;
        if (_settings.IslandShape != IslandShape.Pill ||
            kind == SatelliteActivityKind.None ||
            !IslandScaleCalculator.IsCollapsedDragStripState(state))
        {
            _pendingSatelliteReveal = false;
            _satHitTestable = false;
            SatelliteContainer.IsHitTestVisible = false;
            if (snap || _animator.ReducedMotion)
            {
                _satExiting = false;
                _animator.SnapTo("SatOpacity", 0.0);
                _animator.SnapTo("SatScale", 0.96);
                SatelliteContainer.Visibility = Visibility.Collapsed;
            }
            else if (_satWasVisible)
            {
                _satExiting = true;
                _animator.AnimateTo("SatOpacity", 0.0);
                _animator.AnimateTo("SatScale", ShouldUseDropletMorph() ? 0.88 : 0.96);
                if (ShouldUseDropletMorph())
                {
                    double mainRight = BaseLayoutWidth / 2.0 + _curW / 2.0;
                    _animator.AnimateTo("SatX", LiquidGlassMath.ComputeSatelliteMorphExitX(mainRight, _curSatW));
                }
                else
                {
                    _animator.AnimateTo("SatX", _curSatX + IslandScaleCalculator.SatelliteExitOffsetDip);
                    double clearance = IslandScaleCalculator.ComputeSatelliteClearanceDip(
                        _curW, _curMainScale, _curSatX, _scaleProfile.CollapsedScale, BaseLayoutWidth, FixedCanvasWidth);
                    double cap = IslandScaleCalculator.ComputeSatelliteExitOpacityCap(clearance, _scaleProfile.CollapsedScale);
                    if (cap <= 0.0)
                    {
                        _satExiting = false;
                        _animator.SnapTo("SatOpacity", 0.0);
                        SatelliteContainer.Opacity = 0.0;
                        SatelliteContainer.Visibility = Visibility.Collapsed;
                    }
                    else
                    {
                        SatelliteContainer.Opacity = Math.Min(_curSatOpacity, cap);
                    }
                }
            }
            _satWasVisible = false;
            return;
        }

        bool isPill = _settings.IslandShape == IslandShape.Pill;
        bool isUltraThin = state == NotchVisualState.UltraThinStrip;
        bool isAutoHidden = state == NotchVisualState.AutoHidden;
        double satW = isAutoHidden
            ? PillLayoutMath.AutoHiddenSatelliteWidth
            : MeasureSatelliteWidth(kind, isUltraThin, dpi);

        var layout = PillLayoutMath.ComputeSatelliteLayout(
            BaseLayoutWidth,
            _targetW,
            _targetH,
            _targetTopOffset,
            _targetEar,
            isPill,
            satW,
            isAutoHiddenStrip: isAutoHidden);
        if (!layout.Fits)
        {
            _pendingSatelliteReveal = false;
            _satHitTestable = false;
            SatelliteContainer.IsHitTestVisible = false;
            if (snap || _animator.ReducedMotion)
            {
                _satExiting = false;
                _animator.SnapTo("SatOpacity", 0.0);
                _animator.SnapTo("SatScale", 0.96);
                SatelliteContainer.Visibility = Visibility.Collapsed;
            }
            else if (_satWasVisible)
            {
                _satExiting = true;
                using (_animator.BeginBatch())
                {
                    _animator.AnimateTo("SatOpacity", 0.0);
                    bool useDropletMorph = ShouldUseDropletMorph();
                    _animator.AnimateTo("SatScale", useDropletMorph ? 0.88 : 0.96);
                    double exitX = useDropletMorph
                        ? LiquidGlassMath.ComputeSatelliteMorphExitX(BaseLayoutWidth / 2.0 + _curW / 2.0, _curSatW)
                        : _curSatX + IslandScaleCalculator.SatelliteExitOffsetDip;
                    _animator.AnimateTo("SatX", exitX);
                }
            }
            _satWasVisible = false;
            return;
        }

        _satExiting = false;

        bool canRevealNow = snap || _animator.ReducedMotion || _satWasVisible || ShouldUseDropletMorph() ||
            IslandScaleCalculator.CanRevealSatelliteAfterCollapse(
                _curW, _curMainScale, layout.VisualRect.Left, _scaleProfile.CollapsedScale,
                PillLayoutMath.SatelliteGap, BaseLayoutWidth, FixedCanvasWidth);
        if (!canRevealNow)
        {
            _pendingSatelliteReveal = true;
            _pendingSatTargetX = layout.VisualRect.Left;
            _pendingSatTargetTop = layout.VisualRect.Top;
            _pendingSatTargetW = layout.VisualRect.Width;
            _pendingSatTargetH = layout.VisualRect.Height;
            _pendingSatTargetCorner = layout.CornerRadius;
            _pendingSatIsAutoHidden = isAutoHidden;
            _satHitTestable = false;
            SatelliteContainer.IsHitTestVisible = false;
            SatelliteContainer.Visibility = Visibility.Collapsed;
            return;
        }

        _pendingSatelliteReveal = false;
        SatelliteShadowLayer.Opacity = isAutoHidden ? 0.0 : 1.0;
        SatelliteChrome.Opacity = isAutoHidden ? 0.0 : 1.0;

        _satHitTestable = true;
        SatelliteContainer.IsHitTestVisible = true;
        SatelliteContainer.Visibility = Visibility.Visible;
        LockSatelliteTargetBounds(layout.VisualRect.Width, layout.VisualRect.Height, layout.VisualRect.Top);

        if (snap)
        {
            _animator.SnapTo("SatX", layout.VisualRect.Left);
            _animator.SnapTo("SatTop", layout.VisualRect.Top);
            _animator.SnapTo("SatWidth", layout.VisualRect.Width);
            _animator.SnapTo("SatHeight", layout.VisualRect.Height);
            _animator.SnapTo("SatCorner", layout.CornerRadius);
            _animator.SnapTo("SatScale", 1.0);
            _animator.SnapTo("SatOpacity", 1.0);
            _satelliteGeometryCoalescer.FlushIfDirty(SyncSatelliteVisualGeometry);
            MorphCacheHelper.ResetShadowCache(SatelliteShadowLayer, SatelliteShadowScaleTransform, _curSatW, _curSatH);
            SatelliteShadowLayer.CornerRadius = SatelliteChrome.CornerRadius;
        }
        else
        {
            if (Math.Abs(layout.VisualRect.Width - _curSatW) > 1.0 || Math.Abs(layout.VisualRect.Height - _curSatH) > 1.0)
                BeginSatelliteShadowMorphCache(layout.VisualRect.Width, layout.VisualRect.Height, layout.CornerRadius, dpi);

            if (!_satWasVisible && _curSatOpacity < 0.05)
            {
                double startX = ShouldUseDropletMorph()
                    ? LiquidGlassMath.ComputeSatelliteMorphSpawnX(BaseLayoutWidth / 2.0 + _curW / 2.0, layout.VisualRect.Width)
                    : layout.VisualRect.Left - 4.0;
                _animator.SnapTo("SatX", startX);
                _animator.SnapTo("SatTop", layout.VisualRect.Top);
                _animator.SnapTo("SatWidth", layout.VisualRect.Width);
                _animator.SnapTo("SatHeight", layout.VisualRect.Height);
                _animator.SnapTo("SatCorner", layout.CornerRadius);
                _animator.SnapTo("SatScale", ShouldUseDropletMorph() ? 0.88 : 0.96);
            }
            using (_animator.BeginBatch())
            {
                _animator.AnimateTo("SatX", layout.VisualRect.Left);
                _animator.AnimateTo("SatTop", layout.VisualRect.Top);
                _animator.AnimateTo("SatWidth", layout.VisualRect.Width);
                _animator.AnimateTo("SatHeight", layout.VisualRect.Height);
                _animator.AnimateTo("SatCorner", layout.CornerRadius);
                _animator.AnimateTo("SatScale", 1.0);
                _animator.AnimateTo("SatOpacity", 1.0);
            }
        }
        _satWasVisible = true;
    }

    private double MeasureSatelliteWidth(SatelliteActivityKind kind, bool isUltraThin, double dpi) =>
        kind switch
        {
            SatelliteActivityKind.FocusTimer => Math.Clamp(
                PillWidthMeasurer.MeasureTextWidth(_viewModel.FocusRemainingText, isUltraThin ? 11.0 : 12.0, FontWeights.SemiBold, dpi) + (isUltraThin ? 36.0 : 46.0),
                isUltraThin ? 76.0 : 96.0, 112.0),
            SatelliteActivityKind.AgentWorking => Math.Clamp(
                PillWidthMeasurer.MeasureTextWidth(_viewModel.NowTab.PrimaryAgentSession?.ElapsedPillText ?? "00:00", 11.0, FontWeights.Medium, dpi) + (isUltraThin ? 34.0 : 48.0),
                isUltraThin ? 72.0 : 96.0, isUltraThin ? 92.0 : 116.0),
            SatelliteActivityKind.AgentWaitingApproval => isUltraThin ? 84.0 : 104.0,
            SatelliteActivityKind.Media => _settings.EnableMusicSpectrum ? 76.0 : (isUltraThin ? 28.0 : 36.0),
            SatelliteActivityKind.Meeting => Math.Clamp(
                PillWidthMeasurer.MeasureTextWidth(_viewModel.MeetingElapsedText, 11.0, FontWeights.SemiBold, dpi) + (isUltraThin ? 32.0 : 42.0),
                isUltraThin ? 68.0 : 76.0, 92.0),
            SatelliteActivityKind.CameraMic => PillLayoutMath.GetCameraMicSatelliteWidth(_viewModel.HasDualPrivacyDots, isUltraThin),
            SatelliteActivityKind.Recording => Math.Clamp(
                PillWidthMeasurer.MeasureTextWidth(_viewModel.CaptureTab?.RecordingElapsedText ?? "00:00", 11.0, FontWeights.SemiBold, dpi) + (isUltraThin ? 32.0 : 42.0),
                isUltraThin ? 72.0 : 88.0, isUltraThin ? 90.0 : 104.0),
            SatelliteActivityKind.ActiveTransfer => isUltraThin ? 66.0 : 82.0,
            _ => 0.0
        };

    private (double Width, double Height, double Ear) MeasureFullPillTarget(bool isPill, double dpi)
    {
        double notchEar = isPill ? 0.0 : PillLayoutMath.NotchEarRadius;
        double AddTrailingWidth(double baseW, double baseMaxW, bool allowMicOnPill = true) =>
            isPill
                ? (allowMicOnPill ? PillLayoutMath.AddMicIndicatorWidth(baseW, _viewModel.ShowStandaloneMicDot, baseMaxW + 28.0, _viewModel.HasDualPrivacyDots) : baseW)
                : PillLayoutMath.AddNotchInlineIndicatorsWidth(baseW, _viewModel.HasInlineActivity, _viewModel.ShowStandaloneMicDot, baseMaxW);

        switch (_viewModel.ActiveOuterMode)
        {
            case OuterPillMode.Media:
                {
                    if (_viewModel.NowTab.IsPillLyricsActive)
                    {
                        double baseW = PillLayoutMath.GetMediaPillLyricsWidth(_settings.EnableMusicSpectrum);
                        double lockedW = isPill
                            ? PillLayoutMath.AddMicIndicatorWidth(
                                baseW,
                                _viewModel.ShowStandaloneMicDot,
                                baseW + PillLayoutMath.DualPrivacyIndicatorExtraWidth,
                                _viewModel.HasDualPrivacyDots)
                            : PillLayoutMath.AddNotchInlineIndicatorsWidth(
                                baseW,
                                _viewModel.HasInlineActivity,
                                _viewModel.ShowStandaloneMicDot,
                                baseW);
                        return (lockedW, 36.0, notchEar);
                    }

                    double titleW = Math.Min(148.0, PillWidthMeasurer.MeasureTextWidth(_viewModel.NowTab.MediaTitle, 12.0, FontWeights.SemiBold, dpi));
                    double artistW = _viewModel.NowTab.HasMediaArtist
                        ? Math.Min(76.0, PillWidthMeasurer.MeasureTextWidth(_viewModel.NowTab.MediaArtist, 11.0, FontWeights.Regular, dpi))
                        : 0.0;
                    double trailingW = _settings.EnableMusicSpectrum ? 24.0 : 0.0;
                    double gaps = _settings.EnableMusicSpectrum
                        ? (_viewModel.NowTab.HasMediaArtist ? 24.0 : 16.0)
                        : (_viewModel.NowTab.HasMediaArtist ? 16.0 : 8.0);
                    double minW = _settings.EnableMusicSpectrum ? 264.0 : 232.0;
                    double maxW = _settings.EnableMusicSpectrum ? 320.0 : 288.0;
                    double w = PillLayoutMath.ComputePillWidth(24.0, titleW + artistW, trailingW, gaps, minW, maxW);
                    w = AddTrailingWidth(w, maxW);
                    return (w, 36.0, notchEar);
                }

            case OuterPillMode.SystemFlyout:
                {
                    double w = AddTrailingWidth(220.0, 220.0);
                    return (w, 36.0, notchEar);
                }

            case OuterPillMode.Recording:
                {
                    double elapsedW = PillWidthMeasurer.MeasureTextWidth(_viewModel.CaptureTab?.RecordingElapsedText ?? "00:00", 12.0, FontWeights.SemiBold, dpi);
                    double w = PillLayoutMath.ComputePillWidth(16.0, elapsedW, 69.0, 12.0, 196.0, 224.0);
                    w = AddTrailingWidth(w, 224.0);
                    return (w, 36.0, notchEar);
                }

            case OuterPillMode.TransientToast:
                {
                    double titleW = PillWidthMeasurer.MeasureTextWidth(_viewModel.ToastTitle, 12.0, FontWeights.SemiBold, dpi);
                    double subW = string.IsNullOrEmpty(_viewModel.ToastSubtitle)
                        ? 0.0
                        : Math.Min(180.0, PillWidthMeasurer.MeasureTextWidth(_viewModel.ToastSubtitle, 11.0, FontWeights.Regular, dpi));
                    double gaps = string.IsNullOrEmpty(_viewModel.ToastSubtitle) ? 8.0 : 16.0;
                    double dismissW = _viewModel.HasDismissibleToast ? 28.0 : 0.0;
                    double baseMax = _viewModel.HasDismissibleToast ? 396.0 : 360.0;
                    double w = PillLayoutMath.ComputePillWidth(20.0, titleW + subW, dismissW, gaps, 200.0, baseMax);
                    w = AddTrailingWidth(w, baseMax);
                    return (w, 36.0, notchEar);
                }

            case OuterPillMode.AgentWorking:
                {
                    var primary = _viewModel.NowTab.PrimaryAgentSession;
                    var title = primary?.WorkspaceName ?? "Agent";
                    double titleW = Math.Min(140.0, PillWidthMeasurer.MeasureTextWidth(title, 12.0, FontWeights.SemiBold, dpi));
                    double rightW = _viewModel.NowTab.HasWaitingApprovalAgent
                        ? PillWidthMeasurer.MeasureTextWidth("Review", 11.0, FontWeights.SemiBold, dpi) + 27.0
                        : PillWidthMeasurer.MeasureTextWidth(primary?.ElapsedPillText ?? "00:00", 11.0, FontWeights.Medium, dpi)
                          + (_viewModel.NowTab.ExtraActiveAgentCount > 0 ? 22.0 : 0.0);
                    double w = PillLayoutMath.ComputePillWidth(18.0, titleW, rightW, 16.0, 176.0, 300.0);
                    w = AddTrailingWidth(w, 300.0);
                    return (w, 36.0, notchEar);
                }

            case OuterPillMode.ActiveTransfer:
                {
                    double labelW = PillWidthMeasurer.MeasureTextWidth("Sending", 12.0, FontWeights.Medium, dpi);
                    double pctW = PillWidthMeasurer.MeasureTextWidth("100%", 12.0, FontWeights.SemiBold, dpi);
                    double w = PillLayoutMath.ComputePillWidth(16.0, labelW, pctW, 16.0, 224.0, 304.0);
                    w = AddTrailingWidth(w, 304.0);
                    return (w, 44.0, notchEar);
                }

            case OuterPillMode.Meeting:
                {
                    double nameW = Math.Min(120.0, PillWidthMeasurer.MeasureTextWidth(_viewModel.MeetingAppName, 12.0, FontWeights.SemiBold, dpi));
                    double timeW = PillWidthMeasurer.MeasureTextWidth(_viewModel.MeetingElapsedText, 11.0, FontWeights.Medium, dpi);
                    double w = PillLayoutMath.ComputePillWidth(6.0, nameW, timeW, 16.0, 152.0, 228.0);
                    w = AddTrailingWidth(w, 228.0, allowMicOnPill: false);
                    return (w, 36.0, notchEar);
                }

            case OuterPillMode.CameraMic:
                {
                    double dotsW = isPill ? (_viewModel.HasDualPrivacyDots ? 28.0 : 12.0) : 6.0;
                    double labelW = Math.Min(130.0, PillWidthMeasurer.MeasureTextWidth(_viewModel.CameraMicLabel, 12.0, FontWeights.Medium, dpi));
                    double w = PillLayoutMath.ComputePillWidth(dotsW, labelW, 0.0, 8.0, 128.0, 232.0);
                    w = AddTrailingWidth(w, 232.0, allowMicOnPill: false);
                    return (w, 36.0, notchEar);
                }

            default: // Clock
                {
                    bool showDate = _viewModel.ShowClockDateOnPill;
                    double baseMax = showDate ? 284.0 : 196.0;
                    double clockPillW = ComputeLockedClockPillWidth(
                        isUltraThin: false,
                        showDate: showDate,
                        dateText: showDate ? _viewModel.NowTab.ClockDate : null,
                        use24Hour: _settings.Use24HourClock,
                        showSeconds: _settings.ShowClockSeconds,
                        culture: CultureInfo.CurrentCulture,
                        style: _viewModel.ClockStyle,
                        weightStep: _viewModel.ClockWeightStep,
                        pixelsPerDip: dpi);
                    clockPillW = AddTrailingWidth(clockPillW, baseMax);
                    return (clockPillW, 36.0, notchEar);
                }
        }
    }

    internal static double ComputeLockedClockPillWidth(
        bool isUltraThin,
        bool showDate,
        string? dateText,
        bool use24Hour,
        bool showSeconds,
        CultureInfo culture,
        ClockFaceStyle style,
        int weightStep,
        double pixelsPerDip)
    {
        ClockFaceSurfaceKind surface = isUltraThin ? ClockFaceSurfaceKind.UltraThin24 : ClockFaceSurfaceKind.Pill36;
        double clockW = ClockFaceMeasurer.MeasureLockedClockWidth(
            use24Hour,
            showSeconds,
            culture,
            style,
            weightStep,
            surface,
            pixelsPerDip);

        if (isUltraThin)
            return PillLayoutMath.ComputePillWidth(0.0, clockW, 0.0, 0.0, 96.0, 160.0);

        if (showDate)
        {
            double dateW = MeasureClockDateWidth(dateText, style, culture, pixelsPerDip);
            return PillLayoutMath.ComputePillWidth(0.0, dateW + clockW, 0.0, 8.0, 196.0, 284.0);
        }

        return PillLayoutMath.ComputePillWidth(0.0, clockW, 0.0, 0.0, 132.0, 196.0);
    }

    private static double MeasureClockDateWidth(
        string? dateText,
        ClockFaceStyle style,
        CultureInfo culture,
        double pixelsPerDip)
    {
        if (string.IsNullOrEmpty(dateText))
            return 0.0;

        ClockFaceStyleSpec spec = ClockFaceCatalog.Get(style);
        FontFamily family = ClockFontRegistry.GetDateFontFamily(style);
        FontStretch stretch = spec.UsesInterDateFallback
            ? FontStretches.Normal
            : ClockFontRegistry.GetFontStretch(style);
        var typeface = new Typeface(family, FontStyles.Normal, FontWeights.Regular, stretch);
        return Math.Ceiling(ClockFaceMeasurer.MeasureRunAdvance(dateText, typeface, 11.0, culture, pixelsPerDip));
    }

    private (double Width, double Height) GetExpandedSizeForTab(NotchTabKind tab)
    {
        return tab switch
        {
            NotchTabKind.Now => _viewModel.NowTab.HasMedia
                ? (620.0, 280.0)
                : (620.0, _viewModel.NowTab.IsNoMediaFocusSelected ? 304.0 : 264.0),
            NotchTabKind.Clipboard => (620.0, 320.0),
            NotchTabKind.FileTray => (620.0, 308.0),
            NotchTabKind.Notes => (620.0, 320.0),
            NotchTabKind.LocalSend => (
                620.0,
                380.0
                + (_viewModel.LocalSendTab.IsSending ? 44.0 : (_viewModel.LocalSendTab.HasStatusNotice ? 34.0 : 0.0))
                + (_viewModel.LocalSendTab.HasInputValidationMessage ? 20.0 : 0.0)),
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
            _wasInsideWhilePinned = false;
            _viewModel.IsPinnedOpen = false;
            ApplyVisualState(_viewModel.EvaluateState(), snap: false);
        }
    }

    private static readonly NotchTabKind[] OrderedTabs =
    [
        NotchTabKind.Now,
        NotchTabKind.Clipboard,
        NotchTabKind.LocalSend,
        NotchTabKind.FileTray,
        NotchTabKind.Notes,
        NotchTabKind.Capture
    ];

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_viewModel.Battery.IsOpen)
            {
                _viewModel.Battery.ClosePopover();
                e.Handled = true;
                return;
            }
            bool wasIncoming = _viewModel.VisualState == NotchVisualState.IncomingApproval;
            bool wasQrShare = _viewModel.VisualState == NotchVisualState.QrShare;
            bool wasCaptureResult = _viewModel.VisualState == NotchVisualState.CaptureResult;
            _wasInsideWhilePinned = false;
            _viewModel.IsPinnedOpen = false;
            _viewModel.IsPointerInsideNotch = false;
            _viewModel.IsDragOverDropZone = false;
            if (wasIncoming)
            {
                _pointerTracker.SuppressHoverUntilExit();
                _viewModel.ResetCollapseDelay();
                _viewModel.IncomingApproval.DismissCommand.Execute(null);
            }
            else if (wasQrShare)
            {
                _pointerTracker.SuppressHoverUntilExit();
                _viewModel.ResetCollapseDelay();
                _viewModel.QrShare?.StopCommand.Execute(null);
            }
            else if (wasCaptureResult)
            {
                _pointerTracker.SuppressHoverUntilExit();
                _viewModel.ResetCollapseDelay();
                _viewModel.CaptureTab?.DismissCaptureResultCommand.Execute(null);
            }
            Keyboard.ClearFocus();
            ApplyVisualState(_viewModel.EvaluateState(), snap: false);
            if (WindowActivationHelper.GetForegroundWindowHandle() == _hwnd && _previousForegroundHwnd != IntPtr.Zero)
                WindowActivationHelper.TryRestoreForegroundWindow(_previousForegroundHwnd, _hwnd);
            e.Handled = true;
            return;
        }

        if (_viewModel.VisualState == NotchVisualState.Expanded)
        {
            var mods = Keyboard.Modifiers;
            bool hasCtrl = (mods & ModifierKeys.Control) != 0;
            bool hasAlt = (mods & ModifierKeys.Alt) != 0;
            if (hasCtrl && !hasAlt)
            {
                if (e.Key == Key.Tab)
                {
                    int current = Array.IndexOf(OrderedTabs, _viewModel.ActiveTab);
                    if (current < 0)
                        current = 0;
                    int delta = (mods & ModifierKeys.Shift) != 0 ? -1 : 1;
                    int next = (current + delta + OrderedTabs.Length) % OrderedTabs.Length;
                    _viewModel.SelectTabCommand.Execute(OrderedTabs[next]);
                    e.Handled = true;
                    return;
                }

                if ((mods & ModifierKeys.Shift) == 0)
                {
                    int tabIndex = e.Key switch
                    {
                        Key.D1 or Key.NumPad1 => 0,
                        Key.D2 or Key.NumPad2 => 1,
                        Key.D3 or Key.NumPad3 => 2,
                        Key.D4 or Key.NumPad4 => 3,
                        Key.D5 or Key.NumPad5 => 4,
                        Key.D6 or Key.NumPad6 => 5,
                        _ => -1
                    };
                    if (tabIndex >= 0 && tabIndex < OrderedTabs.Length)
                    {
                        _viewModel.SelectTabCommand.Execute(OrderedTabs[tabIndex]);
                        e.Handled = true;
                        return;
                    }
                }
            }
        }
    }

    private void Window_DragEnter(object sender, DragEventArgs e)
    {
        if (_isPeekHidden)
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }
        WakePointerTimerFast();
        if (_viewModel.IsGameModeActive || _viewModel.IsWindowMovingOrResizing || IsInternalDragActive)
            return;

        if (_viewModel.VisualState == NotchVisualState.Expanded &&
            _viewModel.ActiveTab is NotchTabKind.FileTray or NotchTabKind.LocalSend)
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
        if (_isPeekHidden || _viewModel.IsGameModeActive || _viewModel.IsWindowMovingOrResizing || IsInternalDragActive)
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
            bd.SetResourceReference(Border.BackgroundProperty, "CardHoverBgBrush");
        }
    }

    private void DropTile_DragLeave(object sender, DragEventArgs e)
    {
        if (sender is Border bd)
        {
            bd.BorderBrush = (Brush)FindResource("DashedBorderBrush");
            bd.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        }
    }

    private void DropToTray_Drop(object sender, DragEventArgs e)
    {
        if (sender is Border bd)
        {
            bd.BorderBrush = (Brush)FindResource("DashedBorderBrush");
            bd.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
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
            bd.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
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
            _wasInsideWhilePinned = false;
            _viewModel.IsPinnedOpen = false;
            _viewModel.IsPointerInsideNotch = false;
            _pointerTracker.SuppressHoverUntilExit();
            if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files)
            {
                _viewModel.LocalSendTab.AddPathsToTray(files);
                _viewModel.ShowTransientToast("No LAN devices", "Saved to File Tray", "Check", TimeSpan.FromMilliseconds(2500));
            }
            else if (e.Data.GetDataPresent(DataFormats.UnicodeText))
            {
                _viewModel.ShowTransientToast("No LAN devices", "Can't send text right now", "Copy", TimeSpan.FromMilliseconds(2500));
            }
            ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
        }
    }

    private async void DropToQr_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (sender is Border bd)
        {
            bd.BorderBrush = (Brush)FindResource("DashedBorderBrush");
            bd.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        }
        _viewModel.IsDragOverDropZone = false;
        _wasInsideWhilePinned = false;
        _viewModel.IsPinnedOpen = false;
        _viewModel.IsPointerInsideNotch = false;
        _pointerTracker.SuppressHoverUntilExit();

        if (_viewModel.QrShare is not null)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            {
                await _viewModel.QrShare.StartFilesAsync(files);
            }
            else if (e.Data.GetDataPresent(DataFormats.UnicodeText) && e.Data.GetData(DataFormats.UnicodeText) is string text && !string.IsNullOrWhiteSpace(text))
            {
                await _viewModel.QrShare.StartTextOrUrlAsync(text);
            }
        }
        ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
    }

    private async void DropToPeer_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (sender is Border bd)
        {
            bd.BorderBrush = (Brush)FindResource("DashedBorderBrush");
            bd.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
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

    private void PillAgentHost_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _wasInsideWhilePinned = false;
        _viewModel.OpenAgentPane();
        UpdateActiveTabContent();
        ApplyVisualState(NotchVisualState.Expanded, snap: false, forceTargetUpdate: true);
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

    private void BatteryButton_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_viewModel.Battery.IsOpen)
        {
            _viewModel.Battery.ClosePopover();
            _suppressBatteryClickAfterPreview = true;
        }
        else
        {
            _suppressBatteryClickAfterPreview = false;
        }
    }

    private void BatteryButton_Click(object sender, RoutedEventArgs e)
    {
        if (_suppressBatteryClickAfterPreview)
        {
            _suppressBatteryClickAfterPreview = false;
            return;
        }
        if (_activeFocusContextMenu is { IsOpen: true } fm)
            fm.IsOpen = false;
        if (_activeBatteryContextMenu is { IsOpen: true } bm)
            bm.IsOpen = false;
        _viewModel.Battery.TogglePopoverCommand.Execute(null);
    }

    private void BatteryButton_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_viewModel.Battery.IsOpen)
            _viewModel.Battery.ClosePopover();
        if (_activeFocusContextMenu is { IsOpen: true } fm)
            fm.IsOpen = false;
        if (_activeBatteryContextMenu is { IsOpen: true } prev)
            prev.IsOpen = false;

        var menu = new ContextMenu();
        bool countedOpen = false;
        menu.Opened += (_, _) =>
        {
            if (!countedOpen)
            {
                countedOpen = true;
                SetPopupOpen(true);
            }
        };
        menu.Closed += (_, _) =>
        {
            if (countedOpen)
            {
                countedOpen = false;
                SetPopupOpen(false);
            }
            if (ReferenceEquals(_activeBatteryContextMenu, menu))
                _activeBatteryContextMenu = null;
        };

        var alertsItem = new MenuItem
        {
            Header = "Low Battery Alerts",
            IsCheckable = true,
            IsChecked = _viewModel.Battery.EnableLowBatteryAlerts
        };
        alertsItem.Click += (_, _) => _viewModel.Battery.ToggleLowAlertsCommand.Execute(null);
        menu.Items.Add(alertsItem);

        if (_viewModel.Battery.HasLaptopBattery)
        {
            var laptopItem = new MenuItem
            {
                Header = "Show Laptop",
                IsCheckable = true,
                IsChecked = _viewModel.Battery.ShowLaptop
            };
            laptopItem.Click += (_, _) => _viewModel.Battery.ToggleShowLaptopCommand.Execute(null);
            menu.Items.Add(laptopItem);
        }

        menu.Items.Add(new Separator());
        var settingsItem = new MenuItem { Header = "Battery Settings…" };
        settingsItem.Click += (_, _) => _viewModel.Battery.OpenBatterySettingsCommand.Execute(null);
        menu.Items.Add(settingsItem);

        _activeBatteryContextMenu = menu;
        menu.PlacementTarget = BtnBattery;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
        e.Handled = true;
    }

    private void BatterySettingsLink_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.Battery.OpenBatterySettingsCommand.Execute(null);
    }

    private void MainIslandLayer_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_viewModel.Battery.IsOpen || e.OriginalSource is not DependencyObject src)
            return;

        bool hitInsidePopover = IsDescendantOf(src, BatteryPopoverCard);
        bool hitBatteryButton = IsDescendantOf(src, BtnBattery);
        var action = BatteryPopoverPolicy.EvaluateIslandClickDismiss(true, hitInsidePopover, hitBatteryButton);
        if (action == BatteryPopoverClickAction.CloseAndPassThrough)
        {
            // Never set e.Handled = true so tabs/buttons/Settings fire in the same single click.
            _viewModel.Battery.ClosePopover();
        }
    }

    private void OnBatteryPopoverOpenRequested()
    {
        WakePointerTimerFast();
        _batteryHoverGrace.Reset();
        BatteryPopoverHost.Visibility = Visibility.Visible;
        BatteryPopoverHost.IsHitTestVisible = true;
        BatteryPopoverHost.UpdateLayout();

        if (_animator.ReducedMotion)
        {
            BatteryPopoverHost.BeginAnimation(OpacityProperty, null);
            BatteryPopoverScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            BatteryPopoverScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            BatteryPopoverTranslateTransform.BeginAnimation(TranslateTransform.YProperty, null);
            BatteryPopoverHost.Opacity = 1.0;
            BatteryPopoverScaleTransform.ScaleX = 1.0;
            BatteryPopoverScaleTransform.ScaleY = 1.0;
            BatteryPopoverTranslateTransform.Y = 0.0;
        }
        else
        {
            var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
            var dur = TimeSpan.FromMilliseconds(160);
            BatteryPopoverHost.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.0, 1.0, dur) { EasingFunction = ease });
            BatteryPopoverScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, new System.Windows.Media.Animation.DoubleAnimation(0.94, 1.0, dur) { EasingFunction = ease });
            BatteryPopoverScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, new System.Windows.Media.Animation.DoubleAnimation(0.94, 1.0, dur) { EasingFunction = ease });
            BatteryPopoverTranslateTransform.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(-4.0, 0.0, dur) { EasingFunction = ease });
        }

        // One-shot sweep on visible ring controls
        TriggerBatteryRingSweeps(BatteryRingsItemsControl);

        var popRect = GetCurrentBatteryPopoverRect() ?? new LogicalRect(252, 60, 392, 200);
        var btnRect = GetCurrentBatteryButtonRect();
        var region = BatteryPopoverPolicy.ComputeKeepOpenRegion(GetCurrentShellRect(), popRect, btnRect);
        var fg = WindowActivationHelper.GetForegroundWindowHandle();
        _batteryDismissGuard.Activate(CanvasDipToScreenRegion(region), fg, () =>
        {
            Dispatcher.BeginInvoke(() => _viewModel.Battery.ClosePopover());
        });
    }

    private void OnBatteryPopoverCloseRequested()
    {
        _batteryDismissGuard.Deactivate();
        _batteryHoverGrace.Reset();
        BatteryPopoverHost.IsHitTestVisible = false;
        BatteryPopoverHost.BeginAnimation(OpacityProperty, null);
        BatteryPopoverHost.Opacity = 0.0;
        BatteryPopoverHost.Visibility = Visibility.Collapsed;
    }

    private void OnBatteryViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BatteryPopoverViewModel.IsAnyDeviceLow))
        {
            bool isLow = _viewModel.Battery.IsAnyDeviceLow;
            if (isLow && !_lastBatteryLowVisible)
            {
                if (_animator.ReducedMotion)
                {
                    BatteryLowDot.BeginAnimation(OpacityProperty, null);
                    BatteryLowDot.Opacity = 1.0;
                }
                else
                {
                    BatteryLowDot.BeginAnimation(OpacityProperty,
                        new System.Windows.Media.Animation.DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(180)));
                }
            }
            else if (!isLow)
            {
                BatteryLowDot.BeginAnimation(OpacityProperty, null);
                BatteryLowDot.Opacity = 0.0;
            }
            _lastBatteryLowVisible = isLow;
        }
    }

    private LogicalRect? GetCurrentBatteryPopoverRect()
    {
        if (!_viewModel.Battery.IsOpen || BatteryPopoverHost.Visibility != Visibility.Visible)
            return null;

        double h = BatteryPopoverCard.ActualHeight > 1 ? BatteryPopoverCard.ActualHeight : 180.0;
        double w = BatteryPopoverHost.Width > 1 ? BatteryPopoverHost.Width : 392.0;
        var raw = new LogicalRect(252.0, _curTopOffset + 52.0, w, h + 10.0);
        return IslandScaleCalculator.ScaleRectAroundTopCenter(raw, _curMainScale, BaseLayoutWidth, FixedCanvasWidth);
    }

    private LogicalRect GetCurrentBatteryButtonRect()
    {
        var raw = new LogicalRect(572.0, _curTopOffset + 16.0, 32.0, 40.0);
        return IslandScaleCalculator.ScaleRectAroundTopCenter(raw, _curMainScale, BaseLayoutWidth, FixedCanvasWidth);
    }

    private BatteryKeepOpenScreenRegion CanvasDipToScreenRegion(BatteryPopoverKeepOpenRegion region) =>
        new(
            ShellRect: CanvasDipToScreenRect(region.ShellRect),
            PopoverRect: CanvasDipToScreenRect(region.PopoverRect),
            BridgeRect: region.BridgeRect.Width > 0 && region.BridgeRect.Height > 0
                ? CanvasDipToScreenRect(region.BridgeRect)
                : default);

    private BatteryScreenRect CanvasDipToScreenRect(LogicalRect rect)
    {
        var (scaleX, _) = GetEffectiveDpiScale();
        double monitorWidthDip = _cachedMonitor.Bounds.Width / (scaleX > 0 ? scaleX : 1.0);
        double canvasLeftDip = (monitorWidthDip - FixedCanvasWidth) / 2.0;
        int left = _cachedMonitor.Bounds.Left + (int)Math.Round((rect.Left + canvasLeftDip) * scaleX);
        int top = _cachedMonitor.Bounds.Top + (int)Math.Round(rect.Top * scaleX);
        int width = (int)Math.Round(rect.Width * scaleX);
        int height = (int)Math.Round(rect.Height * scaleX);
        return new BatteryScreenRect(left, top, width, height);
    }

    private static bool IsDescendantOf(DependencyObject source, DependencyObject ancestor)
    {
        DependencyObject? cur = source;
        while (cur is not null)
        {
            if (ReferenceEquals(cur, ancestor))
                return true;
            cur = cur is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                ? System.Windows.Media.VisualTreeHelper.GetParent(cur)
                : LogicalTreeHelper.GetParent(cur);
        }
        return false;
    }

    private static void TriggerBatteryRingSweeps(DependencyObject root)
    {
        int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is Controls.BatteryRingControl ring)
            {
                if (ring.Tag is string key && ring.TryFindResource(key) is Geometry geo)
                    ring.IconData = geo;
                ring.TriggerSweepAnimation();
            }
            else
            {
                TriggerBatteryRingSweeps(child);
            }
        }
    }

    private void HeaderActivityChip_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.HandleHeaderActivityPrimaryClickCommand.Execute(null);
        UpdateActiveTabContent();
        ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
        e.Handled = true;
    }

    private void ShowFocusContextMenu(FrameworkElement target)
    {
        if (_viewModel.Battery.IsOpen)
            _viewModel.Battery.ClosePopover();
        if (_activeFocusContextMenu is { IsOpen: true } previousMenu)
            previousMenu.IsOpen = false;

        var menu = new ContextMenu();
        bool countedOpen = false;
        menu.Opened += (_, _) =>
        {
            if (!countedOpen)
            {
                countedOpen = true;
                SetPopupOpen(true);
            }
        };
        menu.Closed += (_, _) =>
        {
            if (countedOpen)
            {
                countedOpen = false;
                SetPopupOpen(false);
            }
            if (ReferenceEquals(_activeFocusContextMenu, menu))
                _activeFocusContextMenu = null;
        };

        var openItem = new MenuItem { Header = "Open Focus" };
        if (TryFindResource("IconTimer") is Geometry timerGeo)
            MenuItemAssist.SetIconData(openItem, timerGeo);
        openItem.Click += (_, _) =>
        {
            _wasInsideWhilePinned = false;
            _viewModel.OpenFocusPane();
            UpdateActiveTabContent();
            ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
        };

        var add5Item = new MenuItem { Header = "+5 min" };
        if (TryFindResource("IconPlus") is Geometry plusGeo)
            MenuItemAssist.SetIconData(add5Item, plusGeo);
        add5Item.Click += (_, _) =>
        {
            _viewModel.NowTab.AddFocusFiveMinutesCommand.Execute(null);
            ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
        };

        var resetItem = new MenuItem { Header = "Reset" };
        MenuItemAssist.SetIsDestructive(resetItem, true);
        if (TryFindResource("IconRefresh") is Geometry refreshGeo)
            MenuItemAssist.SetIconData(resetItem, refreshGeo);
        resetItem.Click += (_, _) =>
        {
            _viewModel.NowTab.ResetFocusCommand.Execute(null);
            ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
        };

        menu.Items.Add(openItem);
        menu.Items.Add(add5Item);
        menu.Items.Add(new Separator());
        menu.Items.Add(resetItem);

        menu.PlacementTarget = target;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        _activeFocusContextMenu = menu;
        menu.IsOpen = true;
    }

    private void HeaderActivityChip_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (ActivityInteractionPolicy.ResolveSecondaryClick(ActivityClickSurface.HeaderChip, _viewModel.HeaderActivityKind) == ActivityClickOutcome.OpenFocusContextMenu &&
            sender is FrameworkElement target)
        {
            ShowFocusContextMenu(target);
            e.Handled = true;
            return;
        }

        _viewModel.HandleHeaderActivitySecondaryClickCommand.Execute(null);
        UpdateActiveTabContent();
        ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
        e.Handled = true;
    }

    private void HeaderActivityChip_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if ((e.Key == Key.Apps || (e.Key == Key.F10 && (Keyboard.Modifiers & ModifierKeys.Shift) != 0)) &&
            ActivityInteractionPolicy.ResolveSecondaryClick(ActivityClickSurface.HeaderChip, _viewModel.HeaderActivityKind) == ActivityClickOutcome.OpenFocusContextMenu &&
            sender is FrameworkElement target)
        {
            ShowFocusContextMenu(target);
            e.Handled = true;
        }
    }

    private void PillPrivacy_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_viewModel.IsMicInUse && !_viewModel.IsCameraInUse)
            return;
        _pointerTracker.SuppressHoverUntilExit();
        _wasInsideWhilePinned = false;
        _viewModel.IsPinnedOpen = false;
        _viewModel.IsPointerInsideNotch = false;
        _viewModel.ResetCollapseDelay();
        _viewModel.HandleNotchPrivacyDotClickCommand.Execute(null);
        e.Handled = true;
    }

    private void SatelliteContainer_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _wasInsideWhilePinned = false;
        _viewModel.HandleSatellitePrimaryClickCommand.Execute(null);
        if (_viewModel.IsPinnedOpen)
        {
            UpdateActiveTabContent();
            ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
        }
        else
        {
            ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
        }
        e.Handled = true;
    }

    private void SatelliteContainer_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (ActivityInteractionPolicy.ResolveSecondaryClick(ActivityClickSurface.Satellite, _viewModel.ActiveSatelliteKind) == ActivityClickOutcome.OpenFocusContextMenu &&
            sender is FrameworkElement target)
        {
            ShowFocusContextMenu(target);
            e.Handled = true;
            return;
        }

        _wasInsideWhilePinned = false;
        _viewModel.HandleSatelliteSecondaryClickCommand.Execute(null);
        if (_viewModel.IsPinnedOpen)
        {
            UpdateActiveTabContent();
            ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
        }
        e.Handled = true;
    }

    private void NotchInlineActivityButton_Click(object sender, RoutedEventArgs e)
    {
        _wasInsideWhilePinned = false;
        _viewModel.HandleInlineActivityPrimaryClickCommand.Execute(null);
        if (_viewModel.IsPinnedOpen)
            UpdateActiveTabContent();
        ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
        e.Handled = true;
    }

    private void NotchInlineActivityButton_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (ActivityInteractionPolicy.ResolveSecondaryClick(ActivityClickSurface.NotchInline, _viewModel.InlineActivityKind) == ActivityClickOutcome.OpenFocusContextMenu &&
            sender is FrameworkElement target)
        {
            ShowFocusContextMenu(target);
            e.Handled = true;
            return;
        }

        _viewModel.HandleInlineActivitySecondaryClickCommand.Execute(null);
        if (_viewModel.IsPinnedOpen)
            UpdateActiveTabContent();
        ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
        e.Handled = true;
    }

    private void NotchPrivacyDotButton_Click(object sender, RoutedEventArgs e)
    {
        _pointerTracker.SuppressHoverUntilExit();
        _wasInsideWhilePinned = false;
        _viewModel.IsPinnedOpen = false;
        _viewModel.IsPointerInsideNotch = false;
        _viewModel.ResetCollapseDelay();
        _viewModel.HandleNotchPrivacyDotClickCommand.Execute(null);
        e.Handled = true;
    }

    private void MicPrivacyButton_Click(object sender, RoutedEventArgs e)
    {
        _pointerTracker.SuppressHoverUntilExit();
        _wasInsideWhilePinned = false;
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
        _wasInsideWhilePinned = false;
        _viewModel.IsPinnedOpen = false;
        _viewModel.IsPointerInsideNotch = false;
        _viewModel.ResetCollapseDelay();
        _viewModel.InvokeToastClick();
        if (_viewModel.IsPinnedOpen)
        {
            UpdateActiveTabContent();
            ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
        }
        else
        {
            _pointerTracker.SuppressHoverUntilExit();
        }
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
        ApplyVisualState(_viewModel.EvaluateState(), snap: false, forceTargetUpdate: true);
        e.Handled = true;
    }

    private NowTabView BuildOrGetNowTabView()
    {
        if (_nowTabView is null)
        {
            _nowTabView = new NowTabView { DataContext = _viewModel.NowTab };
            _nowTabView.LyricsCacheReleased += OnLyricsCacheReleased;
        }
        return _nowTabView;
    }

    private void OnLyricsCacheReleased()
    {
        if (!IsBusyForBackgroundGc)
            ScheduleIdleGcIfCollapsed(_viewModel.VisualState, resetQuietClock: true);
    }

    private FrameworkElement GetOrCreateTabView(NotchTabKind tab)
    {
        switch (tab)
        {
            case NotchTabKind.Now:
                return BuildOrGetNowTabView();

            case NotchTabKind.FileTray:
                if (_fileTrayTabView is null)
                {
                    var v = new FileTrayTabView { DataContext = _viewModel.LocalSendTab };
                    v.InternalDragStateChanged += active => IsInternalDragActive = active;
                    v.PopupMenuStateChanged += SetPopupOpen;
                    _fileTrayTabView = v;
                }
                return _fileTrayTabView;

            case NotchTabKind.LocalSend:
                if (_localSendTabView is null)
                {
                    var v = new LocalSendTabView { DataContext = _viewModel.LocalSendTab };
                    v.InternalDragStateChanged += active => IsInternalDragActive = active;
                    v.PopupMenuStateChanged += SetPopupOpen;
                    _localSendTabView = v;
                }
                return _localSendTabView;

            case NotchTabKind.Clipboard:
                if (_clipboardTabView is null)
                {
                    if (_viewModel.ClipboardTab is not null)
                    {
                        var v = new ClipboardTabView { DataContext = _viewModel.ClipboardTab };
                        v.InternalDragStateChanged += active => IsInternalDragActive = active;
                        v.PopupMenuStateChanged += SetPopupOpen;
                        _clipboardTabView = v;
                    }
                    else
                    {
                        _clipboardTabView = new ComingSoonTabView("Clipboard History", "Store copied text, image thumbnails, and file paths locally.");
                    }
                }
                return _clipboardTabView;

            case NotchTabKind.Notes:
                if (_notesTabView is null)
                {
                    if (_viewModel.NotesTab is not null)
                    {
                        var v = new NotesTabView { DataContext = _viewModel.NotesTab };
                        v.PopupMenuStateChanged += SetPopupOpen;
                        _notesTabView = v;
                    }
                    else
                    {
                        _notesTabView = new ComingSoonTabView("Notes", "Local auto-saving scratchpad.");
                    }
                }
                return _notesTabView;

            case NotchTabKind.Capture:
                if (_captureTabView is null)
                {
                    _captureTabView = _viewModel.CaptureTab is not null
                        ? new CaptureTabView { DataContext = _viewModel.CaptureTab }
                        : new ComingSoonTabView("Capture", "Capture screen regions, record .mp4, and share via LocalSend.");
                }
                return _captureTabView;

            default:
                return BuildOrGetNowTabView();
        }
    }

    private void ScheduleIdleGcIfCollapsed(NotchVisualState state, bool resetQuietClock = false)
    {
        if (state is NotchVisualState.Expanded or NotchVisualState.DropToSend or NotchVisualState.IncomingApproval or NotchVisualState.QrShare or NotchVisualState.CaptureResult)
        {
            _idleQuietSinceElapsed = null;
            _idleGcTimer?.Stop();
            return;
        }

        var now = _glassClock.Elapsed;
        _idleQuietSinceElapsed = resetQuietClock ? now : (_idleQuietSinceElapsed ?? now);

        _idleGcTimer ??= CreateIdleGcTimer();
        _idleGcTimer.Stop();
        _idleGcTimer.Start();
    }

    private DispatcherTimer CreateIdleGcTimer()
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = IdleCompactingGcPolicy.IdleQuietThreshold
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            var now = _glassClock.Elapsed;
            var quietDuration = _idleQuietSinceElapsed.HasValue
                ? now - _idleQuietSinceElapsed.Value
                : TimeSpan.Zero;
            var action = IdleCompactingGcPolicy.Evaluate(
                isShuttingDown: _isWindowClosed || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished,
                isBusy: IsBusyForBackgroundGc,
                isRecording: _viewModel.CaptureTab?.IsRecordingActive == true,
                quietDuration: quietDuration,
                totalMemoryBytes: GC.GetTotalMemory(forceFullCollection: false),
                now: now,
                lastCompactingGcElapsed: _lastIdleCompactingGcElapsed);

            if (action == IdleGcAction.CompactingFull)
            {
                _lastIdleCompactingGcElapsed = now;
                System.Runtime.GCSettings.LargeObjectHeapCompactionMode =
                    System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            }
            else if (action == IdleGcAction.OptimizedNonCompacting)
            {
                GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
            }
        };
        return timer;
    }

    private void UpdateActiveTabContent()
    {
        bool isExpanded = _viewModel.VisualState == NotchVisualState.Expanded && Visibility == Visibility.Visible;
        if (isExpanded)
        {
            var targetView = GetOrCreateTabView(_viewModel.ActiveTab);
            if (!ReferenceEquals(TabContentHost.Content, targetView))
                TabContentHost.Content = targetView;
        }
        _viewModel.ClipboardTab?.SetTabActive(isExpanded && _viewModel.ActiveTab == NotchTabKind.Clipboard);
        _viewModel.NowTab.SetPanelVisibility(
            isExpanded: isExpanded,
            isNowTabActive: _viewModel.ActiveTab == NotchTabKind.Now);
        SyncSpectrumVisibility();
    }

    internal static bool ShouldSpectrumBeVisible(
        bool windowVisible,
        bool isGameMode,
        bool isPillShape,
        NotchVisualState state,
        OuterPillMode activeOuterMode,
        SatelliteActivityKind activeSatellite,
        NotchTabKind activeTab,
        bool isMusicSpectrumEnabled,
        bool showSpectrumOnUltraThin,
        bool hasMedia,
        bool isLyricsPaneSelected,
        bool hasSyncedLyrics,
        bool hasPlainLyrics)
    {
        if (!windowVisible || isGameMode || state == NotchVisualState.Hidden)
            return false;

        // Host 1: Satellite media pill (only exists in Pill shape while collapsed)
        if (isPillShape &&
            IslandScaleCalculator.IsCollapsedDragStripState(state) &&
            activeSatellite == SatelliteActivityKind.Media &&
            isMusicSpectrumEnabled)
        {
            return true;
        }

        // Host 2: UltraThinStrip spectrum
        if (state == NotchVisualState.UltraThinStrip && showSpectrumOnUltraThin)
            return true;

        // Host 3: FullPill OuterSpectrumBars
        if (state == NotchVisualState.FullPill && activeOuterMode == OuterPillMode.Media && isMusicSpectrumEnabled)
            return true;

        // Host 4: Expanded Now tab empty-lyrics fallback SpectrumBars (excludes static SettingsWindow preview)
        if (state == NotchVisualState.Expanded &&
            activeTab == NotchTabKind.Now &&
            hasMedia &&
            isLyricsPaneSelected &&
            !hasSyncedLyrics &&
            !hasPlainLyrics &&
            isMusicSpectrumEnabled)
        {
            return true;
        }

        return false;
    }

    private void OnNotchWindowIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        SyncSpectrumVisibility();
    }

    private void SyncSpectrumVisibility()
    {
        var now = _viewModel.NowTab;
        bool visible = ShouldSpectrumBeVisible(
            windowVisible: Visibility == Visibility.Visible,
            isGameMode: _viewModel.IsGameModeActive,
            isPillShape: _settings.IslandShape == IslandShape.Pill,
            state: _viewModel.VisualState,
            activeOuterMode: _viewModel.ActiveOuterMode,
            activeSatellite: _viewModel.ActiveSatelliteKind,
            activeTab: _viewModel.ActiveTab,
            isMusicSpectrumEnabled: now.IsMusicSpectrumEnabled,
            showSpectrumOnUltraThin: now.ShowSpectrumOnUltraThin,
            hasMedia: now.HasMedia,
            isLyricsPaneSelected: now.IsLyricsPaneSelected,
            hasSyncedLyrics: now.HasSyncedLyrics,
            hasPlainLyrics: now.HasPlainLyrics);
        now.SetSpectrumVisible(visible);
    }

    protected override void OnClosed(EventArgs e)
    {
        _isWindowClosed = true;
        if (_themeService is not null)
        {
            _themeService.EnvironmentStateChanged -= OnThemeEnvironmentStateChanged;
            _themeService = null;
        }
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemParameters.StaticPropertyChanged -= OnSystemParametersPropertyChanged;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.ToastStateChanged -= OnToastStateChanged;
        _viewModel.IncomingStateChanged -= OnIncomingStateChanged;
        _viewModel.QrShareStateChanged -= OnIncomingStateChanged;
        if (_viewModel.QrShare is not null)
            _viewModel.QrShare.RequestClosePopup -= OnQrShareRequestClose;
        _viewModel.Stage3StateChanged -= OnStage3StateChanged;
        _viewModel.IncomingApproval.RequestClosePopup -= OnIncomingRequestClose;
        if (_viewModel.CaptureTab is not null)
        {
            _viewModel.CaptureTab.RequestCollapseBeforeCapture -= CollapseForCaptureAsync;
            _viewModel.CaptureTab.RequestCloseResultCard -= OnCaptureResultRequestClose;
            _viewModel.CaptureTab.PropertyChanged -= OnCaptureTabPropertyChanged;
        }
        _viewModel.NowTab.PropertyChanged -= OnNowTabPropertyChanged;
        _viewModel.NowTab.LayoutHeightHintChanged -= OnNowTabLayoutHeightHintChanged;
        _viewModel.NowTab.LyricsDataReset -= OnPillLyricsTrackReset;
        _viewModel.NowTab.LyricsPositionJumped -= OnPillLyricsPositionJumped;
        _viewModel.NowTab.SetPillLyricsVisibility(false);
        _viewModel.LocalSendTab.PropertyChanged -= OnLocalSendTabPropertyChanged;
        _viewModel.LocalSendTab.Peers.CollectionChanged -= OnPeersCollectionChanged;
        _viewModel.Battery.OpenRequested -= OnBatteryPopoverOpenRequested;
        _viewModel.Battery.CloseRequested -= OnBatteryPopoverCloseRequested;
        _viewModel.Battery.PropertyChanged -= OnBatteryViewModelPropertyChanged;
        MainIslandLayer.PreviewMouseDown -= MainIslandLayer_PreviewMouseDown;
        _batteryDismissGuard.Dispose();
        _holdToHideGuard.HoldStateChanged -= OnHoldToHideStateChanged;
        _holdToHideGuard.Dispose();
        _animator.FrameStepped -= OnAnimatorFrameStepped;
        _animator.Settled -= OnAnimatorSettled;
        IsVisibleChanged -= OnNotchWindowIsVisibleChanged;
        PreviewMouseMove -= OnNotchWindowPreviewMouseMove;
        _hwndSource?.RemoveHook(WndProc);
        _clipboardMonitor?.Dispose();
        _pointerTimer.Stop();
        _clockTimer.Stop();
        _idleGcTimer?.Stop();
        if (_nowTabView is not null)
            _nowTabView.LyricsCacheReleased -= OnLyricsCacheReleased;
        _displaySettleTimer.Stop();
        _displaySettleTimer.Tick -= OnDisplaySettleTick;
        _animator.Dispose();
        if (_liquidGlassHost is not null)
        {
            _liquidGlassHost.StateChanged -= OnLiquidGlassHostStateChanged;
            _liquidGlassHost.PowerResumed -= OnLiquidGlassPowerResumed;
            _liquidGlassHost.Dispose();
            _liquidGlassHost = null;
        }
        base.OnClosed(e);
    }
}
