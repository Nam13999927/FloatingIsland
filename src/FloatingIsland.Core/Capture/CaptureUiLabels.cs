namespace FloatingIsland.Core.Capture;

public static class CaptureUiLabels
{
    public const string ScreenshotModeLabel = "Screenshot";
    public const string RecordModeLabel = "Record";
    public const string UnassignedHotkeyLabel = "Unassigned";

    public static string FormatQualityLabel(string? quality) => quality switch
    {
        "Compact" => "Compact",
        "High" => "High",
        _ => "Standard"
    };

    public static string FormatHotkeyHint(string? hotkey) =>
        string.IsNullOrWhiteSpace(hotkey) ? UnassignedHotkeyLabel : hotkey;
}
