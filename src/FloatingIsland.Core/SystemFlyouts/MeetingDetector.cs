namespace FloatingIsland.Core.SystemFlyouts;

public sealed record MeetingDetectionResult(
    bool IsInMeeting,
    string AppDisplayName,
    bool HasMic,
    bool HasCamera,
    DateTimeOffset? StartedAtUtc);

public sealed class MeetingDetector
{
    private static readonly Dictionary<string, string> KnownMeetingApps = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Zoom"] = "Zoom",
        ["ms-teams"] = "Teams",
        ["MSTeams"] = "Teams",
        ["Teams"] = "Teams",
        ["Discord"] = "Discord",
        ["Zalo"] = "Zalo",
        ["CiscoCollabHost"] = "Webex",
        ["Webex"] = "Webex",
        ["Slack"] = "Slack",
        ["91750D7E.Slack"] = "Slack",
        ["Skype"] = "Skype",
        ["Microsoft.SkypeApp"] = "Skype",
        ["SkypeApp"] = "Skype",
        ["WhatsApp"] = "WhatsApp",
        ["5319275A.WhatsAppDesktop"] = "WhatsApp",
        ["WhatsAppDesktop"] = "WhatsApp",
        ["Telegram"] = "Telegram",
        ["TelegramMessengerLLP.TelegramDesktop"] = "Telegram",
        ["TelegramDesktop"] = "Telegram"
    };

    private static readonly HashSet<string> ExcludedApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "obs64",
        "FloatingIsland"
    };

    private readonly Func<DateTimeOffset> _clock;
    private DateTimeOffset? _startedAtUtc;

    public MeetingDetector(Func<DateTimeOffset>? clock = null)
    {
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public MeetingDetectionResult Evaluate(IReadOnlyList<string> activeMicApps, IReadOnlyList<string> activeCameraApps)
    {
        string? matchedApp = null;
        bool hasMic = false;
        bool hasCamera = false;

        foreach (var raw in activeMicApps)
        {
            if (TryMatchMeetingApp(raw, out var display))
            {
                matchedApp ??= display;
                hasMic = true;
            }
        }

        foreach (var raw in activeCameraApps)
        {
            if (TryMatchMeetingApp(raw, out var display))
            {
                matchedApp ??= display;
                hasCamera = true;
            }
        }

        if (matchedApp is null || (!hasMic && !hasCamera))
        {
            _startedAtUtc = null;
            return new MeetingDetectionResult(false, string.Empty, false, false, null);
        }

        _startedAtUtc ??= _clock();
        return new MeetingDetectionResult(true, matchedApp, hasMic, hasCamera, _startedAtUtc);
    }

    private static bool TryMatchMeetingApp(string? raw, out string displayName)
    {
        displayName = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        string normalized = NormalizeAppName(raw);
        if (string.IsNullOrWhiteSpace(normalized) || ExcludedApps.Contains(normalized))
            return false;

        if (KnownMeetingApps.TryGetValue(normalized, out var mapped))
        {
            displayName = mapped;
            return true;
        }

        int dot = normalized.LastIndexOf('.');
        if (dot >= 0 && dot < normalized.Length - 1)
        {
            string suffix = normalized[(dot + 1)..];
            if (!ExcludedApps.Contains(suffix) && KnownMeetingApps.TryGetValue(suffix, out mapped))
            {
                displayName = mapped;
                return true;
            }
        }

        return false;
    }

    private static string NormalizeAppName(string raw)
    {
        string trimmed = raw.Trim();
        int slash = Math.Max(trimmed.LastIndexOf('\\'), trimmed.LastIndexOf('/'));
        if (slash >= 0 && slash < trimmed.Length - 1)
            trimmed = trimmed[(slash + 1)..];
        if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[..^4];
        return trimmed.Trim();
    }
}
