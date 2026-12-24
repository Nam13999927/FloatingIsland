using FloatingIsland.Core.Notch;

namespace FloatingIsland.Tests.Notch;

public sealed class IslandOrchestratorTests
{
    private static NotchEnvironmentSnapshot BaseSnapshot(
        bool isPinnedOpen = false,
        bool isPointerInside = false,
        bool isDragOverDropZone = false,
        bool hasIncomingApproval = false,
        bool hasCaptureResult = false,
        bool hasSystemFlyout = false,
        bool hasTransientToast = false,
        bool isGameMode = false,
        bool isExclusiveFullscreen = false) =>
        new(
            DisplayMode: Core.Config.NotchDisplayMode.AutoSlim,
            HideOnExclusiveFullscreen: true,
            IsExclusiveFullscreen: isExclusiveFullscreen,
            HasMaximizedWindow: false,
            IsWindowMovingOrResizing: false,
            IsPointerInsideNotch: isPointerInside,
            IsPinnedOpen: isPinnedOpen,
            IsDragOverDropZone: isDragOverDropZone,
            IsMediaPlaying: false,
            HasActiveTransfer: false,
            HasTransientToast: hasTransientToast,
            HasInterruptiveToast: false,
            IsGameModeManual: isGameMode,
            HasIncomingApproval: hasIncomingApproval,
            HasSystemFlyout: hasSystemFlyout,
            IsRecording: false,
            HasCaptureResult: hasCaptureResult);

    [Fact]
    public void ExpandedLocked_DefersIncomingApprovalAndCaptureResult()
    {
        var orchestrator = new IslandOrchestrator(TimeSpan.FromMilliseconds(300));
        var t0 = DateTimeOffset.UtcNow;

        var open = orchestrator.Evaluate(new IslandOrchestrationInput(BaseSnapshot(isPinnedOpen: true)), t0);
        Assert.Equal(NotchVisualState.Expanded, open.VisualState);

        var deferred = orchestrator.Evaluate(
            new IslandOrchestrationInput(BaseSnapshot(isPinnedOpen: true, hasIncomingApproval: true, hasCaptureResult: true), IsUserInteracting: true),
            t0.AddMilliseconds(50));

        Assert.Equal(NotchVisualState.Expanded, deferred.VisualState);
        Assert.True(deferred.HasDeferredIncomingApproval);
        Assert.True(deferred.HasDeferredCaptureResult);
        Assert.True(deferred.PauseCaptureResultTimer);
    }

    [Fact]
    public void ExpandedClosed_AutoPromotesDeferredIncomingApproval()
    {
        var orchestrator = new IslandOrchestrator(TimeSpan.FromMilliseconds(300));
        var t0 = DateTimeOffset.UtcNow;

        orchestrator.Evaluate(new IslandOrchestrationInput(BaseSnapshot(isPinnedOpen: true, hasIncomingApproval: true)), t0);
        var promoted = orchestrator.Evaluate(
            new IslandOrchestrationInput(BaseSnapshot(isPinnedOpen: false, isPointerInside: false, hasIncomingApproval: true)),
            t0.AddMilliseconds(500));

        Assert.Equal(NotchVisualState.IncomingApproval, promoted.VisualState);
        Assert.False(promoted.HasDeferredIncomingApproval);
    }

    [Fact]
    public void SystemFlyout_PausesAndResumesActionableToast()
    {
        var orchestrator = new IslandOrchestrator();
        var t0 = DateTimeOffset.UtcNow;

        var paused = orchestrator.Evaluate(
            new IslandOrchestrationInput(BaseSnapshot(hasSystemFlyout: true, hasTransientToast: true), HasActionableOrDismissibleToast: true),
            t0);
        Assert.True(paused.PauseToastCountdown);

        var resumed = orchestrator.Evaluate(
            new IslandOrchestrationInput(BaseSnapshot(hasSystemFlyout: false, hasTransientToast: true), HasActionableOrDismissibleToast: true),
            t0.AddSeconds(2));
        Assert.False(resumed.PauseToastCountdown);
    }

    [Fact]
    public void DeferredIncoming_ExpiredWhileExpanded_ClearsBadgeAndQueuesMissedToast()
    {
        var orchestrator = new IslandOrchestrator(TimeSpan.FromMilliseconds(300));
        var t0 = DateTimeOffset.UtcNow;

        var deferred = orchestrator.Evaluate(new IslandOrchestrationInput(BaseSnapshot(isPinnedOpen: true, hasIncomingApproval: true)), t0);
        Assert.True(deferred.HasDeferredIncomingApproval);

        orchestrator.NotifyIncomingExpired();
        var stillExpanded = orchestrator.Evaluate(new IslandOrchestrationInput(BaseSnapshot(isPinnedOpen: true, hasIncomingApproval: false)), t0.AddMilliseconds(50));
        Assert.False(stillExpanded.HasDeferredIncomingApproval);
        Assert.False(stillExpanded.EmitMissedTransferToast);

        var collapsed = orchestrator.Evaluate(new IslandOrchestrationInput(BaseSnapshot(isPinnedOpen: false, hasIncomingApproval: false)), t0.AddMilliseconds(500));
        Assert.True(collapsed.EmitMissedTransferToast);

        var next = orchestrator.Evaluate(new IslandOrchestrationInput(BaseSnapshot(isPinnedOpen: false, hasIncomingApproval: false)), t0.AddMilliseconds(600));
        Assert.False(next.EmitMissedTransferToast);
    }

    [Fact]
    public void GameModeOrExclusiveFullscreen_ClearsDeferredFlagsAndReturnsHidden()
    {
        var orchestrator = new IslandOrchestrator();
        var t0 = DateTimeOffset.UtcNow;

        orchestrator.Evaluate(new IslandOrchestrationInput(BaseSnapshot(isPinnedOpen: true, hasIncomingApproval: true, hasCaptureResult: true)), t0);
        var hidden = orchestrator.Evaluate(new IslandOrchestrationInput(BaseSnapshot(isGameMode: true, hasIncomingApproval: true, hasCaptureResult: true)), t0.AddMilliseconds(20));

        Assert.Equal(NotchVisualState.Hidden, hidden.VisualState);
        Assert.False(hidden.HasDeferredIncomingApproval);
        Assert.False(hidden.HasDeferredCaptureResult);
    }

    [Fact]
    public void QrShareActive_DefersIncomingAndCaptureResultWithoutCollapsing()
    {
        var orchestrator = new IslandOrchestrator(TimeSpan.FromMilliseconds(300));
        var t0 = DateTimeOffset.UtcNow;

        var qr = orchestrator.Evaluate(
            new IslandOrchestrationInput(BaseSnapshot(hasIncomingApproval: true, hasCaptureResult: true) with { HasActiveQrShare = true }),
            t0);

        Assert.Equal(NotchVisualState.QrShare, qr.VisualState);
        Assert.True(qr.HasDeferredIncomingApproval);
        Assert.True(qr.HasDeferredCaptureResult);
        Assert.True(qr.PauseCaptureResultTimer);

        // Hover / pin must NOT hijack QrShare into Expanded
        var hovered = orchestrator.Evaluate(
            new IslandOrchestrationInput(BaseSnapshot(isPinnedOpen: true, isPointerInside: true, hasIncomingApproval: true) with { HasActiveQrShare = true }, IsUserInteracting: true),
            t0.AddMilliseconds(50));
        Assert.Equal(NotchVisualState.QrShare, hovered.VisualState);

        // Once QR closes, deferred incoming promotes immediately
        var afterQr = orchestrator.Evaluate(
            new IslandOrchestrationInput(BaseSnapshot(hasIncomingApproval: true) with { HasActiveQrShare = false }),
            t0.AddMilliseconds(100));
        Assert.Equal(NotchVisualState.IncomingApproval, afterQr.VisualState);
        Assert.False(afterQr.HasDeferredIncomingApproval);
    }

    [Fact]
    public void PreferCaptureResultOnce_PromotesCaptureResultBeforeIncomingApproval()
    {
        var orchestrator = new IslandOrchestrator(TimeSpan.FromMilliseconds(300));
        var t0 = DateTimeOffset.UtcNow;

        orchestrator.Evaluate(
            new IslandOrchestrationInput(BaseSnapshot(isPinnedOpen: true, hasIncomingApproval: true, hasCaptureResult: true)),
            t0);

        orchestrator.PreferCaptureResultOnce();
        var promoted = orchestrator.Evaluate(
            new IslandOrchestrationInput(BaseSnapshot(isPinnedOpen: false, hasIncomingApproval: true, hasCaptureResult: true)),
            t0.AddMilliseconds(500));

        Assert.Equal(NotchVisualState.CaptureResult, promoted.VisualState);

        var afterDismiss = orchestrator.Evaluate(
            new IslandOrchestrationInput(BaseSnapshot(isPinnedOpen: false, hasIncomingApproval: true, hasCaptureResult: false)),
            t0.AddMilliseconds(600));
        Assert.Equal(NotchVisualState.IncomingApproval, afterDismiss.VisualState);
    }

    [Fact]
    public void IncomingApproval_HoveringPointer_StaysInIncomingApprovalWithoutDeferring()
    {
        var orchestrator = new IslandOrchestrator(TimeSpan.FromMilliseconds(300));
        var t0 = DateTimeOffset.UtcNow;

        var shown = orchestrator.Evaluate(
            new IslandOrchestrationInput(BaseSnapshot(hasIncomingApproval: true)),
            t0);
        Assert.Equal(NotchVisualState.IncomingApproval, shown.VisualState);

        var hovered = orchestrator.Evaluate(
            new IslandOrchestrationInput(BaseSnapshot(isPointerInside: true, hasIncomingApproval: true), IsUserInteracting: true),
            t0.AddMilliseconds(50));

        Assert.Equal(NotchVisualState.IncomingApproval, hovered.VisualState);
        Assert.False(hovered.HasDeferredIncomingApproval);
    }

    [Fact]
    public void OpenDeferredIncoming_ThenHoveringPointer_StaysInIncomingApproval()
    {
        var orchestrator = new IslandOrchestrator(TimeSpan.FromMilliseconds(300));
        var t0 = DateTimeOffset.UtcNow;

        var deferred = orchestrator.Evaluate(
            new IslandOrchestrationInput(BaseSnapshot(isPinnedOpen: true, hasIncomingApproval: true)),
            t0);
        Assert.Equal(NotchVisualState.Expanded, deferred.VisualState);
        Assert.True(deferred.HasDeferredIncomingApproval);

        // Clicking amber Incoming pill unpins Expanded, resets collapse delay, and promotes IncomingApproval
        orchestrator.ResetCollapseDelay();
        var promoted = orchestrator.Evaluate(
            new IslandOrchestrationInput(BaseSnapshot(isPinnedOpen: false, isPointerInside: false, hasIncomingApproval: true)),
            t0.AddMilliseconds(50));
        Assert.Equal(NotchVisualState.IncomingApproval, promoted.VisualState);

        // Next pointer tick sees cursor inside IncomingApproval — must NOT bounce back to Expanded
        var stayed = orchestrator.Evaluate(
            new IslandOrchestrationInput(BaseSnapshot(isPinnedOpen: false, isPointerInside: true, hasIncomingApproval: true)),
            t0.AddMilliseconds(75));
        Assert.Equal(NotchVisualState.IncomingApproval, stayed.VisualState);
        Assert.False(stayed.HasDeferredIncomingApproval);
    }

    [Fact]
    public void PointerTrackerAndOrchestrator_HoveringIncomingApprovalAndCaptureResult_NeverHijacksToExpanded()
    {
        var tracker = new IslandPointerTracker();
        var orchestrator = new IslandOrchestrator(TimeSpan.FromMilliseconds(300));
        var t0 = DateTimeOffset.UtcNow;
        var cardRect = new LogicalRect(160, 8, 380, 104);

        var incoming = orchestrator.Evaluate(
            new IslandOrchestrationInput(BaseSnapshot(hasIncomingApproval: true)),
            t0);
        Assert.Equal(NotchVisualState.IncomingApproval, incoming.VisualState);

        bool overIncoming = tracker.Evaluate(
            new IslandPointerInput(350, 60, 700, incoming.VisualState, cardRect, cardRect, false, false),
            t0.AddMilliseconds(20));
        Assert.True(overIncoming);

        var afterIncomingHover = orchestrator.Evaluate(
            new IslandOrchestrationInput(BaseSnapshot(isPointerInside: overIncoming, hasIncomingApproval: true)),
            t0.AddMilliseconds(20));
        Assert.Equal(NotchVisualState.IncomingApproval, afterIncomingHover.VisualState);
        Assert.False(afterIncomingHover.HasDeferredIncomingApproval);

        var capture = orchestrator.Evaluate(
            new IslandOrchestrationInput(BaseSnapshot(hasCaptureResult: true)),
            t0.AddMilliseconds(100));
        Assert.Equal(NotchVisualState.CaptureResult, capture.VisualState);

        bool overCapture = tracker.Evaluate(
            new IslandPointerInput(350, 60, 700, capture.VisualState, cardRect, cardRect, false, false),
            t0.AddMilliseconds(120));
        Assert.True(overCapture);

        var afterCaptureHover = orchestrator.Evaluate(
            new IslandOrchestrationInput(BaseSnapshot(isPointerInside: overCapture, hasCaptureResult: true)),
            t0.AddMilliseconds(120));
        Assert.Equal(NotchVisualState.CaptureResult, afterCaptureHover.VisualState);
        Assert.False(afterCaptureHover.HasDeferredCaptureResult);
    }

    [Fact]
    public void PendingMissedTransferToast_DoesNotEmitWhileFreshIncomingApprovalOrCaptureResultActive()
    {
        var orchestrator = new IslandOrchestrator(TimeSpan.FromMilliseconds(300));
        var t0 = DateTimeOffset.UtcNow;

        orchestrator.Evaluate(new IslandOrchestrationInput(BaseSnapshot(isPinnedOpen: true, hasIncomingApproval: true)), t0);
        orchestrator.NotifyIncomingExpired();

        var freshIncoming = orchestrator.Evaluate(
            new IslandOrchestrationInput(BaseSnapshot(isPinnedOpen: false, hasIncomingApproval: true)),
            t0.AddMilliseconds(500));
        Assert.Equal(NotchVisualState.IncomingApproval, freshIncoming.VisualState);
        Assert.False(freshIncoming.EmitMissedTransferToast);

        var freshCapture = orchestrator.Evaluate(
            new IslandOrchestrationInput(BaseSnapshot(isPinnedOpen: false, hasCaptureResult: true)),
            t0.AddMilliseconds(600));
        Assert.Equal(NotchVisualState.CaptureResult, freshCapture.VisualState);
        Assert.False(freshCapture.EmitMissedTransferToast);

        var idle = orchestrator.Evaluate(
            new IslandOrchestrationInput(BaseSnapshot(isPinnedOpen: false)),
            t0.AddMilliseconds(700));
        Assert.True(idle.EmitMissedTransferToast);
    }

    [Fact]
    public void QrShareActive_DuringWindowMovingOrResizing_KeepsDeferredIncomingApproval()
    {
        var orchestrator = new IslandOrchestrator(TimeSpan.FromMilliseconds(300));
        var t0 = DateTimeOffset.UtcNow;

        var result = orchestrator.Evaluate(
            new IslandOrchestrationInput(
                BaseSnapshot(hasIncomingApproval: true) with
                {
                    HasActiveQrShare = true,
                    IsWindowMovingOrResizing = true
                }),
            t0);

        Assert.Equal(NotchVisualState.QrShare, result.VisualState);
        Assert.True(result.HasDeferredIncomingApproval);
    }
}
