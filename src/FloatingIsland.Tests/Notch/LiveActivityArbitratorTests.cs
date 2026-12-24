using FloatingIsland.Core.Notch;

namespace FloatingIsland.Tests.Notch;

public sealed class LiveActivityArbitratorTests
{
    private static LiveActivitySignals Signals(
        bool flyout = false,
        bool toast = false,
        bool focus = false,
        bool recording = false,
        bool approval = false,
        bool media = false,
        bool meeting = false,
        bool agent = false,
        bool transfer = false,
        bool cameraOrMic = false,
        bool showSpectrumOnUltraThin = false) =>
        new(flyout, toast, focus, recording, approval, media, meeting, agent, transfer, cameraOrMic, showSpectrumOnUltraThin);

    [Fact]
    public void UltraThinStrip_SoloAgentWorking_ShowsSatelliteWithOrWithoutMediaSpectrum()
    {
        var solo = LiveActivityArbitrator.Resolve(Signals(agent: true), NotchVisualState.UltraThinStrip);
        Assert.Equal(SatelliteActivityKind.AgentWorking, solo.SatelliteKind);

        var withSpectrum = LiveActivityArbitrator.Resolve(
            Signals(media: true, agent: true, showSpectrumOnUltraThin: true),
            NotchVisualState.UltraThinStrip);
        Assert.Equal(SatelliteActivityKind.AgentWorking, withSpectrum.SatelliteKind);

        var mediaOnlyNoSpectrum = LiveActivityArbitrator.Resolve(
            Signals(media: true, showSpectrumOnUltraThin: false),
            NotchVisualState.UltraThinStrip);
        Assert.Equal(SatelliteActivityKind.Media, mediaOnlyNoSpectrum.SatelliteKind);

        var mediaOnlyWithSpectrum = LiveActivityArbitrator.Resolve(
            Signals(media: true, showSpectrumOnUltraThin: true),
            NotchVisualState.UltraThinStrip);
        Assert.Equal(SatelliteActivityKind.None, mediaOnlyWithSpectrum.SatelliteKind);
    }

    [Fact]
    public void MediaPlusAgent_AcrossToastAndCollapse_KeepsAgentSteadyOnSatellite()
    {
        var arb = new LiveActivityArbitrator();
        var t0 = DateTimeOffset.UtcNow;

        var slim1 = arb.Resolve(Signals(media: true, agent: true, showSpectrumOnUltraThin: true), NotchVisualState.UltraThinStrip, t0);
        Assert.Equal(SatelliteActivityKind.AgentWorking, slim1.SatelliteKind);

        var toast = arb.Resolve(Signals(toast: true, media: true, agent: true, showSpectrumOnUltraThin: true), NotchVisualState.FullPill, t0.AddMilliseconds(100));
        Assert.Equal(OuterPillMode.TransientToast, toast.MainMode);
        Assert.Equal(SatelliteActivityKind.AgentWorking, toast.SatelliteKind);

        var slim2 = arb.Resolve(Signals(media: true, agent: true, showSpectrumOnUltraThin: true), NotchVisualState.UltraThinStrip, t0.AddMilliseconds(2600));
        Assert.Equal(SatelliteActivityKind.AgentWorking, slim2.SatelliteKind);
    }

    [Fact]
    public void FullPill_SoloAgent_NoDuplicateUnlessToastOrFlyoutCoversMain()
    {
        var arb = new LiveActivityArbitrator();
        var t0 = DateTimeOffset.UtcNow;

        var idle = arb.Resolve(Signals(agent: true), NotchVisualState.FullPill, t0);
        Assert.Equal(OuterPillMode.AgentWorking, idle.MainMode);
        Assert.Equal(SatelliteActivityKind.None, idle.SatelliteKind);

        var toast = arb.Resolve(Signals(toast: true, agent: true), NotchVisualState.FullPill, t0.AddMilliseconds(100));
        Assert.Equal(OuterPillMode.TransientToast, toast.MainMode);
        Assert.Equal(SatelliteActivityKind.AgentWorking, toast.SatelliteKind);

        var afterToast = arb.Resolve(Signals(agent: true), NotchVisualState.FullPill, t0.AddMilliseconds(2700));
        Assert.Equal(OuterPillMode.AgentWorking, afterToast.MainMode);
        Assert.Equal(SatelliteActivityKind.None, afterToast.SatelliteKind);
    }

    [Fact]
    public void AutoHidden_ShowsHighestPriorityLongRunningActivityOnSatellite()
    {
        Assert.Equal(SatelliteActivityKind.AgentWorking,
            LiveActivityArbitrator.Resolve(Signals(agent: true), NotchVisualState.AutoHidden).SatelliteKind);
        Assert.Equal(SatelliteActivityKind.FocusTimer,
            LiveActivityArbitrator.Resolve(Signals(focus: true, agent: true), NotchVisualState.AutoHidden).SatelliteKind);
        Assert.Equal(SatelliteActivityKind.Meeting,
            LiveActivityArbitrator.Resolve(Signals(meeting: true, focus: true), NotchVisualState.AutoHidden).SatelliteKind);
        Assert.Equal(SatelliteActivityKind.Recording,
            LiveActivityArbitrator.Resolve(Signals(recording: true, approval: true, meeting: true), NotchVisualState.AutoHidden).SatelliteKind);
        Assert.Equal(SatelliteActivityKind.ActiveTransfer,
            LiveActivityArbitrator.Resolve(Signals(transfer: true, agent: true), NotchVisualState.AutoHidden).SatelliteKind);
        Assert.Equal(SatelliteActivityKind.Media,
            LiveActivityArbitrator.Resolve(Signals(media: true), NotchVisualState.AutoHidden).SatelliteKind);
    }

    [Fact]
    public void PriorityOrder_AndFocusStopHandsBackToAgentImmediately()
    {
        var arb = new LiveActivityArbitrator();
        var t0 = DateTimeOffset.UtcNow;

        var recWins = arb.Resolve(Signals(recording: true, approval: true, meeting: true, focus: true, transfer: true, agent: true, media: true), NotchVisualState.UltraThinStrip, t0);
        Assert.Equal(SatelliteActivityKind.Recording, recWins.SatelliteKind);

        arb.Reset();
        var approvalWins = arb.Resolve(Signals(approval: true, meeting: true, focus: true, transfer: true, agent: true, media: true), NotchVisualState.UltraThinStrip, t0);
        Assert.Equal(SatelliteActivityKind.AgentWaitingApproval, approvalWins.SatelliteKind);

        arb.Reset();
        var meetingWins = arb.Resolve(Signals(meeting: true, focus: true, transfer: true, agent: true, media: true), NotchVisualState.UltraThinStrip, t0);
        Assert.Equal(SatelliteActivityKind.Meeting, meetingWins.SatelliteKind);

        arb.Reset();
        var focusWins = arb.Resolve(Signals(focus: true, transfer: true, agent: true, media: true), NotchVisualState.UltraThinStrip, t0);
        Assert.Equal(SatelliteActivityKind.FocusTimer, focusWins.SatelliteKind);

        var agentImmediatelyAfterFocusStops = arb.Resolve(Signals(agent: true), NotchVisualState.UltraThinStrip, t0.AddMilliseconds(50));
        Assert.Equal(SatelliteActivityKind.AgentWorking, agentImmediatelyAfterFocusStops.SatelliteKind);

        arb.Reset();
        var transferWins = arb.Resolve(Signals(transfer: true, agent: true, media: true), NotchVisualState.UltraThinStrip, t0);
        Assert.Equal(SatelliteActivityKind.ActiveTransfer, transferWins.SatelliteKind);
    }

    [Fact]
    public void CameraMic_NeverRoutesToSatellite_UsesStandaloneMicDot()
    {
        var slim = LiveActivityArbitrator.Resolve(Signals(cameraOrMic: true), NotchVisualState.UltraThinStrip);
        Assert.Equal(SatelliteActivityKind.None, slim.SatelliteKind);
        Assert.True(slim.ShowStandaloneMicDot);

        var full = LiveActivityArbitrator.Resolve(Signals(cameraOrMic: true, media: true), NotchVisualState.FullPill);
        Assert.Equal(OuterPillMode.Media, full.MainMode);
        Assert.Equal(SatelliteActivityKind.None, full.SatelliteKind);
        Assert.True(full.ShowStandaloneMicDot);

        var hiddenStrip = LiveActivityArbitrator.Resolve(Signals(cameraOrMic: true), NotchVisualState.AutoHidden);
        Assert.Equal(SatelliteActivityKind.None, hiddenStrip.SatelliteKind);
        Assert.False(hiddenStrip.ShowStandaloneMicDot);

        var meetingSlim = LiveActivityArbitrator.Resolve(Signals(meeting: true, cameraOrMic: true), NotchVisualState.UltraThinStrip);
        Assert.Equal(SatelliteActivityKind.Meeting, meetingSlim.SatelliteKind);
        Assert.False(meetingSlim.ShowStandaloneMicDot);
    }

    [Fact]
    public void Hysteresis_HoldsIncumbentFor1500Ms_UrgentAndNewFocusPreemptImmediately()
    {
        var arb = new LiveActivityArbitrator(TimeSpan.FromMilliseconds(1500));
        var t0 = DateTimeOffset.UtcNow;

        var start = arb.Resolve(Signals(agent: true), NotchVisualState.UltraThinStrip, t0);
        Assert.Equal(SatelliteActivityKind.AgentWorking, start.SatelliteKind);

        // Non-urgent higher-priority candidate (transfer) waits for 1500ms hold
        var held = arb.Resolve(Signals(transfer: true, agent: true), NotchVisualState.UltraThinStrip, t0.AddMilliseconds(800));
        Assert.Equal(SatelliteActivityKind.AgentWorking, held.SatelliteKind);

        var switched = arb.Resolve(Signals(transfer: true, agent: true), NotchVisualState.UltraThinStrip, t0.AddMilliseconds(1500));
        Assert.Equal(SatelliteActivityKind.ActiveTransfer, switched.SatelliteKind);

        // Newly activated Focus preempts immediately
        var focusPreempt = arb.Resolve(Signals(focus: true, transfer: true, agent: true), NotchVisualState.UltraThinStrip, t0.AddMilliseconds(1600));
        Assert.Equal(SatelliteActivityKind.FocusTimer, focusPreempt.SatelliteKind);

        // AgentWaitingApproval preempts immediately
        var approvalPreempt = arb.Resolve(Signals(focus: true, approval: true, agent: true), NotchVisualState.UltraThinStrip, t0.AddMilliseconds(1700));
        Assert.Equal(SatelliteActivityKind.AgentWaitingApproval, approvalPreempt.SatelliteKind);

        // Recording preempts immediately
        var recordingPreempt = arb.Resolve(Signals(recording: true, focus: true, approval: true), NotchVisualState.UltraThinStrip, t0.AddMilliseconds(1800));
        Assert.Equal(SatelliteActivityKind.Recording, recordingPreempt.SatelliteKind);
    }

    [Fact]
    public void Expanded_HidesSatelliteAndPopulatesHeaderChipForNonMediaActivities()
    {
        Assert.Equal(SatelliteActivityKind.None,
            LiveActivityArbitrator.Resolve(Signals(media: true), NotchVisualState.Expanded).HeaderActivityKind);

        var focusPlan = LiveActivityArbitrator.Resolve(Signals(focus: true, agent: true), NotchVisualState.Expanded);
        Assert.Equal(SatelliteActivityKind.None, focusPlan.SatelliteKind);
        Assert.Equal(SatelliteActivityKind.FocusTimer, focusPlan.HeaderActivityKind);

        var agentPlan = LiveActivityArbitrator.Resolve(Signals(agent: true, media: true), NotchVisualState.Expanded);
        Assert.Equal(SatelliteActivityKind.None, agentPlan.SatelliteKind);
        Assert.Equal(SatelliteActivityKind.AgentWorking, agentPlan.HeaderActivityKind);

        var recPlan = LiveActivityArbitrator.Resolve(Signals(recording: true, focus: true), NotchVisualState.Expanded);
        Assert.Equal(SatelliteActivityKind.Recording, recPlan.HeaderActivityKind);

        var approvalPlan = LiveActivityArbitrator.Resolve(Signals(approval: true, meeting: true), NotchVisualState.Expanded);
        Assert.Equal(SatelliteActivityKind.AgentWaitingApproval, approvalPlan.HeaderActivityKind);

        var meetingPlan = LiveActivityArbitrator.Resolve(Signals(meeting: true, focus: true), NotchVisualState.Expanded);
        Assert.Equal(SatelliteActivityKind.Meeting, meetingPlan.HeaderActivityKind);

        var transferPlan = LiveActivityArbitrator.Resolve(Signals(transfer: true, agent: true), NotchVisualState.Expanded);
        Assert.Equal(SatelliteActivityKind.ActiveTransfer, transferPlan.HeaderActivityKind);
    }

    [Theory]
    [InlineData(NotchVisualState.Hidden)]
    [InlineData(NotchVisualState.DropToSend)]
    [InlineData(NotchVisualState.IncomingApproval)]
    [InlineData(NotchVisualState.QrShare)]
    [InlineData(NotchVisualState.CaptureResult)]
    public void HiddenOrOverlayStates_HideBothSatelliteAndHeaderChip(NotchVisualState state)
    {
        var plan = LiveActivityArbitrator.Resolve(
            Signals(focus: true, recording: true, approval: true, media: true, meeting: true, agent: true, transfer: true, cameraOrMic: true),
            state);
        Assert.Equal(SatelliteActivityKind.None, plan.SatelliteKind);
        Assert.Equal(SatelliteActivityKind.None, plan.HeaderActivityKind);
        Assert.False(plan.ShowStandaloneMicDot);
    }

    private static LiveActivitySignals NotchSignals(
        bool flyout = false,
        bool toast = false,
        bool focus = false,
        bool recording = false,
        bool approval = false,
        bool media = false,
        bool meeting = false,
        bool agent = false,
        bool transfer = false,
        bool cameraOrMic = false,
        bool showSpectrumOnUltraThin = false) =>
        new(flyout, toast, focus, recording, approval, media, meeting, agent, transfer, cameraOrMic, showSpectrumOnUltraThin, PreferInlineIndicators: true);

    [Fact]
    public void NotchInline_NeverEmitsSatellite_AndAutoHiddenStaysMinimal()
    {
        var full = LiveActivityArbitrator.Resolve(
            NotchSignals(recording: true, approval: true, focus: true, transfer: true, agent: true, media: true, cameraOrMic: true),
            NotchVisualState.FullPill);
        Assert.Equal(SatelliteActivityKind.None, full.SatelliteKind);
        Assert.Equal(SatelliteActivityKind.AgentWaitingApproval, full.InlineActivityKind);
        Assert.True(full.ShowStandaloneMicDot);

        var hidden = LiveActivityArbitrator.Resolve(
            NotchSignals(recording: true, approval: true, focus: true, agent: true, media: true, cameraOrMic: true),
            NotchVisualState.AutoHidden);
        Assert.Equal(SatelliteActivityKind.None, hidden.SatelliteKind);
        Assert.Equal(SatelliteActivityKind.None, hidden.InlineActivityKind);
        Assert.False(hidden.ShowStandaloneMicDot);
    }

    [Fact]
    public void NotchInline_PriorityOrder_HidesMedia_AndMergesMeetingIntoPrivacyDot()
    {
        var arb = new LiveActivityArbitrator();
        var t0 = DateTimeOffset.UtcNow;

        var rec = arb.Resolve(NotchSignals(recording: true, approval: true, focus: true, transfer: true, agent: true, media: true), NotchVisualState.UltraThinStrip, t0);
        Assert.Equal(SatelliteActivityKind.Recording, rec.InlineActivityKind);

        arb.Reset();
        var approval = arb.Resolve(NotchSignals(approval: true, meeting: true, focus: true, transfer: true, agent: true, media: true), NotchVisualState.UltraThinStrip, t0);
        Assert.Equal(SatelliteActivityKind.AgentWaitingApproval, approval.InlineActivityKind);

        arb.Reset();
        var focus = arb.Resolve(NotchSignals(meeting: true, focus: true, transfer: true, agent: true, media: true, cameraOrMic: true), NotchVisualState.UltraThinStrip, t0);
        Assert.Equal(SatelliteActivityKind.FocusTimer, focus.InlineActivityKind);
        Assert.True(focus.ShowStandaloneMicDot);

        arb.Reset();
        var transfer = arb.Resolve(NotchSignals(transfer: true, agent: true, media: true), NotchVisualState.UltraThinStrip, t0);
        Assert.Equal(SatelliteActivityKind.ActiveTransfer, transfer.InlineActivityKind);

        arb.Reset();
        var agent = arb.Resolve(NotchSignals(agent: true, media: true), NotchVisualState.UltraThinStrip, t0);
        Assert.Equal(SatelliteActivityKind.AgentWorking, agent.InlineActivityKind);

        arb.Reset();
        var mediaOnly = arb.Resolve(NotchSignals(media: true), NotchVisualState.UltraThinStrip, t0);
        Assert.Equal(SatelliteActivityKind.None, mediaOnly.InlineActivityKind);

        arb.Reset();
        var meetingOnly = arb.Resolve(NotchSignals(meeting: true, cameraOrMic: true), NotchVisualState.UltraThinStrip, t0);
        Assert.Equal(SatelliteActivityKind.None, meetingOnly.InlineActivityKind);
        Assert.True(meetingOnly.ShowStandaloneMicDot);
    }

    [Fact]
    public void NotchInline_PrivacyDotCoexistsWithInlineActivity_HiddenOnlyWhenMainShowsPrivacy()
    {
        var mediaPlusAgentAndCam = LiveActivityArbitrator.Resolve(
            NotchSignals(media: true, agent: true, cameraOrMic: true),
            NotchVisualState.FullPill);
        Assert.Equal(OuterPillMode.Media, mediaPlusAgentAndCam.MainMode);
        Assert.Equal(SatelliteActivityKind.AgentWorking, mediaPlusAgentAndCam.InlineActivityKind);
        Assert.True(mediaPlusAgentAndCam.ShowStandaloneMicDot);

        var cameraMain = LiveActivityArbitrator.Resolve(
            NotchSignals(cameraOrMic: true),
            NotchVisualState.FullPill);
        Assert.Equal(OuterPillMode.CameraMic, cameraMain.MainMode);
        Assert.False(cameraMain.ShowStandaloneMicDot);

        var meetingMain = LiveActivityArbitrator.Resolve(
            NotchSignals(meeting: true, cameraOrMic: true, focus: true),
            NotchVisualState.FullPill);
        Assert.Equal(OuterPillMode.Meeting, meetingMain.MainMode);
        Assert.Equal(SatelliteActivityKind.FocusTimer, meetingMain.InlineActivityKind);
        Assert.False(meetingMain.ShowStandaloneMicDot);
    }

    [Fact]
    public void NotchInline_DeduplicatesMainDisplayedActivity_AndShowsOnToastOverlay()
    {
        var arb = new LiveActivityArbitrator();
        var t0 = DateTimeOffset.UtcNow;

        var solo = arb.Resolve(NotchSignals(agent: true), NotchVisualState.FullPill, t0);
        Assert.Equal(OuterPillMode.AgentWorking, solo.MainMode);
        Assert.Equal(SatelliteActivityKind.None, solo.InlineActivityKind);

        var toast = arb.Resolve(NotchSignals(toast: true, agent: true), NotchVisualState.FullPill, t0.AddMilliseconds(100));
        Assert.Equal(OuterPillMode.TransientToast, toast.MainMode);
        Assert.Equal(SatelliteActivityKind.AgentWorking, toast.InlineActivityKind);

        var afterToast = arb.Resolve(NotchSignals(agent: true), NotchVisualState.FullPill, t0.AddMilliseconds(2700));
        Assert.Equal(OuterPillMode.AgentWorking, afterToast.MainMode);
        Assert.Equal(SatelliteActivityKind.None, afterToast.InlineActivityKind);
    }

    [Fact]
    public void NotchInline_HysteresisHoldsIncumbent_AndUrgentPreempts()
    {
        var arb = new LiveActivityArbitrator(TimeSpan.FromMilliseconds(1500));
        var t0 = DateTimeOffset.UtcNow;

        Assert.Equal(SatelliteActivityKind.AgentWorking,
            arb.Resolve(NotchSignals(agent: true), NotchVisualState.UltraThinStrip, t0).InlineActivityKind);
        Assert.Equal(SatelliteActivityKind.AgentWorking,
            arb.Resolve(NotchSignals(transfer: true, agent: true), NotchVisualState.UltraThinStrip, t0.AddMilliseconds(800)).InlineActivityKind);
        Assert.Equal(SatelliteActivityKind.ActiveTransfer,
            arb.Resolve(NotchSignals(transfer: true, agent: true), NotchVisualState.UltraThinStrip, t0.AddMilliseconds(1500)).InlineActivityKind);
        Assert.Equal(SatelliteActivityKind.AgentWaitingApproval,
            arb.Resolve(NotchSignals(approval: true, transfer: true, agent: true), NotchVisualState.UltraThinStrip, t0.AddMilliseconds(1600)).InlineActivityKind);
        Assert.Equal(SatelliteActivityKind.Recording,
            arb.Resolve(NotchSignals(recording: true, approval: true), NotchVisualState.UltraThinStrip, t0.AddMilliseconds(1700)).InlineActivityKind);
    }

    [Fact]
    public void NotchInline_ExpandedUsesHeaderChip_AndOverlaysClearInlineAndSatellite()
    {
        var signals = NotchSignals(recording: true, approval: true, focus: true, transfer: true, agent: true, media: true, cameraOrMic: true);

        var expanded = LiveActivityArbitrator.Resolve(signals, NotchVisualState.Expanded);
        Assert.NotEqual(SatelliteActivityKind.None, expanded.HeaderActivityKind);
        Assert.Equal(SatelliteActivityKind.None, expanded.SatelliteKind);
        Assert.Equal(SatelliteActivityKind.None, expanded.InlineActivityKind);
        Assert.False(expanded.ShowStandaloneMicDot);

        foreach (var overlayState in new[]
        {
            NotchVisualState.DropToSend,
            NotchVisualState.IncomingApproval,
            NotchVisualState.QrShare,
            NotchVisualState.CaptureResult
        })
        {
            var plan = LiveActivityArbitrator.Resolve(signals, overlayState);
            Assert.Equal(SatelliteActivityKind.None, plan.SatelliteKind);
            Assert.Equal(SatelliteActivityKind.None, plan.InlineActivityKind);
            Assert.False(plan.ShowStandaloneMicDot);
        }
    }
}
