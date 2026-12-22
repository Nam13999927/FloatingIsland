using System.Net;
using System.Text;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Media;

namespace FloatingIsland.Tests.Media;

public sealed class SyncedLyricsServiceTests : IDisposable
{
    private readonly string _cacheDir;

    public SyncedLyricsServiceTests()
    {
        _cacheDir = Path.Combine(Path.GetTempPath(), $"fi-lyrics-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_cacheDir);
    }

    [Fact]
    public async Task GetLyricsAsync_WhenDisabledInSettings_MakesNoHttpCallAndReturnsNotFound()
    {
        var settings = new AppSettings { LyricsSyncEnabled = false };
        var handler = new StubHandler(_ => throw new InvalidOperationException("HTTP should not be called"));
        using var http = new HttpClient(handler);
        var service = new SyncedLyricsService(settings, _cacheDir, http);

        var result = await service.GetLyricsAsync("Song", "Artist", TimeSpan.FromMinutes(3), CancellationToken.None);

        Assert.False(result.Found);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task GetLyricsAsync_FetchesFromLrclibThenServesFromDiskCache()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        var json = """{"syncedLyrics":"[00:01.00]Hello\n[00:05.00]World","plainLyrics":"Hello\nWorld"}""";
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });
        using var http = new HttpClient(handler);
        var service1 = new SyncedLyricsService(settings, _cacheDir, http);

        var first = await service1.GetLyricsAsync("My Track", "My Artist", TimeSpan.FromSeconds(180), CancellationToken.None);

        Assert.True(first.Found);
        Assert.True(first.IsSynced);
        Assert.Equal(2, first.SyncedLines.Count);
        Assert.Equal(1, handler.CallCount);

        var service2 = new SyncedLyricsService(settings, _cacheDir, http);
        var second = await service2.GetLyricsAsync("My Track", "My Artist", TimeSpan.FromSeconds(180), CancellationToken.None);

        Assert.True(second.Found);
        Assert.True(second.IsSynced);
        Assert.Equal(2, second.SyncedLines.Count);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task GetLyricsAsync_NormalizesAppleMusicArtistWithEmDash()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        string? seenUri = null;
        var handler = new StubHandler(req =>
        {
            seenUri = req.RequestUri!.AbsoluteUri;
            var body = """{"syncedLyrics":"[00:02.00]Cần gì nói iu","plainLyrics":"Cần gì nói iu"}""";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
        });
        using var http = new HttpClient(handler);
        var service = new SyncedLyricsService(settings, _cacheDir, http);

        var result = await service.GetLyricsAsync(
            "CẦN GÌ NÓI IU",
            "Wxrdie — CẦN GÌ NÓI IU - Single",
            TimeSpan.FromSeconds(160),
            CancellationToken.None);

        Assert.True(result.Found);
        Assert.True(result.IsSynced);
        Assert.NotNull(seenUri);
        Assert.Contains("artist_name=Wxrdie", seenUri);
        Assert.DoesNotContain("Single", seenUri);
    }

    [Fact]
    public async Task GetLyricsAsync_404FallsBackToSearchWithCleanedTitle()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        var handler = new StubHandler(req =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("/api/get"))
                return new HttpResponseMessage(HttpStatusCode.NotFound);

            Assert.Contains("/api/search", uri);
            Assert.Contains("Song%20Name", uri);
            Assert.DoesNotContain("Official", uri);
            var body = """[{"trackName":"Song Name","duration":200,"syncedLyrics":"[00:03.00]Found via search","plainLyrics":"Found via search"}]""";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
        });
        using var http = new HttpClient(handler);
        var service = new SyncedLyricsService(settings, _cacheDir, http);

        var result = await service.GetLyricsAsync("Song Name (Official MV)", "Artist", TimeSpan.FromSeconds(200), CancellationToken.None);

        Assert.True(result.Found);
        Assert.True(result.IsSynced);
        Assert.Equal("Found via search", result.SyncedLines[0].Text);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task GetLyricsAsync_WhenLrclibMisses_FallsBackToNetEase()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        var handler = new StubHandler(req =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("lrclib.net"))
                return new HttpResponseMessage(HttpStatusCode.NotFound);

            if (uri.Contains("music.163.com/api/search/get"))
            {
                var body = """{"result":{"songs":[{"id":12345,"name":"Test Song","duration":180000,"artists":[{"name":"Test Artist"}]}]}}""";
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                };
            }

            if (uri.Contains("music.163.com/api/song/lyric"))
            {
                var body = """{"lrc":{"lyric":"[00:04.00]From NetEase"}}""";
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var http = new HttpClient(handler);
        var service = new SyncedLyricsService(settings, _cacheDir, http);

        var result = await service.GetLyricsAsync("Test Song", "Test Artist", TimeSpan.FromSeconds(180), CancellationToken.None);

        Assert.True(result.Found);
        Assert.True(result.IsSynced);
        Assert.Equal("From NetEase", result.SyncedLines[0].Text);
    }

    [Fact]
    public async Task GetLyricsAsync_Transient503Error_IsNotNegativeCached()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        bool failMode = true;
        var handler = new StubHandler(_ =>
        {
            if (failMode)
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);

            var body = """{"syncedLyrics":"[00:02.00]Recovered line","plainLyrics":"Recovered line"}""";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
        });
        using var http = new HttpClient(handler);
        var service = new SyncedLyricsService(settings, _cacheDir, http);

        var first = await service.GetLyricsAsync("Flaky Track", "Artist", TimeSpan.FromSeconds(180), CancellationToken.None);
        Assert.False(first.Found);

        failMode = false;
        var second = await service.GetLyricsAsync("Flaky Track", "Artist", TimeSpan.FromSeconds(180), CancellationToken.None);
        Assert.True(second.Found);
        Assert.Equal("Recovered line", second.SyncedLines[0].Text);
    }

    [Fact]
    public async Task GetLyricsAsync_FreeTextSearchFiltersWrongArtistAndOutOfRangeDuration()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        var handler = new StubHandler(req =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("/api/search?q="))
            {
                var body = """
                    [
                      {"trackName":"Night Sky","artistName":"Wrong Artist","duration":180,"syncedLyrics":"[00:01.00]Wrong artist"},
                      {"trackName":"Night Sky","artistName":"Real Artist","duration":210,"syncedLyrics":"[00:01.00]Wrong duration"},
                      {"trackName":"Night Sky","artistName":"Real Artist","duration":182,"syncedLyrics":"[00:01.00]Exact match"}
                    ]
                    """;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var http = new HttpClient(handler);
        var service = new SyncedLyricsService(settings, _cacheDir, http);

        var result = await service.GetLyricsAsync("Night Sky", "Real Artist", TimeSpan.FromSeconds(180), CancellationToken.None);

        Assert.True(result.Found);
        Assert.True(result.IsSynced);
        Assert.Equal("Exact match", result.SyncedLines[0].Text);
    }

    [Fact]
    public async Task GetLyricsAsync_WhenLrclibThrowsNetworkError_FallsBackToNetEase()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        var handler = new StubHandler(req =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("lrclib.net"))
                throw new HttpRequestException("Simulated DNS failure");

            if (uri.Contains("music.163.com/api/search/get"))
            {
                var body = """{"code":200,"result":{"songs":[{"id":42,"name":"Fallback Song","duration":200000,"artists":[{"name":"Good Artist"}]}]}}""";
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                };
            }

            var lyricBody = """{"code":200,"lrc":{"lyric":"[00:02.00]NetEase saved the day"}}""";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(lyricBody, Encoding.UTF8, "application/json")
            };
        });
        using var http = new HttpClient(handler);
        var service = new SyncedLyricsService(settings, _cacheDir, http);

        var result = await service.GetLyricsAsync("Fallback Song", "Good Artist", TimeSpan.FromSeconds(200), CancellationToken.None);

        Assert.True(result.Found);
        Assert.True(result.IsSynced);
        Assert.Equal("NetEase saved the day", result.SyncedLines[0].Text);
    }

    [Fact]
    public async Task GetLyricsAsync_WhenExactReturnsPlainAndLaterStagesFail_PreservesPlainLyrics()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        var handler = new StubHandler(req =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("/api/get"))
            {
                var body = """{"syncedLyrics":null,"plainLyrics":"Line one\nLine two"}""";
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                };
            }

            throw new HttpRequestException("Upstream down");
        });
        using var http = new HttpClient(handler);
        var service = new SyncedLyricsService(settings, _cacheDir, http);

        var result = await service.GetLyricsAsync("Plain Track", "Artist", TimeSpan.FromSeconds(190), CancellationToken.None);

        Assert.True(result.Found);
        Assert.False(result.IsSynced);
        Assert.Equal("Line one\nLine two", result.PlainLyrics);
    }

    [Fact]
    public async Task GetLyricsAsync_NetEaseAntiBotCode_IsNotNegativeCached()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        bool antiBot = true;
        var handler = new StubHandler(req =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("lrclib.net"))
                return new HttpResponseMessage(HttpStatusCode.NotFound);

            if (uri.Contains("music.163.com/api/search/get"))
            {
                var body = antiBot
                    ? """{"code":-460,"msg":"Cheating"}"""
                    : """{"code":200,"result":{"songs":[{"id":77,"name":"Throttled Song","duration":180000,"artists":[{"name":"Singer"}]}]}}""";
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                };
            }

            var lyricBody = """{"code":200,"lrc":{"lyric":"[00:01.00]Retry succeeded"}}""";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(lyricBody, Encoding.UTF8, "application/json")
            };
        });
        using var http = new HttpClient(handler);
        var service = new SyncedLyricsService(settings, _cacheDir, http);

        var first = await service.GetLyricsAsync("Throttled Song", "Singer", TimeSpan.FromSeconds(180), CancellationToken.None);
        Assert.False(first.Found);

        antiBot = false;
        var second = await service.GetLyricsAsync("Throttled Song", "Singer", TimeSpan.FromSeconds(180), CancellationToken.None);
        Assert.True(second.Found);
        Assert.Equal("Retry succeeded", second.SyncedLines[0].Text);
    }

    [Fact]
    public async Task GetLyricsAsync_OneCharTitleDoesNotSubstringMatchLongerTitle()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        var handler = new StubHandler(req =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("/api/search?q="))
            {
                var body = """[{"trackName":"Very Long Song","artistName":"Artist","duration":180,"syncedLyrics":"[00:01.00]Wrong song"}]""";
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var http = new HttpClient(handler);
        var service = new SyncedLyricsService(settings, _cacheDir, http);

        var result = await service.GetLyricsAsync("V", "Artist", TimeSpan.FromSeconds(180), CancellationToken.None);

        Assert.False(result.Found);
    }

    public void Dispose()
    {
        if (Directory.Exists(_cacheDir))
            Directory.Delete(_cacheDir, recursive: true);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(responder(request));
        }
    }
}
