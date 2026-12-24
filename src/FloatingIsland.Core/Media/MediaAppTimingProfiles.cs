using System.Globalization;

namespace FloatingIsland.Core.Media;

public readonly record struct MediaAppTimingProfile(
    string ProfileName,
    double BaselineLookaheadSeconds,
    bool UseCoarseTimelineStabilizer,
    long BufferingStuckThresholdMs);

/// <summary>
/// Resolves per-application default SMTC baseline lookahead and clock stabilization
/// settings from Windows <c>SourceAppUserModelId</c> / executable identifiers.
/// </summary>
public static class MediaAppTimingProfiles
{
    public static readonly MediaAppTimingProfile AppleMusic = new(
        "Apple Music",
        1.50,
        UseCoarseTimelineStabilizer: true,
        BufferingStuckThresholdMs: 1500);

    public static readonly MediaAppTimingProfile Spotify = new(
        "Spotify",
        0.45,
        UseCoarseTimelineStabilizer: false,
        BufferingStuckThresholdMs: MediaTimelineClock.BufferingStuckThresholdMs);

    public static readonly MediaAppTimingProfile Browser = new(
        "Web / Browser",
        0.20,
        UseCoarseTimelineStabilizer: false,
        BufferingStuckThresholdMs: MediaTimelineClock.BufferingStuckThresholdMs);

    public static readonly MediaAppTimingProfile DesktopPlayer = new(
        "Desktop Player",
        0.20,
        UseCoarseTimelineStabilizer: false,
        BufferingStuckThresholdMs: MediaTimelineClock.BufferingStuckThresholdMs);

    public static readonly MediaAppTimingProfile Default = new(
        "Default",
        0.20,
        UseCoarseTimelineStabilizer: false,
        BufferingStuckThresholdMs: MediaTimelineClock.BufferingStuckThresholdMs);

    private static readonly string[] BrowserSubstringTokens =
    [
        "chrome",
        "msedge",
        "microsoftedge",
        "brave",
        "firefox",
        "opera",
        "vivaldi",
        "floorp",
        "waterfox",
        "librewolf",
        "coccoc",
        "youtube music",
        "th-ch.youtube-music",
        "pear-desktop",
        "cider"
    ];

    private static readonly string[] BrowserWholeTokens =
    [
        "arc",
        "zen"
    ];

    private static readonly string[] DesktopPlayerTokens =
    [
        "tidal",
        "qobuz",
        "deezer",
        "foobar2000",
        "musicbee",
        "vlc",
        "potplayer",
        "zunemusic",
        "mediaplayer",
        "aimp",
        "winamp",
        "mpv",
        "dopamine",
        "itunes",
        "amazonmusic",
        "amazon music",
        "cloudmusic",
        "qqmusic",
        "lx-music"
    ];

    public static MediaAppTimingProfile Resolve(string? sourceAppId)
    {
        if (string.IsNullOrWhiteSpace(sourceAppId))
            return Default;

        string id = sourceAppId.Trim().ToLowerInvariant();

        // Check browsers / web-player wrappers first so web apps (e.g. Apple Music Web /
        // Spotify Web / YouTube Music) always use the low-latency browser profile.
        if (ContainsAny(id, BrowserSubstringTokens) || ContainsWholeToken(id, BrowserWholeTokens))
            return Browser;

        if (id.Contains("applemusic", StringComparison.Ordinal))
            return AppleMusic;

        if (id.Contains("spotify", StringComparison.Ordinal))
            return Spotify;

        if (ContainsAny(id, DesktopPlayerTokens))
            return DesktopPlayer;

        return Default;
    }

    public static string FormatDisplayName(string? sourceAppId)
    {
        if (string.IsNullOrWhiteSpace(sourceAppId))
            return string.Empty;

        string trimmed = sourceAppId.Trim();
        string lower = trimmed.ToLowerInvariant();
        if (!ContainsAny(lower, BrowserSubstringTokens) && !ContainsWholeToken(lower, BrowserWholeTokens))
        {
            if (lower.Contains("applemusic", StringComparison.Ordinal))
                return "Apple Music";
            if (lower.Contains("spotify", StringComparison.Ordinal))
                return "Spotify";
        }

        string clean = trimmed.Split('!')[0];
        if (!clean.Contains('\\') && !clean.Contains('/') && !clean.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            int underscoreIdx = clean.LastIndexOf('_');
            if (underscoreIdx > 0)
            {
                // Microsoft Store Package Family Name (e.g. Microsoft.ZuneMusic_8wekyb3d8bbwe)
                string pkg = clean[..underscoreIdx];
                int dot = pkg.LastIndexOf('.');
                string name = dot >= 0 && dot + 1 < pkg.Length ? pkg[(dot + 1)..] : pkg;
                if (string.Equals(name, "ZuneMusic", StringComparison.OrdinalIgnoreCase))
                    return "Media Player";
                return name;
            }
        }

        return Path.GetFileNameWithoutExtension(clean);
    }

    public static string FormatBaselineLabel(double seconds)
    {
        if (!double.IsFinite(seconds) || Math.Abs(seconds) < 0.005)
            return "0.0s";

        double rounded = Math.Round(seconds, 2);
        bool isTenthExact = Math.Abs(rounded * 10.0 - Math.Round(rounded * 10.0)) < 0.001;
        string fmt = isTenthExact ? "0.0" : "0.00";
        string num = rounded.ToString(fmt, CultureInfo.InvariantCulture);
        return rounded > 0 ? $"+{num}s" : $"{num}s";
    }

    private static bool ContainsAny(string haystack, string[] tokens)
    {
        foreach (string token in tokens)
        {
            if (haystack.Contains(token, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static bool ContainsWholeToken(string haystack, string[] tokens)
    {
        // Split on path/AUMID/package separators so short names like "arc" / "zen"
        // match "arc.exe", "zen.exe", "company!zen", etc. without matching "search" or "citizen".
        int start = 0;
        for (int i = 0; i <= haystack.Length; i++)
        {
            bool isSep = i == haystack.Length || IsTokenSeparator(haystack[i]);
            if (!isSep)
                continue;

            int len = i - start;
            if (len > 0)
            {
                ReadOnlySpan<char> segment = haystack.AsSpan(start, len);
                foreach (string token in tokens)
                {
                    if (segment.Equals(token.AsSpan(), StringComparison.Ordinal))
                        return true;
                }
            }
            start = i + 1;
        }
        return false;
    }

    private static bool IsTokenSeparator(char c) =>
        c is '.' or '!' or '_' or '-' or '/' or '\\' or ' ' or ':';
}
