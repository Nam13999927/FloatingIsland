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
    DateTimeOffset TimelineLastUpdatedUtc = default,
    double PlaybackRate = 1.0,
    bool CanSeek = false,
    DateTimeOffset CapturedUtc = default,
    long CapturedMonotonicMs = 0)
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
