namespace FloatingIsland.Core.Notch;

public enum OuterPillMode
{
    Media,
    TransientToast,
    AgentWorking,
    ActiveTransfer,
    Clock,
    SystemFlyout,
    Recording
}

public static class OuterPillModeResolver
{
    public static OuterPillMode Resolve(
        bool isMediaPlaying,
        bool hasActiveToast,
        bool hasWorkingAgent,
        bool hasActiveTransfer,
        bool isInterruptiveToast = false,
        bool hasSystemFlyout = false,
        bool isRecording = false)
    {
        if (hasSystemFlyout)
            return OuterPillMode.SystemFlyout;

        if (hasActiveToast)
            return OuterPillMode.TransientToast;

        if (isRecording)
            return OuterPillMode.Recording;

        if (isMediaPlaying)
            return OuterPillMode.Media;

        if (hasWorkingAgent)
            return OuterPillMode.AgentWorking;

        if (hasActiveTransfer)
            return OuterPillMode.ActiveTransfer;

        return OuterPillMode.Clock;
    }
}
