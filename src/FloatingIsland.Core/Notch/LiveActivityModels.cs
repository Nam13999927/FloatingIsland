namespace FloatingIsland.Core.Notch;

public enum LiveActivityLeadingKind
{
    None,
    MediaArt,
    AgentLogo,
    RecordingDot,
    PrivacyDot,
    FocusTimerIcon,
    TransferIcon
}

public enum LiveActivityTrailingKind
{
    None,
    SpectrumBars,
    ElapsedTime,
    ReviewBadge,
    ProgressPercent,
    CountdownTime
}

public enum SatelliteActivityKind
{
    None,
    FocusTimer,
    Recording,
    AgentWaitingApproval,
    Media,
    Meeting,
    AgentWorking,
    ActiveTransfer,
    CameraMic
}

public sealed record LiveActivitySignals(
    bool HasSystemFlyout,
    bool HasActiveToast,
    bool IsFocusActive,
    bool IsRecording,
    bool HasWaitingApprovalAgent,
    bool IsMediaPlaying,
    bool IsInMeeting,
    bool HasWorkingAgent,
    bool HasActiveTransfer,
    bool HasCameraOrMic,
    bool ShowSpectrumOnUltraThin = false,
    bool PreferInlineIndicators = false);

public sealed record DualIslandPlan(
    OuterPillMode MainMode,
    SatelliteActivityKind SatelliteKind,
    bool ShowStandaloneMicDot,
    SatelliteActivityKind HeaderActivityKind = SatelliteActivityKind.None,
    SatelliteActivityKind InlineActivityKind = SatelliteActivityKind.None);
