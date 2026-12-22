using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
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

public sealed partial class SyncedLyricsService : IDisposable
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan NegativeCacheTtl = TimeSpan.FromHours(24);

    private readonly AppSettings _settings;
    private readonly string _cacheDir;
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    [GeneratedRegex(@"\s*(\([^)]*(official|mv|video|audio|lyric|visualizer|hd|4k)[^)]*\)|\[[^\]]*(official|mv|video|audio|lyric|visualizer|hd|4k)[^\]]*\])", RegexOptions.IgnoreCase)]
    private static partial Regex NoiseSuffixRegex();

    public SyncedLyricsService(AppSettings settings, string? cacheDir = null, HttpClient? httpClient = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _cacheDir = cacheDir ?? Path.Combine(SettingsStore.GetDefaultAppDataDir(), "lyrics-cache");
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

        var cachePath = GetCacheFilePath(title, artist);
        var cached = TryReadCache(cachePath);
        if (cached is not null)
            return cached;

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(RequestTimeout);

        try
        {
            var (result, exactDefinitive) = await FetchExactAsync(title, artist, duration, timeoutCts.Token).ConfigureAwait(false);
            bool definitive = exactDefinitive;
            if (!result.Found)
            {
                var cleanedTitle = CleanTitle(title);
                var (searchResult, searchDefinitive) = await FetchSearchFallbackAsync(cleanedTitle, artist, timeoutCts.Token).ConfigureAwait(false);
                result = searchResult;
                definitive = exactDefinitive && searchDefinitive;
            }

            if (result.Found || definitive)
                WriteCache(cachePath, result);
            return result;
        }
        catch (OperationCanceledException)
        {
            return LyricsResult.NotFound;
        }
        catch
        {
            return LyricsResult.NotFound;
        }
    }

    private async Task<(LyricsResult Result, bool Definitive)> FetchExactAsync(string title, string artist, TimeSpan duration, CancellationToken ct)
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
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
            return (LyricsResult.NotFound, true);
        if (!resp.IsSuccessStatusCode)
            return (LyricsResult.NotFound, false);

        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var parsed = ParseLrclibObject(json);
        return (parsed, true);
    }

    private async Task<(LyricsResult Result, bool Definitive)> FetchSearchFallbackAsync(string cleanedTitle, string artist, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cleanedTitle))
            return (LyricsResult.NotFound, true);

        var qs = new StringBuilder("https://lrclib.net/api/search?track_name=");
        qs.Append(Uri.EscapeDataString(cleanedTitle));
        if (!string.IsNullOrWhiteSpace(artist))
        {
            qs.Append("&artist_name=");
            qs.Append(Uri.EscapeDataString(artist.Trim()));
        }

        using var resp = await _http.GetAsync(qs.ToString(), ct).ConfigureAwait(false);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
            return (LyricsResult.NotFound, true);
        if (!resp.IsSuccessStatusCode)
            return (LyricsResult.NotFound, false);

        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
            return (LyricsResult.NotFound, true);

        LyricsResult? plainCandidate = null;
        foreach (var el in doc.RootElement.EnumerateArray())
        {
            var parsed = ParseLrclibElement(el);
            if (parsed.IsSynced)
                return (parsed, true);
            if (parsed.Found && plainCandidate is null)
                plainCandidate = parsed;
        }

        return (plainCandidate ?? LyricsResult.NotFound, true);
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

    public static string CleanTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return string.Empty;

        var cleaned = NoiseSuffixRegex().Replace(title, string.Empty);
        int pipeIdx = cleaned.IndexOf('|');
        if (pipeIdx > 2)
            cleaned = cleaned[..pipeIdx];
        return cleaned.Trim();
    }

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
            var temp = path + ".tmp";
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
