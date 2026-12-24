namespace FloatingIsland.Core.Notch;

public enum OuterPillMode
{
    Media,
    TransientToast,
    AgentWorking,
    ActiveTransfer,
    Clock,
    SystemFlyout,
    Recording,
    Meeting,
    CameraMic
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
        bool isRecording = false,
        bool hasWaitingApprovalAgent = false,
        bool isInMeeting = false,
        bool hasCameraOrMic = false)
    {
        if (hasSystemFlyout)
            return OuterPillMode.SystemFlyout;

        if (hasActiveToast)
            return OuterPillMode.TransientToast;

        if (isRecording)
            return OuterPillMode.Recording;

        if (hasWaitingApprovalAgent)
            return OuterPillMode.AgentWorking;

        if (hasActiveTransfer)
            return OuterPillMode.ActiveTransfer;

        if (isMediaPlaying)
            return OuterPillMode.Media;

        if (isInMeeting)
            return OuterPillMode.Meeting;

        if (hasWorkingAgent)
            return OuterPillMode.AgentWorking;

        if (hasCameraOrMic)
            return OuterPillMode.CameraMic;

        return OuterPillMode.Clock;
    }
}
