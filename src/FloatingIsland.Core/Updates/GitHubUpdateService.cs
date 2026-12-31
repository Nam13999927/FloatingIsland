using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace FloatingIsland.Core.Updates;

public sealed class GitHubUpdateService : IDisposable
{
    public const string DefaultRepoOwner = "Nam13999927";
    public const string DefaultRepoName = "FloatingIsland";
    public const string ChecksumsFileName = "SHA256SUMS.txt";

    private readonly HttpClient _http;
    private readonly bool _ownsClient;
    private readonly string _latestReleaseApiUrl;
    private readonly bool _allowCustomDownloadHostForTests;

    public GitHubUpdateService(
        HttpMessageHandler? handler = null,
        string repoOwner = DefaultRepoOwner,
        string repoName = DefaultRepoName,
        bool allowCustomDownloadHostForTests = false)
    {
        _latestReleaseApiUrl = $"https://api.github.com/repos/{repoOwner}/{repoName}/releases/latest";
        _allowCustomDownloadHostForTests = allowCustomDownloadHostForTests;
        if (handler is not null)
        {
            _http = new HttpClient(handler, disposeHandler: false);
            _ownsClient = true;
        }
        else
        {
            _http = new HttpClient();
            _ownsClient = true;
        }

        _http.Timeout = TimeSpan.FromSeconds(15);
        _http.DefaultRequestHeaders.UserAgent.Clear();
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("FloatingIsland-Updater", "2.0"));
        _http.DefaultRequestHeaders.Accept.Clear();
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
    }

    public static string GetTempUpdateDirectory() =>
        Path.Combine(Path.GetTempPath(), "FloatingIslandUpdate");

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(SemVer currentVersion, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        try
        {
            using var response = await _http.GetAsync(_latestReleaseApiUrl, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return new UpdateCheckResult(UpdateCheckOutcome.FailedSilently, null, now);

            string json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var release = ParseLatestReleaseJson(json);
            if (release is null)
                return new UpdateCheckResult(UpdateCheckOutcome.UpToDate, null, now);

            if (release.ParsedVersion > currentVersion)
                return new UpdateCheckResult(UpdateCheckOutcome.UpdateAvailable, release, now);

            return new UpdateCheckResult(UpdateCheckOutcome.UpToDate, null, now);
        }
        catch
        {
            // Offline, timeout, rate limit, or JSON parse failure: stay completely silent.
            return new UpdateCheckResult(UpdateCheckOutcome.FailedSilently, null, now);
        }
    }

    public UpdateReleaseInfo? ParseLatestReleaseJson(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;

            bool draft = root.TryGetProperty("draft", out var draftProp) && draftProp.GetBoolean();
            bool prerelease = root.TryGetProperty("prerelease", out var preProp) && preProp.GetBoolean();
            if (draft || prerelease)
                return null;

            string tagName = root.TryGetProperty("tag_name", out var tagProp) ? (tagProp.GetString() ?? string.Empty) : string.Empty;
            if (!SemVer.TryParse(tagName, out var parsed) || parsed.IsPreRelease)
                return null;

            string htmlUrl = root.TryGetProperty("html_url", out var htmlProp) ? (htmlProp.GetString() ?? string.Empty) : string.Empty;
            if (!IsSafeReleasePageUrl(htmlUrl))
                htmlUrl = $"https://github.com/{DefaultRepoOwner}/{DefaultRepoName}/releases/latest";
            string body = root.TryGetProperty("body", out var bodyProp) ? (bodyProp.GetString() ?? string.Empty) : string.Empty;

            string expectedSetupName = $"FloatingIsland-v{parsed.ToNormalizedString()}-Setup.exe";
            string expectedZipName = $"FloatingIsland-v{parsed.ToNormalizedString()}-win-x64.zip";

            string? setupName = null, setupUrl = null;
            string? zipName = null, zipUrl = null;
            string? checksumsUrl = null;

            if (root.TryGetProperty("assets", out var assetsProp) && assetsProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsProp.EnumerateArray())
                {
                    string name = asset.TryGetProperty("name", out var n) ? (n.GetString() ?? string.Empty) : string.Empty;
                    string url = asset.TryGetProperty("browser_download_url", out var u) ? (u.GetString() ?? string.Empty) : string.Empty;
                    if (!IsAllowedDownloadUrl(url))
                        continue;

                    if (string.Equals(name, expectedSetupName, StringComparison.OrdinalIgnoreCase))
                    {
                        setupName = name;
                        setupUrl = url;
                    }
                    else if (string.Equals(name, expectedZipName, StringComparison.OrdinalIgnoreCase))
                    {
                        zipName = name;
                        zipUrl = url;
                    }
                    else if (string.Equals(name, ChecksumsFileName, StringComparison.OrdinalIgnoreCase))
                    {
                        checksumsUrl = url;
                    }
                }
            }

            return new UpdateReleaseInfo(
                Version: parsed.ToNormalizedString(),
                ParsedVersion: parsed,
                TagName: tagName,
                HtmlUrl: htmlUrl,
                Body: body,
                SetupAssetName: setupName,
                SetupAssetUrl: setupUrl,
                ZipAssetName: zipName,
                ZipAssetUrl: zipUrl,
                ChecksumsAssetUrl: checksumsUrl);
        }
        catch
        {
            return null;
        }
    }

    public async Task<VerifiedDownloadResult> DownloadAndVerifyAsync(
        UpdateReleaseInfo release,
        UpdateInstallKind installKind,
        string? destinationDir = null,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        bool isPortable = installKind == UpdateInstallKind.Portable;
        string? assetName = isPortable ? release.ZipAssetName : release.SetupAssetName;
        string? assetUrl = isPortable ? release.ZipAssetUrl : release.SetupAssetUrl;

        if (string.IsNullOrWhiteSpace(assetName) || string.IsNullOrWhiteSpace(assetUrl))
        {
            return new VerifiedDownloadResult(
                false, false, null, null,
                isPortable
                    ? $"Bản phát hành v{release.Version} thiếu tệp portable (.zip)."
                    : $"Bản phát hành v{release.Version} thiếu tệp cài đặt (Setup.exe).");
        }

        if (string.IsNullOrWhiteSpace(release.ChecksumsAssetUrl))
        {
            return new VerifiedDownloadResult(
                false, false, null, null,
                $"Bản phát hành v{release.Version} thiếu tệp {ChecksumsFileName} bắt buộc. Đã hủy cài đặt.");
        }

        if (!IsAllowedDownloadUrl(assetUrl) || !IsAllowedDownloadUrl(release.ChecksumsAssetUrl))
        {
            return new VerifiedDownloadResult(
                false, false, null, null,
                "Đường dẫn tải không hợp lệ (chỉ chấp nhận HTTPS từ GitHub).");
        }

        string targetDir = string.IsNullOrWhiteSpace(destinationDir) ? GetTempUpdateDirectory() : destinationDir;
        Directory.CreateDirectory(targetDir);

        string finalPath = Path.Combine(targetDir, assetName);
        string partPath = finalPath + ".part";
        string checksumsPath = Path.Combine(targetDir, $"{ChecksumsFileName}.{Guid.NewGuid():N}");

        try
        {
            // 1. Download mandatory SHA256SUMS.txt first (capped at 64 KB)
            const int MaxChecksumsBytes = 65_536;
            string checksumsText;
            using (var csResp = await _http.GetAsync(release.ChecksumsAssetUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                if (!csResp.IsSuccessStatusCode)
                {
                    return new VerifiedDownloadResult(
                        false, false, null, null,
                        $"Không tải được tệp {ChecksumsFileName} (HTTP {(int)csResp.StatusCode}). Đã hủy cài đặt.");
                }

                string? finalCsUrl = csResp.RequestMessage?.RequestUri?.AbsoluteUri;
                if (!string.IsNullOrWhiteSpace(finalCsUrl) && !IsAllowedDownloadUrl(finalCsUrl))
                {
                    return new VerifiedDownloadResult(
                        false, false, null, null,
                        $"Đường dẫn chuyển hướng của {ChecksumsFileName} không hợp lệ. Đã hủy cài đặt.");
                }

                if (csResp.Content.Headers.ContentLength is long csLen && csLen > MaxChecksumsBytes)
                {
                    return new VerifiedDownloadResult(
                        false, false, null, null,
                        $"Tệp {ChecksumsFileName} vượt quá giới hạn kích thước cho phép (64 KB). Đã hủy cài đặt.");
                }

                await using var csStream = await csResp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                using var ms = new MemoryStream();
                byte[] csBuf = new byte[4096];
                int csTotal = 0;
                int csRead;
                while ((csRead = await csStream.ReadAsync(csBuf, ct).ConfigureAwait(false)) > 0)
                {
                    csTotal += csRead;
                    if (csTotal > MaxChecksumsBytes)
                    {
                        return new VerifiedDownloadResult(
                            false, false, null, null,
                            $"Tệp {ChecksumsFileName} vượt quá giới hạn kích thước cho phép (64 KB). Đã hủy cài đặt.");
                    }
                    ms.Write(csBuf, 0, csRead);
                }
                checksumsText = System.Text.Encoding.UTF8.GetString(ms.ToArray());
            }

            if (!Sha256SumsParser.TryGetHashForAsset(checksumsText, assetName, out string expectedSha256))
            {
                return new VerifiedDownloadResult(
                    false, false, null, null,
                    $"Không tìm thấy mã SHA-256 cho '{assetName}' trong {ChecksumsFileName}. Đã hủy cài đặt.");
            }

            // 2. Download target asset to .part file with progress reporting
            TryDeleteFile(partPath);
            TryDeleteFile(finalPath);

            using (var req = new HttpRequestMessage(HttpMethod.Get, assetUrl))
            using (var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                if (!resp.IsSuccessStatusCode)
                {
                    return new VerifiedDownloadResult(
                        false, false, null, null,
                        $"Tải bản cập nhật thất bại (HTTP {(int)resp.StatusCode}).");
                }

                string? finalAssetUrl = resp.RequestMessage?.RequestUri?.AbsoluteUri;
                if (!string.IsNullOrWhiteSpace(finalAssetUrl) && !IsAllowedDownloadUrl(finalAssetUrl))
                {
                    return new VerifiedDownloadResult(
                        false, false, null, null,
                        "Đường dẫn chuyển hướng tải tệp không hợp lệ (chỉ chấp nhận HTTPS từ GitHub).");
                }

                long? totalBytes = resp.Content.Headers.ContentLength;
                var readTimeout = TimeSpan.FromSeconds(45);
                await using var netStream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using (var fs = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                {
                    byte[] buffer = new byte[81920];
                    long received = 0;
                    int read;
                    while (true)
                    {
                        using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        readCts.CancelAfter(readTimeout);
                        try
                        {
                            read = await netStream.ReadAsync(buffer, readCts.Token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                        {
                            TryDeleteFile(partPath);
                            return new VerifiedDownloadResult(
                                false, false, null, null,
                                "Kết nối tải bản cập nhật bị gián đoạn quá lâu (timeout). Vui lòng thử lại.");
                        }

                        if (read <= 0)
                            break;

                        await fs.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                        received += read;
                        if (totalBytes.HasValue && totalBytes.Value > 0)
                        {
                            double pct = Math.Clamp(received * 100.0 / totalBytes.Value, 0.0, 100.0);
                            progress?.Report(pct);
                        }
                    }
                    await fs.FlushAsync(ct).ConfigureAwait(false);
                }
            }

            ct.ThrowIfCancellationRequested();

            // 3. Mandatory SHA-256 verification
            string actualSha256 = await ComputeSha256HexAsync(partPath, ct).ConfigureAwait(false);
            if (!string.Equals(actualSha256, expectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                TryDeleteFile(partPath);
                return new VerifiedDownloadResult(
                    false, false, null, null,
                    $"Kiểm tra SHA-256 thất bại (tệp có thể bị lỗi hoặc bị thay đổi). Đã xóa tệp tải về.");
            }

            File.Move(partPath, finalPath, overwrite: true);
            progress?.Report(100.0);
            return new VerifiedDownloadResult(true, false, finalPath, actualSha256, null);
        }
        catch (OperationCanceledException)
        {
            TryDeleteFile(partPath);
            TryDeleteFile(finalPath);
            return new VerifiedDownloadResult(false, true, null, null, "Đã hủy tải bản cập nhật.");
        }
        catch (Exception ex)
        {
            TryDeleteFile(partPath);
            TryDeleteFile(finalPath);
            return new VerifiedDownloadResult(false, false, null, null, $"Lỗi khi tải bản cập nhật: {ex.Message}");
        }
        finally
        {
            TryDeleteFile(checksumsPath);
        }
    }

    public static async Task<string> ComputeSha256HexAsync(string filePath, CancellationToken ct = default)
    {
        using var sha = SHA256.Create();
        await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        byte[] hash = await sha.ComputeHashAsync(fs, ct).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static bool IsSafeReleasePageUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return false;
        return string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase);
    }

    private bool IsAllowedDownloadUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;

        if (_allowCustomDownloadHostForTests)
            return true;

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return false;

        string host = uri.Host.ToLowerInvariant();
        return host == "github.com"
               || host == "objects.githubusercontent.com"
               || host.EndsWith(".githubusercontent.com", StringComparison.Ordinal);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Ignore cleanup errors
        }
    }

    public void Dispose()
    {
        if (_ownsClient)
            _http.Dispose();
    }
}
