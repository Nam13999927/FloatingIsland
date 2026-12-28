using System.Net;
using System.Security.Cryptography;
using System.Text;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.LocalSend;
using FloatingIsland.Core.Security;

namespace FloatingIsland.Tests.LocalSend;

public sealed class LocalSendProtocolIntegrationTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _downloadDir;
    private readonly string _sourceDir;
    private readonly LocalSendCertificateInfo _certInfo;

    public LocalSendProtocolIntegrationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"fi-ls-test-{Guid.NewGuid():N}");
        _downloadDir = Path.Combine(_tempDir, "downloads");
        _sourceDir = Path.Combine(_tempDir, "source");
        Directory.CreateDirectory(_downloadDir);
        Directory.CreateDirectory(_sourceDir);

        var certProvider = new LocalSendCertificateProvider(
            Path.Combine(_tempDir, "cert.dpapi"),
            new DpapiSecretStore());
        _certInfo = certProvider.GetOrCreateCertificate();
    }

    private AppSettings CreateSettings(int port = 0) => new()
    {
        DeviceAlias = "Test-PC",
        LocalSendPort = port,
        LocalSendEnabled = true,
        LocalSendDownloadDir = _downloadDir,
        AutoAcceptTrustedFingerprints = false
    };

    [Fact]
    public async Task SendFilesAsync_Accepted_UploadsFilesAndNestedFolderWithExactBytes()
    {
        await using var server = new LocalSendServer(CreateSettings(), _certInfo, new PeerRegistry(_certInfo.Sha256Fingerprint));
        server.IncomingTransferRequested += _ => Task.FromResult(true);
        await server.StartAsync(0, CancellationToken.None);

        Assert.Equal(LocalSendServerStatus.Running, server.Status);
        Assert.True(server.ActualPort > 0);

        var file1 = Path.Combine(_sourceDir, "hello.txt");
        await File.WriteAllTextAsync(file1, "Xin chào LocalSend v2!");

        var folder = Path.Combine(_sourceDir, "album");
        Directory.CreateDirectory(folder);
        var nestedFile = Path.Combine(folder, "pic.bin");
        var randomBytes = new byte[4096];
        Random.Shared.NextBytes(randomBytes);
        await File.WriteAllBytesAsync(nestedFile, randomBytes);

        using var client = new LocalSendClient(new LocalSendDeviceInfo(
            Alias: "Sender-Phone",
            Version: "2.1",
            DeviceModel: "iPhone",
            DeviceType: "mobile",
            Fingerprint: "sender-fp",
            Port: 53317,
            Protocol: "https",
            Download: false,
            Announce: false));

        var peer = new LocalSendPeer("127.0.0.1", server.ActualPort, "https", "Test-PC", "2.1", "Windows", "desktop", _certInfo.Sha256Fingerprint, DateTimeOffset.UtcNow);
        var progressUpdates = new List<TransferProgress>();
        var progress = new Progress<TransferProgress>(p => { lock (progressUpdates) progressUpdates.Add(p); });

        var result = await client.SendFilesAsync(peer, new[] { file1, folder }, progress, CancellationToken.None);

        Assert.Equal(TransferStatus.Completed, result.Status);
        Assert.Equal("Xin chào LocalSend v2!", await File.ReadAllTextAsync(Path.Combine(_downloadDir, "hello.txt")));
        Assert.Equal(randomBytes, await File.ReadAllBytesAsync(Path.Combine(_downloadDir, "album", "pic.bin")));
    }

    [Fact]
    public async Task SendTextAsync_Accepted_DeliversTextWithPreview()
    {
        await using var server = new LocalSendServer(CreateSettings(), _certInfo, new PeerRegistry(_certInfo.Sha256Fingerprint));
        IncomingTransferRequest? capturedRequest = null;
        string? completedText = null;

        server.IncomingTransferRequested += req =>
        {
            capturedRequest = req;
            return Task.FromResult(true);
        };
        server.TransferProgressChanged += p =>
        {
            if (p.Direction == TransferDirection.Incoming && p.Status == TransferStatus.Completed)
                completedText = p.ReceivedText;
        };

        await server.StartAsync(0, CancellationToken.None);

        using var client = new LocalSendClient(new LocalSendDeviceInfo(
            "iPhone", "2.1", "iPhone", "mobile", "iphone-fp", 53317, "https", false, false));
        var peer = new LocalSendPeer("127.0.0.1", server.ActualPort, "https", "Test-PC", "2.1", "Windows", "desktop", _certInfo.Sha256Fingerprint, DateTimeOffset.UtcNow);

        var result = await client.SendTextAsync(peer, "OTP: 849201\nLine 2", null, CancellationToken.None);

        Assert.Equal(TransferStatus.Completed, result.Status);
        Assert.NotNull(capturedRequest);
        Assert.True(capturedRequest!.IsTextOnly);
        Assert.Equal("OTP: 849201\nLine 2", capturedRequest.TextPreview);
        Assert.Equal("OTP: 849201\nLine 2", completedText);
    }

    [Fact]
    public async Task SendFilesAsync_WhenRejected_ReturnsRejectedAndWritesNothing()
    {
        await using var server = new LocalSendServer(CreateSettings(), _certInfo, new PeerRegistry(_certInfo.Sha256Fingerprint));
        server.IncomingTransferRequested += _ => Task.FromResult(false);
        await server.StartAsync(0, CancellationToken.None);

        var file1 = Path.Combine(_sourceDir, "secret.txt");
        await File.WriteAllTextAsync(file1, "should not be written");

        using var client = new LocalSendClient(new LocalSendDeviceInfo(
            "iPhone", "2.1", "iPhone", "mobile", "iphone-fp", 53317, "https", false, false));
        var peer = new LocalSendPeer("127.0.0.1", server.ActualPort, "https", "Test-PC", "2.1", "Windows", "desktop", _certInfo.Sha256Fingerprint, DateTimeOffset.UtcNow);

        var result = await client.SendFilesAsync(peer, new[] { file1 }, null, CancellationToken.None);

        Assert.Equal(TransferStatus.Rejected, result.Status);
        Assert.False(File.Exists(Path.Combine(_downloadDir, "secret.txt")));
    }

    [Fact]
    public async Task StartAsync_WhenPortAlreadyInUse_SetsPortInUseStatusWithoutCrashing()
    {
        await using var server1 = new LocalSendServer(CreateSettings(), _certInfo, new PeerRegistry(_certInfo.Sha256Fingerprint));
        await server1.StartAsync(0, CancellationToken.None);
        Assert.Equal(LocalSendServerStatus.Running, server1.Status);

        await using var server2 = new LocalSendServer(CreateSettings(server1.ActualPort), _certInfo, new PeerRegistry(_certInfo.Sha256Fingerprint));
        await server2.StartAsync(server1.ActualPort, CancellationToken.None);

        Assert.Equal(LocalSendServerStatus.PortInUse, server2.Status);
        Assert.False(string.IsNullOrWhiteSpace(server2.StatusMessage));
    }

    [Fact]
    public async Task PrepareUpload_TextOnlyWithCompletePreview_Returns204AndCompletesImmediately()
    {
        await using var server = new LocalSendServer(CreateSettings(), _certInfo, new PeerRegistry(_certInfo.Sha256Fingerprint));
        string? completedText = null;
        server.IncomingTransferRequested += _ => Task.FromResult(true);
        server.TransferProgressChanged += p =>
        {
            if (p.Direction == TransferDirection.Incoming && p.Status == TransferStatus.Completed)
                completedText = p.ReceivedText;
        };
        await server.StartAsync(0, CancellationToken.None);

        using var handler = new SocketsHttpHandler
        {
            SslOptions = { RemoteCertificateValidationCallback = (_, _, _, _) => true }
        };
        using var rawHttp = new HttpClient(handler);
        var senderInfo = new LocalSendDeviceInfo("iPhone", "2.1", "iPhone", "mobile", "iphone-fp", 53317, "https", false, false);
        var previewText = "Hello from iOS LocalSend!";
        var payload = new PrepareUploadRequest(senderInfo, new Dictionary<string, LocalSendFileMetadata>
        {
            ["t1"] = new LocalSendFileMetadata("t1", "message.txt", System.Text.Encoding.UTF8.GetByteCount(previewText), "text/plain", Preview: previewText)
        });
        using var content = new StringContent(System.Text.Json.JsonSerializer.Serialize(payload, new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase }), System.Text.Encoding.UTF8, "application/json");
        using var resp = await rawHttp.PostAsync($"https://127.0.0.1:{server.ActualPort}/api/localsend/v2/prepare-upload", content);

        Assert.Equal(System.Net.HttpStatusCode.NoContent, resp.StatusCode);
        Assert.Equal(previewText, completedText);
    }

    [Fact]
    public async Task CancelEndpoint_CleansUpPartialPartFiles()
    {
        await using var server = new LocalSendServer(CreateSettings(), _certInfo, new PeerRegistry(_certInfo.Sha256Fingerprint));
        server.IncomingTransferRequested += _ => Task.FromResult(true);
        await server.StartAsync(0, CancellationToken.None);

        using var handler = new SocketsHttpHandler
        {
            SslOptions = { RemoteCertificateValidationCallback = (_, _, _, _) => true }
        };
        using var rawHttp = new HttpClient(handler);
        var senderInfo = new LocalSendDeviceInfo("iPhone", "2.1", "iPhone", "mobile", "iphone-fp", 53317, "https", false, false);
        var prepReq = new PrepareUploadRequest(senderInfo, new Dictionary<string, LocalSendFileMetadata>
        {
            ["f1"] = new LocalSendFileMetadata("f1", "big.bin", 1024 * 1024, "application/octet-stream")
        });
        var jsonOpts = new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase };
        using var prepContent = new StringContent(System.Text.Json.JsonSerializer.Serialize(prepReq, jsonOpts), System.Text.Encoding.UTF8, "application/json");
        using var prepResp = await rawHttp.PostAsync($"https://127.0.0.1:{server.ActualPort}/api/localsend/v2/prepare-upload", prepContent);
        var prepData = System.Text.Json.JsonSerializer.Deserialize<PrepareUploadResponse>(await prepResp.Content.ReadAsStringAsync(), jsonOpts)!;

        // Start a slow upload stream that we cancel mid-flight
        using var cts = new CancellationTokenSource();
        var slowStream = new SlowlyAbortedStream();
        using var uploadContent = new StreamContent(slowStream);
        var uploadTask = rawHttp.PostAsync(
            $"https://127.0.0.1:{server.ActualPort}/api/localsend/v2/upload?sessionId={prepData.SessionId}&fileId=f1&token={prepData.Files["f1"]}",
            uploadContent,
            cts.Token);

        await Task.Delay(120);
        using var cancelResp = await rawHttp.PostAsync($"https://127.0.0.1:{server.ActualPort}/api/localsend/v2/cancel?sessionId={prepData.SessionId}", null);
        Assert.Equal(System.Net.HttpStatusCode.OK, cancelResp.StatusCode);

        cts.Cancel();
        try { await uploadTask; } catch { }
        await Task.Delay(100);

        Assert.Empty(Directory.GetFiles(_downloadDir, "*.part"));
        Assert.False(File.Exists(Path.Combine(_downloadDir, "big.bin")));
    }

    [Fact]
    public async Task SendFilesAsync_WithMismatchedPeerFingerprint_FailsTlsValidation()
    {
        await using var server = new LocalSendServer(CreateSettings(), _certInfo, new PeerRegistry(_certInfo.Sha256Fingerprint));
        server.IncomingTransferRequested += _ => Task.FromResult(true);
        await server.StartAsync(0, CancellationToken.None);

        var file1 = Path.Combine(_sourceDir, "pinned.txt");
        await File.WriteAllTextAsync(file1, "tls pin check");

        using var client = new LocalSendClient(new LocalSendDeviceInfo(
            "iPhone", "2.1", "iPhone", "mobile", "iphone-fp", 53317, "https", false, false));
        var wrongPeer = new LocalSendPeer("127.0.0.1", server.ActualPort, "https", "Test-PC", "2.1", "Windows", "desktop", "0000000000000000000000000000000000000000000000000000000000000000", DateTimeOffset.UtcNow);

        var result = await client.SendFilesAsync(wrongPeer, new[] { file1 }, null, CancellationToken.None);

        Assert.Equal(TransferStatus.Failed, result.Status);
        Assert.False(File.Exists(Path.Combine(_downloadDir, "pinned.txt")));
    }

    [Fact]
    public async Task SendFilesAsync_SingleTxtFileWithoutPreview_SavesToDiskInsteadOfTextClipboard()
    {
        await using var server = new LocalSendServer(CreateSettings(), _certInfo, new PeerRegistry(_certInfo.Sha256Fingerprint));
        IncomingTransferRequest? capturedRequest = null;
        server.IncomingTransferRequested += req =>
        {
            capturedRequest = req;
            return Task.FromResult(true);
        };
        await server.StartAsync(0, CancellationToken.None);

        var txtFile = Path.Combine(_sourceDir, "notes.txt");
        await File.WriteAllTextAsync(txtFile, "Single text file payload");

        using var client = new LocalSendClient(server.BuildSelfInfo);
        var peer = new LocalSendPeer("127.0.0.1", server.ActualPort, "https", "Test-PC", "2.1", "Windows", "desktop", _certInfo.Sha256Fingerprint, DateTimeOffset.UtcNow);

        var result = await client.SendFilesAsync(peer, new[] { txtFile }, null, CancellationToken.None);

        Assert.Equal(TransferStatus.Completed, result.Status);
        Assert.NotNull(capturedRequest);
        Assert.False(capturedRequest!.IsTextOnly);
        Assert.Equal("Single text file payload", await File.ReadAllTextAsync(Path.Combine(_downloadDir, "notes.txt")));
    }

    [Fact]
    public async Task LocalSendClient_WithDynamicSelfInfoFactory_SendsUpdatedAlias()
    {
        var senderSettings = CreateSettings();
        senderSettings.DeviceAlias = "Old-Alias";

        await using var server = new LocalSendServer(CreateSettings(), _certInfo, new PeerRegistry(_certInfo.Sha256Fingerprint));
        string? observedAlias = null;
        server.IncomingTransferRequested += req =>
        {
            observedAlias = req.Sender.Alias;
            return Task.FromResult(true);
        };
        await server.StartAsync(0, CancellationToken.None);

        using var client = new LocalSendClient(() => new LocalSendDeviceInfo(
            senderSettings.DeviceAlias, "2.1", "Windows", "desktop", "sender-fp", 53317, "https", false, false));

        senderSettings.DeviceAlias = "Updated-Alias";

        var peer = new LocalSendPeer("127.0.0.1", server.ActualPort, "https", "Test-PC", "2.1", "Windows", "desktop", _certInfo.Sha256Fingerprint, DateTimeOffset.UtcNow);
        var result = await client.SendTextAsync(peer, "hello", null, CancellationToken.None);

        Assert.Equal(TransferStatus.Completed, result.Status);
        Assert.Equal("Updated-Alias", observedAlias);
    }

    [Fact]
    public async Task SendFilesAsync_ParallelDuplicateNames_CreatesUniqueFilesWithoutCollisionError()
    {
        await using var server = new LocalSendServer(CreateSettings(), _certInfo, new PeerRegistry(_certInfo.Sha256Fingerprint));
        server.IncomingTransferRequested += _ => Task.FromResult(true);
        await server.StartAsync(0, CancellationToken.None);

        var dirA = Path.Combine(_sourceDir, "a");
        var dirB = Path.Combine(_sourceDir, "b");
        Directory.CreateDirectory(dirA);
        Directory.CreateDirectory(dirB);
        var fileA = Path.Combine(dirA, "dup.bin");
        var fileB = Path.Combine(dirB, "dup.bin");
        await File.WriteAllBytesAsync(fileA, new byte[] { 1, 2, 3, 4 });
        await File.WriteAllBytesAsync(fileB, new byte[] { 5, 6, 7, 8 });

        using var client = new LocalSendClient(new LocalSendDeviceInfo(
            "iPhone", "2.1", "iPhone", "mobile", "iphone-fp", 53317, "https", false, false));
        var peer = new LocalSendPeer("127.0.0.1", server.ActualPort, "https", "Test-PC", "2.1", "Windows", "desktop", _certInfo.Sha256Fingerprint, DateTimeOffset.UtcNow);

        var results = await Task.WhenAll(
            client.SendFilesAsync(peer, new[] { fileA }, null, CancellationToken.None),
            client.SendFilesAsync(peer, new[] { fileB }, null, CancellationToken.None));

        Assert.All(results, r => Assert.Equal(TransferStatus.Completed, r.Status));
        Assert.True(File.Exists(Path.Combine(_downloadDir, "dup.bin")));
        Assert.True(File.Exists(Path.Combine(_downloadDir, "dup (1).bin")));
    }

    [Fact]
    public void MatchesCertificateFingerprint_AcceptsDerPemSpkiAndRejectsMismatch()
    {
        var cert = _certInfo.Certificate;
        var derFp = Convert.ToHexString(SHA256.HashData(cert.RawData)).ToLowerInvariant();
        var derColonFp = string.Join(":", Enumerable.Range(0, derFp.Length / 2).Select(i => derFp.Substring(i * 2, 2))).ToUpperInvariant();
        var pemLf = cert.ExportCertificatePem().Replace("\r\n", "\n");
        var pemLfFp = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(pemLf))).ToLowerInvariant();
        var pemLfNewlineFp = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(pemLf + "\n"))).ToLowerInvariant();
        var pemCrLfFp = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(pemLf.Replace("\n", "\r\n")))).ToLowerInvariant();

        Assert.True(LocalSendClient.MatchesCertificateFingerprint(cert, derFp));
        Assert.True(LocalSendClient.MatchesCertificateFingerprint(cert, derColonFp));
        Assert.True(LocalSendClient.MatchesCertificateFingerprint(cert, pemLfFp));
        Assert.True(LocalSendClient.MatchesCertificateFingerprint(cert, pemLfNewlineFp));
        Assert.True(LocalSendClient.MatchesCertificateFingerprint(cert, pemCrLfFp));
        Assert.False(LocalSendClient.MatchesCertificateFingerprint(cert, new string('a', 64)));
    }

    [Fact]
    public async Task SendTextAsync_WithOfficialLocalSendPemFingerprint_Succeeds()
    {
        await using var server = new LocalSendServer(CreateSettings(), _certInfo, new PeerRegistry(_certInfo.Sha256Fingerprint));
        server.IncomingTransferRequested += _ => Task.FromResult(true);
        await server.StartAsync(0, CancellationToken.None);

        var pemLf = _certInfo.Certificate.ExportCertificatePem().Replace("\r\n", "\n");
        var pemFp = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(pemLf + "\n"))).ToLowerInvariant();

        using var client = new LocalSendClient(new LocalSendDeviceInfo(
            "PC", "2.1", "Windows", "desktop", "pc-fp", 53317, "https", false, false));
        var peer = new LocalSendPeer("127.0.0.1", server.ActualPort, "https", "iPhone", "2.1", "iPhone", "mobile", pemFp, DateTimeOffset.UtcNow);

        var result = await client.SendTextAsync(peer, "hello via PEM fingerprint", null, CancellationToken.None);

        Assert.Equal(TransferStatus.Completed, result.Status);
    }

    [Fact]
    public async Task SendTextAsync_WhenServerRequiresClientCertificate_SucceedsWithClientCert()
    {
        var clientCertInfo = new LocalSendCertificateProvider(
            Path.Combine(_tempDir, "client-cert.dpapi"),
            new DpapiSecretStore()).GetOrCreateCertificate();

        string? observedClientThumbprint = null;
        await using var stubServer = new MiniHttpServer(async ctx =>
        {
            if (ctx.Method == "POST" && ctx.Path == "/api/localsend/v2/prepare-upload")
            {
                observedClientThumbprint = ctx.ClientCertificate?.Thumbprint;
                await ctx.WriteStatusAsync(ctx.ClientCertificate is not null ? 204 : 403);
                return;
            }
            await ctx.WriteStatusAsync(404);
        }, tlsCertificate: _certInfo.Certificate);

        await stubServer.StartAsync(0);
        try
        {
            var port = stubServer.BoundPort;

            using var client = new LocalSendClient(
                new LocalSendDeviceInfo("PC", "2.1", "Windows", "desktop", clientCertInfo.Sha256Fingerprint, 53317, "https", false, false),
                clientCertInfo.Certificate);
            var peer = new LocalSendPeer("127.0.0.1", port, "https", "iPhone", "2.2", "iPhone", "mobile", _certInfo.Sha256Fingerprint, DateTimeOffset.UtcNow);

            var result = await client.SendTextAsync(peer, "hello mTLS", null, CancellationToken.None);

            Assert.Equal(TransferStatus.Completed, result.Status);
            Assert.Equal(clientCertInfo.Certificate.Thumbprint, observedClientThumbprint);
        }
        finally
        {
            await stubServer.StopAsync();
        }
    }

    private sealed class FixedNetworkProfileService : INetworkProfileService
    {
        public NetworkProfileSnapshot Current { get; set; }
        public event Action<NetworkProfileSnapshot>? ProfileChanged { add { } remove { } }
        public FixedNetworkProfileService(NetworkTrustLevel level, string? name = "TestNet") =>
            Current = new NetworkProfileSnapshot(level, name);
        public void Refresh() { }
        public void Dispose() { }
    }

    [Fact]
    public async Task MyDevice_WithMatchingMtlsCert_AutoAcceptsIntoQuarantineAndWritesMotW()
    {
        var senderCert = new LocalSendCertificateProvider(
            Path.Combine(_tempDir, "my-sender.dpapi"),
            new DpapiSecretStore()).GetOrCreateCertificate();
        var settings = CreateSettings();
        settings.OnlyAcceptTrustedDevices = true;
        settings.AutoAcceptMyDevices = true;
        var store = new TrustedDeviceStore(settings);
        store.SetTier(senderCert.Sha256Fingerprint, "My iPhone", DeviceTrustTier.MyDevice);

        var network = new FixedNetworkProfileService(NetworkTrustLevel.Public, "Cafe");
        bool promptCalled = false;
        TransferProgress? completed = null;

        await using var server = new LocalSendServer(settings, _certInfo, new PeerRegistry(_certInfo.Sha256Fingerprint), store, network);
        server.IncomingTransferRequested += _ => { promptCalled = true; return Task.FromResult(false); };
        server.TransferProgressChanged += p =>
        {
            if (p.Direction == TransferDirection.Incoming && p.Status == TransferStatus.Completed)
                completed = p;
        };
        await server.StartAsync(0, CancellationToken.None);

        var file = Path.Combine(_sourceDir, "mine.txt");
        await File.WriteAllTextAsync(file, "from my phone");

        using var client = new LocalSendClient(
            new LocalSendDeviceInfo("My iPhone", "2.2", "iPhone", "mobile", senderCert.Sha256Fingerprint, 53317, "https", false, false),
            senderCert.Certificate);
        var peer = new LocalSendPeer("127.0.0.1", server.ActualPort, "https", "Test-PC", "2.1", "Windows", "desktop", _certInfo.Sha256Fingerprint, DateTimeOffset.UtcNow);

        var result = await client.SendFilesAsync(peer, new[] { file }, null, CancellationToken.None);

        Assert.Equal(TransferStatus.Completed, result.Status);
        Assert.False(promptCalled);
        Assert.NotNull(completed);
        Assert.True(completed!.IsAutoAccepted);
        Assert.Equal(DeviceTrustTier.MyDevice, completed.SenderTier);
        var saved = Path.Combine(_downloadDir, "MyDevices", "mine.txt");
        Assert.True(File.Exists(saved));
        Assert.True(File.Exists(saved + ":Zone.Identifier"));
    }

    [Fact]
    public async Task SpoofedMyDevice_WithMismatchedClientCert_IsBlockedOnPublicWifi()
    {
        var realMyCert = new LocalSendCertificateProvider(
            Path.Combine(_tempDir, "real-my.dpapi"),
            new DpapiSecretStore()).GetOrCreateCertificate();
        var attackerCert = new LocalSendCertificateProvider(
            Path.Combine(_tempDir, "attacker.dpapi"),
            new DpapiSecretStore()).GetOrCreateCertificate();

        var settings = CreateSettings();
        var store = new TrustedDeviceStore(settings);
        store.SetTier(realMyCert.Sha256Fingerprint, "My iPhone", DeviceTrustTier.MyDevice);
        var network = new FixedNetworkProfileService(NetworkTrustLevel.Public, "Cafe");

        bool blockedFired = false;
        bool blockedMismatch = false;
        await using var server = new LocalSendServer(settings, _certInfo, new PeerRegistry(_certInfo.Sha256Fingerprint), store, network);
        server.IncomingTransferBlocked += (_, _, isMismatch) => { blockedFired = true; blockedMismatch = isMismatch; };
        await server.StartAsync(0, CancellationToken.None);

        using var client = new LocalSendClient(
            new LocalSendDeviceInfo("Spoofed", "2.2", "iPhone", "mobile", realMyCert.Sha256Fingerprint, 53317, "https", false, false),
            attackerCert.Certificate);
        var peer = new LocalSendPeer("127.0.0.1", server.ActualPort, "https", "Test-PC", "2.1", "Windows", "desktop", _certInfo.Sha256Fingerprint, DateTimeOffset.UtcNow);

        var result = await client.SendTextAsync(peer, "spoof!", null, CancellationToken.None);

        Assert.Equal(TransferStatus.Rejected, result.Status);
        Assert.True(blockedFired);
        Assert.True(blockedMismatch);
    }

    [Fact]
    public async Task MissingClientCert_ClaimingMyDevice_DowngradesToUnknownEvenOnPrivateWifi()
    {
        var myCert = new LocalSendCertificateProvider(
            Path.Combine(_tempDir, "my-no-cert.dpapi"),
            new DpapiSecretStore()).GetOrCreateCertificate();
        var settings = CreateSettings();
        var store = new TrustedDeviceStore(settings);
        store.SetTier(myCert.Sha256Fingerprint, "My iPhone", DeviceTrustTier.MyDevice);
        var network = new FixedNetworkProfileService(NetworkTrustLevel.Private, "Home");

        IncomingTransferRequest? captured = null;
        await using var server = new LocalSendServer(settings, _certInfo, new PeerRegistry(_certInfo.Sha256Fingerprint), store, network);
        server.IncomingTransferRequested += req => { captured = req; return Task.FromResult(false); };
        await server.StartAsync(0, CancellationToken.None);

        // No client certificate supplied
        using var client = new LocalSendClient(
            new LocalSendDeviceInfo("Legacy", "2.1", "iPhone", "mobile", myCert.Sha256Fingerprint, 53317, "https", false, false));
        var peer = new LocalSendPeer("127.0.0.1", server.ActualPort, "https", "Test-PC", "2.1", "Windows", "desktop", _certInfo.Sha256Fingerprint, DateTimeOffset.UtcNow);

        var result = await client.SendTextAsync(peer, "no cert", null, CancellationToken.None);

        Assert.Equal(TransferStatus.Rejected, result.Status);
        Assert.NotNull(captured);
        Assert.Equal(DeviceTrustTier.Unknown, captured!.EffectiveTier);
        Assert.False(captured.IsTlsVerified);
        Assert.False(captured.IsTlsMismatch);
    }

    [Fact]
    public async Task TrustedDevice_WithMatchingMtlsCert_OnPublicWifi_PromptsAndWritesMotW()
    {
        var trustedCert = new LocalSendCertificateProvider(
            Path.Combine(_tempDir, "trusted.dpapi"),
            new DpapiSecretStore()).GetOrCreateCertificate();
        var settings = CreateSettings();
        settings.AutoAcceptMyDevices = true;
        var store = new TrustedDeviceStore(settings);
        store.SetTier(trustedCert.Sha256Fingerprint, "Friend Phone", DeviceTrustTier.Trusted);
        var network = new FixedNetworkProfileService(NetworkTrustLevel.Public, "Cafe");

        IncomingTransferRequest? captured = null;
        await using var server = new LocalSendServer(settings, _certInfo, new PeerRegistry(_certInfo.Sha256Fingerprint), store, network);
        server.IncomingTransferRequested += req => { captured = req; return Task.FromResult(true); };
        await server.StartAsync(0, CancellationToken.None);

        var file = Path.Combine(_sourceDir, "friend.txt");
        await File.WriteAllTextAsync(file, "from friend");

        using var client = new LocalSendClient(
            new LocalSendDeviceInfo("Friend Phone", "2.2", "Android", "mobile", trustedCert.Sha256Fingerprint, 53317, "https", false, false),
            trustedCert.Certificate);
        var peer = new LocalSendPeer("127.0.0.1", server.ActualPort, "https", "Test-PC", "2.1", "Windows", "desktop", _certInfo.Sha256Fingerprint, DateTimeOffset.UtcNow);

        var result = await client.SendFilesAsync(peer, new[] { file }, null, CancellationToken.None);

        Assert.Equal(TransferStatus.Completed, result.Status);
        Assert.NotNull(captured);
        Assert.Equal(DeviceTrustTier.Trusted, captured!.EffectiveTier);
        Assert.True(captured.IsTlsVerified);
        var saved = Path.Combine(_downloadDir, "friend.txt");
        Assert.True(File.Exists(saved));
        var ads = File.ReadAllText(saved + ":Zone.Identifier");
        Assert.Contains("ZoneId=3", ads);
    }

    [Fact]
    public async Task PrepareUpload_WithNullInfoOrFiles_ReturnsBadRequest()
    {
        await using var server = new LocalSendServer(CreateSettings(), _certInfo, new PeerRegistry(_certInfo.Sha256Fingerprint));
        await server.StartAsync(0, CancellationToken.None);

        using var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, _, _, _) => true
        };
        using var http = new HttpClient(handler);
        var content = new StringContent("{\"info\":null,\"files\":null}", Encoding.UTF8, "application/json");
        var resp = await http.PostAsync($"https://127.0.0.1:{server.ActualPort}/api/localsend/v2/prepare-upload", content);

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task UnknownSender_OnPublicWifi_WithTempAllowNew_ReachesPrompt()
    {
        var settings = CreateSettings();
        var network = new FixedNetworkProfileService(NetworkTrustLevel.Public, "Cafe");
        IncomingTransferRequest? captured = null;

        await using var server = new LocalSendServer(
            settings,
            _certInfo,
            new PeerRegistry(_certInfo.Sha256Fingerprint),
            trustedDeviceStore: null,
            networkProfileService: network,
            isTemporaryAllowNewActive: () => true);
        server.IncomingTransferRequested += req => { captured = req; return Task.FromResult(false); };
        await server.StartAsync(0, CancellationToken.None);

        using var client = new LocalSendClient(new LocalSendDeviceInfo(
            "Guest", "2.2", "Phone", "mobile", "guest-fp", 53317, "https", false, false));
        var peer = new LocalSendPeer("127.0.0.1", server.ActualPort, "https", "Test-PC", "2.1", "Windows", "desktop", _certInfo.Sha256Fingerprint, DateTimeOffset.UtcNow);

        var result = await client.SendTextAsync(peer, "hello with temp allow", null, CancellationToken.None);

        Assert.Equal(TransferStatus.Rejected, result.Status);
        Assert.NotNull(captured);
        Assert.Equal(DeviceTrustTier.Unknown, captured!.EffectiveTier);
    }

    [Fact]
    public async Task MyDevice_AutoAcceptedText_OnPublicWifi_SucceedsWithoutPrompt()
    {
        var senderCert = new LocalSendCertificateProvider(
            Path.Combine(_tempDir, "my-text.dpapi"),
            new DpapiSecretStore()).GetOrCreateCertificate();
        var settings = CreateSettings();
        settings.OnlyAcceptTrustedDevices = true;
        settings.AutoAcceptMyDevices = true;
        var store = new TrustedDeviceStore(settings);
        store.SetTier(senderCert.Sha256Fingerprint, "My Phone", DeviceTrustTier.MyDevice);
        var network = new FixedNetworkProfileService(NetworkTrustLevel.Public, "Cafe");

        bool promptCalled = false;
        TransferProgress? completed = null;
        await using var server = new LocalSendServer(settings, _certInfo, new PeerRegistry(_certInfo.Sha256Fingerprint), store, network);
        server.IncomingTransferRequested += _ => { promptCalled = true; return Task.FromResult(false); };
        server.TransferProgressChanged += p =>
        {
            if (p.Direction == TransferDirection.Incoming && p.Status == TransferStatus.Completed)
                completed = p;
        };
        await server.StartAsync(0, CancellationToken.None);

        using var client = new LocalSendClient(
            new LocalSendDeviceInfo("My Phone", "2.2", "iPhone", "mobile", senderCert.Sha256Fingerprint, 53317, "https", false, false),
            senderCert.Certificate);
        var peer = new LocalSendPeer("127.0.0.1", server.ActualPort, "https", "Test-PC", "2.1", "Windows", "desktop", _certInfo.Sha256Fingerprint, DateTimeOffset.UtcNow);

        var result = await client.SendTextAsync(peer, "auto text", null, CancellationToken.None);

        Assert.Equal(TransferStatus.Completed, result.Status);
        Assert.False(promptCalled);
        Assert.NotNull(completed);
        Assert.True(completed!.IsAutoAccepted);
        Assert.Equal("auto text", completed.ReceivedText);
    }

    [Fact]
    public async Task UnknownSender_ReceivedExecutable_SetsHasDangerousFileAndWritesMotW()
    {
        var settings = CreateSettings();
        var network = new FixedNetworkProfileService(NetworkTrustLevel.Private, "Home");
        TransferProgress? completed = null;

        await using var server = new LocalSendServer(settings, _certInfo, new PeerRegistry(_certInfo.Sha256Fingerprint), trustedDeviceStore: null, networkProfileService: network);
        server.IncomingTransferRequested += _ => Task.FromResult(true);
        server.TransferProgressChanged += p =>
        {
            if (p.Direction == TransferDirection.Incoming && p.Status == TransferStatus.Completed)
                completed = p;
        };
        await server.StartAsync(0, CancellationToken.None);

        var exeFile = Path.Combine(_sourceDir, "tool.exe");
        await File.WriteAllBytesAsync(exeFile, new byte[] { 0x4D, 0x5A, 0x90, 0x00 });

        using var client = new LocalSendClient(new LocalSendDeviceInfo(
            "Stranger", "2.1", "PC", "desktop", "stranger-fp", 53317, "https", false, false));
        var peer = new LocalSendPeer("127.0.0.1", server.ActualPort, "https", "Test-PC", "2.1", "Windows", "desktop", _certInfo.Sha256Fingerprint, DateTimeOffset.UtcNow);

        var result = await client.SendFilesAsync(peer, new[] { exeFile }, null, CancellationToken.None);

        Assert.Equal(TransferStatus.Completed, result.Status);
        Assert.NotNull(completed);
        Assert.True(completed!.HasDangerousFile);
        var saved = Path.Combine(_downloadDir, "tool.exe");
        Assert.True(File.Exists(saved));
        var ads = File.ReadAllText(saved + ":Zone.Identifier");
        Assert.Contains("ZoneId=3", ads);
    }

    [Fact]
    public async Task Upload_ChunkedAndCancelled_DeletesPartFile()
    {
        var settings = CreateSettings();
        var peerRegistry = new PeerRegistry(_certInfo.Sha256Fingerprint);
        var uploadStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelledTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var server = new LocalSendServer(settings, _certInfo, peerRegistry);
        server.IncomingTransferRequested += _ => Task.FromResult(true);
        server.TransferProgressChanged += p =>
        {
            if (p.Status == TransferStatus.Transferring)
                uploadStarted.TrySetResult(true);
            else if (p.Status == TransferStatus.Cancelled)
                cancelledTcs.TrySetResult(true);
        };
        await server.StartAsync(0, CancellationToken.None);

        using var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, _, _, _) => true
        };
        using var http = new HttpClient(handler);

        var prepJson = """
        {
          "info": { "alias": "Sender", "version": "2.1", "deviceModel": "PC", "deviceType": "desktop", "fingerprint": "fp-chunked", "port": 53317, "protocol": "https", "download": false },
          "files": { "f1": { "id": "f1", "fileName": "big.bin", "size": 1048576, "fileType": "application/octet-stream" } }
        }
        """;
        var prepResp = await http.PostAsync(
            $"https://127.0.0.1:{server.ActualPort}/api/localsend/v2/prepare-upload",
            new StringContent(prepJson, Encoding.UTF8, "application/json"));
        prepResp.EnsureSuccessStatusCode();

        using var prepDoc = System.Text.Json.JsonDocument.Parse(await prepResp.Content.ReadAsStringAsync());
        string sessionId = prepDoc.RootElement.GetProperty("sessionId").GetString()!;
        string token = prepDoc.RootElement.GetProperty("files").GetProperty("f1").GetString()!;

        using var uploadCts = new CancellationTokenSource();
        using var req = new HttpRequestMessage(
            HttpMethod.Post,
            $"https://127.0.0.1:{server.ActualPort}/api/localsend/v2/upload?sessionId={Uri.EscapeDataString(sessionId)}&fileId=f1&token={Uri.EscapeDataString(token)}")
        {
            Content = new ChunkedStalledContent(uploadCts.Token)
        };
        req.Headers.TransferEncodingChunked = true;
        var uploadTask = http.SendAsync(req);

        await uploadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var cancelResp = await http.PostAsync(
            $"https://127.0.0.1:{server.ActualPort}/api/localsend/v2/cancel?sessionId={Uri.EscapeDataString(sessionId)}",
            content: null);
        Assert.Equal(HttpStatusCode.OK, cancelResp.StatusCode);
        Assert.True(await cancelledTcs.Task.WaitAsync(TimeSpan.FromSeconds(5)));

        uploadCts.Cancel();
        try { await uploadTask; } catch { }
        await Task.Delay(150);

        Assert.Empty(Directory.GetFiles(_downloadDir, "*.part"));
    }

    private sealed class ChunkedStalledContent : HttpContent
    {
        private readonly CancellationToken _ct;

        public ChunkedStalledContent(CancellationToken ct) => _ct = ct;

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            byte[] firstChunk = new byte[4096];
            firstChunk.AsSpan().Fill(0x41);
            await stream.WriteAsync(firstChunk, _ct);
            await stream.FlushAsync(_ct);
            await Task.Delay(TimeSpan.FromSeconds(10), _ct);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private sealed class SlowlyAbortedStream : Stream
    {
        private int _chunks;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => 1024 * 1024;
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_chunks++ == 0)
            {
                buffer.Span[..Math.Min(1024, buffer.Length)].Fill(0x41);
                return Math.Min(1024, buffer.Length);
            }
            await Task.Delay(5000, cancellationToken);
            return 0;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }
}
