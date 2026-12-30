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
    public async Task GetLyricsAsync_PrefersLrcRedWordSyncedYamlAndPersistsWordsInCache()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        var yaml = """
            lines:
            - text: Hello world
              start_ms: 1000
              end_ms: 3000
              words:
              - text: Hello
                start_ms: 1000
                end_ms: 1800
              - text: world
                start_ms: 1800
                end_ms: 3000
            """;

        var handler = new StubHandler(req =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("lrc.red/match.json"))
            {
                return OkJson("""[{"isrc":"VNAB12345678","title":"My Song","artist":"My Artist","duration":180}]""");
            }
            if (uri.Contains("lrc.red/s/VNAB12345678.lyricsfile.yaml"))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(yaml, Encoding.UTF8, "text/plain")
                };
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var http = new HttpClient(handler);
        var service1 = new SyncedLyricsService(settings, _cacheDir, http);

        var first = await service1.GetLyricsAsync("My Song", "My Artist", TimeSpan.FromSeconds(180), CancellationToken.None);

        Assert.True(first.Found);
        Assert.True(first.IsSynced);
        Assert.True(first.IsWordSynced);
        Assert.Equal("lrc.red", first.ProviderName);
        Assert.Equal(2, first.SyncedLines[0].Words!.Count);
        Assert.Equal(TimeSpan.FromMilliseconds(1800), first.SyncedLines[0].Words![0].End);
        int callsAfterFirst = handler.CallCount;

        // Second instance reads full word timing from lyrics-cache-v3 with zero HTTP calls
        var service2 = new SyncedLyricsService(settings, _cacheDir, http);
        var second = await service2.GetLyricsAsync("My Song", "My Artist", TimeSpan.FromSeconds(180), CancellationToken.None);

        Assert.True(second.IsWordSynced);
        Assert.Equal("lrc.red", second.ProviderName);
        Assert.Equal(2, second.SyncedLines[0].Words!.Count);
        Assert.Equal(TimeSpan.FromMilliseconds(1800), second.SyncedLines[0].Words![0].End);
        Assert.Equal(callsAfterFirst, handler.CallCount);
    }

    [Fact]
    public async Task GetLyricsAsync_FetchesFromLrclibLyricsFileThenServesFromDiskCache()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        var json = """{"duration":180,"lyricsfile":"lines:\n- text: Hello world\n  start_ms: 1000\n  end_ms: 3000\n  words:\n  - text: Hello\n    start_ms: 1000\n    end_ms: 1900\n  - text: world\n    start_ms: 1900\n    end_ms: 3000\n","syncedLyrics":"[00:01.00]Hello world","plainLyrics":"Hello world"}""";
        var handler = new StubHandler(req =>
        {
            if (IsKpoeUri(req.RequestUri!.AbsoluteUri) || req.RequestUri!.AbsoluteUri.Contains("lrc.red"))
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            return OkJson(json);
        });
        using var http = new HttpClient(handler);
        var service1 = new SyncedLyricsService(settings, _cacheDir, http);

        var first = await service1.GetLyricsAsync("My Track", "My Artist", TimeSpan.FromSeconds(180), CancellationToken.None);

        Assert.True(first.Found);
        Assert.True(first.IsSynced);
        Assert.True(first.IsWordSynced);
        Assert.Equal("LRCLIB", first.ProviderName);
        Assert.Equal(2, first.SyncedLines[0].Words!.Count);
        int calls = handler.CallCount;

        var service2 = new SyncedLyricsService(settings, _cacheDir, http);
        var second = await service2.GetLyricsAsync("My Track", "My Artist", TimeSpan.FromSeconds(180), CancellationToken.None);

        Assert.True(second.Found);
        Assert.True(second.IsWordSynced);
        Assert.Equal(calls, handler.CallCount);
    }

    [Fact]
    public async Task GetLyricsAsync_StrictDurationGuard_RejectsMismatchedRemixOnAllStages()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        var handler = new StubHandler(req =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("lrclib.net/api/get"))
                return OkJson("""{"duration":240,"syncedLyrics":"[00:01.00]Wrong remix cut"}""");
            if (uri.Contains("lrclib.net/api/search"))
                return OkJson("""[{"trackName":"Track","artistName":"Artist","duration":245,"syncedLyrics":"[00:01.00]Still wrong"}]""");
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var http = new HttpClient(handler);
        var service = new SyncedLyricsService(settings, _cacheDir, http);

        var result = await service.GetLyricsAsync("Track", "Artist", TimeSpan.FromSeconds(180), CancellationToken.None);

        Assert.False(result.Found);
        Assert.True(result.IsDurationMismatch);
    }

    [Fact]
    public async Task GetLyricsAsync_NormalizesAppleMusicArtistWithEmDash()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        string? seenUri = null;
        var handler = new StubHandler(req =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            if (IsKpoeUri(uri) || uri.Contains("lrc.red") || uri.Contains("music.163.com") || uri.Contains("amll-ttml-db"))
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            seenUri = uri;
            return OkJson("""{"duration":160,"syncedLyrics":"[00:02.00]Cần gì nói iu","plainLyrics":"Cần gì nói iu"}""");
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
            if (IsKpoeUri(uri) || uri.Contains("lrc.red") || uri.Contains("/api/get") || uri.Contains("music.163.com") || uri.Contains("amll-ttml-db"))
                return new HttpResponseMessage(HttpStatusCode.NotFound);

            Assert.Contains("/api/search", uri);
            Assert.Contains("Song%20Name", uri);
            Assert.DoesNotContain("Official", uri);
            return OkJson("""[{"trackName":"Song Name","duration":200,"syncedLyrics":"[00:03.00]Found via search","plainLyrics":"Found via search"}]""");
        });
        using var http = new HttpClient(handler);
        var service = new SyncedLyricsService(settings, _cacheDir, http);

        var result = await service.GetLyricsAsync("Song Name (Official MV)", "Artist", TimeSpan.FromSeconds(200), CancellationToken.None);

        Assert.True(result.Found);
        Assert.True(result.IsSynced);
        Assert.Equal("Found via search", result.SyncedLines[0].Text);
    }

    [Fact]
    public async Task GetLyricsAsync_WhenLrclibMisses_FallsBackToNetEase()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        var handler = new StubHandler(req =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("lrc.red") || uri.Contains("lrclib.net"))
                return new HttpResponseMessage(HttpStatusCode.NotFound);

            if (uri.Contains("music.163.com/api/search/get"))
                return OkJson("""{"result":{"songs":[{"id":12345,"name":"Test Song","duration":180000,"artists":[{"name":"Test Artist"}]}]}}""");

            if (uri.Contains("music.163.com/api/song/lyric"))
                return OkJson("""{"lrc":{"lyric":"[00:04.00]From NetEase"}}""");

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var http = new HttpClient(handler);
        var service = new SyncedLyricsService(settings, _cacheDir, http);

        var result = await service.GetLyricsAsync("Test Song", "Test Artist", TimeSpan.FromSeconds(180), CancellationToken.None);

        Assert.True(result.Found);
        Assert.True(result.IsSynced);
        Assert.Equal("From NetEase", result.SyncedLines[0].Text);
        Assert.Equal("NetEase", result.ProviderName);
    }

    [Fact]
    public async Task GetLyricsAsync_Transient503Error_IsNotNegativeCached()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        bool failMode = true;
        var handler = new StubHandler(req =>
        {
            if (IsKpoeUri(req.RequestUri!.AbsoluteUri) || req.RequestUri!.AbsoluteUri.Contains("lrc.red"))
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            if (failMode)
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);

            return OkJson("""{"duration":180,"syncedLyrics":"[00:02.00]Recovered line","plainLyrics":"Recovered line"}""");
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
                return OkJson("""
                    [
                      {"trackName":"Night Sky","artistName":"Wrong Artist","duration":180,"syncedLyrics":"[00:01.00]Wrong artist"},
                      {"trackName":"Night Sky","artistName":"Real Artist","duration":210,"syncedLyrics":"[00:01.00]Wrong duration"},
                      {"trackName":"Night Sky","artistName":"Real Artist","duration":182,"syncedLyrics":"[00:01.00]Exact match"}
                    ]
                    """);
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
            if (IsKpoeUri(uri) || uri.Contains("lrc.red"))
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            if (uri.Contains("lrclib.net"))
                throw new HttpRequestException("Simulated DNS failure");

            if (uri.Contains("music.163.com/api/search/get"))
                return OkJson("""{"code":200,"result":{"songs":[{"id":42,"name":"Fallback Song","duration":200000,"artists":[{"name":"Good Artist"}]}]}}""");

            return OkJson("""{"code":200,"lrc":{"lyric":"[00:02.00]NetEase saved the day"}}""");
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
            if (IsKpoeUri(uri) || uri.Contains("lrc.red"))
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            if (uri.Contains("/api/get"))
                return OkJson("""{"duration":190,"syncedLyrics":null,"plainLyrics":"Line one\nLine two"}""");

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
            if (uri.Contains("lrc.red") || uri.Contains("lrclib.net"))
                return new HttpResponseMessage(HttpStatusCode.NotFound);

            if (uri.Contains("music.163.com/api/search/get"))
            {
                return OkJson(antiBot
                    ? """{"code":-460,"msg":"Cheating"}"""
                    : """{"code":200,"result":{"songs":[{"id":77,"name":"Throttled Song","duration":180000,"artists":[{"name":"Singer"}]}]}}""");
            }

            return OkJson("""{"code":200,"lrc":{"lyric":"[00:01.00]Retry succeeded"}}""");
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
                return OkJson("""[{"trackName":"Very Long Song","artistName":"Artist","duration":180,"syncedLyrics":"[00:01.00]Wrong song"}]""");

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var http = new HttpClient(handler);
        var service = new SyncedLyricsService(settings, _cacheDir, http);

        var result = await service.GetLyricsAsync("V", "Artist", TimeSpan.FromSeconds(180), CancellationToken.None);

        Assert.False(result.Found);
    }

    [Fact]
    public async Task GetLyricsAsync_LrcRedStripsFeatMatchesNfdAndFallsBackToSearchJsonAndSecondIsrc()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        string nfdTitle = "Hãy Trao Cho Anh".Normalize(NormalizationForm.FormD);
        var yaml = """
            lines:
            - text: Hãy trao cho anh
              start_ms: 1000
              end_ms: 3000
              words:
              - text: Hãy
                start_ms: 1000
                end_ms: 1500
              - text: trao
                start_ms: 1500
                end_ms: 2000
              - text: cho
                start_ms: 2000
                end_ms: 2500
              - text: anh
                start_ms: 2500
                end_ms: 3000
            """;

        var handler = new StubHandler(req =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("lrc.red/match.json"))
            {
                // Ensure feat. was stripped and irrelevant hit forces search.json fallback
                Assert.DoesNotContain("Snoop", uri);
                return OkJson("""{"hits":[{"isrc":"XX0000000000","title":"Completely Different Song","artist":"Someone","duration":245}]}""");
            }
            if (uri.Contains("lrc.red/search.json"))
            {
                return OkJson("""
                    {"hits":[
                      {"isrc":"VN1111111111","title":"Hãy Trao Cho Anh","artist":"Sơn Tùng M-TP","duration":245,"wordSynced":true},
                      {"isrc":"VN2222222222","title":"Hãy Trao Cho Anh","artist":"Other Collab","duration":246,"wordSynced":true}
                    ]}
                    """);
            }
            if (uri.Contains("VN1111111111"))
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            if (uri.Contains("VN2222222222.lyricsfile.yaml"))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(yaml, Encoding.UTF8, "text/plain")
                };
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var http = new HttpClient(handler);
        var service = new SyncedLyricsService(settings, _cacheDir, http);

        var result = await service.GetLyricsAsync(
            $"{nfdTitle} (feat. Snoop Dogg)",
            "Sơn Tùng M-TP, Snoop Dogg",
            TimeSpan.FromSeconds(245),
            CancellationToken.None);

        Assert.True(result.Found);
        Assert.True(result.IsWordSynced);
        Assert.Equal("lrc.red", result.ProviderName);
    }

    [Fact]
    public async Task GetLyricsAsync_StructuredLrclibSearchRejectsMismatchedTitle()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        var handler = new StubHandler(req =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("lrclib.net/api/search?track_name="))
                return OkJson("""[{"trackName":"Unrelated Anthem","artistName":"Artist","duration":180,"syncedLyrics":"[00:01.00]Wrong"}]""");
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var http = new HttpClient(handler);
        var service = new SyncedLyricsService(settings, _cacheDir, http);

        var result = await service.GetLyricsAsync("Target Song", "Artist", TimeSpan.FromSeconds(180), CancellationToken.None);
        Assert.False(result.Found);
    }

    [Fact]
    public async Task GetLyricsAsync_UsesAmllTtmlDbAfterNetEaseSongIdMatch()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        const string ttml = """
            <tt xmlns="http://www.w3.org/ns/ttml">
              <body><div>
                <p begin="00:01.000" end="00:03.000"><span begin="00:01.000" end="00:02.000">Hello</span> <span begin="00:02.000" end="00:03.000">AMLL</span></p>
              </div></body>
            </tt>
            """;

        var handler = new StubHandler(req =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("lrc.red") || uri.Contains("lrclib.net"))
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            if (uri.Contains("music.163.com/api/search/get"))
                return OkJson("""{"code":200,"result":{"songs":[{"id":777888,"name":"Star Song","duration":200000,"artists":[{"name":"Star Artist"}]}]}}""");
            if (uri.Contains("amll-ttml-db@main/ncm-lyrics/777888.ttml"))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(ttml, Encoding.UTF8, "application/xml")
                };
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var http = new HttpClient(handler);
        var service = new SyncedLyricsService(settings, _cacheDir, http);

        var result = await service.GetLyricsAsync("Star Song", "Star Artist", TimeSpan.FromSeconds(200), CancellationToken.None);

        Assert.True(result.Found);
        Assert.True(result.IsWordSynced);
        Assert.Equal("AMLL", result.ProviderName);
        Assert.Equal(2, result.SyncedLines[0].Words!.Count);
    }

    [Fact]
    public async Task GetLyricsAsync_LrclibSearchUnrelatedDifferentDuration_ReturnsNotFoundNotDurationMismatch()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        var handler = new StubHandler(req =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("lrclib.net/api/search"))
            {
                return OkJson("""[{"trackName":"Completely Different Track","artistName":"Other Artist","duration":300,"syncedLyrics":"[00:01.00]Unrelated"}]""");
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var http = new HttpClient(handler);
        var service = new SyncedLyricsService(settings, _cacheDir, http);

        var result = await service.GetLyricsAsync("My Rare Song", "My Artist", TimeSpan.FromSeconds(180), CancellationToken.None);

        Assert.False(result.Found);
        Assert.False(result.IsDurationMismatch);
    }

    [Fact]
    public async Task GetLyricsAsync_LrclibLineSyncedHit_UpgradesToAmllWordSyncWhenAvailable()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        const string ttml = """
            <tt xmlns="http://www.w3.org/ns/ttml">
              <body><div>
                <p begin="00:01.000" end="00:03.000"><span begin="00:01.000" end="00:02.000">Word</span> <span begin="00:02.000" end="00:03.000">upgrade</span></p>
              </div></body>
            </tt>
            """;

        var handler = new StubHandler(req =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("lrclib.net/api/get"))
                return OkJson("""{"duration":200,"syncedLyrics":"[00:01.00]Word upgrade","plainLyrics":"Word upgrade"}""");
            if (uri.Contains("music.163.com/api/search/get"))
                return OkJson("""{"code":200,"result":{"songs":[{"id":999111,"name":"Upgrade Song","duration":200000,"artists":[{"name":"Upgrade Artist"}]}]}}""");
            if (uri.Contains("amll-ttml-db@main/ncm-lyrics/999111.ttml"))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(ttml, Encoding.UTF8, "application/xml")
                };
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var http = new HttpClient(handler);
        var service = new SyncedLyricsService(settings, _cacheDir, http);

        var result = await service.GetLyricsAsync("Upgrade Song", "Upgrade Artist", TimeSpan.FromSeconds(200), CancellationToken.None);

        Assert.True(result.Found);
        Assert.True(result.IsWordSynced);
        Assert.Equal("AMLL", result.ProviderName);
    }

    [Fact]
    public async Task GetLyricsAsync_LrclibLineSyncedHit_SkipsNetEaseLineFallbackWhenAmll404()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        bool hitNetEaseLyric = false;
        var handler = new StubHandler(req =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("lrclib.net/api/get"))
                return OkJson("""{"duration":200,"syncedLyrics":"[00:01.00]Line synced from LRCLIB","plainLyrics":"Line synced from LRCLIB"}""");
            if (uri.Contains("music.163.com/api/search/get"))
                return OkJson("""{"code":200,"result":{"songs":[{"id":999222,"name":"Line Song","duration":200000,"artists":[{"name":"Line Artist"}]}]}}""");
            if (uri.Contains("music.163.com/api/song/lyric"))
            {
                hitNetEaseLyric = true;
                return OkJson("""{"lrc":{"lyric":"[00:01.00]From NetEase"}}""");
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var http = new HttpClient(handler);
        var service = new SyncedLyricsService(settings, _cacheDir, http);

        var result = await service.GetLyricsAsync("Line Song", "Line Artist", TimeSpan.FromSeconds(200), CancellationToken.None);

        Assert.True(result.Found);
        Assert.True(result.IsSynced);
        Assert.Equal("LRCLIB", result.ProviderName);
        Assert.False(hitNetEaseLyric);
    }

    [Fact]
    public async Task GetLyricsAsync_KpoeAppleWordSynced_ReturnsImmediatelyWithoutCallingLrcRed()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        bool calledLrcRedOrLrclib = false;
        const string kpoeJson = """
            {
              "type": "Word",
              "metadata": { "source": "apple", "title": "My Song", "artist": "My Artist", "duration": 180 },
              "lyrics": [
                {
                  "time": 1000,
                  "duration": 1500,
                  "text": "Hello world",
                  "syllabus": [
                    { "text": "Hello", "time": 1000, "duration": 700 },
                    { "text": "world", "time": 1700, "duration": 800 }
                  ]
                }
              ]
            }
            """;
        var handler = new StubHandler(req =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("lyricsplus.binimum.org/v2/lyrics/get"))
                return OkJson(kpoeJson);
            if (uri.Contains("lrc.red") || uri.Contains("lrclib.net"))
                calledLrcRedOrLrclib = true;
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var http = new HttpClient(handler);
        var service = new SyncedLyricsService(settings, _cacheDir, http);

        var result = await service.GetLyricsAsync("My Song", "My Artist", TimeSpan.FromSeconds(180), CancellationToken.None);

        Assert.True(result.Found);
        Assert.True(result.IsWordSynced);
        Assert.Equal("Apple Music", result.ProviderName);
        Assert.False(calledLrcRedOrLrclib);
    }

    [Fact]
    public async Task GetLyricsAsync_KpoePrimaryMirrorFails_FallsBackToSecondMirror()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        const string kpoeJson = """
            {
              "type": "Word",
              "metadata": { "source": "musixmatch", "title": "Mirror Song", "artist": "Artist", "duration": 180 },
              "lyrics": [
                {
                  "time": 1000,
                  "duration": 1200,
                  "text": "From mirror",
                  "syllabus": [
                    { "text": "From", "time": 1000, "duration": 500 },
                    { "text": "mirror", "time": 1500, "duration": 700 }
                  ]
                }
              ]
            }
            """;
        var handler = new StubHandler(req =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("lyricsplus.binimum.org"))
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            if (IsKpoeUri(uri))
                return OkJson(kpoeJson);
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var http = new HttpClient(handler);
        var service = new SyncedLyricsService(settings, _cacheDir, http);

        var result = await service.GetLyricsAsync("Mirror Song", "Artist", TimeSpan.FromSeconds(180), CancellationToken.None);

        Assert.True(result.Found);
        Assert.True(result.IsWordSynced);
        Assert.Equal("Musixmatch", result.ProviderName);
    }

    [Fact]
    public async Task GetLyricsAsync_KpoeEmptyOrMismatchedMetadata_FallsThroughToNextMirrorAndLrcRed()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        var yaml = """
            lines:
            - text: Real lyrics
              start_ms: 1000
              end_ms: 2500
              words:
              - text: Real
                start_ms: 1000
                end_ms: 1700
              - text: lyrics
                start_ms: 1700
                end_ms: 2500
            """;
        var handler = new StubHandler(req =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("lyricsplus.binimum.org"))
                return OkJson("""{"lyrics":[]}""");
            if (IsKpoeUri(uri))
                return OkJson("""{"type":"Word","metadata":{"source":"apple","title":"Wrong Track","artist":"Other","duration":180},"lyrics":[{"time":1000,"duration":1000,"text":"Wrong","syllabus":[{"text":"Wrong","time":1000,"duration":1000}]}]}""");
            if (uri.Contains("lrc.red/match.json"))
                return OkJson("""[{"isrc":"VNAB99999999","title":"Target Track","artist":"Real Artist","duration":180}]""");
            if (uri.Contains("lrc.red/s/VNAB99999999.lyricsfile.yaml"))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(yaml, Encoding.UTF8, "text/plain") };
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var http = new HttpClient(handler);
        var service = new SyncedLyricsService(settings, _cacheDir, http);

        var result = await service.GetLyricsAsync("Target Track", "Real Artist", TimeSpan.FromSeconds(180), CancellationToken.None);

        Assert.True(result.Found);
        Assert.Equal("lrc.red", result.ProviderName);
        Assert.Equal("Real lyrics", result.SyncedLines[0].Text);
    }

    [Fact]
    public async Task GetLyricsAsync_KpoeMissingDuration_CapsAtQuality2AndRejectsLongLastLine()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        var yaml = """
            lines:
            - text: Verified word
              start_ms: 1000
              end_ms: 2000
              words:
              - text: Verified
                start_ms: 1000
                end_ms: 1500
              - text: word
                start_ms: 1500
                end_ms: 2000
            """;

        var handlerA = new StubHandler(req =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("lyricsplus.binimum.org"))
                return OkJson("""{"type":"Word","metadata":{"source":"apple","title":"Cap Song","artist":"Artist"},"lyrics":[{"time":1000,"duration":1000,"text":"Unverified word","syllabus":[{"text":"Unverified","time":1000,"duration":500},{"text":"word","time":1500,"duration":500}]}]}""");
            if (uri.Contains("lrc.red/match.json"))
                return OkJson("""[{"isrc":"VNAB11112222","title":"Cap Song","artist":"Artist","duration":180}]""");
            if (uri.Contains("lrc.red/s/VNAB11112222.lyricsfile.yaml"))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(yaml, Encoding.UTF8, "text/plain") };
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var httpA = new HttpClient(handlerA);
        var serviceA = new SyncedLyricsService(settings, _cacheDir, httpA);
        var resA = await serviceA.GetLyricsAsync("Cap Song", "Artist", TimeSpan.FromSeconds(180), CancellationToken.None);
        Assert.True(resA.Found);
        Assert.Equal("lrc.red", resA.ProviderName);

        var handlerB = new StubHandler(req =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("lyricsplus.binimum.org"))
                return OkJson("""{"type":"Word","metadata":{"source":"apple","title":"Too Long","artist":"Artist"},"lyrics":[{"time":190000,"duration":2000,"text":"Way past end","syllabus":[{"text":"Way","time":190000,"duration":1000},{"text":"end","time":191000,"duration":1000}]}]}""");
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var httpB = new HttpClient(handlerB);
        var serviceB = new SyncedLyricsService(settings, _cacheDir, httpB);
        var resB = await serviceB.GetLyricsAsync("Too Long", "Artist", TimeSpan.FromSeconds(180), CancellationToken.None);
        Assert.False(resB.Found);
        Assert.True(resB.IsDurationMismatch);
    }

    [Fact]
    public async Task GetLyricsAsync_DurationDiff6Seconds_RejectedUnderTight5SecondTolerance()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        var handler = new StubHandler(req =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("lrclib.net/api/get"))
                return OkJson("""{"duration":186,"syncedLyrics":"[00:01.00]Six seconds off"}""");
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var http = new HttpClient(handler);
        var service = new SyncedLyricsService(settings, _cacheDir, http);

        var result = await service.GetLyricsAsync("Tight Song", "Artist", TimeSpan.FromSeconds(180), CancellationToken.None);

        Assert.False(result.Found);
        Assert.True(result.IsDurationMismatch);
    }

    [Fact]
    public async Task GetLyricsAsync_KpoeValidWordSyncedQuality2_DoesNotQueryAdditionalMirrors()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        int kpoeCalls = 0;
        var handler = new StubHandler(req =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            if (IsKpoeUri(uri))
            {
                kpoeCalls++;
                if (uri.Contains("lyricsplus.binimum.org"))
                    return OkJson("""{"type":"Word","metadata":{"source":"apple","title":"One Mirror","artist":"Artist"},"lyrics":[{"time":1000,"duration":1000,"text":"Valid Q2","syllabus":[{"text":"Valid","time":1000,"duration":500},{"text":"Q2","time":1500,"duration":500}]}]}""");
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var http = new HttpClient(handler);
        var service = new SyncedLyricsService(settings, _cacheDir, http);

        var result = await service.GetLyricsAsync("One Mirror", "Artist", TimeSpan.FromSeconds(180), CancellationToken.None);

        Assert.True(result.Found);
        Assert.True(result.IsWordSynced);
        Assert.Equal("Apple Music", result.ProviderName);
        Assert.Equal(1, kpoeCalls);
    }

    [Fact]
    public async Task GetLyricsAsync_KpoeTimeoutAfterValidQuality2Hit_PreservesBestCandidate()
    {
        var settings = new AppSettings { LyricsSyncEnabled = true };
        var handler = new AsyncStubHandler(async (req, ct) =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("lyricsplus.binimum.org"))
                return OkJson("""{"type":"Line","metadata":{"source":"apple","title":"Keep Me","artist":"Artist"},"lyrics":[{"time":1000,"duration":1000,"text":"Valid Q2 line"}]}""");
            if (IsKpoeUri(uri))
            {
                await Task.Delay(TimeSpan.FromSeconds(10), ct);
                return new HttpResponseMessage(HttpStatusCode.RequestTimeout);
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var http = new HttpClient(handler);
        var service = new SyncedLyricsService(settings, _cacheDir, http);

        var result = await service.GetLyricsAsync("Keep Me", "Artist", TimeSpan.FromSeconds(180), CancellationToken.None);

        Assert.True(result.Found);
        Assert.False(result.IsWordSynced);
        Assert.Equal("Apple Music", result.ProviderName);
    }

    private static bool IsKpoeUri(string uri) =>
        uri.Contains("lyricsplus", StringComparison.OrdinalIgnoreCase) ||
        uri.Contains("lyrics-plus-backend", StringComparison.OrdinalIgnoreCase);

    private static HttpResponseMessage OkJson(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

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

    private sealed class AsyncStubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }
}
