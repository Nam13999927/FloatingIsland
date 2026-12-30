using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FloatingIsland.Core.Config;

namespace FloatingIsland.Core.Media;

public sealed record LyricsResult(
    IReadOnlyList<LyricLine> SyncedLines,
    string? PlainLyrics,
    bool IsSynced,
    bool Found,
    bool IsWordSynced = false,
    string ProviderName = "",
    bool IsDurationMismatch = false)
{
    public static LyricsResult NotFound { get; } = new(Array.Empty<LyricLine>(), null, false, false);
    public static LyricsResult DurationMismatch { get; } = new(Array.Empty<LyricLine>(), null, false, false, false, string.Empty, true);
}

public sealed class SyncedLyricsService : IDisposable
{
    private const string LrcRedUserAgent = "FloatingIsland/2.0 (+https://github.com/FloatingIsland)";
    private static readonly TimeSpan StageTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan KpoeStageTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan KpoeServerTimeout = TimeSpan.FromSeconds(2.5);
    private static readonly TimeSpan NegativeCacheTtl = TimeSpan.FromHours(24);
    private const double DurationMatchToleranceSeconds = 5.0;
    private const double TightWordDurationSeconds = 3.5;
    private const string KpoeSourceOrder = "apple,lyricsplus,musixmatch,spotify,qq,deezer,musixmatch-word";
    private static readonly string[] KpoeServers =
    [
        "https://lyricsplus.binimum.org",
        "https://lyricsplus-seven.vercel.app",
        "https://lyricsplus.prjktla.workers.dev",
        "https://lyrics-plus-backend.vercel.app"
    ];

    private readonly AppSettings _settings;
    private readonly string _cacheDir;
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    public SyncedLyricsService(AppSettings settings, string? cacheDir = null, HttpClient? httpClient = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _cacheDir = cacheDir ?? Path.Combine(SettingsStore.GetDefaultAppDataDir(), "lyrics-cache-v5");
        if (httpClient is not null)
        {
            _http = httpClient;
            _ownsHttp = false;
        }
        else
        {
            _http = new HttpClient();
            _http.DefaultRequestHeaders.UserAgent.ParseAdd(LrcRedUserAgent);
            _ownsHttp = true;
        }
    }

    public async Task<LyricsResult> GetLyricsAsync(
        string title,
        string artist,
        TimeSpan duration,
        CancellationToken ct,
        string? album = null)
    {
        if (!_settings.LyricsSyncEnabled || string.IsNullOrWhiteSpace(title))
            return LyricsResult.NotFound;

        var meta = MediaMetadataNormalizer.Normalize(title, artist, album, null);
        var lookupTitle = string.IsNullOrWhiteSpace(meta.CleanTitle) ? meta.DisplayTitle : meta.CleanTitle;
        var lookupArtist = meta.CleanArtist;
        var lookupAlbum = (album ?? string.Empty).Trim();

        var cachePath = GetCacheFilePath(lookupTitle, lookupArtist, duration);
        var cached = TryReadCache(cachePath);
        if (cached is not null)
            return cached;

        LyricsCandidate? best = null;
        bool allDefinitive = true;
        bool sawDurationMismatch = false;

        void Consider(StageOutcome outcome)
        {
            allDefinitive &= outcome.Definitive;
            sawDurationMismatch |= outcome.SawDurationMismatch;
            if (outcome.Candidate is not { } cand)
                return;
            if (best is null || cand.Quality > best.Quality ||
                (cand.Quality == best.Quality && cand.Score > best.Score))
            {
                best = cand;
            }
        }

        try
        {
            // 0. KPoe / LyricsPlus (public multi-mirror Apple/Musixmatch/QQ word-level sync)
            Consider(await RunStageAsync(
                token => FetchKpoeAsync(lookupTitle, lookupArtist, lookupAlbum, duration, token, ct), ct, KpoeStageTimeout).ConfigureAwait(false));
            if (best is { Quality: >= 3 })
            {
                WriteCache(cachePath, best.Result);
                return best.Result;
            }

            // 1. lrc.red (ISRC -> lyricsfile.yaml word-level, fallback .lrc)
            Consider(await RunStageAsync(
                token => FetchLrcRedAsync(lookupTitle, lookupArtist, lookupAlbum, duration, token), ct).ConfigureAwait(false));
            if (best is { Quality: >= 3 })
            {
                WriteCache(cachePath, best.Result);
                return best.Result;
            }

            // 2. LRCLIB Exact (checks lyricsfile YAML first, then syncedLyrics, with strict duration guard)
            Consider(await RunStageAsync(
                token => FetchLrclibExactAsync(meta.DisplayTitle, lookupArtist, duration, token), ct).ConfigureAwait(false));
            if (best is { Quality: >= 3 })
            {
                WriteCache(cachePath, best.Result);
                return best.Result;
            }

            // 3. LRCLIB Structured Search (strict <= 5s duration guard)
            Consider(await RunStageAsync(
                token => FetchLrclibSearchAsync(lookupTitle, lookupArtist, duration, freeText: false, token), ct).ConfigureAwait(false));
            if (best is { Quality: >= 3 })
            {
                WriteCache(cachePath, best.Result);
                return best.Result;
            }

            // 4. LRCLIB Free-Text Search (strict title/artist + <= 5s duration guard)
            if (best is null || !best.Result.IsSynced)
            {
                Consider(await RunStageAsync(
                    token => FetchLrclibSearchAsync(lookupTitle, lookupArtist, duration, freeText: true, token), ct).ConfigureAwait(false));
                if (best is { Quality: >= 3 })
                {
                    WriteCache(cachePath, best.Result);
                    return best.Result;
                }
            }

            // 5. AMLL TTML DB (word-synced upgrade) + NetEase Cloud Music Fallback (line-level LRC, strict <= 5s duration guard)
            if (best is null || !best.Result.IsWordSynced)
            {
                bool skipLineFallback = best is { Result.IsSynced: true };
                Consider(await RunStageAsync(
                    token => FetchNetEaseFallbackAsync(lookupTitle, lookupArtist, duration, skipLineFallback, token), ct).ConfigureAwait(false));
            }

            var finalResult = best?.Result
                ?? (sawDurationMismatch ? LyricsResult.DurationMismatch : LyricsResult.NotFound);

            if (finalResult.Found || allDefinitive)
                WriteCache(cachePath, finalResult);
            return finalResult;
        }
        catch (OperationCanceledException)
        {
            return best?.Result ?? LyricsResult.NotFound;
        }
    }

    private static async Task<StageOutcome> RunStageAsync(
        Func<CancellationToken, Task<StageOutcome>> stage,
        CancellationToken callerCt,
        TimeSpan? timeoutOverride = null)
    {
        callerCt.ThrowIfCancellationRequested();
        using var stageCts = CancellationTokenSource.CreateLinkedTokenSource(callerCt);
        stageCts.CancelAfter(timeoutOverride ?? StageTimeout);
        try
        {
            return await stage(stageCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (callerCt.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return new StageOutcome(null, Definitive: false, SawDurationMismatch: false);
        }
    }

    private async Task<StageOutcome> FetchKpoeAsync(
        string cleanedTitle,
        string artist,
        string album,
        TimeSpan duration,
        CancellationToken ct,
        CancellationToken callerCt)
    {
        if (string.IsNullOrWhiteSpace(cleanedTitle))
            return StageOutcome.EmptyDefinitive;

        string lookupTitle = MediaMetadataNormalizer.CleanLookupTitle(cleanedTitle);
        if (string.IsNullOrWhiteSpace(lookupTitle))
            lookupTitle = cleanedTitle;
        string primaryArtist = MediaMetadataNormalizer.ExtractPrimaryArtist(artist);
        string lookupAlbum = album.Trim();
        if (lookupAlbum.EndsWith(" - Single", StringComparison.OrdinalIgnoreCase) ||
            lookupAlbum.EndsWith(" - EP", StringComparison.OrdinalIgnoreCase))
        {
            lookupAlbum = string.Empty;
        }

        bool checkDuration = duration.TotalSeconds >= 10;
        double targetSec = duration.TotalSeconds;

        var qs = new StringBuilder("/v2/lyrics/get?title=");
        qs.Append(Uri.EscapeDataString(lookupTitle.Trim()));
        if (!string.IsNullOrWhiteSpace(primaryArtist))
        {
            qs.Append("&artist=");
            qs.Append(Uri.EscapeDataString(primaryArtist.Trim()));
        }
        if (!string.IsNullOrWhiteSpace(lookupAlbum))
        {
            qs.Append("&album=");
            qs.Append(Uri.EscapeDataString(lookupAlbum));
        }
        if (checkDuration)
        {
            qs.Append("&duration=");
            qs.Append((int)Math.Round(targetSec));
        }
        qs.Append("&source=");
        qs.Append(Uri.EscapeDataString(KpoeSourceOrder));
        string pathAndQuery = qs.ToString();

        LyricsCandidate? best = null;
        bool sawMismatch = false;
        bool sawTransientError = false;

        for (int i = 0; i < KpoeServers.Length; i++)
        {
            callerCt.ThrowIfCancellationRequested();
            if (ct.IsCancellationRequested)
            {
                sawTransientError = true;
                break;
            }
            string url = KpoeServers[i] + pathAndQuery;
            using var mirrorCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            mirrorCts.CancelAfter(KpoeServerTimeout);
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.TryAddWithoutValidation("User-Agent", LrcRedUserAgent);
                using var resp = await _http.SendAsync(req, mirrorCts.Token).ConfigureAwait(false);
                if (resp.StatusCode == HttpStatusCode.NotFound)
                    continue;
                if (!resp.IsSuccessStatusCode)
                {
                    sawTransientError = true;
                    continue;
                }

                var json = await resp.Content.ReadAsStringAsync(mirrorCts.Token).ConfigureAwait(false);
                var parsed = KpoeLyricsParser.Parse(json);
                if (parsed is null || parsed.Lines.Count == 0)
                    continue;

                if (!string.IsNullOrWhiteSpace(parsed.Title) &&
                    !IsLooseTitleMatch(lookupTitle, parsed.Title) &&
                    !IsLooseTitleMatch(cleanedTitle, parsed.Title))
                {
                    continue;
                }

                bool hasCandDur = parsed.DurationSeconds.HasValue && parsed.DurationSeconds.Value > 0;
                double durDiff = 0.0;
                if (checkDuration && hasCandDur)
                {
                    durDiff = Math.Abs(parsed.DurationSeconds!.Value - targetSec);
                    if (durDiff > DurationMatchToleranceSeconds)
                    {
                        sawMismatch = true;
                        continue;
                    }
                }
                else if (checkDuration)
                {
                    double lastLineEndSec = GetLastLineEndSeconds(parsed.Lines);
                    if (lastLineEndSec > targetSec + DurationMatchToleranceSeconds)
                    {
                        sawMismatch = true;
                        continue;
                    }
                    durDiff = TightWordDurationSeconds + 1.0;
                }

                if (!string.IsNullOrWhiteSpace(artist) && !string.IsNullOrWhiteSpace(parsed.Artist))
                {
                    bool artistOk = IsLooseTitleMatch(artist, parsed.Artist) ||
                                    (!string.IsNullOrWhiteSpace(primaryArtist) && IsLooseTitleMatch(primaryArtist, parsed.Artist));
                    if (!artistOk && !(checkDuration && hasCandDur && durDiff <= 3.0))
                        continue;
                }

                var res = new LyricsResult(
                    parsed.Lines,
                    PlainLyrics: null,
                    IsSynced: true,
                    Found: true,
                    IsWordSynced: parsed.IsWordSynced,
                    ProviderName: parsed.ProviderLabel);
                int quality = ComputeQuality(res, byModel: false, durDiff);
                double providerBonus = string.Equals(parsed.ProviderLabel, "Apple Music", StringComparison.Ordinal) ? 20.0
                    : string.Equals(parsed.ProviderLabel, "Musixmatch", StringComparison.Ordinal) ? 10.0
                    : 5.0;
                double score = 110.0 + providerBonus - durDiff * 12.0;
                var candidate = new LyricsCandidate(res, quality, score);
                if (best is null || candidate.Quality > best.Quality || (candidate.Quality == best.Quality && candidate.Score > best.Score))
                    best = candidate;

                if (best.Quality >= 3 || best.Result.IsWordSynced)
                    break;
            }
            catch (OperationCanceledException) when (callerCt.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                sawTransientError = true;
                break;
            }
            catch
            {
                sawTransientError = true;
            }
        }

        return new StageOutcome(best, Definitive: !sawTransientError || best is not null, SawDurationMismatch: sawMismatch);
    }

    private static double GetLastLineEndSeconds(IReadOnlyList<LyricLine> lines)
    {
        double maxMs = 0.0;
        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            double endMs = line.EndTimestamp?.TotalMilliseconds ?? line.Timestamp.TotalMilliseconds;
            if (line.Words is { Count: > 0 })
            {
                var lastWord = line.Words[^1];
                double wordEndMs = lastWord.End?.TotalMilliseconds ?? lastWord.Start.TotalMilliseconds;
                if (wordEndMs > endMs)
                    endMs = wordEndMs;
            }
            if (endMs > maxMs)
                maxMs = endMs;
        }
        return maxMs / 1000.0;
    }

    private async Task<StageOutcome> FetchLrcRedAsync(
        string cleanedTitle,
        string artist,
        string album,
        TimeSpan duration,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cleanedTitle))
            return StageOutcome.EmptyDefinitive;

        string lookupTitle = MediaMetadataNormalizer.CleanLookupTitle(cleanedTitle);
        if (string.IsNullOrWhiteSpace(lookupTitle))
            lookupTitle = cleanedTitle;
        string primaryArtist = MediaMetadataNormalizer.ExtractPrimaryArtist(artist);
        string lookupAlbum = album.Trim();
        if (lookupAlbum.EndsWith(" - Single", StringComparison.OrdinalIgnoreCase) ||
            lookupAlbum.EndsWith(" - EP", StringComparison.OrdinalIgnoreCase))
        {
            lookupAlbum = string.Empty;
        }

        bool definitive = true;
        bool sawMismatch = false;
        bool checkDuration = duration.TotalSeconds >= 10;
        double targetSec = duration.TotalSeconds;

        var candidates = new List<LrcRedCandidate>();

        async Task<bool> QueryCandidatesAsync(string url)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("User-Agent", LrcRedUserAgent);
            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.NotFound)
                return true;
            if (!resp.IsSuccessStatusCode)
            {
                definitive = false;
                return false;
            }

            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(json))
                return true;

            using var doc = JsonDocument.Parse(json);
            CollectLrcRedCandidates(doc.RootElement, candidates, depth: 0);
            return true;
        }

        List<(LrcRedCandidate Cand, double DurDiff, double Score)> FilterAcceptable()
        {
            var list = new List<(LrcRedCandidate Cand, double DurDiff, double Score)>();
            foreach (var cand in candidates)
            {
                if (string.IsNullOrWhiteSpace(cand.Title) ||
                    (!IsLooseTitleMatch(lookupTitle, cand.Title) && !IsLooseTitleMatch(cleanedTitle, cand.Title)))
                    continue;

                double durDiff = 0.0;
                bool hasCandDur = cand.DurationSec.HasValue && cand.DurationSec.Value > 0;
                if (checkDuration && hasCandDur)
                    durDiff = Math.Abs(cand.DurationSec!.Value - targetSec);
                else if (checkDuration)
                    durDiff = TightWordDurationSeconds + 1.0;

                if (!string.IsNullOrWhiteSpace(artist) && !string.IsNullOrWhiteSpace(cand.Artist))
                {
                    bool artistOk = IsLooseTitleMatch(artist, cand.Artist) ||
                                    (!string.IsNullOrWhiteSpace(primaryArtist) && IsLooseTitleMatch(primaryArtist, cand.Artist));
                    // Tolerate differing collab artist formatting when duration aligns within 3s.
                    if (!artistOk && !(checkDuration && hasCandDur && durDiff <= 3.0))
                        continue;
                }

                if (checkDuration && hasCandDur && durDiff > DurationMatchToleranceSeconds)
                {
                    sawMismatch = true;
                    continue;
                }

                double score = 100.0 - durDiff * 12.0;
                if (cand.WordSyncedHint) score += 20.0;
                if (cand.ByModel) score -= 10.0;
                list.Add((cand, durDiff, score));
            }
            return list;
        }

        // 1) match.json
        var matchQs = new StringBuilder("https://lrc.red/match.json?title=");
        matchQs.Append(Uri.EscapeDataString(lookupTitle.Trim()));
        if (!string.IsNullOrWhiteSpace(primaryArtist))
        {
            matchQs.Append("&artist=");
            matchQs.Append(Uri.EscapeDataString(primaryArtist.Trim()));
        }
        if (!string.IsNullOrWhiteSpace(lookupAlbum))
        {
            matchQs.Append("&album=");
            matchQs.Append(Uri.EscapeDataString(lookupAlbum));
        }
        if (checkDuration)
        {
            matchQs.Append("&duration=");
            matchQs.Append((int)Math.Round(targetSec));
        }

        await QueryCandidatesAsync(matchQs.ToString()).ConfigureAwait(false);
        var acceptable = FilterAcceptable();

        // 2) search.json fallback if match.json yielded zero acceptable hits
        if (acceptable.Count == 0 && definitive)
        {
            var q = string.IsNullOrWhiteSpace(primaryArtist) ? lookupTitle : $"{lookupTitle} {primaryArtist}";
            await QueryCandidatesAsync($"https://lrc.red/search.json?q={Uri.EscapeDataString(q.Trim())}").ConfigureAwait(false);
            acceptable = FilterAcceptable();
        }

        if (acceptable.Count == 0)
            return new StageOutcome(null, definitive, sawMismatch);

        acceptable.Sort((a, b) =>
        {
            int hintCmp = b.Cand.WordSyncedHint.CompareTo(a.Cand.WordSyncedHint);
            if (hintCmp != 0) return hintCmp;
            int scoreCmp = b.Score.CompareTo(a.Score);
            if (scoreCmp != 0) return scoreCmp;
            return a.DurDiff.CompareTo(b.DurDiff);
        });

        LyricsCandidate? best = null;
        int probeCount = Math.Min(3, acceptable.Count);
        for (int i = 0; i < probeCount; i++)
        {
            var chosen = acceptable[i];
            var isrc = Uri.EscapeDataString(chosen.Cand.Isrc);

            bool byModel = chosen.Cand.ByModel;
            IReadOnlyList<LyricLine> lines = Array.Empty<LyricLine>();

            // Fetch lyricsfile.yaml first (contains real per-word start_ms/end_ms)
            using (var yamlReq = new HttpRequestMessage(HttpMethod.Get, $"https://lrc.red/s/{isrc}.lyricsfile.yaml"))
            {
                yamlReq.Headers.TryAddWithoutValidation("User-Agent", LrcRedUserAgent);
                using var yamlResp = await _http.SendAsync(yamlReq, ct).ConfigureAwait(false);
                if (yamlResp.StatusCode == HttpStatusCode.OK)
                {
                    var yaml = await yamlResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(yaml))
                    {
                        if (LyricsFileYamlParser.HasByModelFlag(yaml))
                            byModel = true;
                        lines = LyricsFileYamlParser.Parse(yaml);
                    }
                }
                else if (yamlResp.StatusCode != HttpStatusCode.NotFound)
                {
                    definitive = false;
                    break;
                }
            }

            // Fallback to .lrc for this ISRC if YAML wasn't available
            if (lines.Count == 0)
            {
                using var lrcReq = new HttpRequestMessage(HttpMethod.Get, $"https://lrc.red/s/{isrc}.lrc");
                lrcReq.Headers.TryAddWithoutValidation("User-Agent", LrcRedUserAgent);
                using var lrcResp = await _http.SendAsync(lrcReq, ct).ConfigureAwait(false);
                if (lrcResp.StatusCode == HttpStatusCode.OK)
                {
                    var lrcText = await lrcResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    lines = LrcParser.Parse(lrcText);
                }
                else if (lrcResp.StatusCode != HttpStatusCode.NotFound)
                {
                    definitive = false;
                    break;
                }
            }

            if (lines.Count == 0)
                continue;

            bool isWordSynced = HasWordTimings(lines);
            int quality = isWordSynced
                ? ((!byModel && chosen.DurDiff <= TightWordDurationSeconds) ? 3 : 2)
                : 1;
            var result = new LyricsResult(lines, null, IsSynced: true, Found: true, IsWordSynced: isWordSynced, ProviderName: "lrc.red");
            var candResult = new LyricsCandidate(result, quality, chosen.Score);
            if (best is null || candResult.Quality > best.Quality || (candResult.Quality == best.Quality && candResult.Score > best.Score))
                best = candResult;

            if (best.Quality >= 3)
                break;
        }

        return new StageOutcome(best, definitive, sawMismatch);
    }

    private static void CollectLrcRedCandidates(JsonElement node, List<LrcRedCandidate> outList, int depth)
    {
        if (depth > 6)
            return;

        if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in node.EnumerateArray())
                CollectLrcRedCandidates(item, outList, depth + 1);
            return;
        }

        if (node.ValueKind != JsonValueKind.Object)
            return;

        string? isrc = TryGetString(node, "isrc") ??
                       TryGetString(node, "ISRC") ??
                       TryGetString(node, "isrc_code") ??
                       TryGetString(node, "isrcCode");
        if (IsValidIsrc(isrc))
        {
            string? title = TryGetString(node, "title") ??
                            TryGetString(node, "trackName") ??
                            TryGetString(node, "track_name") ??
                            TryGetString(node, "song_name") ??
                            TryGetString(node, "name");
            string? artist = TryGetString(node, "artist") ??
                             TryGetString(node, "artistName") ??
                             TryGetString(node, "artist_name") ??
                             TryGetFirstArtistName(node);
            double? durSec = TryGetDurationSeconds(node);
            string? source = TryGetString(node, "source") ?? TryGetString(node, "timing_source") ?? TryGetString(node, "timingSource");
            bool byModel = TryGetBool(node, "byModel") || TryGetBool(node, "by_model") ||
                           (source is not null && source.Contains("model", StringComparison.OrdinalIgnoreCase));
            string? timingType = TryGetString(node, "timing_type") ?? TryGetString(node, "timingType") ?? TryGetString(node, "syncType");
            bool wordHint = TryGetBool(node, "wordSynced") || TryGetBool(node, "word_synced") || TryGetBool(node, "hasWordSync") ||
                            string.Equals(timingType, "word", StringComparison.OrdinalIgnoreCase);

            if (!outList.Any(c => string.Equals(c.Isrc, isrc, StringComparison.OrdinalIgnoreCase)))
                outList.Add(new LrcRedCandidate(isrc!, title, artist, durSec, byModel, wordHint));
        }

        foreach (var prop in node.EnumerateObject())
        {
            if (prop.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                CollectLrcRedCandidates(prop.Value, outList, depth + 1);
        }
    }

    private async Task<StageOutcome> FetchLrclibExactAsync(
        string title,
        string artist,
        TimeSpan duration,
        CancellationToken ct)
    {
        var qs = new StringBuilder("https://lrclib.net/api/get?track_name=");
        qs.Append(Uri.EscapeDataString(title.Trim()));
        if (!string.IsNullOrWhiteSpace(artist))
        {
            qs.Append("&artist_name=");
            qs.Append(Uri.EscapeDataString(artist.Trim()));
        }
        if (duration.TotalSeconds >= 10)
        {
            qs.Append("&duration=");
            qs.Append((int)Math.Round(duration.TotalSeconds));
        }

        using var resp = await _http.GetAsync(qs.ToString(), ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound)
            return StageOutcome.EmptyDefinitive;
        if (!resp.IsSuccessStatusCode)
            return new StageOutcome(null, Definitive: false, SawDurationMismatch: false);

        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        var el = doc.RootElement;
        if (el.ValueKind != JsonValueKind.Object)
            return StageOutcome.EmptyDefinitive;

        bool checkDuration = duration.TotalSeconds >= 10;
        double? candDur = TryGetDurationSeconds(el);
        double durDiff = 0.0;
        if (checkDuration && candDur.HasValue && candDur.Value > 0)
        {
            durDiff = Math.Abs(candDur.Value - duration.TotalSeconds);
            if (durDiff > DurationMatchToleranceSeconds)
                return new StageOutcome(null, Definitive: true, SawDurationMismatch: true);
        }

        var parsed = ParseLrclibElement(el, out bool byModel);
        if (!parsed.Found)
            return StageOutcome.EmptyDefinitive;

        int quality = ComputeQuality(parsed, byModel, durDiff);
        double score = 100.0 - durDiff * 12.0;
        return new StageOutcome(new LyricsCandidate(parsed, quality, score), Definitive: true, SawDurationMismatch: false);
    }

    private async Task<StageOutcome> FetchLrclibSearchAsync(
        string cleanedTitle,
        string artist,
        TimeSpan duration,
        bool freeText,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cleanedTitle))
            return StageOutcome.EmptyDefinitive;

        string url;
        if (freeText)
        {
            var query = string.IsNullOrWhiteSpace(artist) ? cleanedTitle : $"{cleanedTitle} {artist}";
            url = $"https://lrclib.net/api/search?q={Uri.EscapeDataString(query.Trim())}";
        }
        else
        {
            var qs = new StringBuilder("https://lrclib.net/api/search?track_name=");
            qs.Append(Uri.EscapeDataString(cleanedTitle));
            if (!string.IsNullOrWhiteSpace(artist))
            {
                qs.Append("&artist_name=");
                qs.Append(Uri.EscapeDataString(artist.Trim()));
            }
            url = qs.ToString();
        }

        using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound)
            return StageOutcome.EmptyDefinitive;
        if (!resp.IsSuccessStatusCode)
            return new StageOutcome(null, Definitive: false, SawDurationMismatch: false);

        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
            return StageOutcome.EmptyDefinitive;

        bool checkDuration = duration.TotalSeconds >= 10;
        double targetSec = duration.TotalSeconds;
        bool sawMismatch = false;
        LyricsCandidate? best = null;

        foreach (var el in doc.RootElement.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Object)
                continue;

            var parsed = ParseLrclibElement(el, out bool byModel);
            if (!parsed.Found)
                continue;

            string? candTitle = TryGetString(el, "trackName");
            string? candArtist = TryGetString(el, "artistName");
            double? candDuration = TryGetDurationSeconds(el);

            double diff = 0.0;
            bool hasCandDur = candDuration.HasValue && candDuration.Value > 0;
            if (checkDuration && hasCandDur)
                diff = Math.Abs(candDuration!.Value - targetSec);
            else if (checkDuration)
                diff = TightWordDurationSeconds + 1.0;

            if (string.IsNullOrWhiteSpace(candTitle) || !IsLooseTitleMatch(cleanedTitle, candTitle))
                continue;
            if (!string.IsNullOrWhiteSpace(artist))
            {
                bool artistOk = !string.IsNullOrWhiteSpace(candArtist) && IsLooseTitleMatch(artist, candArtist);
                if (freeText)
                {
                    if (!artistOk)
                        continue;
                }
                else if (!artistOk && !string.IsNullOrWhiteSpace(candArtist) &&
                         !(checkDuration && hasCandDur && diff <= 3.0))
                {
                    continue;
                }
            }

            if (checkDuration && hasCandDur && diff > DurationMatchToleranceSeconds)
            {
                // Hard reject mismatched remix/live cuts across ALL stages (only after title+artist match).
                sawMismatch = true;
                continue;
            }

            int quality = ComputeQuality(parsed, byModel, diff);
            double score = (freeText ? 80.0 : 95.0) - diff * 12.0;
            if (best is null || quality > best.Quality || (quality == best.Quality && score > best.Score))
                best = new LyricsCandidate(parsed, quality, score);
        }

        return new StageOutcome(best, Definitive: true, SawDurationMismatch: sawMismatch);
    }

    private async Task<StageOutcome> FetchNetEaseFallbackAsync(
        string cleanedTitle,
        string artist,
        TimeSpan duration,
        bool skipLineFallback,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cleanedTitle))
            return StageOutcome.EmptyDefinitive;

        bool sawMismatch = false;
        try
        {
            var query = string.IsNullOrWhiteSpace(artist) ? cleanedTitle : $"{cleanedTitle} {artist}";
            var searchUrl = $"https://music.163.com/api/search/get?s={Uri.EscapeDataString(query.Trim())}&type=1&limit=5";
            using var searchReq = new HttpRequestMessage(HttpMethod.Get, searchUrl);
            searchReq.Headers.Referrer = new Uri("https://music.163.com/");

            using var searchResp = await _http.SendAsync(searchReq, ct).ConfigureAwait(false);
            if (searchResp.StatusCode == HttpStatusCode.NotFound)
                return StageOutcome.EmptyDefinitive;
            if (!searchResp.IsSuccessStatusCode)
                return new StageOutcome(null, Definitive: false, SawDurationMismatch: false);

            var searchJson = await searchResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var searchDoc = JsonDocument.Parse(searchJson);
            if (searchDoc.RootElement.TryGetProperty("code", out var searchCodeProp) &&
                searchCodeProp.ValueKind == JsonValueKind.Number &&
                searchCodeProp.GetInt32() != 200)
            {
                return new StageOutcome(null, Definitive: false, SawDurationMismatch: false);
            }
            if (!searchDoc.RootElement.TryGetProperty("result", out var resultObj) ||
                resultObj.ValueKind != JsonValueKind.Object ||
                !resultObj.TryGetProperty("songs", out var songsArr) ||
                songsArr.ValueKind != JsonValueKind.Array ||
                songsArr.GetArrayLength() == 0)
            {
                return StageOutcome.EmptyDefinitive;
            }

            bool checkDuration = duration.TotalSeconds >= 10;
            double targetSec = duration.TotalSeconds;
            long? bestSongId = null;
            double bestScore = double.MaxValue;

            foreach (var song in songsArr.EnumerateArray())
            {
                if (song.ValueKind != JsonValueKind.Object)
                    continue;
                if (!song.TryGetProperty("id", out var idProp) || idProp.ValueKind != JsonValueKind.Number)
                    continue;

                var songName = TryGetString(song, "name");
                if (!IsLooseTitleMatch(cleanedTitle, songName))
                    continue;

                bool artistMatch = string.IsNullOrWhiteSpace(artist);
                if (!artistMatch && song.TryGetProperty("artists", out var artistsArr) && artistsArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var a in artistsArr.EnumerateArray())
                    {
                        var aName = TryGetString(a, "name");
                        if (IsLooseTitleMatch(artist, aName))
                        {
                            artistMatch = true;
                            break;
                        }
                    }
                }

                if (!artistMatch)
                    continue;

                double diff = 0.0;
                if (checkDuration)
                {
                    if (song.TryGetProperty("duration", out var durProp) && durProp.ValueKind == JsonValueKind.Number)
                    {
                        double songSec = durProp.GetDouble() / 1000.0;
                        diff = Math.Abs(songSec - targetSec);
                        if (diff > DurationMatchToleranceSeconds)
                        {
                            sawMismatch = true;
                            continue;
                        }
                    }
                    else
                    {
                        diff = DurationMatchToleranceSeconds;
                    }
                }

                if (diff < bestScore)
                {
                    bestScore = diff;
                    bestSongId = idProp.GetInt64();
                }
            }

            if (bestSongId is null)
                return new StageOutcome(null, Definitive: true, SawDurationMismatch: sawMismatch);

            // Try AMLL TTML DB (free word-synced TTML keyed by NetEase song ID) first.
            try
            {
                var ttmlUrl = $"https://cdn.jsdelivr.net/gh/amll-dev/amll-ttml-db@main/ncm-lyrics/{bestSongId.Value}.ttml";
                using var ttmlResp = await _http.GetAsync(ttmlUrl, ct).ConfigureAwait(false);
                if (ttmlResp.StatusCode == HttpStatusCode.OK)
                {
                    var ttml = await ttmlResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    var ttmlLines = TtmlLyricsParser.Parse(ttml);
                    if (ttmlLines.Count > 0)
                    {
                        bool isWordTtml = HasWordTimings(ttmlLines);
                        var amllRes = new LyricsResult(ttmlLines, null, IsSynced: true, Found: true, IsWordSynced: isWordTtml, ProviderName: "AMLL");
                        double durDiff = bestScore == double.MaxValue ? 0.0 : bestScore;
                        int quality = ComputeQuality(amllRes, byModel: false, durDiff);
                        return new StageOutcome(new LyricsCandidate(amllRes, quality, 90.0 - durDiff * 12.0), Definitive: true, SawDurationMismatch: sawMismatch);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Fall through cleanly to NetEase line-level LRC
            }

            if (skipLineFallback)
                return new StageOutcome(null, Definitive: true, SawDurationMismatch: sawMismatch);

            var lyricUrl = $"https://music.163.com/api/song/lyric?id={bestSongId.Value}&lv=1&kv=1&tv=-1";
            using var lyricReq = new HttpRequestMessage(HttpMethod.Get, lyricUrl);
            lyricReq.Headers.Referrer = new Uri("https://music.163.com/");

            using var lyricResp = await _http.SendAsync(lyricReq, ct).ConfigureAwait(false);
            if (lyricResp.StatusCode == HttpStatusCode.NotFound)
                return new StageOutcome(null, Definitive: true, SawDurationMismatch: sawMismatch);
            if (!lyricResp.IsSuccessStatusCode)
                return new StageOutcome(null, Definitive: false, SawDurationMismatch: sawMismatch);

            var lyricJson = await lyricResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var lyricDoc = JsonDocument.Parse(lyricJson);
            if (lyricDoc.RootElement.TryGetProperty("code", out var lyricCodeProp) &&
                lyricCodeProp.ValueKind == JsonValueKind.Number &&
                lyricCodeProp.GetInt32() != 200)
            {
                return new StageOutcome(null, Definitive: false, SawDurationMismatch: sawMismatch);
            }
            if (lyricDoc.RootElement.TryGetProperty("lrc", out var lrcObj) &&
                lrcObj.ValueKind == JsonValueKind.Object &&
                lrcObj.TryGetProperty("lyric", out var lrcTextProp) &&
                lrcTextProp.ValueKind == JsonValueKind.String)
            {
                var lrcText = lrcTextProp.GetString();
                var lines = LrcParser.Parse(lrcText);
                if (lines.Count > 0)
                {
                    bool isWord = HasWordTimings(lines);
                    var res = new LyricsResult(lines, lrcText, IsSynced: true, Found: true, IsWordSynced: isWord, ProviderName: "NetEase");
                    return new StageOutcome(new LyricsCandidate(res, isWord ? 2 : 1, 70.0 - bestScore * 12.0), Definitive: true, SawDurationMismatch: sawMismatch);
                }
            }

            return new StageOutcome(null, Definitive: true, SawDurationMismatch: sawMismatch);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return new StageOutcome(null, Definitive: false, SawDurationMismatch: sawMismatch);
        }
        catch
        {
            return new StageOutcome(null, Definitive: false, SawDurationMismatch: sawMismatch);
        }
    }

    private static LyricsResult ParseLrclibElement(JsonElement el, out bool byModel)
    {
        byModel = false;
        if (el.ValueKind != JsonValueKind.Object)
            return LyricsResult.NotFound;

        if (TryGetBool(el, "instrumental"))
            return LyricsResult.NotFound;

        string? fileRaw = TryGetString(el, "lyricsfile");
        string? syncedRaw = TryGetString(el, "syncedLyrics");
        string? plainRaw = TryGetString(el, "plainLyrics");

        // Prefer LRCLIB's structured lyricsfile YAML (carries end_ms & per-word start_ms/end_ms)
        if (!string.IsNullOrWhiteSpace(fileRaw))
        {
            byModel = LyricsFileYamlParser.HasByModelFlag(fileRaw);
            var yamlLines = LyricsFileYamlParser.Parse(fileRaw);
            if (yamlLines.Count > 0)
            {
                bool isWord = HasWordTimings(yamlLines);
                return new LyricsResult(yamlLines, plainRaw, IsSynced: true, Found: true, IsWordSynced: isWord, ProviderName: "LRCLIB");
            }
        }

        var lines = LrcParser.Parse(syncedRaw);
        if (lines.Count > 0)
        {
            bool isWord = HasWordTimings(lines);
            return new LyricsResult(lines, plainRaw, IsSynced: true, Found: true, IsWordSynced: isWord, ProviderName: "LRCLIB");
        }

        if (!string.IsNullOrWhiteSpace(plainRaw))
            return new LyricsResult(Array.Empty<LyricLine>(), plainRaw.Trim(), IsSynced: false, Found: true, IsWordSynced: false, ProviderName: "LRCLIB");

        return LyricsResult.NotFound;
    }

    private static int ComputeQuality(LyricsResult result, bool byModel, double durDiff)
    {
        if (!result.IsSynced)
            return 0;
        if (result.IsWordSynced)
            return (!byModel && durDiff <= TightWordDurationSeconds) ? 3 : 2;
        return 1;
    }

    private static bool HasWordTimings(IReadOnlyList<LyricLine> lines)
    {
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].Words is { Count: > 0 })
                return true;
        }
        return false;
    }

    private static bool IsValidIsrc(string? isrc)
    {
        if (string.IsNullOrWhiteSpace(isrc))
            return false;
        string s = isrc.Trim();
        if (s.Length < 8 || s.Length > 20)
            return false;
        foreach (char c in s)
        {
            if (!char.IsLetterOrDigit(c) && c != '-')
                return false;
        }
        return true;
    }

    private static string? TryGetString(JsonElement el, string propName) =>
        el.TryGetProperty(propName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static string? TryGetFirstArtistName(JsonElement el)
    {
        if (!el.TryGetProperty("artists", out var arr) || arr.ValueKind != JsonValueKind.Array)
            return null;
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
                return item.GetString();
            if (item.ValueKind == JsonValueKind.Object)
                return TryGetString(item, "name") ?? TryGetString(item, "artistName");
        }
        return null;
    }

    private static bool TryGetBool(JsonElement el, string propName) =>
        el.TryGetProperty(propName, out var prop) && prop.ValueKind == JsonValueKind.True;

    private static double? TryGetDurationSeconds(JsonElement el)
    {
        if (el.TryGetProperty("durationMs", out var msProp) && msProp.ValueKind == JsonValueKind.Number)
            return msProp.GetDouble() / 1000.0;
        if (el.TryGetProperty("duration_ms", out var msProp2) && msProp2.ValueKind == JsonValueKind.Number)
            return msProp2.GetDouble() / 1000.0;
        if (el.TryGetProperty("durationSec", out var secProp) && secProp.ValueKind == JsonValueKind.Number)
            return secProp.GetDouble();
        if (el.TryGetProperty("duration", out var dProp) && dProp.ValueKind == JsonValueKind.Number)
        {
            double v = dProp.GetDouble();
            return v >= 10000 ? v / 1000.0 : v;
        }
        return null;
    }

    private static bool IsLooseTitleMatch(string expected, string? candidate)
    {
        if (string.IsNullOrWhiteSpace(expected) || string.IsNullOrWhiteSpace(candidate))
            return false;

        var normA = NormalizeForMatch(expected);
        var normB = NormalizeForMatch(candidate);
        if (string.IsNullOrEmpty(normA) || string.IsNullOrEmpty(normB))
            return false;

        if (Math.Min(normA.Length, normB.Length) < 2)
            return string.Equals(normA, normB, StringComparison.Ordinal);

        return normA.Contains(normB, StringComparison.Ordinal) ||
               normB.Contains(normA, StringComparison.Ordinal);
    }

    private static string NormalizeForMatch(string input)
    {
        var normalized = input.Normalize(NormalizationForm.FormC);
        var sb = new StringBuilder(normalized.Length);
        foreach (char c in normalized.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c))
                sb.Append(c);
        }
        return sb.ToString();
    }

    public static string CleanTitle(string title) => MediaMetadataNormalizer.CleanTitle(title);

    private string GetCacheFilePath(string title, string artist, TimeSpan duration)
    {
        // Include rounded duration bucket (2s) so remix/live versions never collide in cache.
        int durBucket = duration.TotalSeconds >= 10 ? (int)Math.Round(duration.TotalSeconds / 2.0) * 2 : 0;
        var key = $"{title.Trim().ToLowerInvariant()}|{artist.Trim().ToLowerInvariant()}|{durBucket}";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();
        return Path.Combine(_cacheDir, $"{hash}.json");
    }

    private static LyricsResult? TryReadCache(string path)
    {
        try
        {
            if (!File.Exists(path))
                return null;

            var json = File.ReadAllText(path);
            var entry = JsonSerializer.Deserialize<CacheEntry>(json);
            if (entry is null)
                return null;

            if (!entry.Found)
            {
                if (DateTimeOffset.UtcNow - entry.CachedAtUtc > NegativeCacheTtl)
                    return null;
                return entry.IsDurationMismatch ? LyricsResult.DurationMismatch : LyricsResult.NotFound;
            }

            IReadOnlyList<LyricLine> lines = Array.Empty<LyricLine>();
            if (entry.Lines is { Count: > 0 })
            {
                var list = new List<LyricLine>(entry.Lines.Count);
                foreach (var l in entry.Lines)
                {
                    IReadOnlyList<LyricWord>? words = null;
                    if (l.Words is { Count: > 0 })
                    {
                        var wList = new LyricWord[l.Words.Count];
                        for (int i = 0; i < l.Words.Count; i++)
                        {
                            var w = l.Words[i];
                            wList[i] = new LyricWord(
                                w.Text,
                                w.CharStart,
                                w.CharLength,
                                TimeSpan.FromMilliseconds(w.StartMs),
                                w.EndMs.HasValue ? TimeSpan.FromMilliseconds(w.EndMs.Value) : null);
                        }
                        words = wList;
                    }

                    list.Add(new LyricLine(
                        TimeSpan.FromMilliseconds(l.StartMs),
                        l.Text,
                        l.EndMs.HasValue ? TimeSpan.FromMilliseconds(l.EndMs.Value) : null,
                        words,
                        l.SecondaryText,
                        l.IsBackingVocal));
                }
                lines = list;
            }

            bool isSynced = lines.Count > 0;
            bool isWord = entry.IsWordSynced && HasWordTimings(lines);
            return new LyricsResult(
                lines,
                entry.PlainLyrics,
                isSynced,
                entry.Found,
                isWord,
                entry.ProviderName ?? string.Empty,
                entry.IsDurationMismatch);
        }
        catch
        {
            return null;
        }
    }

    private void WriteCache(string path, LyricsResult result)
    {
        string? temp = null;
        try
        {
            Directory.CreateDirectory(_cacheDir);

            List<CachedLine>? cachedLines = null;
            if (result.IsSynced && result.SyncedLines.Count > 0)
            {
                cachedLines = new List<CachedLine>(result.SyncedLines.Count);
                foreach (var line in result.SyncedLines)
                {
                    List<CachedWord>? cachedWords = null;
                    if (line.Words is { Count: > 0 })
                    {
                        cachedWords = new List<CachedWord>(line.Words.Count);
                        foreach (var w in line.Words)
                        {
                            cachedWords.Add(new CachedWord(
                                w.Text,
                                w.CharStart,
                                w.CharLength,
                                w.Start.TotalMilliseconds,
                                w.End?.TotalMilliseconds));
                        }
                    }

                    cachedLines.Add(new CachedLine(
                        line.Timestamp.TotalMilliseconds,
                        line.EndTimestamp?.TotalMilliseconds,
                        line.Text,
                        line.SecondaryText,
                        line.IsBackingVocal,
                        cachedWords));
                }
            }

            var entry = new CacheEntry(
                result.Found,
                result.IsWordSynced,
                result.ProviderName,
                result.IsDurationMismatch,
                result.PlainLyrics,
                cachedLines,
                DateTimeOffset.UtcNow);

            temp = $"{path}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(entry));
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            try
            {
                if (temp is not null && File.Exists(temp))
                    File.Delete(temp);
            }
            catch { }
            // Cache write failures must never break lyrics display
        }
    }

    public void Dispose()
    {
        if (_ownsHttp)
            _http.Dispose();
    }

    private sealed record LrcRedCandidate(
        string Isrc,
        string? Title,
        string? Artist,
        double? DurationSec,
        bool ByModel,
        bool WordSyncedHint);

    private sealed record LyricsCandidate(LyricsResult Result, int Quality, double Score);

    private sealed record StageOutcome(LyricsCandidate? Candidate, bool Definitive, bool SawDurationMismatch)
    {
        public static StageOutcome EmptyDefinitive { get; } = new(null, true, false);
    }

    private sealed record CachedWord(string Text, int CharStart, int CharLength, double StartMs, double? EndMs);

    private sealed record CachedLine(
        double StartMs,
        double? EndMs,
        string Text,
        string? SecondaryText,
        bool IsBackingVocal,
        List<CachedWord>? Words);

    private sealed record CacheEntry(
        bool Found,
        bool IsWordSynced,
        string? ProviderName,
        bool IsDurationMismatch,
        string? PlainLyrics,
        List<CachedLine>? Lines,
        DateTimeOffset CachedAtUtc);
}
