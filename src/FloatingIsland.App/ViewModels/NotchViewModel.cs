using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Notch;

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
    private readonly NotchStateMachine _stateMachine = new(TimeSpan.FromMilliseconds(300));
    private readonly ToastCountdownTimer _toastTimer = new();
    private DateTimeOffset _flyoutExpiresAtUtc = DateTimeOffset.MinValue;
    private Action? _toastClickAction;

    [ObservableProperty] private NotchVisualState _visualState = NotchVisualState.FullPill;
    [ObservableProperty] private OuterPillMode _activeOuterMode = OuterPillMode.Clock;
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
    [ObservableProperty] private bool _hasUpdateBadge;
    [ObservableProperty] private string _toastTitle = string.Empty;
    [ObservableProperty] private string _toastSubtitle = string.Empty;
    [ObservableProperty] private string _toastIconKind = "Copy";
    [ObservableProperty] private bool _showClockDateOnPill;

    // Stage 3: System Flyout (Volume / Brightness)
    [ObservableProperty] private bool _hasSystemFlyout;
    [ObservableProperty] private string _flyoutIconKind = "Volume";
    [ObservableProperty] private int _flyoutPercent;
    [ObservableProperty] private bool _flyoutIsMuted;

    // Stage 3: Mic Privacy Indicator (Kiểu 1)
    [ObservableProperty] private bool _isMicInUse;
    [ObservableProperty] private bool _isMicMuted;
    [ObservableProperty] private string _micTooltip = string.Empty;

    public NowTabViewModel NowTab { get; }
    public LocalSendTabViewModel LocalSendTab { get; }
    public ClipboardTabViewModel? ClipboardTab { get; }
    public NotesTabViewModel? NotesTab { get; }
    public IncomingPopupViewModel IncomingApproval { get; }
    public CaptureTabViewModel? CaptureTab { get; }
    public event Action? OpenSettingsRequested;
    public event Action? ToastStateChanged;
    public event Action? IncomingStateChanged;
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
        CaptureTabViewModel? captureTab = null)
    {
        _settings = settings;
        NowTab = nowTab;
        LocalSendTab = localSendTab;
        ClipboardTab = clipboardTab;
        NotesTab = notesTab;
        IncomingApproval = incomingApproval ?? new IncomingPopupViewModel();
        CaptureTab = captureTab;
        _showClockDateOnPill = _settings.ShowClockDateOnPill;

        IncomingApproval.RequestClosePopup += () =>
        {
            IsPinnedOpen = false;
            IsPointerInsideNotch = false;
            _stateMachine.ResetCollapseDelay();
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
            CaptureTab.ScreenshotCopiedToastRequested += (title, sub, clickAction) =>
                ShowTransientToast(title, sub, "Check", TimeSpan.FromMilliseconds(2500), isInterruptive: true, clickAction: clickAction);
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
                IsPinnedOpen = false;
                IsPointerInsideNotch = false;
                _stateMachine.ResetCollapseDelay();
                Stage3StateChanged?.Invoke();
            };
        }
    }

    public void ResetCollapseDelay() => _stateMachine.ResetCollapseDelay();

    public void SyncVisualSettings()
    {
        ShowClockDateOnPill = _settings.ShowClockDateOnPill;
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
        IsMicInUse = inUse;
        IsMicMuted = isMuted;
        if (!inUse)
            MicTooltip = string.Empty;
        else if (isMuted)
            MicTooltip = string.IsNullOrWhiteSpace(activeAppsSummary) ? "Micro đang tắt tiếng — bấm để bật" : $"Mic tắt ({activeAppsSummary}) — bấm để bật";
        else
            MicTooltip = string.IsNullOrWhiteSpace(activeAppsSummary) ? "Micro đang mở — bấm để tắt tiếng" : $"Đang dùng mic: {activeAppsSummary} — bấm để tắt";
        Stage3StateChanged?.Invoke();
    }

    [RelayCommand]
    private void ToggleMicMute()
    {
        if (ToggleMicMuteRequested is not null)
            IsMicMuted = ToggleMicMuteRequested.Invoke();
    }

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

        ToastTitle = title;
        ToastSubtitle = subtitle;
        ToastIconKind = iconKind;
        IsInterruptiveToast = isInterruptive;
        _toastClickAction = clickAction;
        HasActionableToast = clickAction is not null;
        HasDismissibleToast = isDismissible;
        IsHoveringActionableToast = false;
        _toastTimer.Start(duration ?? TimeSpan.FromMilliseconds(2500), nowOverride ?? DateTimeOffset.UtcNow);
        HasActiveToast = true;
        EvaluateState();
        ToastStateChanged?.Invoke();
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
        HasActiveToast = false;
        IsInterruptiveToast = false;
        _toastTimer.Clear();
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
        HasActiveToast = false;
        IsInterruptiveToast = false;
        _toastTimer.Clear();
        EvaluateState();
        ToastStateChanged?.Invoke();
        action.Invoke();
    }

    public NotchVisualState EvaluateState() => EvaluateStateAt(DateTimeOffset.UtcNow);

    internal NotchVisualState EvaluateStateAt(DateTimeOffset now)
    {
        if (IsGameModeActive)
        {
            if (HasActiveToast)
            {
                HasActiveToast = false;
                IsInterruptiveToast = false;
                HasActionableToast = false;
                HasDismissibleToast = false;
                IsHoveringActionableToast = false;
                _toastClickAction = null;
                _toastTimer.Clear();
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
                bool paused = (HasActionableToast || HasDismissibleToast) && IsHoveringActionableToast;
                if (_toastTimer.Tick(now, isPaused: paused))
                {
                    HasActiveToast = false;
                    IsInterruptiveToast = false;
                    HasActionableToast = false;
                    HasDismissibleToast = false;
                    IsHoveringActionableToast = false;
                    _toastClickAction = null;
                    ToastStateChanged?.Invoke();
                }
            }

            if (HasSystemFlyout && now >= _flyoutExpiresAtUtc)
            {
                HasSystemFlyout = false;
                Stage3StateChanged?.Invoke();
            }
        }

        bool isRecording = CaptureTab?.IsRecordingActive == true;
        bool hasCaptureResult = CaptureTab?.HasCaptureResult == true;

        var nextOuter = OuterPillModeResolver.Resolve(
            NowTab.IsPlaying,
            HasActiveToast,
            NowTab.HasWorkingAgent,
            LocalSendTab.IsSending,
            isInterruptiveToast: IsInterruptiveToast,
            hasSystemFlyout: HasSystemFlyout,
            isRecording: isRecording);

        if (nextOuter != ActiveOuterMode)
            ActiveOuterMode = nextOuter;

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
            HasCaptureResult: hasCaptureResult);

        CaptureTab?.SetGameModeActive(IsGameModeActive);

        var next = _stateMachine.Evaluate(snapshot, now);
        if (next != VisualState)
            VisualState = next;
        return VisualState;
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
