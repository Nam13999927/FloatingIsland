using FloatingIsland.Core.Notch;

namespace FloatingIsland.Tests.Notch;

public sealed class OuterPillModeResolverTests
{
    [Fact]
    public void Resolve_InterruptiveToastWinsOverMediaPlaying()
    {
        Assert.Equal(
            OuterPillMode.TransientToast,
            OuterPillModeResolver.Resolve(
                isMediaPlaying: true,
                hasActiveToast: true,
                hasWorkingAgent: true,
                hasActiveTransfer: true,
                isInterruptiveToast: true));
    }

    [Fact]
    public void Resolve_ActiveToastTemporarilyWinsOverMediaPlaying()
    {
        Assert.Equal(
            OuterPillMode.TransientToast,
            OuterPillModeResolver.Resolve(
                isMediaPlaying: true,
                hasActiveToast: true,
                hasWorkingAgent: true,
                hasActiveTransfer: true));
    }

    [Fact]
    public void Resolve_MediaPlayingWinsWhenNoToastIsActive()
    {
        Assert.Equal(
            OuterPillMode.Media,
            OuterPillModeResolver.Resolve(
                isMediaPlaying: true,
                hasActiveToast: false,
                hasWorkingAgent: true,
                hasActiveTransfer: true));
    }

    [Fact]
    public void Resolve_TransientToastWinsOverAgentAndTransfer()
    {
        Assert.Equal(
            OuterPillMode.TransientToast,
            OuterPillModeResolver.Resolve(
                isMediaPlaying: false,
                hasActiveToast: true,
                hasWorkingAgent: true,
                hasActiveTransfer: true));
    }

    [Fact]
    public void Resolve_Priority3Order_AgentThenTransferThenClock()
    {
        Assert.Equal(
            OuterPillMode.AgentWorking,
            OuterPillModeResolver.Resolve(
                isMediaPlaying: false,
                hasActiveToast: false,
                hasWorkingAgent: true,
                hasActiveTransfer: true));

        Assert.Equal(
            OuterPillMode.ActiveTransfer,
            OuterPillModeResolver.Resolve(
                isMediaPlaying: false,
                hasActiveToast: false,
                hasWorkingAgent: false,
                hasActiveTransfer: true));

        Assert.Equal(
            OuterPillMode.Clock,
            OuterPillModeResolver.Resolve(
                isMediaPlaying: false,
                hasActiveToast: false,
                hasWorkingAgent: false,
                hasActiveTransfer: false));
    }

    [Fact]
    public void Resolve_Stage3Priority_SystemFlyoutThenToastThenRecordingThenMedia()
    {
        Assert.Equal(OuterPillMode.SystemFlyout, OuterPillModeResolver.Resolve(true, true, true, true, true, hasSystemFlyout: true, isRecording: true));
        Assert.Equal(OuterPillMode.TransientToast, OuterPillModeResolver.Resolve(true, true, true, true, false, hasSystemFlyout: false, isRecording: true));
        Assert.Equal(OuterPillMode.Recording, OuterPillModeResolver.Resolve(true, false, true, true, false, hasSystemFlyout: false, isRecording: true));
        Assert.Equal(OuterPillMode.Media, OuterPillModeResolver.Resolve(true, false, true, true, false, hasSystemFlyout: false, isRecording: false));
    }
}
