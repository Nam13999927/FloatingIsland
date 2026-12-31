namespace FloatingIsland.Core.Notch;

public sealed record IslandOrchestrationInput(
    NotchEnvironmentSnapshot Snapshot,
    bool IsUserInteracting = false,
    bool HasActionableOrDismissibleToast = false);

public sealed record IslandOrchestrationResult(
    NotchVisualState VisualState,
    bool HasDeferredIncomingApproval,
    bool HasDeferredCaptureResult,
    bool PauseToastCountdown,
    bool PauseCaptureResultTimer,
    bool EmitMissedTransferToast);

public sealed class IslandOrchestrator
{
    private readonly NotchStateMachine _stateMachine;
    private readonly TimeSpan _collapseDelay;
    private DateTimeOffset _lastLockedAt = DateTimeOffset.MinValue;
    private bool _hasDeferredIncoming;
    private bool _hasDeferredCaptureResult;
    private bool _pendingMissedTransferToast;
    private bool _preferCaptureResultOnce;

    public IslandOrchestrator(TimeSpan? collapseDelay = null)
    {
        _collapseDelay = collapseDelay ?? TimeSpan.FromMilliseconds(300);
        _stateMachine = new NotchStateMachine(_collapseDelay);
    }

    public NotchVisualState CurrentState => _stateMachine.CurrentState;
    public bool HasDeferredIncomingApproval => _hasDeferredIncoming;
    public bool HasDeferredCaptureResult => _hasDeferredCaptureResult;

    public void ResetCollapseDelay()
    {
        _lastLockedAt = DateTimeOffset.MinValue;
        _stateMachine.ResetCollapseDelay();
    }

    public void PreferCaptureResultOnce() => _preferCaptureResultOnce = true;

    public void NotifyIncomingExpired()
    {
        if (_hasDeferredIncoming)
        {
            _hasDeferredIncoming = false;
            _pendingMissedTransferToast = true;
        }
    }

    public IslandOrchestrationResult Evaluate(IslandOrchestrationInput input, DateTimeOffset now)
    {
        var s = input.Snapshot;

        if (s.IsGameModeManual || (s.IsExclusiveFullscreen && s.HideOnExclusiveFullscreen))
        {
            _hasDeferredIncoming = false;
            _hasDeferredCaptureResult = false;
            _pendingMissedTransferToast = false;
            _preferCaptureResultOnce = false;
            _lastLockedAt = DateTimeOffset.MinValue;
            var hidden = _stateMachine.Evaluate(s, now);
            return new IslandOrchestrationResult(hidden, false, false, false, false, false);
        }

        if (!s.HasCaptureResult)
            _preferCaptureResultOnce = false;

        bool dragLocked = s.IsDragOverDropZone && !s.IsWindowMovingOrResizing;
        bool qrLocked = s.HasActiveQrShare && !dragLocked;
        bool isAlreadyExpanded = _stateMachine.CurrentState == NotchVisualState.Expanded;
        bool expandedInputActive = !qrLocked &&
                                   !s.IsWindowMovingOrResizing &&
                                   (s.IsPinnedOpen || (isAlreadyExpanded && (s.IsPointerInsideNotch || input.IsUserInteracting)));
        bool expandedGraceActive = !qrLocked &&
                                   !s.IsWindowMovingOrResizing &&
                                   _stateMachine.CurrentState == NotchVisualState.Expanded &&
                                   _lastLockedAt != DateTimeOffset.MinValue &&
                                   (now - _lastLockedAt) < _collapseDelay;

        bool willStayLocked = dragLocked || qrLocked || expandedInputActive || expandedGraceActive;

        NotchVisualState state;
        if (qrLocked)
        {
            _lastLockedAt = DateTimeOffset.MinValue;
            _hasDeferredIncoming = s.HasIncomingApproval;
            _hasDeferredCaptureResult = s.HasCaptureResult;

            state = _stateMachine.Evaluate(
                s with
                {
                    HasIncomingApproval = false,
                    HasCaptureResult = false
                },
                now);
        }
        else if (willStayLocked)
        {
            if (expandedInputActive)
                _lastLockedAt = now;

            _hasDeferredIncoming = s.HasIncomingApproval;
            _hasDeferredCaptureResult = s.HasCaptureResult;

            state = _stateMachine.Evaluate(
                s with
                {
                    HasIncomingApproval = false,
                    HasCaptureResult = false,
                    IsPinnedOpen = s.IsPinnedOpen || input.IsUserInteracting
                },
                now);
        }
        else
        {
            _lastLockedAt = DateTimeOffset.MinValue;
            _hasDeferredIncoming = false;
            _hasDeferredCaptureResult = false;

            var evalSnapshot = (_preferCaptureResultOnce && s.HasCaptureResult)
                ? s with { HasIncomingApproval = false }
                : s;
            state = _stateMachine.Evaluate(evalSnapshot, now);
            if (state == NotchVisualState.Expanded &&
                (s.IsPinnedOpen || s.IsPointerInsideNotch || input.IsUserInteracting))
            {
                _lastLockedAt = now;
            }
        }

        bool pauseToastCountdown = s.HasSystemFlyout && s.HasTransientToast && input.HasActionableOrDismissibleToast;
        bool pauseCaptureResultTimer = _hasDeferredCaptureResult;

        bool emitMissed = false;
        if (!willStayLocked && _pendingMissedTransferToast &&
            state is not (NotchVisualState.Expanded or NotchVisualState.DropToSend or NotchVisualState.IncomingApproval or NotchVisualState.QrShare or NotchVisualState.CaptureResult))
        {
            emitMissed = true;
            _pendingMissedTransferToast = false;
        }

        return new IslandOrchestrationResult(
            state,
            _hasDeferredIncoming,
            _hasDeferredCaptureResult,
            pauseToastCountdown,
            pauseCaptureResultTimer,
            emitMissed);
    }
}
