using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FloatingIsland.App.Services;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Focus;
using FloatingIsland.Core.Notch;
using FloatingIsland.Core.SystemFlyouts;
using FloatingIsland.Core.Theme;

namespace FloatingIsland.App.ViewModels;

public enum NotchTabKind
{
    Now,
    Clipboard,
    FileTray,
    Notes,
    LocalSend,
    Capture
}

public sealed partial class NotchViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly IslandOrchestrator _orchestrator = new(TimeSpan.FromMilliseconds(300));
    private readonly LiveActivityArbitrator _arbitrator = new();
    private readonly MeetingDetector _meetingDetector = new();
    private readonly FocusTimerService _focusTimer;
    private readonly ToastCountdownTimer _toastTimer = new();
    private readonly ToastCoalescer _toastCoalescer = new();
    private DateTimeOffset _flyoutExpiresAtUtc = DateTimeOffset.MinValue;
    private Action? _toastClickAction;
    private IReadOnlyList<string> _activeMicApps = Array.Empty<string>();
    private IReadOnlyList<string> _activeCameraApps = Array.Empty<string>();
    private DateTimeOffset? _meetingStartedAtUtc;
    private bool _isUserInteracting;
    private bool _isEvaluatingState;

    [ObservableProperty] private NotchVisualState _visualState = NotchVisualState.FullPill;
    [ObservableProperty] private OuterPillMode _activeOuterMode = OuterPillMode.Clock;
    [ObservableProperty] private SatelliteActivityKind _activeSatelliteKind = SatelliteActivityKind.None;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHeaderActivityChip))]
    private SatelliteActivityKind _headerActivityKind = SatelliteActivityKind.None;
    [ObservableProperty] private bool _showStandaloneMicDot;
    [ObservableProperty] private bool _isSatelliteUltraThin;
    [ObservableProperty] private bool _isSatelliteAutoHidden;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHeaderFocusCompact))]
    [NotifyPropertyChangedFor(nameof(IsHeaderActivityCompact))]
    private bool _hasDeferredIncomingApproval;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHeaderFocusCompact))]
    [NotifyPropertyChangedFor(nameof(IsHeaderActivityCompact))]
    private bool _hasDeferredCaptureResult;

    public bool HasHeaderActivityChip => HeaderActivityKind != SatelliteActivityKind.None;
    public bool IsHeaderFocusCompact => HasDeferredIncomingApproval && HasDeferredCaptureResult;
    public bool IsHeaderActivityCompact => HasDeferredIncomingApproval && HasDeferredCaptureResult;
    [ObservableProperty] private NotchTabKind _activeTab = NotchTabKind.Now;
    [ObservableProperty] private bool _isPointerInsideNotch;
    [ObservableProperty] private bool _isPinnedOpen;
    [ObservableProperty] private bool _isPopupOpen;
    [ObservableProperty] private bool _isDragOverDropZone;
    [ObservableProperty] private bool _hasMaximizedWindow;
    [ObservableProperty] private bool _isExclusiveFullscreen;
    [ObservableProperty] private bool _isWindowMovingOrResizing;

    [ObservableProperty] private bool _hasActiveToast;
    [ObservableProperty] private bool _isInterruptiveToast;
    [ObservableProperty] private bool _hasActionableToast;
    [ObservableProperty] private bool _hasDismissibleToast;
    [ObservableProperty] private bool _isHoveringActionableToast;
    [ObservableProperty] private bool _isHoveringToast;
    [ObservableProperty] private bool _hasUpdateBadge;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToastLiveAnnouncement))]
    private string _toastTitle = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToastLiveAnnouncement))]
    private string _toastSubtitle = string.Empty;

    public string ToastLiveAnnouncement =>
        string.IsNullOrWhiteSpace(ToastSubtitle) ? ToastTitle : $"{ToastTitle}. {ToastSubtitle}";
    [ObservableProperty] private string _toastIconKind = "Copy";
    [ObservableProperty] private bool _showClockDateOnPill;
    [ObservableProperty] private ClockFaceStyle _clockStyle = ClockFaceStyle.Default;
    [ObservableProperty] private int _clockWeightStep;
    [ObservableProperty] private string _clockColorHex = ClockFaceMath.DefaultColorHex;
    [ObservableProperty] private double _clockColorShade = ClockFaceMath.DefaultShade;
    [ObservableProperty] private ClockFaceMaterial _clockMaterial = ClockFaceMaterial.Solid;
    [ObservableProperty] private IslandTheme _activeIslandTheme = IslandTheme.Obsidian;
    [ObservableProperty] private bool _isHighContrastActive;
    [ObservableProperty] private bool _isReduceTransparencyActive;
    [ObservableProperty] private FontFamily _clockDateFontFamily = ClockFontRegistry.GetDateFontFamily(ClockFaceStyle.Default);
    [ObservableProperty] private FontStretch _clockDateFontStretch = FontStretches.Normal;
    [ObservableProperty] private Brush _clockDateBrush = CreateDefaultClockDateBrush();

    // Stage 3: System Flyout (Volume / Brightness)
    [ObservableProperty] private bool _hasSystemFlyout;
    [ObservableProperty] private string _flyoutIconKind = "Volume";
    [ObservableProperty] private int _flyoutPercent;
    [ObservableProperty] private bool _flyoutIsMuted;

    // Stage 3 & Wave 2: Mic / Camera / Meeting Privacy Indicators
    [ObservableProperty] private bool _isMicInUse;
    [ObservableProperty] private bool _isMicMuted;
    [ObservableProperty] private bool _isCameraInUse;
    [ObservableProperty] private bool _hasAnyPrivacySensor;
    [ObservableProperty] private bool _isInMeeting;
    [ObservableProperty] private string _meetingAppName = string.Empty;
    [ObservableProperty] private string _meetingElapsedText = "00:00";
    [ObservableProperty] private string _cameraMicLabel = string.Empty;
    [ObservableProperty] private bool _hasDualPrivacyDots;
    [ObservableProperty] private string _primaryPrivacyDotKind = "Mic";
    [ObservableProperty] private string _micTooltip = string.Empty;
    [ObservableProperty] private string _cameraTooltip = string.Empty;
    [ObservableProperty] private string _combinedPrivacyTooltip = string.Empty;

    // Shape-aware inline indicators (Notch only; Pill keeps detached satellite)
    [ObservableProperty] private bool _isNotchShape;
    [ObservableProperty] private bool _isReducedMotion;
    [ObservableProperty] private SatelliteActivityKind _inlineActivityKind = SatelliteActivityKind.None;
    [ObservableProperty] private bool _hasInlineActivity;
    [ObservableProperty] private bool _hasTrailingIndicator;
    [ObservableProperty] private string _inlineActivityTooltip = string.Empty;
    [ObservableProperty] private string _headerActivityAutomationName = string.Empty;
    [ObservableProperty] private string _satelliteAutomationName = string.Empty;

    // Wave 2: Focus satellite state
    [ObservableProperty] private bool _isFocusActive;
    [ObservableProperty] private bool _isFocusPaused;
    [ObservableProperty] private string _focusRemainingText = "25:00";

    public NowTabViewModel NowTab { get; }
    public BatteryPopoverViewModel Battery { get; } = new();
    public LocalSendTabViewModel LocalSendTab { get; }
    public ClipboardTabViewModel? ClipboardTab { get; }
    public NotesTabViewModel? NotesTab { get; }
    public IncomingPopupViewModel IncomingApproval { get; }
    public QrShareViewModel? QrShare { get; }
    public CaptureTabViewModel? CaptureTab { get; }
    public event Action? OpenSettingsRequested;
    public event Action? OpenBatterySettingsRequested;
    public event Action? ToastStateChanged;
    public event Action? IncomingStateChanged;
    public event Action? QrShareStateChanged;
    public event Action? Stage3StateChanged;
    public event Func<bool>? ToggleMicMuteRequested;

    public bool IsGameModeActive =>
        _settings.GameModeManualEnabled || (IsExclusiveFullscreen && _settings.HideOnExclusiveFullscreen);

    public NotchViewModel(
        AppSettings settings,
        NowTabViewModel nowTab,
        LocalSendTabViewModel localSendTab,
        ClipboardTabViewModel? clipboardTab = null,
        NotesTabViewModel? notesTab = null,
        IncomingPopupViewModel? incomingApproval = null,
        CaptureTabViewModel? captureTab = null,
        FocusTimerService? focusTimer = null,
        QrShareViewModel? qrShare = null)
    {
        _settings = settings;
        NowTab = nowTab;
        LocalSendTab = localSendTab;
        ClipboardTab = clipboardTab;
        NotesTab = notesTab;
        IncomingApproval = incomingApproval ?? new IncomingPopupViewModel(_settings);
        CaptureTab = captureTab;
        QrShare = qrShare;
        _focusTimer = focusTimer ?? nowTab.FocusTimer;
        _showClockDateOnPill = _settings.ShowClockDateOnPill;
        _clockStyle = _settings.ClockStyle;
        _clockWeightStep = _settings.ClockWeightStep;
        _clockColorHex = _settings.ClockColorHex;
        _clockColorShade = _settings.ClockColorShade;
        _clockMaterial = _settings.ClockMaterial;
        _activeIslandTheme = _settings.Theme;
        _isNotchShape = _settings.IslandShape == IslandShape.Notch;
        RefreshClockDateTypographyAndBrush();
        Battery.OpenBatterySettingsRequested += () => OpenBatterySettingsRequested?.Invoke();

        if (QrShare is not null)
        {
            QrShare.StateChanged += () =>
            {
                if (QrShare.IsVisible)
                {
                    IsPinnedOpen = false;
                    IsPointerInsideNotch = false;
                    _orchestrator.ResetCollapseDelay();
                }
                EvaluateState();
                QrShareStateChanged?.Invoke();
            };
            QrShare.OpenDeferredIncomingRequested += () =>
            {
                EvaluateState();
                QrShareStateChanged?.Invoke();
            };
            QrShare.ToastRequested += (title, sub, icon) =>
                ShowTransientToast(title, sub, icon, TimeSpan.FromMilliseconds(2600));
        }

        SyncFocusProperties(_focusTimer.Snapshot);
        _focusTimer.StateChanged += snapshot =>
        {
            void Apply()
            {
                SyncFocusProperties(snapshot);
                if (!_isEvaluatingState)
                    EvaluateState();
                Stage3StateChanged?.Invoke();
            }
            if (System.Windows.Application.Current?.Dispatcher is { } disp && !disp.CheckAccess())
                disp.BeginInvoke(Apply);
            else
                Apply();
        };

        IncomingApproval.RequestClosePopup += () =>
        {
            if (VisualState != NotchVisualState.IncomingApproval)
                return;
            IsPinnedOpen = false;
            IsPointerInsideNotch = false;
            _orchestrator.ResetCollapseDelay();
        };
        IncomingApproval.PromptExpiredWhileVisible += () =>
        {
            _orchestrator.NotifyIncomingExpired();
        };
        IncomingApproval.StateChanged += () =>
        {
            EvaluateState();
            IncomingStateChanged?.Invoke();
        };
        IncomingApproval.TextCopiedToastRequested += (title, sub) =>
            ShowTransientToast(title, sub, "Check", TimeSpan.FromMilliseconds(2500));

        if (CaptureTab is not null)
        {
            CaptureTab.ScreenshotCopiedToastRequested += (title, sub) =>
                ShowTransientToast(title, sub, "Check", TimeSpan.FromMilliseconds(2500), isInterruptive: true);
            CaptureTab.StatusToastRequested += (title, sub, icon) =>
                ShowTransientToast(title, sub, icon, TimeSpan.FromMilliseconds(2500));
            CaptureTab.RecordingStateChanged += () =>
            {
                EvaluateState();
                Stage3StateChanged?.Invoke();
            };
            CaptureTab.CaptureResultStateChanged += () =>
            {
                EvaluateState();
                Stage3StateChanged?.Invoke();
            };
            CaptureTab.RequestCloseResultCard += () =>
            {
                if (VisualState != NotchVisualState.CaptureResult)
                    return;
                IsPinnedOpen = false;
                IsPointerInsideNotch = false;
                _orchestrator.ResetCollapseDelay();
                Stage3StateChanged?.Invoke();
            };
        }
    }

    public void ResetCollapseDelay() => _orchestrator.ResetCollapseDelay();

    public void SetUserInteracting(bool interacting) => _isUserInteracting = interacting;

    public void SyncVisualSettings()
    {
        ShowClockDateOnPill = _settings.ShowClockDateOnPill;
        ClockStyle = _settings.ClockStyle;
        ClockWeightStep = _settings.ClockWeightStep;
        ClockColorHex = _settings.ClockColorHex;
        ClockColorShade = _settings.ClockColorShade;
        ClockMaterial = _settings.ClockMaterial;
        ActiveIslandTheme = _settings.Theme;
        RefreshClockDateTypographyAndBrush();
        bool nextNotch = _settings.IslandShape == IslandShape.Notch;
        if (nextNotch != IsNotchShape)
        {
            IsNotchShape = nextNotch;
            _arbitrator.Reset();
        }
    }

    public void SyncAccessibilityState(bool isHighContrast, bool reduceTransparency)
    {
        IsHighContrastActive = isHighContrast;
        IsReduceTransparencyActive = reduceTransparency;
        RefreshClockDateTypographyAndBrush();
    }

    partial void OnClockStyleChanged(ClockFaceStyle value) => RefreshClockDateTypographyAndBrush();
    partial void OnClockColorHexChanged(string value) => RefreshClockDateBrush();
    partial void OnClockColorShadeChanged(double value) => RefreshClockDateBrush();
    partial void OnClockMaterialChanged(ClockFaceMaterial value) => RefreshClockDateBrush();
    partial void OnActiveIslandThemeChanged(IslandTheme value) => RefreshClockDateBrush();
    partial void OnIsHighContrastActiveChanged(bool value) => RefreshClockDateBrush();
    partial void OnIsReduceTransparencyActiveChanged(bool value) => RefreshClockDateBrush();

    private void RefreshClockDateTypographyAndBrush()
    {
        ClockFaceStyleSpec spec = ClockFaceCatalog.Get(ClockStyle);
        ClockDateFontFamily = ClockFontRegistry.GetDateFontFamily(ClockStyle);
        ClockDateFontStretch = spec.UsesInterDateFallback
            ? FontStretches.Normal
            : ClockFontRegistry.GetFontStretch(ClockStyle);
        RefreshClockDateBrush();
    }

    private void RefreshClockDateBrush()
    {
        if (IsHighContrastActive)
        {
            ClockDateBrush = SystemColors.WindowTextBrush;
            return;
        }

        ArgbColor effective = ClockFaceMath.ResolveEffectiveColor(
            ClockColorHex,
            ClockColorShade,
            ClockMaterial,
            ActiveIslandTheme,
            out _);

        byte alpha = ActiveIslandTheme == IslandTheme.LiquidGlass ? (byte)0xE0 : (byte)0xB8;
        var brush = new SolidColorBrush(Color.FromArgb(alpha, effective.R, effective.G, effective.B));
        brush.Freeze();
        ClockDateBrush = brush;
    }

    private static Brush CreateDefaultClockDateBrush()
    {
        var brush = new SolidColorBrush(Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF));
        brush.Freeze();
        return brush;
    }

    public void ShowSystemFlyout(string iconKind, int percent, bool isMuted = false, TimeSpan? duration = null)
    {
        if (IsGameModeActive)
            return;

        FlyoutIconKind = iconKind;
        FlyoutPercent = Math.Clamp(percent, 0, 100);
        FlyoutIsMuted = isMuted;
        _flyoutExpiresAtUtc = DateTimeOffset.UtcNow + (duration ?? TimeSpan.FromMilliseconds(1500));
        HasSystemFlyout = true;
        EvaluateState();
        Stage3StateChanged?.Invoke();
    }

    public void UpdateMicPrivacy(bool inUse, bool isMuted, string activeAppsSummary)
    {
        var apps = inUse && !string.IsNullOrWhiteSpace(activeAppsSummary)
            ? activeAppsSummary.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : Array.Empty<string>();
        UpdateMicPrivacy(inUse, isMuted, apps, activeAppsSummary);
    }

    public void UpdateMicPrivacy(bool inUse, bool isMuted, IReadOnlyList<string> activeApps, string activeAppsSummary)
    {
        IsMicInUse = inUse;
        IsMicMuted = isMuted;
        _activeMicApps = inUse ? activeApps : Array.Empty<string>();
        RefreshPrivacyAndMeetingState(activeAppsSummary);
    }

    public void UpdateCameraPrivacy(bool inUse, IReadOnlyList<string> activeApps)
    {
        IsCameraInUse = inUse;
        _activeCameraApps = inUse ? activeApps : Array.Empty<string>();
        RefreshPrivacyAndMeetingState(string.Join(", ", _activeMicApps.Take(3)));
    }

    private void RefreshPrivacyAndMeetingState(string micSummary)
    {
        HasAnyPrivacySensor = IsMicInUse || IsCameraInUse;
        HasDualPrivacyDots = IsMicInUse && IsCameraInUse;

        var meeting = _meetingDetector.Evaluate(_activeMicApps, _activeCameraApps);
        IsInMeeting = meeting.IsInMeeting;
        MeetingAppName = meeting.AppDisplayName;
        _meetingStartedAtUtc = meeting.StartedAtUtc;
        UpdateMeetingElapsed();

        if (IsCameraInUse)
        {
            PrimaryPrivacyDotKind = "Camera";
            CameraMicLabel = _activeCameraApps.Count > 0 ? _activeCameraApps[0] : "Camera";
        }
        else if (IsMicInUse)
        {
            PrimaryPrivacyDotKind = IsMicMuted ? "MicMuted" : "Mic";
            CameraMicLabel = _activeMicApps.Count > 0 ? _activeMicApps[0] : "Microphone";
        }
        else
        {
            PrimaryPrivacyDotKind = "Mic";
            CameraMicLabel = string.Empty;
        }

        if (!IsMicInUse)
            MicTooltip = string.Empty;
        else if (IsMicMuted)
            MicTooltip = string.IsNullOrWhiteSpace(micSummary) ? "Mic muted — click to unmute" : $"Mic muted ({micSummary}) — click to unmute";
        else
            MicTooltip = string.IsNullOrWhiteSpace(micSummary) ? "Mic active — click to mute" : $"Mic active: {micSummary} — click to mute";

        if (!IsCameraInUse)
            CameraTooltip = string.Empty;
        else
        {
            var camApps = _activeCameraApps.Count > 0 ? string.Join(", ", _activeCameraApps.Take(3)) : "Camera";
            CameraTooltip = $"Camera active ({camApps}) — click to open Privacy Settings";
        }

        if (IsCameraInUse && IsMicInUse)
        {
            var camApps = _activeCameraApps.Count > 0 ? string.Join(", ", _activeCameraApps.Take(3)) : "Camera";
            var micDetail = string.IsNullOrWhiteSpace(micSummary)
                ? (IsMicMuted ? "Muted" : "Active")
                : (IsMicMuted ? $"Muted, {micSummary}" : micSummary);
            var micAction = IsMicMuted ? "unmute" : "mute";
            CombinedPrivacyTooltip = $"Camera ({camApps}) · Mic ({micDetail}) — click to {micAction} mic";
        }
        else if (IsCameraInUse)
            CombinedPrivacyTooltip = CameraTooltip;
        else if (IsMicInUse)
            CombinedPrivacyTooltip = MicTooltip;
        else
            CombinedPrivacyTooltip = string.Empty;

        EvaluateState();
        Stage3StateChanged?.Invoke();
    }

    private void UpdateMeetingElapsed()
    {
        if (!IsInMeeting || !_meetingStartedAtUtc.HasValue)
        {
            MeetingElapsedText = "00:00";
            return;
        }

        var elapsed = DateTimeOffset.UtcNow - _meetingStartedAtUtc.Value;
        if (elapsed < TimeSpan.Zero)
            elapsed = TimeSpan.Zero;
        MeetingElapsedText = elapsed.TotalHours >= 1
            ? $"{(int)elapsed.TotalHours}:{elapsed.Minutes:00}:{elapsed.Seconds:00}"
            : $"{(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}";
    }

    private void SyncFocusProperties(FocusTimerSnapshot snapshot)
    {
        IsFocusActive = snapshot.IsActive;
        IsFocusPaused = snapshot.Status == FocusTimerStatus.Paused;
        FocusRemainingText = snapshot.FormattedRemaining;
    }

    [RelayCommand]
    private void ToggleMicMute()
    {
        if (!IsMicInUse)
            return;
        if (ToggleMicMuteRequested is not null)
            IsMicMuted = ToggleMicMuteRequested.Invoke();
    }

    [RelayCommand]
    private void OpenCameraPrivacySettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:privacy-webcam") { UseShellExecute = true });
        }
        catch
        {
            // Ignore on restricted environments
        }
    }

    private bool IsToastInteractionBlocked() =>
        _isUserInteracting ||
        VisualState is NotchVisualState.Expanded
            or NotchVisualState.DropToSend
            or NotchVisualState.IncomingApproval
            or NotchVisualState.QrShare
            or NotchVisualState.CaptureResult;

    public void ShowTransientToast(
        string title,
        string subtitle,
        string iconKind = "Copy",
        TimeSpan? duration = null,
        bool isInterruptive = false,
        Action? clickAction = null,
        bool isDismissible = false,
        DateTimeOffset? nowOverride = null)
    {
        if (IsGameModeActive)
            return;

        var now = nowOverride ?? DateTimeOffset.UtcNow;
        var effectiveDuration = duration ?? TimeSpan.FromMilliseconds(2500);
        var outcome = _toastCoalescer.Push(
            title,
            subtitle,
            iconKind,
            effectiveDuration,
            isInterruptive,
            IsToastInteractionBlocked(),
            now);

        if (!outcome.Accepted)
            return;

        if (outcome.Coalesced)
        {
            ToastTitle = outcome.DisplayTitle;
            ToastSubtitle = outcome.Subtitle;
            _toastTimer.Start(outcome.Duration, now);
            ToastStateChanged?.Invoke();
            return;
        }

        ArmToast(outcome.DisplayTitle, outcome.Subtitle, outcome.IconKind, outcome.Duration, isInterruptive, clickAction, isDismissible, now);
        EvaluateState();
        ToastStateChanged?.Invoke();
    }

    private void ArmToast(
        string title,
        string subtitle,
        string iconKind,
        TimeSpan duration,
        bool isInterruptive,
        Action? clickAction,
        bool isDismissible,
        DateTimeOffset now)
    {
        ToastTitle = title;
        ToastSubtitle = subtitle;
        ToastIconKind = iconKind;
        IsInterruptiveToast = isInterruptive;
        _toastClickAction = clickAction;
        HasActionableToast = clickAction is not null;
        HasDismissibleToast = isDismissible;
        IsHoveringActionableToast = false;
        IsHoveringToast = false;
        _toastTimer.Start(duration, now);
        HasActiveToast = true;
    }

    [RelayCommand]
    public void DismissToast()
    {
        if (!HasActiveToast)
            return;

        _toastClickAction = null;
        HasActionableToast = false;
        HasDismissibleToast = false;
        IsHoveringActionableToast = false;
        IsHoveringToast = false;
        HasActiveToast = false;
        IsInterruptiveToast = false;
        _toastTimer.Clear();
        _toastCoalescer.ClearActive();
        EvaluateState();
        ToastStateChanged?.Invoke();
    }

    public void InvokeToastClick()
    {
        var action = _toastClickAction;
        if (action is null)
            return;

        _toastClickAction = null;
        HasActionableToast = false;
        HasDismissibleToast = false;
        IsHoveringActionableToast = false;
        IsHoveringToast = false;
        HasActiveToast = false;
        IsInterruptiveToast = false;
        _toastTimer.Clear();
        _toastCoalescer.ClearActive();
        EvaluateState();
        ToastStateChanged?.Invoke();
        action.Invoke();
    }

    public NotchVisualState EvaluateState() => EvaluateStateAt(DateTimeOffset.UtcNow);

    internal NotchVisualState EvaluateStateAt(DateTimeOffset now)
    {
        if (_isEvaluatingState)
            return VisualState;

        _isEvaluatingState = true;
        try
        {
            _focusTimer.Tick(now);
            SyncFocusProperties(_focusTimer.Snapshot);
            UpdateMeetingElapsed();

            if (IsGameModeActive)
            {
                if (HasActiveToast || _toastCoalescer.HasPending)
                {
                    HasActiveToast = false;
                    IsInterruptiveToast = false;
                    HasActionableToast = false;
                    HasDismissibleToast = false;
                    IsHoveringActionableToast = false;
                    IsHoveringToast = false;
                    _toastClickAction = null;
                    _toastTimer.Clear();
                    _toastCoalescer.ClearAll();
                    ToastStateChanged?.Invoke();
                }
                if (HasSystemFlyout)
                {
                    HasSystemFlyout = false;
                    Stage3StateChanged?.Invoke();
                }
            }
            else
            {
                if (HasActiveToast)
                {
                    bool pauseForFlyout = HasSystemFlyout && (HasActionableToast || HasDismissibleToast);
                    bool paused = pauseForFlyout || IsHoveringToast;
                    if (_toastTimer.Tick(now, isPaused: paused))
                    {
                        HasActiveToast = false;
                        IsInterruptiveToast = false;
                        HasActionableToast = false;
                        HasDismissibleToast = false;
                        IsHoveringActionableToast = false;
                        IsHoveringToast = false;
                        _toastClickAction = null;
                        _toastCoalescer.ClearActive();
                        ToastStateChanged?.Invoke();
                    }
                }

                var promoted = _toastCoalescer.TryPromotePending(now, IsToastInteractionBlocked());
                if (promoted is { Accepted: true } p)
                {
                    if (p.Coalesced)
                    {
                        ToastTitle = p.DisplayTitle;
                        ToastSubtitle = p.Subtitle;
                        _toastTimer.Start(p.Duration, now);
                    }
                    else
                    {
                        ArmToast(p.DisplayTitle, p.Subtitle, p.IconKind, p.Duration, false, null, false, now);
                    }
                    ToastStateChanged?.Invoke();
                }

                if (HasSystemFlyout && now >= _flyoutExpiresAtUtc)
                {
                    HasSystemFlyout = false;
                    Stage3StateChanged?.Invoke();
                }
            }

            bool isRecording = CaptureTab?.IsRecordingActive == true;
            bool hasCaptureResult = CaptureTab?.HasCaptureResult == true;

            var snapshot = new NotchEnvironmentSnapshot(
                DisplayMode: _settings.DisplayMode,
                HideOnExclusiveFullscreen: _settings.HideOnExclusiveFullscreen,
                IsExclusiveFullscreen: IsExclusiveFullscreen,
                HasMaximizedWindow: HasMaximizedWindow,
                IsWindowMovingOrResizing: IsWindowMovingOrResizing,
                IsPointerInsideNotch: IsPointerInsideNotch,
                IsPinnedOpen: IsPinnedOpen,
                IsDragOverDropZone: IsDragOverDropZone,
                IsMediaPlaying: NowTab.IsPlaying,
                HasActiveTransfer: LocalSendTab.IsSending,
                HasTransientToast: HasActiveToast,
                HasInterruptiveToast: HasActiveToast && IsInterruptiveToast,
                IsGameModeManual: _settings.GameModeManualEnabled,
                HasIncomingApproval: IncomingApproval.IsVisible,
                HasSystemFlyout: HasSystemFlyout,
                IsRecording: isRecording,
                HasCaptureResult: hasCaptureResult,
                HasActiveQrShare: QrShare?.IsVisible == true);

            CaptureTab?.SetGameModeActive(IsGameModeActive);

            var orch = _orchestrator.Evaluate(
                new IslandOrchestrationInput(
                    snapshot,
                    IsUserInteracting: _isUserInteracting,
                    HasActionableOrDismissibleToast: HasActionableToast || HasDismissibleToast),
                now);

            bool emittedMissed = false;
            if (orch.EmitMissedTransferToast && !IsGameModeActive)
            {
                var missedOutcome = _toastCoalescer.Push("Missed transfer", "Request expired", "Alert", TimeSpan.FromMilliseconds(2500), false, false, now);
                ArmToast(missedOutcome.DisplayTitle, missedOutcome.Subtitle, missedOutcome.IconKind, missedOutcome.Duration, false, null, false, now);
                emittedMissed = true;
                orch = _orchestrator.Evaluate(
                    new IslandOrchestrationInput(
                        snapshot with { HasTransientToast = true },
                        IsUserInteracting: _isUserInteracting,
                        HasActionableOrDismissibleToast: HasActionableToast || HasDismissibleToast),
                    now);
            }

            CaptureTab?.SetDeferred(orch.PauseCaptureResultTimer);
            HasDeferredIncomingApproval = orch.HasDeferredIncomingApproval;
            HasDeferredCaptureResult = orch.HasDeferredCaptureResult;
            if (QrShare is not null)
                QrShare.HasDeferredIncomingApproval = orch.HasDeferredIncomingApproval;

            if (orch.VisualState != VisualState)
                VisualState = orch.VisualState;

            var plan = _arbitrator.Resolve(
                new LiveActivitySignals(
                    HasSystemFlyout: HasSystemFlyout,
                    HasActiveToast: HasActiveToast,
                    IsFocusActive: IsFocusActive,
                    IsRecording: isRecording,
                    HasWaitingApprovalAgent: NowTab.HasWaitingApprovalAgent,
                    IsMediaPlaying: NowTab.IsPlaying,
                    IsInMeeting: IsInMeeting,
                    HasWorkingAgent: NowTab.HasWorkingAgent,
                    HasActiveTransfer: LocalSendTab.IsSending,
                    HasCameraOrMic: HasAnyPrivacySensor,
                    ShowSpectrumOnUltraThin: NowTab.ShowSpectrumOnUltraThin,
                    PreferInlineIndicators: IsNotchShape),
                VisualState,
                now);

            if (plan.MainMode != ActiveOuterMode)
                ActiveOuterMode = plan.MainMode;
            if (plan.SatelliteKind != ActiveSatelliteKind)
                ActiveSatelliteKind = plan.SatelliteKind;
            if (plan.HeaderActivityKind != HeaderActivityKind)
                HeaderActivityKind = plan.HeaderActivityKind;
            if (plan.InlineActivityKind != InlineActivityKind)
                InlineActivityKind = plan.InlineActivityKind;
            HasInlineActivity = plan.InlineActivityKind != SatelliteActivityKind.None;
            ShowStandaloneMicDot = plan.ShowStandaloneMicDot;
            HasTrailingIndicator = (IsNotchShape && HasInlineActivity) || ShowStandaloneMicDot;
            UpdateInlineActivityTooltip(plan.InlineActivityKind);
            HeaderActivityAutomationName = FormatActivityAutomationName(plan.HeaderActivityKind);
            SatelliteAutomationName = FormatActivityAutomationName(plan.SatelliteKind);
            IsSatelliteUltraThin = VisualState == NotchVisualState.UltraThinStrip;
            IsSatelliteAutoHidden = VisualState == NotchVisualState.AutoHidden;

            if (emittedMissed)
                ToastStateChanged?.Invoke();

            return VisualState;
        }
        finally
        {
            _isEvaluatingState = false;
        }
    }

    public void OpenAgentPane()
    {
        ActiveTab = NotchTabKind.Now;
        NowTab.SelectAgentPane();
        IsPinnedOpen = true;
        EvaluateState();
    }

    public void OpenFocusPane()
    {
        ActiveTab = NotchTabKind.Now;
        NowTab.SelectFocusPane();
        IsPinnedOpen = true;
        EvaluateState();
    }

    [RelayCommand]
    private void OpenDeferredIncoming()
    {
        IsPinnedOpen = false;
        IsPointerInsideNotch = false;
        _isUserInteracting = false;
        _orchestrator.ResetCollapseDelay();
        EvaluateState();
    }

    [RelayCommand]
    private void OpenDeferredCaptureResult()
    {
        IsPinnedOpen = false;
        IsPointerInsideNotch = false;
        _isUserInteracting = false;
        _orchestrator.ResetCollapseDelay();
        _orchestrator.PreferCaptureResultOnce();
        EvaluateState();
    }

    [RelayCommand]
    private void HandleSatellitePrimaryClick() =>
        ExecuteActivityOutcome(ActivityInteractionPolicy.ResolvePrimaryClick(ActivityClickSurface.Satellite, ActiveSatelliteKind));

    [RelayCommand]
    private void HandleSatelliteSecondaryClick() =>
        ExecuteActivityOutcome(ActivityInteractionPolicy.ResolveSecondaryClick(ActivityClickSurface.Satellite, ActiveSatelliteKind));

    [RelayCommand]
    private void HandleHeaderActivityPrimaryClick() =>
        ExecuteActivityOutcome(ActivityInteractionPolicy.ResolvePrimaryClick(ActivityClickSurface.HeaderChip, HeaderActivityKind));

    [RelayCommand]
    private void HandleHeaderActivitySecondaryClick() =>
        ExecuteActivityOutcome(ActivityInteractionPolicy.ResolveSecondaryClick(ActivityClickSurface.HeaderChip, HeaderActivityKind));

    [RelayCommand]
    private void HandleInlineActivityPrimaryClick() =>
        ExecuteActivityOutcome(ActivityInteractionPolicy.ResolvePrimaryClick(ActivityClickSurface.NotchInline, InlineActivityKind));

    [RelayCommand]
    private void HandleInlineActivitySecondaryClick() =>
        ExecuteActivityOutcome(ActivityInteractionPolicy.ResolveSecondaryClick(ActivityClickSurface.NotchInline, InlineActivityKind));

    [RelayCommand]
    private void HandleNotchPrivacyDotClick()
    {
        if (IsMicInUse)
            ToggleMicMute();
        else if (IsCameraInUse)
            OpenCameraPrivacySettingsCommand.Execute(null);
    }

    private void UpdateInlineActivityTooltip(SatelliteActivityKind kind)
    {
        InlineActivityTooltip = kind switch
        {
            SatelliteActivityKind.Recording =>
                $"{(CaptureTab?.IsRecordingPaused == true ? "Recording paused" : "Recording")} {CaptureTab?.RecordingElapsedText ?? "00:00"} — click to open Capture",
            SatelliteActivityKind.AgentWaitingApproval =>
                $"{NowTab.PrimaryAgentSession?.WorkspaceName ?? "Agent"} · Review needed — click to open",
            SatelliteActivityKind.FocusTimer =>
                ActivityInteractionPolicy.FormatFocusInlineTooltip(FocusRemainingText, IsFocusPaused),
            SatelliteActivityKind.ActiveTransfer =>
                $"Sending {LocalSendTab.ActiveProgressPercent:0}% — click to open LocalSend",
            SatelliteActivityKind.AgentWorking =>
                $"{NowTab.PrimaryAgentSession?.WorkspaceName ?? "Agent"} · {NowTab.PrimaryAgentSession?.ElapsedPillText ?? "00:00"} — click to open",
            _ => string.Empty
        };
    }

    private string FormatActivityAutomationName(SatelliteActivityKind kind) => kind switch
    {
        SatelliteActivityKind.Recording =>
            $"Recording {CaptureTab?.RecordingElapsedText ?? "00:00"}{(CaptureTab?.IsRecordingPaused == true ? ", paused" : ", active")}",
        SatelliteActivityKind.AgentWaitingApproval =>
            $"{NowTab.PrimaryAgentSession?.WorkspaceName ?? "AI agent"}, review needed",
        SatelliteActivityKind.AgentWorking =>
            $"{NowTab.PrimaryAgentSession?.WorkspaceName ?? "AI agent"}, working {NowTab.PrimaryAgentSession?.ElapsedPillText ?? "00:00"}",
        SatelliteActivityKind.FocusTimer =>
            $"Focus timer {FocusRemainingText}{(IsFocusPaused ? ", paused" : ", running")}",
        SatelliteActivityKind.Meeting =>
            $"Meeting active, {MeetingElapsedText}",
        SatelliteActivityKind.CameraMic =>
            IsMicInUse && IsCameraInUse ? "Microphone and camera active" :
            IsMicInUse ? (IsMicMuted ? "Microphone muted" : "Microphone active") :
            IsCameraInUse ? "Camera active" : "Privacy indicator",
        SatelliteActivityKind.ActiveTransfer =>
            $"Sending files, {LocalSendTab.ActiveProgressPercent:0} percent",
        SatelliteActivityKind.Media =>
            $"Now playing, {NowTab.MediaTitle}",
        _ => string.Empty
    };

    private void ExecuteActivityOutcome(ActivityClickOutcome outcome)
    {
        switch (outcome)
        {
            case ActivityClickOutcome.ToggleFocusPause:
                NowTab.ToggleFocusPauseCommand.Execute(null);
                break;
            case ActivityClickOutcome.OpenFocusContextMenu:
                OpenFocusPane();
                break;
            case ActivityClickOutcome.OpenAgentPane:
                OpenAgentPane();
                break;
            case ActivityClickOutcome.ToggleMediaPlayPause:
                NowTab.PlayPauseCommand.Execute(null);
                break;
            case ActivityClickOutcome.OpenMediaLyrics:
                ActiveTab = NotchTabKind.Now;
                NowTab.SelectLyricsPaneCommand.Execute(null);
                IsPinnedOpen = true;
                EvaluateState();
                break;
            case ActivityClickOutcome.ToggleMicMute:
                ToggleMicMute();
                break;
            case ActivityClickOutcome.OpenCaptureRecording:
                if (CaptureTab is not null)
                    CaptureTab.ActiveCaptureMode = Core.Capture.CaptureModeHelper.RecordingTimerTargetMode;
                ActiveTab = NotchTabKind.Capture;
                IsPinnedOpen = true;
                EvaluateState();
                break;
            case ActivityClickOutcome.OpenLocalSend:
                ActiveTab = NotchTabKind.LocalSend;
                IsPinnedOpen = true;
                EvaluateState();
                break;
        }
    }

    [RelayCommand]
    private void SelectTab(NotchTabKind tab)
    {
        ActiveTab = tab;
        EvaluateState();
    }

    [RelayCommand]
    private void OpenSettings() => OpenSettingsRequested?.Invoke();

    [RelayCommand]
    private void CollapseNow()
    {
        IsPinnedOpen = false;
        IsPointerInsideNotch = false;
        EvaluateState();
    }
}
