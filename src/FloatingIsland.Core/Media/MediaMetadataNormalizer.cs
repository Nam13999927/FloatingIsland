using System.Text.RegularExpressions;

namespace FloatingIsland.Core.Media;

public sealed record NormalizedMediaMetadata(
    string DisplayTitle,
    string CleanTitle,
    string CleanArtist,
    string AlbumTitle,
    string DisplaySubtitle);

public static partial class MediaMetadataNormalizer
{
    [GeneratedRegex(@"\s*(\([^)]*(official|mv|video|audio|lyric|visualizer|hd|4k)[^)]*\)|\[[^\]]*(official|mv|video|audio|lyric|visualizer|hd|4k)[^\]]*\])", RegexOptions.IgnoreCase)]
    private static partial Regex NoiseSuffixRegex();

    public static NormalizedMediaMetadata Normalize(
        string? rawTitle,
        string? rawArtist,
        string? rawAlbum,
        string? sourceAppLabel)
    {
        var displayTitle = string.IsNullOrWhiteSpace(rawTitle) ? string.Empty : rawTitle.Trim();
        var cleanTitle = CleanTitle(displayTitle);

        var artistInput = string.IsNullOrWhiteSpace(rawArtist) ? string.Empty : rawArtist.Trim();
        var albumTitle = string.IsNullOrWhiteSpace(rawAlbum) ? string.Empty : rawAlbum.Trim();
        string cleanArtist = artistInput;
        string extractedAlbum = string.Empty;

        // Apple Music Windows SMTC often sends "Artist — Album" in the Artist field.
        if (!string.IsNullOrEmpty(artistInput))
        {
            int sepIdx = artistInput.IndexOf(" \u2014 ", StringComparison.Ordinal);
            int sepLen = 3;
            if (sepIdx < 0)
            {
                sepIdx = artistInput.IndexOf(" \u2013 ", StringComparison.Ordinal);
                sepLen = 3;
            }

            if (sepIdx > 0)
            {
                cleanArtist = artistInput[..sepIdx].Trim();
                extractedAlbum = artistInput[(sepIdx + sepLen)..].Trim();
            }
        }

        if (string.IsNullOrWhiteSpace(albumTitle) && !string.IsNullOrWhiteSpace(extractedAlbum))
            albumTitle = extractedAlbum;

        var subParts = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(cleanArtist))
            subParts.Add(cleanArtist);
        if (!string.IsNullOrWhiteSpace(albumTitle) &&
            !string.Equals(albumTitle, cleanArtist, StringComparison.OrdinalIgnoreCase))
        {
            subParts.Add(albumTitle);
        }

        var leftSub = string.Join(" \u2014 ", subParts);
        var app = string.IsNullOrWhiteSpace(sourceAppLabel) ? string.Empty : sourceAppLabel.Trim();
        var displaySubtitle = string.IsNullOrWhiteSpace(app)
            ? leftSub
            : string.IsNullOrWhiteSpace(leftSub) ? app : $"{leftSub} \u00B7 {app}";

        return new NormalizedMediaMetadata(displayTitle, cleanTitle, cleanArtist, albumTitle, displaySubtitle);
    }

    public static string CleanTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return string.Empty;

        var cleaned = NoiseSuffixRegex().Replace(title, string.Empty);
        int pipeIdx = cleaned.IndexOf('|');
        if (pipeIdx > 2)
            cleaned = cleaned[..pipeIdx];
        return cleaned.Trim();
    }
}
