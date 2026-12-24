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

    [GeneratedRegex(@"\s*(\([^)]*(feat\.?|ft\.?|featuring|with\s+)[^)]*\)|\[[^\]]*(feat\.?|ft\.?|featuring|with\s+)[^\]]*\])", RegexOptions.IgnoreCase)]
    private static partial Regex FeaturedSuffixRegex();

    [GeneratedRegex(@"\s*[-–—]\s*(remaster(?:ed)?(?:\s+\d{4})?|\d{4}\s+remaster(?:ed)?|radio\s+edit|single(?:\s+version)?|ep|live(?:\s+at\s+.*|\s+from\s+.*)?|acoustic(?:\s+version)?|explicit|clean|deluxe(?:\s+edition)?|bonus\s+track)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex EditionSuffixRegex();

    [GeneratedRegex(@"\s*(?:,|&|\bx\b|\bfeat\.?|\bft\.?|\bfeaturing\b|/)\s*", RegexOptions.IgnoreCase)]
    private static partial Regex ArtistSplitRegex();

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

    public static string CleanLookupTitle(string? title)
    {
        var cleaned = CleanTitle(title);
        if (string.IsNullOrEmpty(cleaned))
            return string.Empty;

        var noFeat = FeaturedSuffixRegex().Replace(cleaned, string.Empty).Trim();
        if (noFeat.Length >= 2)
            cleaned = noFeat;

        var noEdition = EditionSuffixRegex().Replace(cleaned, string.Empty).Trim();
        if (noEdition.Length >= 2)
            cleaned = noEdition;

        return cleaned;
    }

    public static string ExtractPrimaryArtist(string? artist)
    {
        if (string.IsNullOrWhiteSpace(artist))
            return string.Empty;

        var trimmed = artist.Trim();
        var parts = ArtistSplitRegex().Split(trimmed);
        foreach (var part in parts)
        {
            var candidate = part.Trim();
            if (candidate.Length > 0)
                return candidate;
        }
        return trimmed;
    }
}
