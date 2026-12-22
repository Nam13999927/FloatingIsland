using FloatingIsland.Core.Media;

namespace FloatingIsland.Tests.Media;

public sealed class MediaMetadataNormalizerTests
{
    [Fact]
    public void Normalize_SplitsAppleMusicEmDashArtistAndAlbum()
    {
        var result = MediaMetadataNormalizer.Normalize(
            "CẦN GÌ NÓI IU",
            "Wxrdie — CẦN GÌ NÓI IU - Single",
            "",
            "Apple Music");

        Assert.Equal("CẦN GÌ NÓI IU", result.DisplayTitle);
        Assert.Equal("CẦN GÌ NÓI IU", result.CleanTitle);
        Assert.Equal("Wxrdie", result.CleanArtist);
        Assert.Equal("CẦN GÌ NÓI IU - Single", result.AlbumTitle);
        Assert.Equal("Wxrdie — CẦN GÌ NÓI IU - Single · Apple Music", result.DisplaySubtitle);
    }

    [Fact]
    public void Normalize_SplitsEnDashAndAvoidsDuplicateAlbumInSubtitle()
    {
        var result = MediaMetadataNormalizer.Normalize(
            "Track",
            "Artist – Album Name",
            "Album Name",
            "Apple Music");

        Assert.Equal("Artist", result.CleanArtist);
        Assert.Equal("Album Name", result.AlbumTitle);
        Assert.Equal("Artist — Album Name · Apple Music", result.DisplaySubtitle);
    }

    [Fact]
    public void Normalize_LeavesNormalArtistUntouchedAndCleansTitleNoise()
    {
        var result = MediaMetadataNormalizer.Normalize(
            "Song Name (Official MV) | Lyric Video",
            "Marzuz",
            "ả",
            "Spotify");

        Assert.Equal("Song Name", result.CleanTitle);
        Assert.Equal("Marzuz", result.CleanArtist);
        Assert.Equal("Marzuz — ả · Spotify", result.DisplaySubtitle);
    }
}
