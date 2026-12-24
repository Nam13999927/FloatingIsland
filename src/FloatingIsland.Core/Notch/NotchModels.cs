using FloatingIsland.Core.Config;

namespace FloatingIsland.Core.Notch;

public enum NotchVisualState
{
    Hidden,
    AutoHidden,
    UltraThinStrip,
    FullPill,
    Expanded,
    DropToSend,
    IncomingApproval,
    QrShare,
    CaptureResult
}

public sealed record NotchEnvironmentSnapshot(
    NotchDisplayMode DisplayMode,
    bool HideOnExclusiveFullscreen,
    bool IsExclusiveFullscreen,
    bool HasMaximizedWindow,
    bool IsWindowMovingOrResizing,
    bool IsPointerInsideNotch,
    bool IsPinnedOpen,
    bool IsDragOverDropZone,
    bool IsMediaPlaying,
    bool HasActiveTransfer,
    bool HasTransientToast = false,
    bool HasInterruptiveToast = false,
    bool IsGameModeManual = false,
    bool HasIncomingApproval = false,
    bool HasSystemFlyout = false,
    bool IsRecording = false,
    bool HasCaptureResult = false,
    bool HasActiveQrShare = false);
