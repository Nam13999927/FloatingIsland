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
}
