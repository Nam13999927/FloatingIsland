using System.Globalization;

namespace FloatingIsland.Core.Formatting;

public static class IslandDisplayFormatters
{
    public static string FormatFileTraySummary(int fileCount, long totalBytes)
    {
        string noun = fileCount == 1 ? "file" : "files";
        return $"{fileCount} {noun} · {FormatBytes(totalBytes)}";
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 0)
            bytes = 0;

        if (bytes < 1024)
            return string.Create(CultureInfo.InvariantCulture, $"{bytes} B");
        if (bytes < 1024 * 1024)
            return string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:0.0} KB");
        if (bytes < 1024L * 1024L * 1024L)
            return string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024.0):0.0} MB");

        return string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024.0 * 1024.0):0.00} GB");
    }

    public static string FormatTrackDuration(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
            return "--:--";

        if (duration.TotalHours >= 1)
            return string.Create(CultureInfo.InvariantCulture, $"{(int)duration.TotalHours}:{duration.Minutes:00}:{duration.Seconds:00}");

        return string.Create(CultureInfo.InvariantCulture, $"{(int)duration.TotalMinutes}:{duration.Seconds:00}");
    }

    public static string FormatNoteSidebarTimestamp(DateTimeOffset updatedAtLocal, DateTimeOffset nowLocal)
    {
        if (updatedAtLocal.Date == nowLocal.Date)
            return updatedAtLocal.ToString("HH:mm", CultureInfo.InvariantCulture);

        return updatedAtLocal.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture);
    }

    public static string FormatNoteSavedStatus(DateTimeOffset updatedAtLocal) =>
        $"Saved · {updatedAtLocal.ToString("HH:mm", CultureInfo.InvariantCulture)}";
}
