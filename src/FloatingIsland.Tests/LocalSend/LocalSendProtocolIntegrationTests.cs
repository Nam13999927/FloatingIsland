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

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }
}
