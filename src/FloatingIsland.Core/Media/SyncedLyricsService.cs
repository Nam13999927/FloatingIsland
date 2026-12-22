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
    bool Found)
{
    public static LyricsResult NotFound { get; } = new(Array.Empty<LyricLine>(), null, false, false);
}

public sealed class SyncedLyricsService : IDisposable
{
    private static readonly TimeSpan StageTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan NegativeCacheTtl = TimeSpan.FromHours(24);
    private const double DurationMatchToleranceSeconds = 8.0;

    private readonly AppSettings _settings;
    private readonly string _cacheDir;
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    public SyncedLyricsService(AppSettings settings, string? cacheDir = null, HttpClient? httpClient = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _cacheDir = cacheDir ?? Path.Combine(SettingsStore.GetDefaultAppDataDir(), "lyrics-cache-v2");
        if (httpClient is not null)
        {
            _http = httpClient;
            _ownsHttp = false;
        }
        else
        {
            _http = new HttpClient();
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("FloatingIsland/1.0 (https://localhost)");
            _ownsHttp = true;
        }
    }

    public async Task<LyricsResult> GetLyricsAsync(string title, string artist, TimeSpan duration, CancellationToken ct)
    {
        if (!_settings.LyricsSyncEnabled || string.IsNullOrWhiteSpace(title))
            return LyricsResult.NotFound;

        var meta = MediaMetadataNormalizer.Normalize(title, artist, null, null);
        var lookupTitle = string.IsNullOrWhiteSpace(meta.CleanTitle) ? meta.DisplayTitle : meta.CleanTitle;
        var lookupArtist = meta.CleanArtist;

        var cachePath = GetCacheFilePath(lookupTitle, lookupArtist);
        var cached = TryReadCache(cachePath);
        if (cached is not null)
            return cached;

        LyricsResult? bestPlain = null;
        bool allDefinitive = true;

        try
        {
            // 1. LRCLIB Exact
            var (exactResult, exactDefinitive) = await RunStageAsync(
                token => FetchLrclibExactAsync(meta.DisplayTitle, lookupArtist, duration, token), ct).ConfigureAwait(false);
            allDefinitive &= exactDefinitive;
            if (exactResult.IsSynced)
            {
                WriteCache(cachePath, exactResult);
                return exactResult;
            }
            if (exactResult.Found)
                bestPlain ??= exactResult;

            // 2. LRCLIB Structured Search
            var (structResult, structDefinitive) = await RunStageAsync(
                token => FetchLrclibSearchAsync(lookupTitle, lookupArtist, duration, freeText: false, token), ct).ConfigureAwait(false);
            allDefinitive &= structDefinitive;
            if (structResult.IsSynced)
            {
                WriteCache(cachePath, structResult);
                return structResult;
            }
            if (structResult.Found)
                bestPlain ??= structResult;

            // 3. LRCLIB Free-Text Search
            var (freeResult, freeDefinitive) = await RunStageAsync(
                token => FetchLrclibSearchAsync(lookupTitle, lookupArtist, duration, freeText: true, token), ct).ConfigureAwait(false);
            allDefinitive &= freeDefinitive;
            if (freeResult.IsSynced)
            {
                WriteCache(cachePath, freeResult);
                return freeResult;
            }
            if (freeResult.Found)
                bestPlain ??= freeResult;

            // 4. NetEase Cloud Music Fallback
            var (neteaseResult, neteaseDefinitive) = await RunStageAsync(
                token => FetchNetEaseFallbackAsync(lookupTitle, lookupArtist, duration, token), ct).ConfigureAwait(false);
            allDefinitive &= neteaseDefinitive;
            if (neteaseResult.IsSynced)
            {
                WriteCache(cachePath, neteaseResult);
                return neteaseResult;
            }
            if (neteaseResult.Found)
                bestPlain ??= neteaseResult;

            var finalResult = bestPlain ?? LyricsResult.NotFound;
            if (finalResult.Found || allDefinitive)
                WriteCache(cachePath, finalResult);
            return finalResult;
        }
        catch (OperationCanceledException)
        {
            return bestPlain ?? LyricsResult.NotFound;
        }
    }

    private static async Task<(LyricsResult Result, bool Definitive)> RunStageAsync(
        Func<CancellationToken, Task<(LyricsResult Result, bool Definitive)>> stage,
        CancellationToken callerCt)
    {
        callerCt.ThrowIfCancellationRequested();
        using var stageCts = CancellationTokenSource.CreateLinkedTokenSource(callerCt);
        stageCts.CancelAfter(StageTimeout);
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
            return (LyricsResult.NotFound, false);
        }
    }

    private async Task<(LyricsResult Result, bool Definitive)> FetchLrclibExactAsync(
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
            return (LyricsResult.NotFound, true);
        if (!resp.IsSuccessStatusCode)
            return (LyricsResult.NotFound, false);

        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var parsed = ParseLrclibObject(json);
        return (parsed, true);
    }

    private async Task<(LyricsResult Result, bool Definitive)> FetchLrclibSearchAsync(
        string cleanedTitle,
        string artist,
        TimeSpan duration,
        bool freeText,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cleanedTitle))
            return (LyricsResult.NotFound, true);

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
            return (LyricsResult.NotFound, true);
        if (!resp.IsSuccessStatusCode)
            return (LyricsResult.NotFound, false);

        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
            return (LyricsResult.NotFound, true);

        bool checkDuration = duration.TotalSeconds >= 10;
        double targetSec = duration.TotalSeconds;

        LyricsResult? bestSynced = null;
        double bestSyncedDiff = double.MaxValue;
        LyricsResult? bestPlain = null;
        double bestPlainDiff = double.MaxValue;

        foreach (var el in doc.RootElement.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Object)
                continue;

            var parsed = ParseLrclibElement(el);
            if (!parsed.Found)
                continue;

            string? candTitle = el.TryGetProperty("trackName", out var tn) && tn.ValueKind == JsonValueKind.String
                ? tn.GetString()
                : null;
            string? candArtist = el.TryGetProperty("artistName", out var an) && an.ValueKind == JsonValueKind.String
                ? an.GetString()
                : null;
            double? candDuration = el.TryGetProperty("duration", out var durProp) && durProp.ValueKind == JsonValueKind.Number
                ? durProp.GetDouble()
                : null;

            double diff = (checkDuration && candDuration.HasValue)
                ? Math.Abs(candDuration.Value - targetSec)
                : 0.0;

            if (freeText)
            {
                if (string.IsNullOrWhiteSpace(candTitle) || !IsLooseTitleMatch(cleanedTitle, candTitle))
                    continue;
                if (!string.IsNullOrWhiteSpace(artist) &&
                    (string.IsNullOrWhiteSpace(candArtist) || !IsLooseTitleMatch(artist, candArtist)))
                    continue;
                if (checkDuration)
                {
                    if (candDuration.HasValue && diff > DurationMatchToleranceSeconds)
                        continue;
                    if (!candDuration.HasValue)
                        diff = DurationMatchToleranceSeconds + 1.0;
                }
            }
            else if (checkDuration && candDuration.HasValue && diff > DurationMatchToleranceSeconds)
            {
                // Still allow structured matches within tolerance first, otherwise deprioritize
                diff += 1000.0;
            }

            if (parsed.IsSynced)
            {
                if (diff < bestSyncedDiff)
                {
                    bestSyncedDiff = diff;
                    bestSynced = parsed;
                }
            }
            else
            {
                if (diff < bestPlainDiff)
                {
                    bestPlainDiff = diff;
                    bestPlain = parsed;
                }
            }
        }

        return (bestSynced ?? bestPlain ?? LyricsResult.NotFound, true);
    }

    private async Task<(LyricsResult Result, bool Definitive)> FetchNetEaseFallbackAsync(
        string cleanedTitle,
        string artist,
        TimeSpan duration,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cleanedTitle))
            return (LyricsResult.NotFound, true);

        try
        {
            var query = string.IsNullOrWhiteSpace(artist) ? cleanedTitle : $"{cleanedTitle} {artist}";
            var searchUrl = $"https://music.163.com/api/search/get?s={Uri.EscapeDataString(query.Trim())}&type=1&limit=5";
            using var searchReq = new HttpRequestMessage(HttpMethod.Get, searchUrl);
            searchReq.Headers.Referrer = new Uri("https://music.163.com/");

            using var searchResp = await _http.SendAsync(searchReq, ct).ConfigureAwait(false);
            if (searchResp.StatusCode == HttpStatusCode.NotFound)
                return (LyricsResult.NotFound, true);
            if (!searchResp.IsSuccessStatusCode)
                return (LyricsResult.NotFound, false);

            var searchJson = await searchResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var searchDoc = JsonDocument.Parse(searchJson);
            if (searchDoc.RootElement.TryGetProperty("code", out var searchCodeProp) &&
                searchCodeProp.ValueKind == JsonValueKind.Number &&
                searchCodeProp.GetInt32() != 200)
            {
                return (LyricsResult.NotFound, false);
            }
            if (!searchDoc.RootElement.TryGetProperty("result", out var resultObj) ||
                resultObj.ValueKind != JsonValueKind.Object ||
                !resultObj.TryGetProperty("songs", out var songsArr) ||
                songsArr.ValueKind != JsonValueKind.Array ||
                songsArr.GetArrayLength() == 0)
            {
                return (LyricsResult.NotFound, true);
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

                var songName = song.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String
                    ? nameProp.GetString()
                    : null;
                if (!IsLooseTitleMatch(cleanedTitle, songName))
                    continue;

                double diff = 0.0;
                if (checkDuration)
                {
                    if (song.TryGetProperty("duration", out var durProp) && durProp.ValueKind == JsonValueKind.Number)
                    {
                        double songSec = durProp.GetDouble() / 1000.0;
                        diff = Math.Abs(songSec - targetSec);
                        if (diff > DurationMatchToleranceSeconds)
                            continue;
                    }
                    else
                    {
                        diff = DurationMatchToleranceSeconds;
                    }
                }

                bool artistMatch = string.IsNullOrWhiteSpace(artist);
                if (!artistMatch && song.TryGetProperty("artists", out var artistsArr) && artistsArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var a in artistsArr.EnumerateArray())
                    {
                        var aName = a.TryGetProperty("name", out var an) && an.ValueKind == JsonValueKind.String
                            ? an.GetString()
                            : null;
                        if (IsLooseTitleMatch(artist, aName))
                        {
                            artistMatch = true;
                            break;
                        }
                    }
                }

                if (!artistMatch)
                    continue;

                double score = diff;
                if (score < bestScore)
                {
                    bestScore = score;
                    bestSongId = idProp.GetInt64();
                }
            }

            if (bestSongId is null)
                return (LyricsResult.NotFound, true);

            var lyricUrl = $"https://music.163.com/api/song/lyric?id={bestSongId.Value}&lv=1&kv=1&tv=-1";
            using var lyricReq = new HttpRequestMessage(HttpMethod.Get, lyricUrl);
            lyricReq.Headers.Referrer = new Uri("https://music.163.com/");

            using var lyricResp = await _http.SendAsync(lyricReq, ct).ConfigureAwait(false);
            if (lyricResp.StatusCode == HttpStatusCode.NotFound)
                return (LyricsResult.NotFound, true);
            if (!lyricResp.IsSuccessStatusCode)
                return (LyricsResult.NotFound, false);

            var lyricJson = await lyricResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var lyricDoc = JsonDocument.Parse(lyricJson);
            if (lyricDoc.RootElement.TryGetProperty("code", out var lyricCodeProp) &&
                lyricCodeProp.ValueKind == JsonValueKind.Number &&
                lyricCodeProp.GetInt32() != 200)
            {
                return (LyricsResult.NotFound, false);
            }
            if (lyricDoc.RootElement.TryGetProperty("lrc", out var lrcObj) &&
                lrcObj.ValueKind == JsonValueKind.Object &&
                lrcObj.TryGetProperty("lyric", out var lrcTextProp) &&
                lrcTextProp.ValueKind == JsonValueKind.String)
            {
                var lrcText = lrcTextProp.GetString();
                var lines = LrcParser.Parse(lrcText);
                if (lines.Count > 0)
                    return (new LyricsResult(lines, lrcText, IsSynced: true, Found: true), true);
            }

            return (LyricsResult.NotFound, true);
        }
        catch (OperationCanceledException)
        {
            return (LyricsResult.NotFound, false);
        }
        catch
        {
            return (LyricsResult.NotFound, false);
        }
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
        var sb = new StringBuilder(input.Length);
        foreach (char c in input.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c))
                sb.Append(c);
        }
        return sb.ToString();
    }

    private static LyricsResult ParseLrclibObject(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return ParseLrclibElement(doc.RootElement);
    }

    private static LyricsResult ParseLrclibElement(JsonElement el)
    {
        if (el.ValueKind != JsonValueKind.Object)
            return LyricsResult.NotFound;

        string? syncedRaw = el.TryGetProperty("syncedLyrics", out var sProp) && sProp.ValueKind == JsonValueKind.String
            ? sProp.GetString()
            : null;
        string? plainRaw = el.TryGetProperty("plainLyrics", out var pProp) && pProp.ValueKind == JsonValueKind.String
            ? pProp.GetString()
            : null;

        var lines = LrcParser.Parse(syncedRaw);
        if (lines.Count > 0)
            return new LyricsResult(lines, plainRaw, IsSynced: true, Found: true);

        if (!string.IsNullOrWhiteSpace(plainRaw))
            return new LyricsResult(Array.Empty<LyricLine>(), plainRaw.Trim(), IsSynced: false, Found: true);

        return LyricsResult.NotFound;
    }

    public static string CleanTitle(string title) => MediaMetadataNormalizer.CleanTitle(title);

    private string GetCacheFilePath(string title, string artist)
    {
        var key = $"{title.Trim().ToLowerInvariant()}|{artist.Trim().ToLowerInvariant()}";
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
                return LyricsResult.NotFound;
            }

            var lines = LrcParser.Parse(entry.SyncedLyrics);
            return new LyricsResult(lines, entry.PlainLyrics, lines.Count > 0, true);
        }
        catch
        {
            return null;
        }
    }

    private void WriteCache(string path, LyricsResult result)
    {
        try
        {
            Directory.CreateDirectory(_cacheDir);
            string? syncedRaw = null;
            if (result.IsSynced && result.SyncedLines.Count > 0)
            {
                var sb = new StringBuilder();
                foreach (var line in result.SyncedLines)
                {
                    int totalMinutes = (int)line.Timestamp.TotalMinutes;
                    sb.Append('[')
                      .Append(totalMinutes.ToString("00"))
                      .Append(':')
                      .Append(line.Timestamp.Seconds.ToString("00"))
                      .Append('.')
                      .Append(line.Timestamp.Milliseconds.ToString("000"))
                      .Append(']')
                      .Append(line.Text)
                      .Append('\n');
                }
                syncedRaw = sb.ToString();
            }

            var entry = new CacheEntry(result.Found, syncedRaw, result.PlainLyrics, DateTimeOffset.UtcNow);
            var temp = $"{path}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(entry));
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            // Cache write failures must never break lyrics display
        }
    }

    public void Dispose()
    {
        if (_ownsHttp)
            _http.Dispose();
    }

    private sealed record CacheEntry(bool Found, string? SyncedLyrics, string? PlainLyrics, DateTimeOffset CachedAtUtc);
}
