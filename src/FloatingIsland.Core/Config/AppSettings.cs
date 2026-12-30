using FloatingIsland.Core.LocalSend;
using FloatingIsland.Core.SystemFlyouts;
using FloatingIsland.Core.Theme;

namespace FloatingIsland.Core.Config;

public enum NotchDisplayMode
{
    AutoSlim,
    AlwaysFullPill,
    MakeRoom
}

public enum IslandShape
{
    Notch,
    Pill
}

public enum IslandTheme
{
    Obsidian,
    MidnightGlass,
    AdaptiveTint,
    LiquidGlass
}

public enum LiquidGlassStyle
{
    Crystal,
    Smoky
}

public enum HoldToHideKey
{
    Z,
    LeftAlt,
    LeftCtrl,
    LeftShift,
    CapsLock
}

public static class HoldToHideSettingsClamp
{
    public static void Normalize(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!Enum.IsDefined(settings.HoldToHideKey))
            settings.HoldToHideKey = HoldToHideKey.Z;
    }
}

public static class LiquidGlassSettingsClamp
{
    public const double DefaultRefraction = 0.70;
    public const double DefaultBlur = 0.45;

    public static double ClampUnit(double value, double fallback)
    {
        if (!double.IsFinite(value))
            return fallback;
        return Math.Clamp(value, 0.0, 1.0);
    }

    public static void Normalize(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!Enum.IsDefined(settings.LiquidGlassStyle))
            settings.LiquidGlassStyle = LiquidGlassStyle.Crystal;
        settings.LiquidGlassRefraction = ClampUnit(settings.LiquidGlassRefraction, DefaultRefraction);
        settings.LiquidGlassBlur = ClampUnit(settings.LiquidGlassBlur, DefaultBlur);
    }

    public static void ResetToDefaults(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.LiquidGlassStyle = LiquidGlassStyle.Crystal;
        settings.LiquidGlassRefraction = DefaultRefraction;
        settings.LiquidGlassBlur = DefaultBlur;
        settings.LiquidGlassMorphingEnabled = true;
    }
}

public static class ClockFaceSettingsClamp
{
    public static void Normalize(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!Enum.IsDefined(settings.ClockStyle))
            settings.ClockStyle = ClockFaceStyle.Default;
        if (!Enum.IsDefined(settings.ClockMaterial))
            settings.ClockMaterial = ClockFaceMaterial.Solid;
        settings.ClockWeightStep = Math.Clamp(settings.ClockWeightStep, 0, 5);
        settings.ClockColorHex = ClockFaceMath.TryParseHexColor(settings.ClockColorHex, out var validClockHex)
            ? $"#{validClockHex.R:X2}{validClockHex.G:X2}{validClockHex.B:X2}"
            : ClockFaceMath.DefaultColorHex;
        settings.ClockColorShade = LiquidGlassSettingsClamp.ClampUnit(
            settings.ClockColorShade,
            ClockFaceMath.DefaultShade);
    }
}

public sealed class AppSettings
{
    public NotchDisplayMode DisplayMode { get; set; } = NotchDisplayMode.AutoSlim;
    public IslandShape IslandShape { get; set; } = IslandShape.Notch;
    public IslandTheme Theme { get; set; } = IslandTheme.Obsidian;
    public LiquidGlassStyle LiquidGlassStyle { get; set; } = LiquidGlassStyle.Crystal;
    public double LiquidGlassRefraction { get; set; } = LiquidGlassSettingsClamp.DefaultRefraction;
    public double LiquidGlassBlur { get; set; } = LiquidGlassSettingsClamp.DefaultBlur;
    public bool LiquidGlassMorphingEnabled { get; set; } = true;
    public bool LiquidGlassButtonsEnabled { get; set; } = false;
    public bool AutoIslandScale { get; set; } = true;
    public double IslandScale { get; set; } = 1.0;
    public bool ShowCopyToastOnIsland { get; set; } = true;
    public bool LyricsSyncEnabled { get; set; } = true;
    public bool ShowLyricsOnPill { get; set; } = false;
    public double LyricsOffsetSeconds { get; set; } = 0.0;
    public bool EnableEstimatedWordSweep { get; set; } = true;
    public bool AdaptiveSpectrumColors { get; set; } = true;
    public bool EnableMusicSpectrum { get; set; } = true;
    public bool HideOnExclusiveFullscreen { get; set; } = true;
    public bool GameModeManualEnabled { get; set; } = false;
    public bool HoldToHideEnabled { get; set; } = true;
    public HoldToHideKey HoldToHideKey { get; set; } = HoldToHideKey.Z;
    public bool Use24HourClock { get; set; } = true;
    public bool ShowClockSeconds { get; set; } = false;
    public bool ShowClockDateOnPill { get; set; } = false;
    public ClockFaceStyle ClockStyle { get; set; } = ClockFaceStyle.Default;
    public int ClockWeightStep { get; set; } = 0;
    public string ClockColorHex { get; set; } = ClockFaceMath.DefaultColorHex;
    public double ClockColorShade { get; set; } = ClockFaceMath.DefaultShade;
    public ClockFaceMaterial ClockMaterial { get; set; } = ClockFaceMaterial.Solid;
    public double AnimationSpeed { get; set; } = 1.0;
    public string Language { get; set; } = "vi";
    public string? SelectedMonitorDeviceName { get; set; }
    public int MonitorSelectionVersion { get; set; } = 2;

    public string DeviceAlias { get; set; } = Environment.MachineName;
    public int LocalSendPort { get; set; } = 53317;
    public bool LocalSendEnabled { get; set; } = true;
    public string LocalSendDownloadDir { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Downloads",
        "FloatingIsland");

    public bool AutoAcceptTrustedFingerprints { get; set; } = false;
    public List<string> TrustedFingerprints { get; set; } = new();
    public bool OnlyAcceptTrustedDevices { get; set; } = false;
    public bool AutoAcceptMyDevices { get; set; } = true;
    public bool HideIncomingTransferPreview { get; set; } = true;
    public List<TrustedDeviceEntry> TrustedDevices { get; set; } = new();

    // Stage 2: Clipboard
    public bool ClipboardPersistToDisk { get; set; } = false;
    public int ClipboardMaxItems { get; set; } = 100;
    public int ClipboardMaxDiskSizeMb { get; set; } = 50;
    public bool ClipboardCapturePaused { get; set; } = false;

    // Stage 2: AI Agents
    public bool AntigravityHookEnabled { get; set; } = true;
    public bool AntigravityHookUserOptedOut { get; set; } = false;
    public bool CodexHookEnabled { get; set; } = false;
    public bool CodexSessionWatcherEnabled { get; set; } = true;
    public bool ClaudeCodeHookEnabled { get; set; } = true;
    public bool ClaudeCodeHookUserOptedOut { get; set; } = false;

    // Stage 2: Telegram Bot (1-way)
    public bool TelegramEnabled { get; set; } = false;
    public string? TelegramBotTokenProtected { get; set; }
    public string TelegramChatId { get; set; } = string.Empty;
    public bool TelegramNotifyOnWorking { get; set; } = false;
    public bool TelegramNotifyOnDone { get; set; } = true;
    public int TelegramDebounceSeconds { get; set; } = 5;

    // Stage 3: Capture & Recording
    public string CaptureSaveDir { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        "FloatingIsland");
    public bool AutoSaveScreenshotPng { get; set; } = false;
    public bool HideIslandFromCapture { get; set; } = true;
    public string ScreenshotHotkey { get; set; } = "Ctrl+Shift+S";
    public string RecordHotkey { get; set; } = "Ctrl+Shift+R";
    public bool RecordSystemAudio { get; set; } = true;
    public bool RecordMicrophone { get; set; } = false;
    public int RecordingFps { get; set; } = 30;
    public string RecordingQuality { get; set; } = "Standard";

    // Stage 3: System Flyouts & Startup
    public bool EnableVolumeFlyout { get; set; } = true;
    public bool EnableBrightnessFlyout { get; set; } = true;
    public bool EnableMicPrivacyIndicator { get; set; } = true;
    public bool EnableCameraPrivacyIndicator { get; set; } = true;
    public bool EnableBluetoothBattery { get; set; } = true;
    public bool EnableBatteryMonitor { get; set; } = true;
    public bool EnableExternalBatteryGateway { get; set; } = true;
    public bool BatteryShowLaptop { get; set; } = true;
    public bool EnableLowBatteryAlerts { get; set; } = true;
    public int BatteryDefaultLowThresholdPercent { get; set; } = BatteryAlertTracker.DefaultLowThreshold;
    public int BatteryDefaultCriticalThresholdPercent { get; set; } = BatteryAlertTracker.DefaultCriticalThreshold;
    public List<BatteryDevicePreference> BatteryDevicePreferences { get; set; } = new();
    public bool StartWithWindows { get; set; } = false;
    public bool RememberLastSettingsSection { get; set; } = true;
    public string? LastSettingsSection { get; set; }

    // Wave 2: Privacy & Focus
    public bool MaskSensitivePreviewsByDefault { get; set; } = true;
    public int FocusDefaultMinutes { get; set; } = 25;

    // Self-Update
    public bool AutoCheckUpdates { get; set; } = true;
    public string SkippedUpdateVersion { get; set; } = string.Empty;
    public string LastNotifiedUpdateVersion { get; set; } = string.Empty;
    public DateTimeOffset? LastUpdateCheckUtc { get; set; }
}
