using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Security;
using FloatingIsland.Core.Storage;

namespace FloatingIsland.Core.LocalSend;

public sealed class LocalSendServer : IAsyncDisposable
{
    private const int BufferSize = 64 * 1024;
    private const int MaxTextBytes = 10 * 1024 * 1024;
    private const int MaxRegisterJsonBytes = 64 * 1024;
    private const int MaxPrepareUploadJsonBytes = 2 * 1024 * 1024;
    private const long ProgressThrottleMs = 50;
    private static readonly TimeSpan SessionIdleTimeout = TimeSpan.FromMinutes(10);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private sealed class IncomingSession
    {
        public required string SessionId { get; init; }
        public required LocalSendDeviceInfo Sender { get; init; }
        public required Dictionary<string, LocalSendFileMetadata> Files { get; init; }
        public required Dictionary<string, string> Tokens { get; init; }
        public required long TotalBytes { get; init; }
        public required bool IsTextOnly { get; init; }
        public DeviceTrustTier EffectiveTier { get; init; } = DeviceTrustTier.Unknown;
        public bool IsAutoAccepted { get; init; }
        public long BytesReceived;
        public long LastProgressTickMs;
        public long LastActivityTickMs = Environment.TickCount64;
        public readonly ConcurrentBag<string> SavedPaths = new();
        public readonly ConcurrentBag<string> ActivePartFiles = new();
        public readonly ConcurrentDictionary<string, bool> CompletedFiles = new();
        public readonly ConcurrentDictionary<string, byte> ClaimedFiles = new();
        public readonly CancellationTokenSource Cts = new();
        public int ActiveUploads;
        public int Disposed;
    }

    private readonly AppSettings _settings;
    private readonly LocalSendCertificateInfo _certInfo;
    private readonly PeerRegistry _peerRegistry;
    private readonly TrustedDeviceStore? _trustedDeviceStore;
    private readonly INetworkProfileService? _networkProfileService;
    private readonly Func<bool>? _isTemporaryAllowNewActive;
    private readonly ConcurrentDictionary<string, IncomingSession> _sessions = new();
    private readonly object _fileMoveGate = new();
    private MiniHttpServer? _server;
    private Timer? _sessionPruneTimer;

    public LocalSendServerStatus Status { get; private set; } = LocalSendServerStatus.Stopped;
    public string? StatusMessage { get; private set; }
    public int ActualPort { get; private set; }
    public int ConfiguredPort { get; private set; }
    public string? LastErrorDetail { get; private set; }

    public event Func<IncomingTransferRequest, Task<bool>>? IncomingTransferRequested;
    public event Action<LocalSendDeviceInfo, NetworkTrustLevel, bool>? IncomingTransferBlocked;
    public event Action<TransferProgress>? TransferProgressChanged;
    public event Action<LocalSendPeer>? PeerRegistered;

    public LocalSendServer(
        AppSettings settings,
        LocalSendCertificateInfo certInfo,
        PeerRegistry peerRegistry,
        TrustedDeviceStore? trustedDeviceStore = null,
        INetworkProfileService? networkProfileService = null,
        Func<bool>? isTemporaryAllowNewActive = null)
    {
        _settings = settings;
        _certInfo = certInfo;
        _peerRegistry = peerRegistry;
        _trustedDeviceStore = trustedDeviceStore;
        _networkProfileService = networkProfileService;
        _isTemporaryAllowNewActive = isTemporaryAllowNewActive;
    }

    public LocalSendDeviceInfo BuildSelfInfo() => new(
        Alias: _settings.DeviceAlias,
        Version: "2.1",
        DeviceModel: "Windows",
        DeviceType: "desktop",
        Fingerprint: _certInfo.Sha256Fingerprint,
        Port: ActualPort > 0 ? ActualPort : _settings.LocalSendPort,
        Protocol: "https",
        Download: false,
        Announce: true);

    public async Task StartAsync(int port, CancellationToken cancellationToken = default)
    {
        await StopAsync();

        try
        {
            var server = new MiniHttpServer(DispatchRequestAsync, tlsCertificate: _certInfo.Certificate);
            await server.StartAsync(port, cancellationToken);
            _server = server;

            ActualPort = server.BoundPort > 0 ? server.BoundPort : port;

            Status = LocalSendServerStatus.Running;
            ConfiguredPort = port;
            LastErrorDetail = null;
            StatusMessage = $"Listening on port {ActualPort} (HTTPS)";
            _sessionPruneTimer = new Timer(_ => PruneExpiredSessions(), null, TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(2));
        }
        catch (Exception ex) when (IsAddressInUse(ex))
        {
            Status = LocalSendServerStatus.PortInUse;
            ConfiguredPort = port;
            LastErrorDetail = ex.Message;
            StatusMessage = $"Port {port} is already in use by another app. Change port or disable receiving in Settings.";
            ActualPort = 0;
        }
        catch (Exception ex)
        {
            Status = LocalSendServerStatus.Error;
            ConfiguredPort = port;
            LastErrorDetail = ex.Message;
            StatusMessage = $"Could not start LocalSend server: {ex.Message}";
            ActualPort = 0;
        }
    }

    public async Task StopAsync()
    {
        _sessionPruneTimer?.Dispose();
        _sessionPruneTimer = null;

        foreach (var session in _sessions.Values)
        {
            session.Cts.Cancel();
            CleanupPartFiles(session);
            session.Cts.Dispose();
        }
        _sessions.Clear();

        if (_server is not null)
        {
            try
            {
                await _server.StopAsync();
                await _server.DisposeAsync();
            }
            catch
            {
                // Ignore shutdown errors
            }
            _server = null;
        }

        ActualPort = 0;
        Status = LocalSendServerStatus.Stopped;
        StatusMessage = null;
    }

    public async ValueTask DisposeAsync() => await StopAsync();

    private Task DispatchRequestAsync(MiniHttpContext ctx)
    {
        if (string.Equals(ctx.Method, "GET", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(ctx.Path, "/api/localsend/v2/info", StringComparison.Ordinal))
        {
            return ctx.WriteJsonAsync(BuildSelfInfo(), JsonOptions);
        }

        if (string.Equals(ctx.Method, "POST", StringComparison.OrdinalIgnoreCase))
        {
            return ctx.Path switch
            {
                "/api/localsend/v2/register" => HandleRegisterAsync(ctx),
                "/api/localsend/v2/prepare-upload" => HandlePrepareUploadAsync(ctx),
                "/api/localsend/v2/upload" => HandleUploadAsync(ctx),
                "/api/localsend/v2/cancel" => HandleCancelAsync(ctx),
                _ => ctx.WriteStatusAsync(404)
            };
        }

        return ctx.WriteStatusAsync(404);
    }

    private static async Task<(bool Ok, bool TooLarge, T? Value)> DeserializeJsonBoundedAsync<T>(
        Stream body,
        int maxBytes,
        CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var buffer = new byte[Math.Min(8192, maxBytes)];
        int read;
        while ((read = await body.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            if (ms.Length + read > maxBytes)
                return (false, true, default);
            ms.Write(buffer, 0, read);
        }

        if (ms.Length == 0)
            return (false, false, default);

        ms.Position = 0;
        try
        {
            var value = await JsonSerializer.DeserializeAsync<T>(ms, JsonOptions, ct).ConfigureAwait(false);
            return (value is not null, false, value);
        }
        catch (JsonException)
        {
            return (false, false, default);
        }
    }

    private async Task HandleRegisterAsync(MiniHttpContext ctx)
    {
        if (ctx.RequestHeaders.TryGetValue("Content-Length", out var regClRaw) &&
            long.TryParse(regClRaw.Trim(), out long regCl) &&
            regCl > MaxRegisterJsonBytes)
        {
            await ctx.WriteStatusAsync(413);
            return;
        }

        var (ok, tooLarge, info) = await DeserializeJsonBoundedAsync<LocalSendDeviceInfo>(ctx.RequestBody, MaxRegisterJsonBytes, ctx.RequestAborted);
        if (tooLarge)
        {
            await ctx.WriteStatusAsync(413);
            return;
        }
        if (!ok || info is null || string.IsNullOrWhiteSpace(info.Alias))
        {
            await ctx.WriteStatusAsync(400);
            return;
        }

        var remoteIp = FormatRemoteIp(ctx.RemoteIpAddress);
        string protocol = string.IsNullOrWhiteSpace(info.Protocol) ? "https" : info.Protocol.Trim().ToLowerInvariant();
        if (protocol is not ("https" or "http"))
        {
            await ctx.WriteStatusAsync(400);
            return;
        }

        bool isTlsVerified = ctx.ClientCertificate is not null &&
                             !string.IsNullOrWhiteSpace(info.Fingerprint) &&
                             LocalSendClient.MatchesCertificateFingerprint(ctx.ClientCertificate, info.Fingerprint);

        var peer = new LocalSendPeer(
            remoteIp,
            info.Port,
            protocol,
            info.Alias,
            info.Version,
            info.DeviceModel,
            info.DeviceType,
            info.Fingerprint,
            DateTimeOffset.UtcNow);

        _peerRegistry.Upsert(peer, isTlsVerified: isTlsVerified);
        PeerRegistered?.Invoke(peer);
        await ctx.WriteJsonAsync(BuildSelfInfo(), JsonOptions);
    }

    private async Task HandlePrepareUploadAsync(MiniHttpContext ctx)
    {
        if (ctx.RequestHeaders.TryGetValue("Content-Length", out var prepClRaw) &&
            long.TryParse(prepClRaw.Trim(), out long prepCl) &&
            prepCl > MaxPrepareUploadJsonBytes)
        {
            await ctx.WriteStatusAsync(413);
            return;
        }

        var (ok, tooLarge, req) = await DeserializeJsonBoundedAsync<PrepareUploadRequest>(ctx.RequestBody, MaxPrepareUploadJsonBytes, ctx.RequestAborted);
        if (tooLarge)
        {
            await ctx.WriteStatusAsync(413);
            return;
        }
        if (!ok || req is null || req.Info is null || req.Files is null || req.Files.Count == 0 || string.IsNullOrWhiteSpace(req.Info.Alias))
        {
            await ctx.WriteStatusAsync(400);
            return;
        }

        var fileList = new List<LocalSendFileMetadata>(req.Files.Count);
        long totalSize = 0;
        try
        {
            foreach (var kv in req.Files)
            {
                if (string.IsNullOrWhiteSpace(kv.Key) || kv.Value is null || string.IsNullOrWhiteSpace(kv.Value.FileName) || kv.Value.Size < 0)
                {
                    await ctx.WriteStatusAsync(400);
                    return;
                }
                checked { totalSize += kv.Value.Size; }
                fileList.Add(kv.Value);
            }
        }
        catch (OverflowException)
        {
            await ctx.WriteStatusAsync(400);
            return;
        }

        PruneExpiredSessions();

        var sessionId = Guid.NewGuid().ToString("N");
        bool isTextOnly = fileList.Count == 1 &&
                          string.Equals(fileList[0].FileType, "text/plain", StringComparison.OrdinalIgnoreCase) &&
                          fileList[0].Preview is not null;
        string? textPreview = isTextOnly ? fileList[0].Preview : null;

        var clientCert = ctx.ClientCertificate;
        bool hasClientCert = clientCert is not null;
        bool isTlsVerified = hasClientCert &&
                             !string.IsNullOrWhiteSpace(req.Info.Fingerprint) &&
                             LocalSendClient.MatchesCertificateFingerprint(clientCert!, req.Info.Fingerprint);
        bool isTlsMismatch = hasClientCert && !isTlsVerified;

        var storedTier = _trustedDeviceStore is not null
            ? _trustedDeviceStore.GetTier(req.Info.Fingerprint)
            : (_settings.TrustedFingerprints.Contains(req.Info.Fingerprint, StringComparer.OrdinalIgnoreCase)
                ? DeviceTrustTier.Trusted
                : DeviceTrustTier.Unknown);

        var networkTrust = _networkProfileService?.Current.TrustLevel ?? NetworkTrustLevel.Private;
        bool tempAllow = _isTemporaryAllowNewActive?.Invoke() ?? false;
        var policy = LocalSendTrustPolicy.Evaluate(
            networkTrust,
            _settings.OnlyAcceptTrustedDevices,
            _settings.AutoAcceptMyDevices,
            storedTier,
            isTlsVerified,
            tempAllow);

        if (policy.Decision == IncomingTrustDecision.BlockUnknown)
        {
            IncomingTransferBlocked?.Invoke(req.Info, networkTrust, isTlsMismatch);
            await ctx.WriteStatusAsync(403);
            return;
        }

        bool isAutoAccepted = policy.Decision == IncomingTrustDecision.AutoAcceptMyDevice;
        bool accepted = isAutoAccepted;
        if (!accepted)
        {
            if (IncomingTransferRequested is null)
            {
                accepted = false;
            }
            else
            {
                using var promptCts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
                promptCts.CancelAfter(TimeSpan.FromSeconds(60));
                bool isAliasConflict = _trustedDeviceStore?.FindAliasConflict(req.Info.Alias, req.Info.Fingerprint) is not null;
                var incomingReq = new IncomingTransferRequest(
                    sessionId,
                    req.Info,
                    fileList,
                    totalSize,
                    isTextOnly,
                    textPreview,
                    promptCts.Token,
                    policy.EffectiveTier,
                    isTlsVerified,
                    isTlsMismatch,
                    networkTrust,
                    isAliasConflict);

                try
                {
                    accepted = await IncomingTransferRequested.Invoke(incomingReq);
                }
                catch
                {
                    accepted = false;
                }
            }
        }

        if (!accepted)
        {
            await ctx.WriteStatusAsync(403);
            return;
        }

        if (isTextOnly &&
            !string.IsNullOrEmpty(textPreview) &&
            Encoding.UTF8.GetByteCount(textPreview) >= fileList[0].Size)
        {
            TransferProgressChanged?.Invoke(new TransferProgress(
                sessionId,
                TransferDirection.Incoming,
                req.Info.Alias,
                fileList[0].FileName,
                1,
                fileList[0].Size,
                fileList[0].Size,
                100.0,
                TransferStatus.Completed,
                ReceivedText: textPreview,
                SenderTier: policy.EffectiveTier,
                IsAutoAccepted: isAutoAccepted,
                SenderFingerprint: req.Info.Fingerprint));
            await ctx.WriteStatusAsync(204);
            return;
        }

        var tokens = new Dictionary<string, string>(req.Files.Count);
        foreach (var key in req.Files.Keys)
        {
            tokens[key] = Guid.NewGuid().ToString("N");
        }

        var session = new IncomingSession
        {
            SessionId = sessionId,
            Sender = req.Info,
            Files = req.Files,
            Tokens = tokens,
            TotalBytes = totalSize,
            IsTextOnly = isTextOnly,
            EffectiveTier = policy.EffectiveTier,
            IsAutoAccepted = isAutoAccepted
        };
        _sessions[sessionId] = session;

        var firstName = fileList[0].FileName;
        TransferProgressChanged?.Invoke(new TransferProgress(
            sessionId,
            TransferDirection.Incoming,
            req.Info.Alias,
            firstName,
            fileList.Count,
            0,
            totalSize,
            0,
            TransferStatus.Pending,
            SenderTier: policy.EffectiveTier,
            IsAutoAccepted: isAutoAccepted,
            SenderFingerprint: req.Info.Fingerprint));

        await ctx.WriteJsonAsync(new PrepareUploadResponse(sessionId, tokens), JsonOptions);
    }

    private async Task HandleUploadAsync(MiniHttpContext ctx)
    {
        var sessionId = ctx.Query.TryGetValue("sessionId", out var sid) ? sid : string.Empty;
        var fileId = ctx.Query.TryGetValue("fileId", out var fid) ? fid : string.Empty;
        var token = ctx.Query.TryGetValue("token", out var tok) ? tok : string.Empty;

        if (!_sessions.TryGetValue(sessionId, out var session) ||
            !session.Tokens.TryGetValue(fileId, out var expectedToken) ||
            !string.Equals(expectedToken, token, StringComparison.Ordinal) ||
            !session.Files.TryGetValue(fileId, out var meta))
        {
            await ctx.WriteStatusAsync(403);
            return;
        }

        if (session.CompletedFiles.ContainsKey(fileId) || !session.ClaimedFiles.TryAdd(fileId, 1))
        {
            await ctx.WriteStatusAsync(409);
            return;
        }

        Interlocked.Increment(ref session.ActiveUploads);
        CancellationTokenSource linkedCts;
        try
        {
            linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, session.Cts.Token);
        }
        catch (ObjectDisposedException)
        {
            Interlocked.Decrement(ref session.ActiveUploads);
            await ctx.WriteStatusAsync(499);
            return;
        }

        try
        {
        using (linkedCts)
        {
        if (session.IsTextOnly)
        {
            using var ms = new MemoryStream();
            var buffer = new byte[8192];
            int read;
            while ((read = await ctx.RequestBody.ReadAsync(buffer, linkedCts.Token)) > 0)
            {
                if (ms.Length + read > MaxTextBytes)
                {
                    await ctx.WriteStatusAsync(413);
                    return;
                }
                ms.Write(buffer, 0, read);
            }

            var text = Encoding.UTF8.GetString(ms.ToArray());
            session.CompletedFiles[fileId] = true;
            TransferProgressChanged?.Invoke(new TransferProgress(
                sessionId,
                TransferDirection.Incoming,
                session.Sender.Alias,
                meta.FileName,
                session.Files.Count,
                ms.Length,
                Math.Max(ms.Length, session.TotalBytes),
                100.0,
                TransferStatus.Completed,
                ReceivedText: text,
                SenderTier: session.EffectiveTier,
                IsAutoAccepted: session.IsAutoAccepted,
                SenderFingerprint: session.Sender.Fingerprint));

            _sessions.TryRemove(sessionId, out _);
            await ctx.WriteStatusAsync(200);
            return;
        }

        string targetRoot = session.IsAutoAccepted
            ? Path.Combine(_settings.LocalSendDownloadDir, "MyDevices")
            : _settings.LocalSendDownloadDir;

        string finalPath;
        try
        {
            finalPath = UniqueFilePathResolver.ResolveSafeFilePath(targetRoot, meta.FileName);
        }
        catch (InvalidOperationException)
        {
            await ctx.WriteStatusAsync(400, "Unsafe file path.");
            return;
        }

        var parentDir = Path.GetDirectoryName(finalPath)!;
        Directory.CreateDirectory(parentDir);

        var partPath = finalPath + "." + Guid.NewGuid().ToString("N")[..8] + ".part";
        session.ActivePartFiles.Add(partPath);

        try
        {
            long fileBytesWritten = 0;
            await using (var fs = new FileStream(partPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, useAsync: true))
            {
                var buffer = new byte[BufferSize];
                int read;
                while ((read = await ctx.RequestBody.ReadAsync(buffer, linkedCts.Token)) > 0)
                {
                    if (fileBytesWritten + read > meta.Size)
                    {
                        fs.Close();
                        TryDeleteFile(partPath);
                        await ctx.WriteStatusAsync(413, "Uploaded file exceeded declared size.");
                        return;
                    }

                    fileBytesWritten += read;
                    await fs.WriteAsync(buffer.AsMemory(0, read), linkedCts.Token);
                    var nowTick = Environment.TickCount64;
                    Interlocked.Exchange(ref session.LastActivityTickMs, nowTick);
                    var received = Interlocked.Add(ref session.BytesReceived, read);

                    var lastProgressTick = Interlocked.Read(ref session.LastProgressTickMs);
                    if (nowTick - lastProgressTick >= ProgressThrottleMs &&
                        Interlocked.CompareExchange(ref session.LastProgressTickMs, nowTick, lastProgressTick) == lastProgressTick)
                    {
                        double pct = session.TotalBytes > 0 ? Math.Min(100.0, received * 100.0 / session.TotalBytes) : 100.0;
                        TransferProgressChanged?.Invoke(new TransferProgress(
                            sessionId,
                            TransferDirection.Incoming,
                            session.Sender.Alias,
                            meta.FileName,
                            session.Files.Count,
                            received,
                            session.TotalBytes,
                            pct,
                            TransferStatus.Transferring));
                    }
                }
            }

            // Always write Mark-of-the-Web for LAN-received files (including MyDevice).
            SafeFilePolicy.TryWriteMarkOfTheWeb(partPath);

            // Quarantine auto-accepted MyDevice files into a dedicated subfolder.
            lock (_fileMoveGate)
            {
                Directory.CreateDirectory(targetRoot);
                finalPath = UniqueFilePathResolver.ResolveSafeFilePath(targetRoot, meta.FileName);
                Directory.CreateDirectory(Path.GetDirectoryName(finalPath)!);
                File.Move(partPath, finalPath, overwrite: false);
            }
            session.SavedPaths.Add(finalPath);
            session.CompletedFiles[fileId] = true;

            if (session.CompletedFiles.Count >= session.Files.Count)
            {
                var savedPaths = session.SavedPaths.ToArray();
                bool hasDangerous = SafeFilePolicy.ContainsDangerousFile(savedPaths);
                TransferProgressChanged?.Invoke(new TransferProgress(
                    sessionId,
                    TransferDirection.Incoming,
                    session.Sender.Alias,
                    meta.FileName,
                    session.Files.Count,
                    session.TotalBytes,
                    session.TotalBytes,
                    100.0,
                    TransferStatus.Completed,
                    SavedFilePaths: savedPaths,
                    SenderTier: session.EffectiveTier,
                    IsAutoAccepted: session.IsAutoAccepted,
                    SenderFingerprint: session.Sender.Fingerprint,
                    HasDangerousFile: hasDangerous));
                _sessions.TryRemove(sessionId, out _);
            }

            await ctx.WriteStatusAsync(200);
        }
        catch (OperationCanceledException)
        {
            TryDeleteFile(partPath);
            await ctx.WriteStatusAsync(499);
        }
        catch (Exception ex)
        {
            TryDeleteFile(partPath);
            TransferProgressChanged?.Invoke(new TransferProgress(
                sessionId,
                TransferDirection.Incoming,
                session.Sender.Alias,
                meta.FileName,
                session.Files.Count,
                Interlocked.Read(ref session.BytesReceived),
                session.TotalBytes,
                0,
                TransferStatus.Failed,
                ErrorMessage: ex.Message));
            await ctx.WriteStatusAsync(500);
        }
        }
        }
        finally
        {
            if (Interlocked.Decrement(ref session.ActiveUploads) == 0 &&
                !_sessions.ContainsKey(sessionId) &&
                Interlocked.CompareExchange(ref session.Disposed, 1, 0) == 0)
            {
                session.Cts.Dispose();
            }
        }
    }

    private Task HandleCancelAsync(MiniHttpContext ctx)
    {
        var sessionId = ctx.Query.TryGetValue("sessionId", out var sid) ? sid : string.Empty;
        if (_sessions.TryRemove(sessionId, out var session))
        {
            try { session.Cts.Cancel(); } catch (ObjectDisposedException) { }
            CleanupPartFiles(session);
            TransferProgressChanged?.Invoke(new TransferProgress(
                sessionId,
                TransferDirection.Incoming,
                session.Sender.Alias,
                session.Files.Values.FirstOrDefault()?.FileName ?? string.Empty,
                session.Files.Count,
                Interlocked.Read(ref session.BytesReceived),
                session.TotalBytes,
                0,
                TransferStatus.Cancelled));
            if (Volatile.Read(ref session.ActiveUploads) == 0 &&
                Interlocked.CompareExchange(ref session.Disposed, 1, 0) == 0)
            {
                session.Cts.Dispose();
            }
        }
        return ctx.WriteStatusAsync(200);
    }

    private void PruneExpiredSessions()
    {
        var nowTick = Environment.TickCount64;
        var timeoutMs = (long)SessionIdleTimeout.TotalMilliseconds;
        foreach (var kvp in _sessions)
        {
            if (nowTick - Interlocked.Read(ref kvp.Value.LastActivityTickMs) > timeoutMs &&
                _sessions.TryRemove(kvp.Key, out var expired))
            {
                try { expired.Cts.Cancel(); } catch { }
                CleanupPartFiles(expired);
                if (Volatile.Read(ref expired.ActiveUploads) == 0 &&
                    Interlocked.CompareExchange(ref expired.Disposed, 1, 0) == 0)
                {
                    expired.Cts.Dispose();
                }
            }
        }
    }

    private static string FormatRemoteIp(IPAddress? addr)
    {
        if (addr is null)
            return "127.0.0.1";
        return addr.IsIPv4MappedToIPv6 ? addr.MapToIPv4().ToString() : addr.ToString();
    }

    private static void CleanupPartFiles(IncomingSession session)
    {
        foreach (var part in session.ActivePartFiles)
        {
            TryDeleteFile(part);
        }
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
            // Ignore cleanup failure
        }
    }

    private static bool IsAddressInUse(Exception ex)
    {
        for (var cur = ex; cur is not null; cur = cur.InnerException)
        {
            if (cur is SocketException se && se.SocketErrorCode == SocketError.AddressAlreadyInUse)
                return true;
            if (cur.Message.Contains("address already in use", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}
