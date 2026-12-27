namespace FloatingIsland.Core.UI;

public enum SettingsSectionId
{
    General,
    Appearance,
    MediaClock,
    IndicatorsPrivacy,
    Battery,
    Capture,
    Clipboard,
    LocalSend,
    AiAgents
}

public enum SettingsSubPageId
{
    None,
    AboutUpdate,
    LyricsOffsets,
    BatteryAdvanced,
    LocalSendDevices,
    TelegramBot
}

public readonly record struct SettingsDestination(SettingsSectionId Section, SettingsSubPageId SubPage);

public static class SettingsNavigationRouter
{
    public const string WindowTitlePrefix = "Cài đặt FloatingIsland";

    public static bool TryParseSectionId(string? raw, out SettingsSectionId section)
    {
        section = SettingsSectionId.General;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        var trimmed = raw.Trim();
        if (string.Equals(trimmed, "DynamicIsland", StringComparison.OrdinalIgnoreCase))
        {
            section = SettingsSectionId.Appearance;
            return true;
        }
        if (string.Equals(trimmed, "SystemFlyouts", StringComparison.OrdinalIgnoreCase))
        {
            section = SettingsSectionId.IndicatorsPrivacy;
            return true;
        }
        if (string.Equals(trimmed, "Telegram", StringComparison.OrdinalIgnoreCase))
        {
            section = SettingsSectionId.AiAgents;
            return true;
        }
        if (string.Equals(trimmed, "About", StringComparison.OrdinalIgnoreCase))
        {
            section = SettingsSectionId.General;
            return true;
        }

        if (Enum.TryParse<SettingsSectionId>(trimmed, ignoreCase: true, out var parsed) &&
            Enum.IsDefined(parsed))
        {
            section = parsed;
            return true;
        }

        return false;
    }

    public static SettingsDestination ResolveDeepLink(string? legacyOrNewName)
    {
        if (string.IsNullOrWhiteSpace(legacyOrNewName))
            return new SettingsDestination(SettingsSectionId.General, SettingsSubPageId.None);

        var trimmed = legacyOrNewName.Trim();
        if (string.Equals(trimmed, "About", StringComparison.OrdinalIgnoreCase))
            return new SettingsDestination(SettingsSectionId.General, SettingsSubPageId.AboutUpdate);
        if (string.Equals(trimmed, "Telegram", StringComparison.OrdinalIgnoreCase))
            return new SettingsDestination(SettingsSectionId.AiAgents, SettingsSubPageId.TelegramBot);

        return TryParseSectionId(trimmed, out var section)
            ? new SettingsDestination(section, SettingsSubPageId.None)
            : new SettingsDestination(SettingsSectionId.General, SettingsSubPageId.None);
    }

    public static SettingsDestination ResolveInitialDestination(
        bool rememberLast,
        string? lastSectionRaw,
        string? deepLinkName)
    {
        if (!string.IsNullOrWhiteSpace(deepLinkName))
            return ResolveDeepLink(deepLinkName);

        if (rememberLast && TryParseSectionId(lastSectionRaw, out var restored))
            return new SettingsDestination(restored, SettingsSubPageId.None);

        return new SettingsDestination(SettingsSectionId.General, SettingsSubPageId.None);
    }

    public static SettingsSectionId GetParentSection(SettingsSubPageId subPage) => subPage switch
    {
        SettingsSubPageId.AboutUpdate => SettingsSectionId.General,
        SettingsSubPageId.LyricsOffsets => SettingsSectionId.MediaClock,
        SettingsSubPageId.BatteryAdvanced => SettingsSectionId.Battery,
        SettingsSubPageId.LocalSendDevices => SettingsSectionId.LocalSend,
        SettingsSubPageId.TelegramBot => SettingsSectionId.AiAgents,
        _ => SettingsSectionId.General
    };

    public static string GetSectionTitle(SettingsSectionId section) => section switch
    {
        SettingsSectionId.General => "Cài đặt chung",
        SettingsSectionId.Appearance => "Giao diện & Đảo",
        SettingsSectionId.MediaClock => "Nhạc & Đồng hồ",
        SettingsSectionId.IndicatorsPrivacy => "Chỉ báo & Riêng tư",
        SettingsSectionId.Battery => "Pin thiết bị",
        SettingsSectionId.Capture => "Quay & Chụp",
        SettingsSectionId.Clipboard => "Clipboard",
        SettingsSectionId.LocalSend => "LocalSend (LAN)",
        SettingsSectionId.AiAgents => "AI Agents",
        _ => "Cài đặt chung"
    };

    public static string GetDisplayTitle(SettingsSectionId section, SettingsSubPageId subPage) => subPage switch
    {
        SettingsSubPageId.AboutUpdate => "Giới thiệu & Cập nhật",
        SettingsSubPageId.LyricsOffsets => "Tinh chỉnh độ lệch lời bài hát",
        SettingsSubPageId.BatteryAdvanced => "Thiết bị tùy chỉnh & Chẩn đoán",
        SettingsSubPageId.LocalSendDevices => "Thiết bị của tôi & Thiết bị tin cậy",
        SettingsSubPageId.TelegramBot => "Telegram Bot (1 chiều)",
        _ => GetSectionTitle(section)
    };

    public static string GetWindowTitle(SettingsSectionId section, SettingsSubPageId subPage) =>
        $"{WindowTitlePrefix} — {GetDisplayTitle(section, subPage)}";
}
