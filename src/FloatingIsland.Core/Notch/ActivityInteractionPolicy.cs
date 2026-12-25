namespace FloatingIsland.Core.Notch;

public enum ActivityClickSurface
{
    Satellite,
    HeaderChip,
    NotchInline
}

public enum ActivityClickOutcome
{
    None,
    ToggleFocusPause,
    OpenFocusContextMenu,
    OpenAgentPane,
    ToggleMediaPlayPause,
    OpenMediaLyrics,
    ToggleMicMute,
    OpenCaptureRecording,
    OpenLocalSend
}

public static class ActivityInteractionPolicy
{
    public static ActivityClickOutcome ResolvePrimaryClick(ActivityClickSurface surface, SatelliteActivityKind kind) =>
        kind switch
        {
            SatelliteActivityKind.FocusTimer => ActivityClickOutcome.ToggleFocusPause,
            SatelliteActivityKind.AgentWorking or SatelliteActivityKind.AgentWaitingApproval => ActivityClickOutcome.OpenAgentPane,
            SatelliteActivityKind.Media => ActivityClickOutcome.ToggleMediaPlayPause,
            SatelliteActivityKind.Meeting or SatelliteActivityKind.CameraMic => ActivityClickOutcome.ToggleMicMute,
            SatelliteActivityKind.Recording => ActivityClickOutcome.OpenCaptureRecording,
            SatelliteActivityKind.ActiveTransfer => ActivityClickOutcome.OpenLocalSend,
            _ => ActivityClickOutcome.None
        };

    public static ActivityClickOutcome ResolveSecondaryClick(ActivityClickSurface surface, SatelliteActivityKind kind) =>
        kind switch
        {
            SatelliteActivityKind.FocusTimer => ActivityClickOutcome.OpenFocusContextMenu,
            SatelliteActivityKind.Media => ActivityClickOutcome.OpenMediaLyrics,
            _ => ActivityClickOutcome.None
        };

    public static string FormatFocusInlineTooltip(string remainingText, bool isPaused) =>
        $"Focus {remainingText}{(isPaused ? " (Paused)" : string.Empty)} — click to {(isPaused ? "resume" : "pause")} · right-click for menu";
}
