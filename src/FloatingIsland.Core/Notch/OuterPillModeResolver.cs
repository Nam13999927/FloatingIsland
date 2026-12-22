namespace FloatingIsland.Core.Notch;

public enum OuterPillMode
{
    Media,
    TransientToast,
    AgentWorking,
    ActiveTransfer,
    Clock
}

public static class OuterPillModeResolver
{
    public static OuterPillMode Resolve(
        bool isMediaPlaying,
        bool hasActiveToast,
        bool hasWorkingAgent,
        bool hasActiveTransfer,
        bool isInterruptiveToast = false)
    {
        if (hasActiveToast && isInterruptiveToast)
            return OuterPillMode.TransientToast;

        if (isMediaPlaying)
            return OuterPillMode.Media;

        if (hasActiveToast)
            return OuterPillMode.TransientToast;

        if (hasWorkingAgent)
            return OuterPillMode.AgentWorking;

        if (hasActiveTransfer)
            return OuterPillMode.ActiveTransfer;

        return OuterPillMode.Clock;
    }
}
