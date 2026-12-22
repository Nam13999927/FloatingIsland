namespace FloatingIsland.Platform.Media;

public sealed record MediaTrackInfo(
    string Title,
    string Artist,
    string SourceAppId,
    bool IsPlaying,
    bool HasSession,
    byte[]? ThumbnailBytes,
    TimeSpan Position,
    TimeSpan Duration,
    string AlbumTitle = "",
    DateTimeOffset TimelineLastUpdatedUtc = default)
{
    public static MediaTrackInfo Empty { get; } = new(
        string.Empty,
        string.Empty,
        string.Empty,
        false,
        false,
        null,
        TimeSpan.Zero,
        TimeSpan.Zero);
}
