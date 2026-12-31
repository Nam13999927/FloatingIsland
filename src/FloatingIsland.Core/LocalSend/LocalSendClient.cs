using System.ComponentModel;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace FloatingIsland.Core.LocalSend;

public sealed class LocalSendClient : IDisposable
{
    private const int StreamBufferSize = 64 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly Func<LocalSendDeviceInfo> _selfInfoFactory;
    private readonly X509Certificate2? _clientCertificate;

    public LocalSendClient(Func<LocalSendDeviceInfo> selfInfoFactory, X509Certificate2? clientCertificate = null)
    {
        _selfInfoFactory = selfInfoFactory ?? throw new ArgumentNullException(nameof(selfInfoFactory));
        _clientCertificate = clientCertificate;
    }

    public LocalSendClient(LocalSendDeviceInfo selfInfo, X509Certificate2? clientCertificate = null)
        : this(() => selfInfo, clientCertificate)
    {
    }

    private HttpClient CreateHttpClientForPeer(LocalSendPeer peer)
    {
        var expectedFp = peer.Fingerprint?.Trim();
        var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            ConnectTimeout = TimeSpan.FromSeconds(8),
            SslOptions =
            {
                RemoteCertificateValidationCallback = (_, cert, _, _) =>
                {
                    if (cert is null || string.IsNullOrWhiteSpace(expectedFp))
                        return false;

                    using var owned = cert is X509Certificate2 ? null : new X509Certificate2(cert);
                    var x509 = cert as X509Certificate2 ?? owned!;
                    return MatchesCertificateFingerprint(x509, expectedFp);
                }
            }
        };

        if (_clientCertificate is not null)
        {
            handler.SslOptions.ClientCertificates = new X509CertificateCollection { _clientCertificate };
            handler.SslOptions.LocalCertificateSelectionCallback = (_, _, _, _, _) => _clientCertificate;
        }

        return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public static bool MatchesCertificateFingerprint(X509Certificate2 cert, string? expectedFingerprint)
    {
        if (string.IsNullOrWhiteSpace(expectedFingerprint))
            return false;

        var normalized = FingerprintFormatter.Normalize(expectedFingerprint);
        if (normalized.Length == 0)
            return false;

        // 1. DER SHA-256 (standard X.509 raw bytes)
        if (MatchesSha256(cert.RawData, normalized))
            return true;

        // 2. PEM UTF-8 SHA-256 (official LocalSend v2 Flutter/Dart apps hash the PEM string)
        var pemLf = cert.ExportCertificatePem().Replace("\r\n", "\n", StringComparison.Ordinal);
        if (MatchesSha256(Encoding.UTF8.GetBytes(pemLf), normalized) ||
            MatchesSha256(Encoding.UTF8.GetBytes(pemLf + "\n"), normalized))
        {
            return true;
        }

        var pemCrLf = pemLf.Replace("\n", "\r\n", StringComparison.Ordinal);
        if (MatchesSha256(Encoding.UTF8.GetBytes(pemCrLf), normalized) ||
            MatchesSha256(Encoding.UTF8.GetBytes(pemCrLf + "\r\n"), normalized))
        {
            return true;
        }

        // 3. SPKI SHA-256 fallback
        try
        {
            var spki = cert.PublicKey.ExportSubjectPublicKeyInfo();
            if (MatchesSha256(spki, normalized))
                return true;
        }
        catch
        {
            // Ignore unsupported key formats
        }

        return false;
    }

    private static bool MatchesSha256(byte[] data, string normalizedExpectedHex)
    {
        var hash = Convert.ToHexString(SHA256.HashData(data));
        return string.Equals(hash, normalizedExpectedHex, StringComparison.OrdinalIgnoreCase);
    }

    private static string BuildBaseUrl(LocalSendPeer peer)
    {
        var protocol = string.IsNullOrWhiteSpace(peer.Protocol) ? "https" : peer.Protocol.Trim().ToLowerInvariant();
        if (!string.Equals(protocol, "https", StringComparison.Ordinal))
            throw new InvalidOperationException($"Refusing insecure LocalSend protocol '{protocol}'. HTTPS is required.");
        var host = peer.IpAddress.Trim();
        if (host.Contains(':') && !host.StartsWith('['))
            host = $"[{host}]";
        return $"{protocol}://{host}:{peer.Port}";
    }

    private static string FormatSendError(Exception ex)
    {
        Exception? cur = ex;
        while (cur is not null)
        {
            if (cur is AuthenticationException)
                return "TLS certificate mismatch with receiver.";
            if (cur is Win32Exception w32 && w32.NativeErrorCode == unchecked((int)0x80090326))
                return "TLS handshake failed with receiver (valid certificate required).";
            if (cur is SocketException se)
                return $"Could not connect to device (ensure LocalSend is open on the same Wi-Fi): {se.SocketErrorCode}.";
            if (cur is TimeoutException)
                return "Connection timed out.";
            cur = cur.InnerException;
        }

        if (ex is TaskCanceledException)
            return "Connection timed out.";

        var innermost = ex;
        while (innermost.InnerException is not null)
            innermost = innermost.InnerException;

        if (string.Equals(ex.Message, "An error occurred while sending the request.", StringComparison.Ordinal) &&
            !ReferenceEquals(innermost, ex) &&
            !string.IsNullOrWhiteSpace(innermost.Message))
        {
            return innermost.Message;
        }

        return ex.Message;
    }

    public async Task<TransferProgress> SendFilesAsync(
        LocalSendPeer peer,
        IReadOnlyList<string> paths,
        IProgress<TransferProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var entries = ExpandEntries(paths);
        if (entries.Count == 0)
        {
            return new TransferProgress(
                string.Empty,
                TransferDirection.Outgoing,
                peer.Alias,
                string.Empty,
                0,
                0,
                0,
                0,
                TransferStatus.Failed,
                ErrorMessage: "No valid files to send.");
        }

        var filesMap = new Dictionary<string, LocalSendFileMetadata>(entries.Count);
        foreach (var (id, fullPath, relativeName, size) in entries)
        {
            filesMap[id] = new LocalSendFileMetadata(id, relativeName, size, GuessMimeType(fullPath));
        }

        var totalBytes = entries.Sum(e => e.Size);
        var firstName = entries[0].RelativeName;
        string? sessionId = null;
        string baseUrl;
        try
        {
            baseUrl = BuildBaseUrl(peer);
        }
        catch (Exception ex)
        {
            var failed = new TransferProgress(string.Empty, TransferDirection.Outgoing, peer.Alias, firstName, entries.Count, 0, totalBytes, 0, TransferStatus.Failed, ErrorMessage: FormatSendError(ex));
            progress?.Report(failed);
            return failed;
        }
        using var http = CreateHttpClientForPeer(peer);

        try
        {
            var prepReq = new PrepareUploadRequest(_selfInfoFactory(), filesMap);
            using var prepContent = new StringContent(JsonSerializer.Serialize(prepReq, JsonOptions), Encoding.UTF8, "application/json");
            using var prepResp = await http.PostAsync($"{baseUrl}/api/localsend/v2/prepare-upload", prepContent, cancellationToken);

            if (prepResp.StatusCode == HttpStatusCode.Forbidden)
            {
                var rejected = new TransferProgress(string.Empty, TransferDirection.Outgoing, peer.Alias, firstName, entries.Count, 0, totalBytes, 0, TransferStatus.Rejected);
                progress?.Report(rejected);
                return rejected;
            }

            if (prepResp.StatusCode == HttpStatusCode.NoContent)
            {
                var instantDone = new TransferProgress(string.Empty, TransferDirection.Outgoing, peer.Alias, firstName, entries.Count, totalBytes, totalBytes, 100.0, TransferStatus.Completed);
                progress?.Report(instantDone);
                return instantDone;
            }

            prepResp.EnsureSuccessStatusCode();
            var prepJson = await prepResp.Content.ReadAsStringAsync(cancellationToken);
            var prepData = JsonSerializer.Deserialize<PrepareUploadResponse>(prepJson, JsonOptions)
                ?? throw new InvalidOperationException("Invalid prepare-upload response.");

            sessionId = prepData.SessionId;
            long bytesSent = 0;

            foreach (var (id, fullPath, relativeName, _) in entries)
            {
                if (!prepData.Files.TryGetValue(id, out var token))
                    continue;

                await using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, StreamBufferSize, useAsync: true);
                using var streamContent = new ProgressStreamContent(fs, StreamBufferSize, delta =>
                {
                    bytesSent += delta;
                    double pct = totalBytes > 0 ? Math.Min(100.0, bytesSent * 100.0 / totalBytes) : 100.0;
                    progress?.Report(new TransferProgress(
                        sessionId,
                        TransferDirection.Outgoing,
                        peer.Alias,
                        relativeName,
                        entries.Count,
                        bytesSent,
                        totalBytes,
                        pct,
                        TransferStatus.Transferring));
                });
                streamContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

                var uploadUrl = $"{baseUrl}/api/localsend/v2/upload?sessionId={Uri.EscapeDataString(sessionId)}&fileId={Uri.EscapeDataString(id)}&token={Uri.EscapeDataString(token)}";
                using var uploadResp = await http.PostAsync(uploadUrl, streamContent, cancellationToken);
                uploadResp.EnsureSuccessStatusCode();
            }

            var completed = new TransferProgress(sessionId, TransferDirection.Outgoing, peer.Alias, firstName, entries.Count, totalBytes, totalBytes, 100.0, TransferStatus.Completed);
            progress?.Report(completed);
            return completed;
        }
        catch (OperationCanceledException)
        {
            if (sessionId is not null)
                await TryCancelRemoteAsync(http, baseUrl, sessionId);

            var cancelled = new TransferProgress(sessionId ?? string.Empty, TransferDirection.Outgoing, peer.Alias, firstName, entries.Count, 0, totalBytes, 0, TransferStatus.Cancelled);
            progress?.Report(cancelled);
            return cancelled;
        }
        catch (Exception ex)
        {
            var failed = new TransferProgress(sessionId ?? string.Empty, TransferDirection.Outgoing, peer.Alias, firstName, entries.Count, 0, totalBytes, 0, TransferStatus.Failed, ErrorMessage: FormatSendError(ex));
            progress?.Report(failed);
            return failed;
        }
    }

    public async Task<TransferProgress> SendTextAsync(
        LocalSendPeer peer,
        string text,
        IProgress<TransferProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var fileId = "text-1";
        var filesMap = new Dictionary<string, LocalSendFileMetadata>
        {
            [fileId] = new LocalSendFileMetadata(fileId, "message.txt", bytes.LongLength, "text/plain", Preview: text)
        };

        string? sessionId = null;
        string baseUrl;
        try
        {
            baseUrl = BuildBaseUrl(peer);
        }
        catch (Exception ex)
        {
            var failed = new TransferProgress(string.Empty, TransferDirection.Outgoing, peer.Alias, "message.txt", 1, 0, bytes.Length, 0, TransferStatus.Failed, ErrorMessage: FormatSendError(ex));
            progress?.Report(failed);
            return failed;
        }
        using var http = CreateHttpClientForPeer(peer);

        try
        {
            var prepReq = new PrepareUploadRequest(_selfInfoFactory(), filesMap);
            using var prepContent = new StringContent(JsonSerializer.Serialize(prepReq, JsonOptions), Encoding.UTF8, "application/json");
            using var prepResp = await http.PostAsync($"{baseUrl}/api/localsend/v2/prepare-upload", prepContent, cancellationToken);

            if (prepResp.StatusCode == HttpStatusCode.Forbidden)
            {
                var rejected = new TransferProgress(string.Empty, TransferDirection.Outgoing, peer.Alias, "message.txt", 1, 0, bytes.Length, 0, TransferStatus.Rejected);
                progress?.Report(rejected);
                return rejected;
            }

            if (prepResp.StatusCode == HttpStatusCode.NoContent)
            {
                var instantDone = new TransferProgress(string.Empty, TransferDirection.Outgoing, peer.Alias, "message.txt", 1, bytes.Length, bytes.Length, 100.0, TransferStatus.Completed);
                progress?.Report(instantDone);
                return instantDone;
            }

            prepResp.EnsureSuccessStatusCode();
            var prepData = JsonSerializer.Deserialize<PrepareUploadResponse>(await prepResp.Content.ReadAsStringAsync(cancellationToken), JsonOptions)
                ?? throw new InvalidOperationException("Invalid prepare-upload response.");

            sessionId = prepData.SessionId;
            if (prepData.Files.TryGetValue(fileId, out var token))
            {
                using var body = new ByteArrayContent(bytes);
                body.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
                var uploadUrl = $"{baseUrl}/api/localsend/v2/upload?sessionId={Uri.EscapeDataString(sessionId)}&fileId={Uri.EscapeDataString(fileId)}&token={Uri.EscapeDataString(token)}";
                using var uploadResp = await http.PostAsync(uploadUrl, body, cancellationToken);
                uploadResp.EnsureSuccessStatusCode();
            }

            var completed = new TransferProgress(sessionId, TransferDirection.Outgoing, peer.Alias, "message.txt", 1, bytes.Length, bytes.Length, 100.0, TransferStatus.Completed);
            progress?.Report(completed);
            return completed;
        }
        catch (OperationCanceledException)
        {
            if (sessionId is not null)
                await TryCancelRemoteAsync(http, baseUrl, sessionId);
            var cancelled = new TransferProgress(sessionId ?? string.Empty, TransferDirection.Outgoing, peer.Alias, "message.txt", 1, 0, bytes.Length, 0, TransferStatus.Cancelled);
            progress?.Report(cancelled);
            return cancelled;
        }
        catch (Exception ex)
        {
            var failed = new TransferProgress(sessionId ?? string.Empty, TransferDirection.Outgoing, peer.Alias, "message.txt", 1, 0, bytes.Length, 0, TransferStatus.Failed, ErrorMessage: FormatSendError(ex));
            progress?.Report(failed);
            return failed;
        }
    }

    private static async Task TryCancelRemoteAsync(HttpClient http, string baseUrl, string sessionId)
    {
        try
        {
            using var cancelCts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await http.PostAsync($"{baseUrl}/api/localsend/v2/cancel?sessionId={Uri.EscapeDataString(sessionId)}", null, cancelCts.Token);
        }
        catch
        {
            // Ignore cancel errors
        }
    }

    public void Dispose() { }

    private static List<(string Id, string FullPath, string RelativeName, long Size)> ExpandEntries(IReadOnlyList<string> paths)
    {
        var results = new List<(string, string, string, long)>();
        int idx = 1;

        foreach (var rawPath in paths)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
                continue;

            var fullPath = Path.GetFullPath(rawPath);
            if (File.Exists(fullPath))
            {
                var fi = new FileInfo(fullPath);
                results.Add(($"f{idx++}", fullPath, fi.Name, fi.Length));
            }
            else if (Directory.Exists(fullPath))
            {
                var rootParent = Path.GetDirectoryName(fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? fullPath;
                foreach (var file in Directory.EnumerateFiles(fullPath, "*", SearchOption.AllDirectories))
                {
                    var fi = new FileInfo(file);
                    var rel = Path.GetRelativePath(rootParent, file).Replace('\\', '/');
                    results.Add(($"f{idx++}", file, rel, fi.Length));
                }
            }
        }

        return results;
    }

    private static string GuessMimeType(string filePath) =>
        Path.GetExtension(filePath).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".mp4" => "video/mp4",
            ".pdf" => "application/pdf",
            ".txt" or ".md" or ".json" => "text/plain",
            _ => "application/octet-stream"
        };

    private sealed class ProgressStreamContent : HttpContent
    {
        private readonly Stream _source;
        private readonly int _bufferSize;
        private readonly Action<int> _onChunkWritten;

        public ProgressStreamContent(Stream source, int bufferSize, Action<int> onChunkWritten)
        {
            _source = source;
            _bufferSize = bufferSize;
            _onChunkWritten = onChunkWritten;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            var buffer = new byte[_bufferSize];
            int read;
            while ((read = await _source.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await stream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                _onChunkWritten(read);
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            if (_source.CanSeek)
            {
                length = _source.Length;
                return true;
            }
            length = 0;
            return false;
        }
    }
}
