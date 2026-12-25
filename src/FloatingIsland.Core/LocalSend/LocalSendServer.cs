using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Security;
using FloatingIsland.Core.Storage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FloatingIsland.Core.LocalSend;

public sealed class LocalSendServer : IAsyncDisposable
{
    private const int BufferSize = 64 * 1024;
    private const int MaxTextBytes = 10 * 1024 * 1024;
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
        public readonly CancellationTokenSource Cts = new();
    }

    private readonly AppSettings _settings;
    private readonly LocalSendCertificateInfo _certInfo;
    private readonly PeerRegistry _peerRegistry;
    private readonly TrustedDeviceStore? _trustedDeviceStore;
    private readonly INetworkProfileService? _networkProfileService;
    private readonly Func<bool>? _isTemporaryAllowNewActive;
    private readonly ConcurrentDictionary<string, IncomingSession> _sessions = new();
    private readonly object _fileMoveGate = new();
    private WebApplication? _app;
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
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(kestrel =>
            {
                kestrel.Limits.MaxRequestBodySize = null;
                kestrel.Listen(IPAddress.Any, port, listen =>
                {
                    listen.UseHttps(_certInfo.Certificate, https =>
                    {
                        https.ClientCertificateMode = ClientCertificateMode.AllowCertificate;
                        https.AllowAnyClientCertificate();
                    });
                });
            });

            var app = builder.Build();
            MapEndpoints(app);

            await app.StartAsync(cancellationToken);
            _app = app;

            var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
            var firstAddress = addresses?.Addresses.FirstOrDefault();
            ActualPort = firstAddress is not null && Uri.TryCreate(firstAddress, UriKind.Absolute, out var uri)
                ? uri.Port
                : port;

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

        if (_app is not null)
        {
            try
            {
                await _app.StopAsync();
                await _app.DisposeAsync();
            }
            catch
            {
                // Ignore shutdown errors
            }
            _app = null;
        }

        ActualPort = 0;
        Status = LocalSendServerStatus.Stopped;
        StatusMessage = null;
    }

    public async ValueTask DisposeAsync() => await StopAsync();

    private void MapEndpoints(WebApplication app)
    {
        app.MapGet("/api/localsend/v2/info", () => Results.Json(BuildSelfInfo(), JsonOptions));

        app.MapPost("/api/localsend/v2/register", async (HttpContext ctx) =>
        {
            var info = await JsonSerializer.DeserializeAsync<LocalSendDeviceInfo>(ctx.Request.Body, JsonOptions, ctx.RequestAborted);
            if (info is null)
                return Results.BadRequest();

            var remoteIp = FormatRemoteIp(ctx.Connection.RemoteIpAddress);
            var peer = new LocalSendPeer(
                remoteIp,
                info.Port,
                string.IsNullOrWhiteSpace(info.Protocol) ? "https" : info.Protocol,
                info.Alias,
                info.Version,
                info.DeviceModel,
                info.DeviceType,
                info.Fingerprint,
                DateTimeOffset.UtcNow);

            _peerRegistry.Upsert(peer);
            PeerRegistered?.Invoke(peer);
            return Results.Json(BuildSelfInfo(), JsonOptions);
        });

        app.MapPost("/api/localsend/v2/prepare-upload", async (HttpContext ctx) =>
        {
            var req = await JsonSerializer.DeserializeAsync<PrepareUploadRequest>(ctx.Request.Body, JsonOptions, ctx.RequestAborted);
            if (req is null || req.Info is null || req.Files is null || req.Files.Count == 0)
                return Results.BadRequest();

            PruneExpiredSessions();

            var sessionId = Guid.NewGuid().ToString("N");
            var fileList = req.Files.Values.ToList();
            long totalSize = fileList.Sum(f => Math.Max(0, f.Size));
            bool isTextOnly = fileList.Count == 1 &&
                              string.Equals(fileList[0].FileType, "text/plain", StringComparison.OrdinalIgnoreCase) &&
                              fileList[0].Preview is not null;
            string? textPreview = isTextOnly ? fileList[0].Preview : null;

            var clientCert = await ctx.Connection.GetClientCertificateAsync(ctx.RequestAborted);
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
                return Results.StatusCode(StatusCodes.Status403Forbidden);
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
                return Results.StatusCode(StatusCodes.Status403Forbidden);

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
                return Results.NoContent();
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

            return Results.Json(new PrepareUploadResponse(sessionId, tokens), JsonOptions);
        });

        app.MapPost("/api/localsend/v2/upload", async (HttpContext ctx) =>
        {
            var sessionId = ctx.Request.Query["sessionId"].ToString();
            var fileId = ctx.Request.Query["fileId"].ToString();
            var token = ctx.Request.Query["token"].ToString();

            if (!_sessions.TryGetValue(sessionId, out var session) ||
                !session.Tokens.TryGetValue(fileId, out var expectedToken) ||
                !string.Equals(expectedToken, token, StringComparison.Ordinal) ||
                !session.Files.TryGetValue(fileId, out var meta))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, session.Cts.Token);

            if (session.IsTextOnly)
            {
                using var ms = new MemoryStream();
                var buffer = new byte[8192];
                int read;
                while ((read = await ctx.Request.Body.ReadAsync(buffer, linkedCts.Token)) > 0)
                {
                    if (ms.Length + read > MaxTextBytes)
                        return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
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

                if (_sessions.TryRemove(sessionId, out var completedTextSession))
                    completedTextSession.Cts.Dispose();
                return Results.Ok();
            }

            string finalPath;
            try
            {
                finalPath = UniqueFilePathResolver.ResolveSafeFilePath(_settings.LocalSendDownloadDir, meta.FileName);
            }
            catch (InvalidOperationException)
            {
                return Results.BadRequest("Unsafe file path.");
            }

            var parentDir = Path.GetDirectoryName(finalPath)!;
            Directory.CreateDirectory(parentDir);

            var partPath = finalPath + "." + Guid.NewGuid().ToString("N")[..8] + ".part";
            session.ActivePartFiles.Add(partPath);

            try
            {
                await using (var fs = new FileStream(partPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, useAsync: true))
                {
                    var buffer = new byte[BufferSize];
                    int read;
                    while ((read = await ctx.Request.Body.ReadAsync(buffer, linkedCts.Token)) > 0)
                    {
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
                    var targetDir = session.IsAutoAccepted
                        ? Path.Combine(_settings.LocalSendDownloadDir, "MyDevices")
                        : _settings.LocalSendDownloadDir;
                    Directory.CreateDirectory(targetDir);
                    finalPath = UniqueFilePathResolver.ResolveSafeFilePath(targetDir, meta.FileName);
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
                    if (_sessions.TryRemove(sessionId, out var completedSession))
                        completedSession.Cts.Dispose();
                }

                return Results.Ok();
            }
            catch (OperationCanceledException)
            {
                TryDeleteFile(partPath);
                return Results.StatusCode(499);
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
                return Results.StatusCode(StatusCodes.Status500InternalServerError);
            }
        });

        app.MapPost("/api/localsend/v2/cancel", (HttpContext ctx) =>
        {
            var sessionId = ctx.Request.Query["sessionId"].ToString();
            if (_sessions.TryRemove(sessionId, out var session))
            {
                session.Cts.Cancel();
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
                session.Cts.Dispose();
            }
            return Results.Ok();
        });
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
                expired.Cts.Dispose();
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
