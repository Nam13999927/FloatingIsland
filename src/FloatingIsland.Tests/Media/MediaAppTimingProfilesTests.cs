using FloatingIsland.Core.Media;

namespace FloatingIsland.Tests.Media;

public sealed class MediaAppTimingProfilesTests
{
    [Theory]
    [InlineData("AppleInc.AppleMusicWin_nzyj5cx40ttqa!App")]
    [InlineData("AppleMusic.exe")]
    public void Resolve_AppleMusicWindows_ReturnsCoarseProfile(string appId)
    {
        var profile = MediaAppTimingProfiles.Resolve(appId);

        Assert.Equal("Apple Music", profile.ProfileName);
        Assert.Equal(1.50, profile.BaselineLookaheadSeconds);
        Assert.True(profile.UseCoarseTimelineStabilizer);
        Assert.Equal(1500, profile.BufferingStuckThresholdMs);
    }

    [Theory]
    [InlineData("Spotify.exe")]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify")]
    public void Resolve_SpotifyDesktop_ReturnsSpotifyProfile(string appId)
    {
        var profile = MediaAppTimingProfiles.Resolve(appId);

        Assert.Equal("Spotify", profile.ProfileName);
        Assert.Equal(0.45, profile.BaselineLookaheadSeconds);
        Assert.False(profile.UseCoarseTimelineStabilizer);
        Assert.Equal(MediaTimelineClock.BufferingStuckThresholdMs, profile.BufferingStuckThresholdMs);
    }

    [Theory]
    [InlineData("chrome.exe")]
    [InlineData("msedge.exe")]
    [InlineData("Chrome._crx_cinhimbnkkaeohfgghhklpknlkffjgod")]
    [InlineData("firefox.exe")]
    [InlineData("brave.exe")]
    [InlineData("zen.exe")]
    [InlineData("arc.exe")]
    [InlineData("com.github.th-ch.youtube-music")]
    [InlineData("Cider.exe")]
    public void Resolve_BrowsersAndWebPlayers_ReturnBrowserProfile(string appId)
    {
        var profile = MediaAppTimingProfiles.Resolve(appId);

        Assert.Equal("Web / Browser", profile.ProfileName);
        Assert.Equal(0.20, profile.BaselineLookaheadSeconds);
        Assert.False(profile.UseCoarseTimelineStabilizer);
        Assert.Equal(MediaTimelineClock.BufferingStuckThresholdMs, profile.BufferingStuckThresholdMs);
    }

    [Theory]
    [InlineData("chrome.exe!AppleMusicWeb")]
    [InlineData("msedge.exe!SpotifyWeb")]
    public void Resolve_BrowserTokensTakePrecedenceOverDesktopAppTokens(string appId)
    {
        var profile = MediaAppTimingProfiles.Resolve(appId);

        Assert.Equal("Web / Browser", profile.ProfileName);
        Assert.Equal(0.20, profile.BaselineLookaheadSeconds);
        Assert.False(profile.UseCoarseTimelineStabilizer);
    }

    [Theory]
    [InlineData("vlc.exe")]
    [InlineData("foobar2000.exe")]
    [InlineData("MusicBee.exe")]
    [InlineData("TIDAL.exe")]
    [InlineData("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic")]
    public void Resolve_DesktopPlayers_ReturnDesktopPlayerProfile(string appId)
    {
        var profile = MediaAppTimingProfiles.Resolve(appId);

        Assert.Equal("Desktop Player", profile.ProfileName);
        Assert.Equal(0.20, profile.BaselineLookaheadSeconds);
        Assert.False(profile.UseCoarseTimelineStabilizer);
    }

    [Theory]
    [InlineData("SearchApp.exe")]
    [InlineData("CitizenPlayer.exe")]
    public void Resolve_ShortBrowserTokenSubstrings_DoNotFalseMatch(string appId)
    {
        var profile = MediaAppTimingProfiles.Resolve(appId);

        Assert.Equal("Default", profile.ProfileName);
        Assert.Equal(0.20, profile.BaselineLookaheadSeconds);
        Assert.False(profile.UseCoarseTimelineStabilizer);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("UnknownCustomPlayer.exe")]
    public void Resolve_NullEmptyOrUnknown_ReturnsDefaultProfile(string? appId)
    {
        var profile = MediaAppTimingProfiles.Resolve(appId);

        Assert.Equal("Default", profile.ProfileName);
        Assert.Equal(0.20, profile.BaselineLookaheadSeconds);
        Assert.False(profile.UseCoarseTimelineStabilizer);
        Assert.Equal(MediaTimelineClock.BufferingStuckThresholdMs, profile.BufferingStuckThresholdMs);
    }

    [Theory]
    [InlineData(1.50, "+1.5s")]
    [InlineData(0.45, "+0.45s")]
    [InlineData(0.20, "+0.2s")]
    [InlineData(0.0, "0.0s")]
    public void FormatBaselineLabel_FormatsCleanly(double seconds, string expected)
    {
        Assert.Equal(expected, MediaAppTimingProfiles.FormatBaselineLabel(seconds));
    }

    [Theory]
    [InlineData("AppleInc.AppleMusicWin_nzyj5cx40ttqa!App", "Apple Music")]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify")]
    [InlineData("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", "Media Player")]
    [InlineData("chrome.exe", "chrome")]
    [InlineData(@"C:\Apps\MusicBee.exe", "MusicBee")]
    [InlineData(@"C:\Apps\my_player.exe", "my_player")]
    public void FormatDisplayName_HandlesStoreAumidsAndWin32Executables(string appId, string expected)
    {
        Assert.Equal(expected, MediaAppTimingProfiles.FormatDisplayName(appId));
    }
}
