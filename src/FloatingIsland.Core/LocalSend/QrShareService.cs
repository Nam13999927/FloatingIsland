using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Net.Codecrete.QrCodeGenerator;

namespace FloatingIsland.Core.LocalSend;

public sealed class QrShareService : IAsyncDisposable
{
    public const int MaxDirectTextUtf8Bytes = 256;
    public const int MaxDirectUrlUtf8Bytes = 1024;
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromMinutes(5);

    private readonly Func<string?> _lanIpProvider;
    private readonly TimeSpan _ttl;
    private readonly TimeSpan _postDownloadCloseDelay;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);

    private MiniHttpServer? _server;
    private CancellationTokenSource? _expiryCts;
    private Action? _sessionCleanup;
    private int _activeSessionEpoch;
    private QrShareSessionInfo? _currentSession;

    public QrShareSessionInfo? CurrentSession
    {
        get { lock (_gate) return _currentSession; }
    }

    public event Action<QrShareSessionInfo?>? SessionChanged;
    public event Action<string>? SessionCompletedAutoClosed;
    public event Action? SessionExpired;

    public QrShareService(
        Func<string?>? lanIpProvider = null,
        TimeSpan? ttl = null,
        TimeSpan? postDownloadCloseDelay = null)
    {
        _lanIpProvider = lanIpProvider ?? LanAddressResolver.GetBestLanIpv4Address;
        _ttl = ttl ?? DefaultTtl;
        _postDownloadCloseDelay = postDownloadCloseDelay ?? TimeSpan.FromMilliseconds(1500);
    }

    public static bool IsLanOrLoopbackAddress(IPAddress? address)
    {
        if (address is null)
            return false;

        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        if (IPAddress.IsLoopback(address))
            return true;

        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && bytes.Length == 4)
        {
            if (bytes[0] == 10) return true;
            if (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) return true;
            if (bytes[0] == 192 && bytes[1] == 168) return true;
            if (bytes[0] == 169 && bytes[1] == 254) return true;
            return false;
        }

        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 && bytes.Length == 16)
        {
            if (address.IsIPv6LinkLocal) return true;
            if ((bytes[0] & 0xFE) == 0xFC) return true; // ULA fc00::/7
            return false;
        }

        return false;
    }

    public static QrShareMode ClassifyTextPayload(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return QrShareMode.DirectText;

        var trimmed = text.Trim();
        if (!trimmed.Contains('\n') &&
            !trimmed.Contains('\r') &&
            Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) &&
            (string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase)) &&
            Encoding.UTF8.GetByteCount(trimmed) <= MaxDirectUrlUtf8Bytes)
        {
            return QrShareMode.DirectUrl;
        }

        return Encoding.UTF8.GetByteCount(text) <= MaxDirectTextUtf8Bytes
            ? QrShareMode.DirectText
            : QrShareMode.LocalLongText;
    }

    public static QrMatrixData EncodeQr(string payload)
    {
        var qr = QrCode.EncodeText(payload, QrCode.Ecc.Medium);
        var modules = new bool[qr.Size * qr.Size];
        for (int y = 0; y < qr.Size; y++)
        {
            for (int x = 0; x < qr.Size; x++)
            {
                modules[y * qr.Size + x] = qr.GetModule(x, y);
            }
        }
        return new QrMatrixData(qr.Size, modules);
    }

    public async Task<QrShareStartResult> StartTextOrUrlAsync(string text, NetworkTrustLevel networkTrust)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new QrShareStartResult(false, null, null, "Nothing to share");

        var mode = ClassifyTextPayload(text);
        if (mode is QrShareMode.DirectUrl or QrShareMode.DirectText)
        {
            var trimmed = mode == QrShareMode.DirectUrl ? text.Trim() : text;
            QrMatrixData matrix;
            try
            {
                matrix = EncodeQr(trimmed);
            }
            catch (Exception)
            {
                return new QrShareStartResult(false, null, null, "Content too large for QR");
            }

            string title = mode == QrShareMode.DirectUrl && Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
                ? uri.Host
                : "Text QR";
            string subtitle = mode == QrShareMode.DirectUrl
                ? "Scan to open link"
                : $"{Encoding.UTF8.GetByteCount(trimmed)} bytes · Direct QR";

            QrShareSessionInfo session;
            await _lifecycleLock.WaitAsync().ConfigureAwait(false);
            try
            {
                await StopUnlockedAsync(emitNullEvent: false).ConfigureAwait(false);
                int epoch;
                lock (_gate)
                {
                    epoch = ++_activeSessionEpoch;
                    session = new QrShareSessionInfo(
                        mode,
                        title,
                        subtitle,
                        trimmed,
                        IsTokenizedHttp: false,
                        ExpiresAtUtc: null,
                        FileCount: 0,
                        TotalBytes: Encoding.UTF8.GetByteCount(trimmed),
                        DownloadCount: 0,
                        SessionId: epoch);
                    _currentSession = session;
                }
            }
            finally
            {
                _lifecycleLock.Release();
            }

            SessionChanged?.Invoke(session);
            return new QrShareStartResult(true, session, matrix, null);
        }

        // LocalLongText (> 256 UTF-8 bytes)
        if (networkTrust == NetworkTrustLevel.Public)
            return new QrShareStartResult(false, null, null, "QR file share disabled on Public Wi-Fi");

        var lanIp = _lanIpProvider();
        if (string.IsNullOrWhiteSpace(lanIp))
            return new QrShareStartResult(false, null, null, "No active LAN connection");

        return await StartHttpServerAsync(
            lanIp,
            QrShareMode.LocalLongText,
            files: Array.Empty<SharedFileEntry>(),
            longText: text,
            title: "Long text",
            subtitle: $"{Encoding.UTF8.GetByteCount(text)} bytes · Same Wi-Fi");
    }

    public async Task<QrShareStartResult> StartFilesAsync(IReadOnlyList<string> filePaths, NetworkTrustLevel networkTrust)
    {
        var files = new List<SharedFileEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in filePaths)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;
            if (Directory.Exists(raw))
                return new QrShareStartResult(false, null, null, "Folders cannot be shared via QR yet");
            if (!File.Exists(raw))
                continue;
            var full = Path.GetFullPath(raw);
            if (!seen.Add(full))
                continue;
            var fi = new FileInfo(full);
            files.Add(new SharedFileEntry(full, fi.Name, fi.Length));
        }

        if (files.Count == 0)
            return new QrShareStartResult(false, null, null, "No valid files to share");

        if (networkTrust == NetworkTrustLevel.Public)
            return new QrShareStartResult(false, null, null, "QR file share disabled on Public Wi-Fi");

        var lanIp = _lanIpProvider();
        if (string.IsNullOrWhiteSpace(lanIp))
            return new QrShareStartResult(false, null, null, "No active LAN connection");

        long totalBytes = files.Sum(f => f.SizeBytes);
        string title = files.Count == 1 ? files[0].FileName : $"{files.Count} files";
        string subtitle = files.Count == 1
            ? $"{FormatBytes(totalBytes)} · Same Wi-Fi"
            : $"{FormatBytes(totalBytes)} · Same Wi-Fi";

        return await StartHttpServerAsync(lanIp, QrShareMode.LocalFiles, files, longText: null, title, subtitle);
    }

    private sealed record SharedFileEntry(string FullPath, string FileName, long SizeBytes);

    private async Task<QrShareStartResult> StartHttpServerAsync(
        string lanIp,
        QrShareMode mode,
        IReadOnlyList<SharedFileEntry> files,
        string? longText,
        string title,
        string subtitle)
    {
        QrShareSessionInfo? createdSession = null;
        QrMatrixData? createdMatrix = null;
        string? errorMessage = null;

        await _lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopUnlockedAsync(emitNullEvent: false).ConfigureAwait(false);

            int epoch;
            lock (_gate)
            {
                epoch = ++_activeSessionEpoch;
            }

            string token = GenerateUrlSafeToken();
            byte[] expectedTokenBytes = Encoding.UTF8.GetBytes(token);
            var downloadedIndices = new ConcurrentDictionary<int, bool>();
            var claimedIndices = new ConcurrentDictionary<int, bool>();
            int zipClaimed = 0;
            int downloadCount = 0;
            int tokenConsumed = 0;
            int autoCloseTriggered = 0;
            long totalBytes = mode == QrShareMode.LocalLongText
                ? Encoding.UTF8.GetByteCount(longText ?? string.Empty)
                : files.Sum(f => f.SizeBytes);
            var textBytes = mode == QrShareMode.LocalLongText
                ? Encoding.UTF8.GetBytes(longText ?? string.Empty)
                : Array.Empty<byte>();
            int expectedItemsCount = mode == QrShareMode.LocalLongText ? 1 : files.Count;

            var zipGate = new SemaphoreSlim(1, 1);
            string? cachedZipPath = null;
            void CleanupZip()
            {
                var p = Interlocked.Exchange(ref cachedZipPath, null);
                if (p is not null)
                {
                    try { if (File.Exists(p)) File.Delete(p); } catch { }
                }
                zipGate.Dispose();
            }

            bool IsValidToken(string? candidate)
            {
                if (Volatile.Read(ref tokenConsumed) != 0)
                    return false;
                if (string.IsNullOrEmpty(candidate))
                    return false;
                var actualBytes = Encoding.UTF8.GetBytes(candidate);
                if (actualBytes.Length != expectedTokenBytes.Length)
                    return false;
                return CryptographicOperations.FixedTimeEquals(actualBytes, expectedTokenBytes);
            }

            void RecordCompletedDownload(int? index, bool isZipAll)
            {
                int count = Interlocked.Increment(ref downloadCount);
                if (index.HasValue)
                    downloadedIndices[index.Value] = true;

                QrShareSessionInfo? updated = null;
                lock (_gate)
                {
                    if (_activeSessionEpoch == epoch && _currentSession is not null)
                    {
                        _currentSession = _currentSession with { DownloadCount = count };
                        updated = _currentSession;
                    }
                }
                if (updated is not null)
                    SessionChanged?.Invoke(updated);

                bool shouldClose = isZipAll || expectedItemsCount <= 1 || downloadedIndices.Count >= expectedItemsCount;
                if (shouldClose)
                {
                    // Immediately invalidate the token before the delayed server shutdown so a second download is rejected right away.
                    Interlocked.Exchange(ref tokenConsumed, 1);
                }

                if (shouldClose && Interlocked.CompareExchange(ref autoCloseTriggered, 1, 0) == 0)
                {
                    _ = Task.Run(async () =>
                    {
                        try { await Task.Delay(_postDownloadCloseDelay).ConfigureAwait(false); } catch { }
                        bool closed = await StopIfEpochAsync(epoch).ConfigureAwait(false);
                        if (closed)
                            SessionCompletedAutoClosed?.Invoke("Download complete");
                    });
                }
            }

            MiniHttpServer? server = null;
            try
            {
                server = new MiniHttpServer(async ctx =>
                {
                    if (!string.Equals(ctx.Method, "GET", StringComparison.OrdinalIgnoreCase) && !ctx.IsHead)
                    {
                        await ctx.WriteStatusAsync(405).ConfigureAwait(false);
                        return;
                    }

                    // Expected routes:
                    //   /q/{tok}
                    //   /q/{tok}/dl/{index}
                    //   /q/{tok}/zip
                    var path = ctx.Path;
                    if (!path.StartsWith("/q/", StringComparison.Ordinal))
                    {
                        await ctx.WriteStatusAsync(404).ConfigureAwait(false);
                        return;
                    }

                    var rest = path[3..];
                    var parts = rest.Split('/', StringSplitOptions.None);
                    if (parts.Length == 0 || string.IsNullOrEmpty(parts[0]))
                    {
                        await ctx.WriteStatusAsync(404).ConfigureAwait(false);
                        return;
                    }

                    string tok;
                    try
                    {
                        tok = Uri.UnescapeDataString(parts[0]);
                    }
                    catch (UriFormatException)
                    {
                        SetSecurityHeaders(ctx);
                        await ctx.WriteStatusAsync(400).ConfigureAwait(false);
                        return;
                    }

                    SetSecurityHeaders(ctx);
                    if (!IsLanOrLoopbackAddress(ctx.RemoteIpAddress))
                    {
                        await ctx.WriteStatusAsync(403).ConfigureAwait(false);
                        return;
                    }

                    if (parts.Length == 1)
                    {
                        if (!IsValidToken(tok))
                        {
                            await ctx.WriteStatusAsync(404).ConfigureAwait(false);
                            return;
                        }

                        var html = mode == QrShareMode.LocalLongText
                            ? BuildLongTextHtml(tok, longText ?? string.Empty, totalBytes)
                            : BuildFilesHtml(tok, files, totalBytes);
                        await ctx.WriteTextAsync(html, "text/html; charset=utf-8").ConfigureAwait(false);
                        return;
                    }

                    if (parts.Length == 3 && string.Equals(parts[1], "dl", StringComparison.Ordinal) &&
                        int.TryParse(parts[2], out int index))
                    {
                        if (!IsValidToken(tok))
                        {
                            await ctx.WriteStatusAsync(404).ConfigureAwait(false);
                            return;
                        }
                        if (downloadedIndices.ContainsKey(index))
                        {
                            await ctx.WriteStatusAsync(410).ConfigureAwait(false);
                            return;
                        }

                        ctx.ResponseHeaders["Accept-Ranges"] = "none";

                        if (mode == QrShareMode.LocalLongText)
                        {
                            if (index != 0)
                            {
                                await ctx.WriteStatusAsync(404).ConfigureAwait(false);
                                return;
                            }
                            if (!ctx.IsHead && !claimedIndices.TryAdd(0, true))
                            {
                                await ctx.WriteStatusAsync(410).ConfigureAwait(false);
                                return;
                            }
                            SetAttachmentHeader(ctx, "shared-text.txt");
                            await ctx.WriteBytesAsync(textBytes, "text/plain; charset=utf-8").ConfigureAwait(false);
                            if (!ctx.IsHead && !ctx.RequestAborted.IsCancellationRequested)
                                RecordCompletedDownload(0, isZipAll: false);
                            else if (!ctx.IsHead)
                                claimedIndices.TryRemove(0, out _);
                            return;
                        }

                        if (index < 0 || index >= files.Count)
                        {
                            await ctx.WriteStatusAsync(404).ConfigureAwait(false);
                            return;
                        }

                        var entry = files[index];
                        if (!File.Exists(entry.FullPath))
                        {
                            await ctx.WriteStatusAsync(404).ConfigureAwait(false);
                            return;
                        }

                        var fi = new FileInfo(entry.FullPath);
                        SetAttachmentHeader(ctx, entry.FileName);
                        if (ctx.IsHead)
                        {
                            ctx.ContentType = "application/octet-stream";
                            ctx.ContentLength = fi.Length;
                            await ctx.WriteStatusAsync(200).ConfigureAwait(false);
                            return;
                        }

                        if (!claimedIndices.TryAdd(index, true))
                        {
                            await ctx.WriteStatusAsync(410).ConfigureAwait(false);
                            return;
                        }

                        try
                        {
                            await using var fs = new FileStream(entry.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, useAsync: true);
                            await ctx.StreamFromAsync(fs, "application/octet-stream", fi.Length, 200, ctx.RequestAborted).ConfigureAwait(false);
                            if (!ctx.RequestAborted.IsCancellationRequested)
                                RecordCompletedDownload(index, isZipAll: false);
                            else
                                claimedIndices.TryRemove(index, out _);
                        }
                        catch
                        {
                            claimedIndices.TryRemove(index, out _);
                            throw;
                        }
                        return;
                    }

                    if (parts.Length == 2 && string.Equals(parts[1], "zip", StringComparison.Ordinal))
                    {
                        if (!IsValidToken(tok) || mode != QrShareMode.LocalFiles || files.Count <= 1)
                        {
                            await ctx.WriteStatusAsync(404).ConfigureAwait(false);
                            return;
                        }

                        ctx.ResponseHeaders["Accept-Ranges"] = "none";
                        SetAttachmentHeader(ctx, "FloatingIsland-Files.zip");
                        if (ctx.IsHead)
                        {
                            ctx.ContentType = "application/zip";
                            await ctx.WriteStatusAsync(200).ConfigureAwait(false);
                            return;
                        }

                        if (Interlocked.CompareExchange(ref zipClaimed, 1, 0) != 0)
                        {
                            await ctx.WriteStatusAsync(410).ConfigureAwait(false);
                            return;
                        }

                        try
                        {
                        string zipToServe;
                        await zipGate.WaitAsync(ctx.RequestAborted).ConfigureAwait(false);
                        try
                        {
                            if (cachedZipPath is null || !File.Exists(cachedZipPath))
                            {
                                string tempBuild = Path.Combine(Path.GetTempPath(), $"fi-qr-{Guid.NewGuid():N}.tmp");
                                try
                                {
                                    using (var zipStream = new FileStream(tempBuild, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true))
                                    using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create, leaveOpen: false))
                                    {
                                        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                                        foreach (var f in files)
                                        {
                                            if (!File.Exists(f.FullPath)) continue;
                                            ctx.RequestAborted.ThrowIfCancellationRequested();
                                            string entryName = DeduplicateName(f.FileName, usedNames);
                                            var zipEntry = archive.CreateEntry(entryName, CompressionLevel.Fastest);
                                            await using var entryStream = zipEntry.Open();
                                            await using var src = new FileStream(f.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, useAsync: true);
                                            await src.CopyToAsync(entryStream, 64 * 1024, ctx.RequestAborted).ConfigureAwait(false);
                                        }
                                    }

                                    string finalZip = tempBuild + ".zip";
                                    File.Move(tempBuild, finalZip, overwrite: true);
                                    cachedZipPath = finalZip;
                                }
                                catch
                                {
                                    try { if (File.Exists(tempBuild)) File.Delete(tempBuild); } catch { }
                                    throw;
                                }
                            }

                            zipToServe = cachedZipPath;
                        }
                        finally
                        {
                            zipGate.Release();
                        }

                        var zipInfo = new FileInfo(zipToServe);
                        await using var fs = new FileStream(zipToServe, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, useAsync: true);
                        await ctx.StreamFromAsync(fs, "application/zip", zipInfo.Length, 200, ctx.RequestAborted).ConfigureAwait(false);
                        if (!ctx.RequestAborted.IsCancellationRequested)
                            RecordCompletedDownload(index: null, isZipAll: true);
                        else
                            Interlocked.Exchange(ref zipClaimed, 0);
                        }
                        catch
                        {
                            Interlocked.Exchange(ref zipClaimed, 0);
                            throw;
                        }
                        return;
                    }

                    await ctx.WriteStatusAsync(404).ConfigureAwait(false);
                });

                await server.StartAsync(0).ConfigureAwait(false);
                int port = server.BoundPort;

                var url = $"http://{lanIp}:{port}/q/{token}";
                createdMatrix = EncodeQr(url);
                var expiresAt = DateTimeOffset.UtcNow.Add(_ttl);

                createdSession = new QrShareSessionInfo(
                    mode,
                    title,
                    subtitle,
                    url,
                    IsTokenizedHttp: true,
                    ExpiresAtUtc: expiresAt,
                    FileCount: expectedItemsCount,
                    TotalBytes: totalBytes,
                    DownloadCount: 0,
                    SessionId: epoch);

                var expiryCts = new CancellationTokenSource();
                lock (_gate)
                {
                    _server = server;
                    _expiryCts = expiryCts;
                    _sessionCleanup = CleanupZip;
                    _currentSession = createdSession;
                }

                _ = Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(_ttl, expiryCts.Token).ConfigureAwait(false);
                        bool expired = await StopIfEpochAsync(epoch).ConfigureAwait(false);
                        if (expired)
                            SessionExpired?.Invoke();
                    }
                    catch (OperationCanceledException)
                    {
                    }
                });
            }
            catch (Exception ex)
            {
                if (server is not null)
                {
                    try { await server.StopAsync().ConfigureAwait(false); } catch { }
                    try { await server.DisposeAsync().ConfigureAwait(false); } catch { }
                }
                CleanupZip();
                await StopUnlockedAsync(emitNullEvent: false).ConfigureAwait(false);
                errorMessage = $"QR share failed: {ex.Message}";
            }
        }
        finally
        {
            _lifecycleLock.Release();
        }

        if (createdSession is not null && createdMatrix is not null)
        {
            SessionChanged?.Invoke(createdSession);
            return new QrShareStartResult(true, createdSession, createdMatrix, null);
        }

        return new QrShareStartResult(false, null, null, errorMessage ?? "QR share failed");
    }

    private async Task<bool> StopIfEpochAsync(int epoch)
    {
        bool stopped = false;
        await _lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            MiniHttpServer? server;
            CancellationTokenSource? cts;
            Action? cleanup;
            lock (_gate)
            {
                if (_activeSessionEpoch != epoch || (_server is null && _currentSession is null))
                    return false;
                _activeSessionEpoch++;
                server = _server;
                cts = _expiryCts;
                cleanup = _sessionCleanup;
                _server = null;
                _expiryCts = null;
                _sessionCleanup = null;
                _currentSession = null;
            }

            cts?.Cancel();
            cts?.Dispose();
            if (server is not null)
            {
                try { await server.StopAsync().ConfigureAwait(false); } catch { }
                try { await server.DisposeAsync().ConfigureAwait(false); } catch { }
            }
            cleanup?.Invoke();
            stopped = true;
        }
        finally
        {
            _lifecycleLock.Release();
        }

        if (stopped)
            SessionChanged?.Invoke(null);
        return stopped;
    }

    public async Task StopAsync()
    {
        bool hadSession;
        await _lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            hadSession = await StopUnlockedAsync(emitNullEvent: false).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleLock.Release();
        }

        if (hadSession)
            SessionChanged?.Invoke(null);
    }

    private async Task<bool> StopUnlockedAsync(bool emitNullEvent)
    {
        MiniHttpServer? server;
        CancellationTokenSource? cts;
        Action? cleanup;
        bool hadSession;
        lock (_gate)
        {
            _activeSessionEpoch++;
            hadSession = _currentSession is not null || _server is not null;
            server = _server;
            cts = _expiryCts;
            cleanup = _sessionCleanup;
            _server = null;
            _expiryCts = null;
            _sessionCleanup = null;
            _currentSession = null;
        }

        cts?.Cancel();
        cts?.Dispose();
        if (server is not null)
        {
            try { await server.StopAsync().ConfigureAwait(false); } catch { }
            try { await server.DisposeAsync().ConfigureAwait(false); } catch { }
        }
        cleanup?.Invoke();

        if (hadSession && emitNullEvent)
            SessionChanged?.Invoke(null);
        return hadSession;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _lifecycleLock.Dispose();
    }

    private static void SetSecurityHeaders(MiniHttpContext ctx)
    {
        ctx.ResponseHeaders["Cache-Control"] = "no-store";
        ctx.ResponseHeaders["X-Content-Type-Options"] = "nosniff";
        ctx.ResponseHeaders["Referrer-Policy"] = "no-referrer";
    }

    private static string GenerateUrlSafeToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(16);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static void SetAttachmentHeader(MiniHttpContext ctx, string fileName)
    {
        var asciiFallback = new string(fileName.Select(c => c is >= ' ' and <= '~' && c is not '"' and not '\\' and not ';' ? c : '_').ToArray());
        var encoded = Uri.EscapeDataString(fileName);
        ctx.ResponseHeaders["Content-Disposition"] = $"attachment; filename=\"{asciiFallback}\"; filename*=UTF-8''{encoded}";
    }

    private static string DeduplicateName(string fileName, HashSet<string> used)
    {
        if (used.Add(fileName))
            return fileName;

        string stem = Path.GetFileNameWithoutExtension(fileName);
        string ext = Path.GetExtension(fileName);
        for (int i = 1; i < 10000; i++)
        {
            string candidate = $"{stem} ({i}){ext}";
            if (used.Add(candidate))
                return candidate;
        }
        return $"{Guid.NewGuid():N}{ext}";
    }

    private static string BuildFilesHtml(string token, IReadOnlyList<SharedFileEntry> files, long totalBytes)
    {
        var sb = new StringBuilder();
        sb.Append("""
<!doctype html><html lang="en"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>FloatingIsland Share</title>
<style>
body{margin:0;padding:24px;background:#0d0d10;color:#f5f5f7;font-family:-apple-system,BlinkMacSystemFont,Segoe UI,sans-serif;}
.card{max-width:440px;margin:0 auto;background:#1a1a1f;border:1px solid #2c2c34;border-radius:18px;padding:18px;}
h1{font-size:18px;margin:0 0 4px;} .sub{font-size:13px;color:#9a9aa5;margin-bottom:16px;}
.row{display:flex;align-items:center;justify-content:space-between;gap:12px;padding:12px 0;border-top:1px solid #26262e;}
.name{font-size:14px;font-weight:600;word-break:break-word;} .meta{font-size:12px;color:#8e8e98;margin-top:2px;}
.btn{display:inline-block;background:#0a84ff;color:#fff;text-decoration:none;font-weight:600;font-size:13px;padding:9px 14px;border-radius:999px;white-space:nowrap;}
.btn-all{display:block;text-align:center;margin-top:16px;padding:12px;background:#f5f5f7;color:#111;}
</style></head><body><div class="card">
""");
        sb.Append($"<h1>{(files.Count == 1 ? WebUtility.HtmlEncode(files[0].FileName) : $"{files.Count} files")}</h1>");
        sb.Append($"<div class=\"sub\">FloatingIsland · {FormatBytes(totalBytes)}</div>");
        for (int i = 0; i < files.Count; i++)
        {
            var f = files[i];
            sb.Append($"<div class=\"row\"><div><div class=\"name\">{WebUtility.HtmlEncode(f.FileName)}</div>");
            sb.Append($"<div class=\"meta\">{FormatBytes(f.SizeBytes)}</div></div>");
            sb.Append($"<a class=\"btn\" href=\"/q/{WebUtility.UrlEncode(token)}/dl/{i}\">Download</a></div>");
        }
        if (files.Count > 1)
            sb.Append($"<a class=\"btn btn-all\" href=\"/q/{WebUtility.UrlEncode(token)}/zip\">Download All (.zip)</a>");
        sb.Append("</div></body></html>");
        return sb.ToString();
    }

    private static string BuildLongTextHtml(string token, string text, long byteCount)
    {
        var encoded = WebUtility.HtmlEncode(text);
        var urlTok = WebUtility.UrlEncode(token);
        return $$"""
<!doctype html><html lang="en"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>FloatingIsland Text</title>
<style>
body{margin:0;padding:24px;background:#0d0d10;color:#f5f5f7;font-family:-apple-system,BlinkMacSystemFont,Segoe UI,sans-serif;}
.card{max-width:520px;margin:0 auto;background:#1a1a1f;border:1px solid #2c2c34;border-radius:18px;padding:18px;}
h1{font-size:18px;margin:0 0 4px;} .sub{font-size:13px;color:#9a9aa5;margin-bottom:14px;}
pre{background:#111115;border:1px solid #26262e;border-radius:12px;padding:12px;white-space:pre-wrap;word-break:break-word;font-size:13px;max-height:55vh;overflow:auto;}
.actions{display:flex;gap:10px;margin-top:14px;}
.btn{flex:1;text-align:center;border:0;cursor:pointer;background:#0a84ff;color:#fff;text-decoration:none;font-weight:600;font-size:14px;padding:11px;border-radius:999px;}
.btn-alt{background:#2c2c34;color:#f5f5f7;}
</style></head><body><div class="card">
<h1>Shared text</h1><div class="sub">FloatingIsland · {{byteCount}} bytes</div>
<pre id="t">{{encoded}}</pre>
<div class="actions">
<button class="btn" onclick="copySharedText(this)">Copy</button>
<a class="btn btn-alt" href="/q/{{urlTok}}/dl/0">Download .txt</a>
</div></div>
<script>
function copySharedText(btn){
  var txt=document.getElementById('t').textContent||'';
  function ok(){btn.textContent='Copied';}
  function fallback(){
    var ta=document.createElement('textarea');
    ta.value=txt;ta.setAttribute('readonly','');
    ta.style.position='fixed';ta.style.opacity='0';ta.style.left='-9999px';
    document.body.appendChild(ta);ta.focus();ta.select();
    try{ta.setSelectionRange(0,txt.length);}catch(e){}
    var copied=false;
    try{copied=document.execCommand('copy');}catch(e){}
    document.body.removeChild(ta);
    if(copied)ok();
  }
  if(navigator.clipboard&&window.isSecureContext){
    navigator.clipboard.writeText(txt).then(ok,fallback);
  }else{fallback();}
}
</script></body></html>
""";
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0.#} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024.0):0.##} MB";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):0.##} GB";
    }
}
