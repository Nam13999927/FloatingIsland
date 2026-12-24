using FloatingIsland.Core.Config;

namespace FloatingIsland.Core.Notch;

public sealed class NotchStateMachine
{
    private readonly TimeSpan _collapseDelay;
    private DateTimeOffset _lastExpandedActivityAt = DateTimeOffset.MinValue;

    public NotchVisualState CurrentState { get; private set; } = NotchVisualState.FullPill;

    public void ResetCollapseDelay()
    {
        _lastExpandedActivityAt = DateTimeOffset.MinValue;
    }

    public NotchStateMachine(TimeSpan? collapseDelay = null)
    {
        _collapseDelay = collapseDelay ?? TimeSpan.FromMilliseconds(300);
    }

    public NotchVisualState Evaluate(NotchEnvironmentSnapshot snapshot, DateTimeOffset now)
    {
        if (snapshot.IsGameModeManual || (snapshot.IsExclusiveFullscreen && snapshot.HideOnExclusiveFullscreen))
        {
            _lastExpandedActivityAt = DateTimeOffset.MinValue;
            CurrentState = NotchVisualState.Hidden;
            return CurrentState;
        }

        var restingState = snapshot.HasMaximizedWindow
            ? snapshot.DisplayMode switch
            {
                NotchDisplayMode.MakeRoom => NotchVisualState.AutoHidden,
                NotchDisplayMode.AutoSlim => NotchVisualState.UltraThinStrip,
                _ => NotchVisualState.FullPill
            }
            : NotchVisualState.FullPill;

        if (snapshot.IsDragOverDropZone && !snapshot.IsWindowMovingOrResizing)
        {
            CurrentState = NotchVisualState.DropToSend;
            return CurrentState;
        }

        if (snapshot.HasIncomingApproval)
        {
            _lastExpandedActivityAt = DateTimeOffset.MinValue;
            CurrentState = NotchVisualState.IncomingApproval;
            return CurrentState;
        }

        if (snapshot.HasActiveQrShare)
        {
            _lastExpandedActivityAt = DateTimeOffset.MinValue;
            CurrentState = NotchVisualState.QrShare;
            return CurrentState;
        }

        if (snapshot.HasCaptureResult)
        {
            _lastExpandedActivityAt = DateTimeOffset.MinValue;
            CurrentState = NotchVisualState.CaptureResult;
            return CurrentState;
        }

        if (snapshot.IsWindowMovingOrResizing)
        {
            _lastExpandedActivityAt = DateTimeOffset.MinValue;
            CurrentState = snapshot.IsRecording ? NotchVisualState.FullPill : restingState;
            return CurrentState;
        }

        if (snapshot.IsPinnedOpen || snapshot.IsPointerInsideNotch)
        {
            _lastExpandedActivityAt = now;
            CurrentState = NotchVisualState.Expanded;
            return CurrentState;
        }

        if (CurrentState == NotchVisualState.Expanded &&
            _lastExpandedActivityAt != DateTimeOffset.MinValue &&
            (now - _lastExpandedActivityAt) < _collapseDelay)
        {
            return NotchVisualState.Expanded;
        }

        if (snapshot.HasSystemFlyout || snapshot.HasInterruptiveToast || snapshot.HasTransientToast || snapshot.IsRecording)
        {
            CurrentState = NotchVisualState.FullPill;
            return CurrentState;
        }

        CurrentState = restingState;
        return CurrentState;
    }
}
