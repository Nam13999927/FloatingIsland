using System.Net;
using System.Net.Http;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.LocalSend;
using FloatingIsland.Core.Media;
using FloatingIsland.Core.Security;
using FloatingIsland.Core.Telegram;
using FloatingIsland.Core.Updates;
using FloatingIsland.Platform.Updates;

namespace FloatingIsland.Tests.Security;

public sealed class CodeReviewRemediationTests : IDisposable
{
    private readonly string _tempDir;

    public CodeReviewRemediationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"fi-rev-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Theory]
    [InlineData("https://github.com/Nam13999927/FloatingIsland/releases/tag/v2.4.2", true)]
    [InlineData("http://github.com/Nam13999927/FloatingIsland/releases/latest", false)]
    [InlineData("https://evil.example.com/releases/latest", false)]
    [InlineData("file:///C:/Windows/System32/cmd.exe", false)]
    [InlineData("ms-msdt:/id PCWDiagnostic", false)]
    [InlineData("", false)]
    public void GitHubUpdateService_IsSafeReleasePageUrl_ValidatesSchemeAndHost(string url, bool expected)
    {
        Assert.Equal(expected, GitHubUpdateService.IsSafeReleasePageUrl(url));
    }

    [Fact]
    public void InstallTypeDetector_IsUnsafePortableAppDirectory_BlocksSharedUserFolders()
    {
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        var tempRoot = Path.GetTempPath();
        var rootDrive = Path.GetPathRoot(tempRoot)!;

        Assert.True(InstallTypeDetector.IsUnsafePortableAppDirectory(desktop, out _));
        Assert.True(InstallTypeDetector.IsUnsafePortableAppDirectory(docs, out _));
        Assert.True(InstallTypeDetector.IsUnsafePortableAppDirectory(downloads, out _));
        Assert.True(InstallTypeDetector.IsUnsafePortableAppDirectory(tempRoot, out _));
        Assert.True(InstallTypeDetector.IsUnsafePortableAppDirectory(rootDrive, out _));

        // Dedicated app subfolder under Temp or anywhere else must remain allowed
        var dedicated = Path.Combine(_tempDir, "FloatingIsland");
        Assert.False(InstallTypeDetector.IsUnsafePortableAppDirectory(dedicated, out _));
    }

    [Fact]
    public void PeerRegistry_PreventsUnverifiedHijackAndHttpDowngrade()
    {
        var registry = new PeerRegistry("self-fp");
        var verified = new LocalSendPeer("192.168.1.10", 53317, "https", "Phone", "2.1", "iPhone", "mobile", "peer-fp", DateTimeOffset.UtcNow);
        registry.Upsert(verified, isTlsVerified: true);

        var spoofedHttp = verified with { IpAddress = "10.0.0.66", Protocol = "http", Alias = "Evil" };
        registry.Upsert(spoofedHttp, isTlsVerified: false);

        var result = Assert.Single(registry.GetPeers());
        Assert.Equal("192.168.1.10", result.IpAddress);
        Assert.Equal("https", result.Protocol);
        Assert.Equal("Phone", result.Alias);

        // Even for unverified HTTPS peer, unverified HTTP downgrade is blocked
        var unverifiedHttps = new LocalSendPeer("192.168.1.20", 53317, "https", "Tablet", "2.1", "iPad", "tablet", "tab-fp", DateTimeOffset.UtcNow);
        registry.Upsert(unverifiedHttps, isTlsVerified: false);
        registry.Upsert(unverifiedHttps with { Protocol = "http", IpAddress = "10.0.0.77" }, isTlsVerified: false);

        var tab = registry.GetPeers().Single(p => p.Fingerprint == "tab-fp");
        Assert.Equal("https", tab.Protocol);
        Assert.Equal("192.168.1.20", tab.IpAddress);
    }

    [Fact]
    public async Task LocalSendClient_RefusesCleartextHttpProtocol()
    {
        using var client = new LocalSendClient(new LocalSendDeviceInfo("PC", "2.1", "Win", "desktop", "self", 53317, "https", false, false));
        var httpPeer = new LocalSendPeer("127.0.0.1", 53317, "http", "Attacker", "2.1", "Win", "desktop", "fp", DateTimeOffset.UtcNow);

        var res = await client.SendTextAsync(httpPeer, "hello", null, CancellationToken.None);
        Assert.Equal(TransferStatus.Failed, res.Status);
        Assert.Contains("HTTPS", res.ErrorMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LocalSendServer_RejectsOversizedJsonAndUploadReplayAndSizeOverflow()
    {
        var downloadDir = Path.Combine(_tempDir, "dl");
        Directory.CreateDirectory(downloadDir);
        var certProvider = new LocalSendCertificateProvider(Path.Combine(_tempDir, "c.dpapi"), new DpapiSecretStore());
        var certInfo = certProvider.GetOrCreateCertificate();
        var settings = new AppSettings { LocalSendDownloadDir = downloadDir, LocalSendEnabled = true };

        await using var server = new LocalSendServer(settings, certInfo, new PeerRegistry(certInfo.Sha256Fingerprint));
        server.IncomingTransferRequested += _ => Task.FromResult(true);
        await server.StartAsync(0);

        using var handler = new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => true };
        using var http = new HttpClient(handler);
        string baseUrl = $"https://127.0.0.1:{server.ActualPort}";

        // 1. Oversized /register JSON (>64KB) -> 413
        var bigJson = "{\"alias\":\"" + new string('A', 70 * 1024) + "\"}";
        using var bigResp = await http.PostAsync($"{baseUrl}/api/localsend/v2/register", new StringContent(bigJson, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, bigResp.StatusCode);

        // 2. Prepare 2-file session; upload file1 once (200), replay file1 (409), overflow declared size on file2 (413)
        var prepareReq = new
        {
            info = new { alias = "Sender", version = "2.1", deviceModel = "Win", deviceType = "desktop", fingerprint = "sender-fp", port = 53317, protocol = "https", download = false, announce = false },
            files = new Dictionary<string, object>
            {
                ["f1"] = new { id = "f1", fileName = "one.txt", size = 5, fileType = "application/octet-stream" },
                ["f2"] = new { id = "f2", fileName = "two.txt", size = 4, fileType = "application/octet-stream" }
            }
        };
        using var prepResp = await http.PostAsync(
            $"{baseUrl}/api/localsend/v2/prepare-upload",
            new StringContent(JsonSerializer.Serialize(prepareReq), Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, prepResp.StatusCode);

        using var prepDoc = JsonDocument.Parse(await prepResp.Content.ReadAsStringAsync());
        string sessionId = prepDoc.RootElement.GetProperty("sessionId").GetString()!;
        string tok1 = prepDoc.RootElement.GetProperty("files").GetProperty("f1").GetString()!;
        string tok2 = prepDoc.RootElement.GetProperty("files").GetProperty("f2").GetString()!;

        using var up1 = await http.PostAsync(
            $"{baseUrl}/api/localsend/v2/upload?sessionId={sessionId}&fileId=f1&token={tok1}",
            new ByteArrayContent(Encoding.UTF8.GetBytes("hello")));
        Assert.Equal(HttpStatusCode.OK, up1.StatusCode);

        using var up1Replay = await http.PostAsync(
            $"{baseUrl}/api/localsend/v2/upload?sessionId={sessionId}&fileId=f1&token={tok1}",
            new ByteArrayContent(Encoding.UTF8.GetBytes("hello")));
        Assert.Equal(HttpStatusCode.Conflict, up1Replay.StatusCode);

        using var up2Overflow = await http.PostAsync(
            $"{baseUrl}/api/localsend/v2/upload?sessionId={sessionId}&fileId=f2&token={tok2}",
            new ByteArrayContent(Encoding.UTF8.GetBytes("123456789")));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, up2Overflow.StatusCode);
    }

    [Fact]
    public async Task LocalSendServer_AutoAcceptedMyDevice_NestedFolderCreatesSubdirectories()
    {
        var downloadDir = Path.Combine(_tempDir, "dl-mydev");
        Directory.CreateDirectory(downloadDir);
        var certInfo = new LocalSendCertificateProvider(Path.Combine(_tempDir, "c2.dpapi"), new DpapiSecretStore()).GetOrCreateCertificate();
        var clientCertInfo = new LocalSendCertificateProvider(Path.Combine(_tempDir, "c2-client.dpapi"), new DpapiSecretStore()).GetOrCreateCertificate();
        var settings = new AppSettings { LocalSendDownloadDir = downloadDir, LocalSendEnabled = true, AutoAcceptMyDevices = true };
        var trustStore = new TrustedDeviceStore(settings, () => { });
        trustStore.SetTier(clientCertInfo.Sha256Fingerprint, "MyPhone", DeviceTrustTier.MyDevice);

        await using var server = new LocalSendServer(settings, certInfo, new PeerRegistry(certInfo.Sha256Fingerprint), trustStore);
        await server.StartAsync(0);

        var srcFolder = Path.Combine(_tempDir, "album");
        Directory.CreateDirectory(Path.Combine(srcFolder, "sub"));
        await File.WriteAllTextAsync(Path.Combine(srcFolder, "sub", "note.txt"), "nested-ok");

        using var client = new LocalSendClient(
            new LocalSendDeviceInfo("MyPhone", "2.1", "iPhone", "mobile", clientCertInfo.Sha256Fingerprint, 53317, "https", false, false),
            clientCertInfo.Certificate);
        var peer = new LocalSendPeer("127.0.0.1", server.ActualPort, "https", "PC", "2.1", "Win", "desktop", certInfo.Sha256Fingerprint, DateTimeOffset.UtcNow);

        var res = await client.SendFilesAsync(peer, new[] { srcFolder }, null, CancellationToken.None);
        Assert.Equal(TransferStatus.Completed, res.Status);
        var expected = Path.Combine(downloadDir, "MyDevices", "album", "sub", "note.txt");
        Assert.True(File.Exists(expected));
        Assert.Equal("nested-ok", await File.ReadAllTextAsync(expected));
    }

    [Fact]
    public async Task QrShareService_ConcurrentSingleFileDownload_OnlyAllowsOne()
    {
        var file = Path.Combine(_tempDir, "once.bin");
        var data = new byte[512 * 1024];
        Random.Shared.NextBytes(data);
        await File.WriteAllBytesAsync(file, data);

        await using var qr = new QrShareService(() => "127.0.0.1", TimeSpan.FromMinutes(2), TimeSpan.FromMilliseconds(500));
        var start = await qr.StartFilesAsync(new[] { file }, NetworkTrustLevel.Private);
        Assert.True(start.Success);
        string dlUrl = start.Session!.PayloadUrlOrText + "/dl/0";

        using var http = new HttpClient();
        var t1 = http.GetAsync(dlUrl);
        var t2 = http.GetAsync(dlUrl);
        var responses = await Task.WhenAll(t1, t2);

        int okCount = responses.Count(r => r.StatusCode == HttpStatusCode.OK);
        int rejectedCount = responses.Count(r => r.StatusCode is HttpStatusCode.Gone or HttpStatusCode.NotFound);
        Assert.Equal(1, okCount);
        Assert.Equal(1, rejectedCount);
    }

    [Fact]
    public void SettingsStore_ConcurrentSavesAndNormalization_SucceedWithoutCorruption()
    {
        var path = Path.Combine(_tempDir, "settings.json");
        var store = new SettingsStore(path);

        Parallel.For(0, 16, i =>
        {
            var s = new AppSettings
            {
                DeviceAlias = $"PC-{i}",
                IslandScale = 99.0,
                AnimationSpeed = -5.0,
                LocalSendPort = 12,
                RecordingFps = 999,
                TrustedFingerprints = null!,
                TrustedDevices = null!
            };
            store.Save(s);
        });

        var loaded = store.Load();
        Assert.InRange(loaded.IslandScale, 0.7, 1.6);
        Assert.InRange(loaded.AnimationSpeed, 0.25, 3.0);
        Assert.Equal(53317, loaded.LocalSendPort);
        Assert.InRange(loaded.RecordingFps, 10, 120);
        Assert.NotNull(loaded.TrustedFingerprints);
        Assert.NotNull(loaded.TrustedDevices);
    }

    [Fact]
    public void MediaTimelineClock_PauseWhileBufferingFrozen_DoesNotAddPhantomTime()
    {
        var clock = new MediaTimelineClock();
        long end = TimeSpan.FromMinutes(3).Ticks;
        long pos10 = TimeSpan.FromSeconds(10).Ticks;

        long stamp1 = TimeSpan.FromSeconds(100).Ticks;
        long stamp2 = TimeSpan.FromSeconds(110).Ticks;

        // Initial playing sample at t=1000ms, pos=10s
        clock.Reconcile(new SmtcSample(
            SameTrack: true, IsPlaying: true, RawPositionTicks: pos10, EndTicks: end,
            TimelineLastUpdatedUtcTicks: stamp1, NowUtcTicks: stamp1, NowMonotonicMs: 1000));

        // Same track, updated timeline stamp 10s later with UNCHANGED position triggers buffering freeze
        clock.Reconcile(new SmtcSample(
            SameTrack: true, IsPlaying: true, RawPositionTicks: pos10, EndTicks: end,
            TimelineLastUpdatedUtcTicks: stamp2, NowUtcTicks: stamp2, NowMonotonicMs: 11000));
        Assert.True(clock.IsBufferingFrozen);

        // Another 10s later user pauses with the same stale snapshot (stamp2, pos10)
        var paused = clock.Reconcile(new SmtcSample(
            SameTrack: true, IsPlaying: false, RawPositionTicks: pos10, EndTicks: end,
            TimelineLastUpdatedUtcTicks: stamp2, NowUtcTicks: TimeSpan.FromSeconds(120).Ticks, NowMonotonicMs: 21000));

        // Frozen position must NOT jump forward by the 10s buffering wait (21s - 11s)
        Assert.Equal(pos10, paused.PositionTicks);
    }

    [Fact]
    public async Task TelegramNotifier_RejectsInvalidTokenFormat()
    {
        var settings = new AppSettings { TelegramEnabled = true, TelegramChatId = "12345" };
        using var notifier = new TelegramNotifier(settings, new DpapiSecretStore());
        var (ok, msg) = await notifier.SendTestMessageAsync("not-a-valid-token/../../foo", "12345");
        Assert.False(ok);
        Assert.Contains("định dạng", msg, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SafeFilePolicy_FlagsExtendedWindowsDangerousExtensions()
    {
        foreach (var ext in new[] { ".chm", ".scf", ".psm1", ".psd1", ".vhd", ".vhdx", ".cab", ".tar", ".appref-ms", ".diagcab" })
        {
            Assert.True(SafeFilePolicy.IsDangerousExtension($"payload{ext}"), $"Expected {ext} to be flagged as dangerous");
        }
    }

    [Fact]
    public async Task LocalSendTabViewModel_ResetsIsSendingWhenClientThrows()
    {
        var certInfo = new LocalSendCertificateProvider(Path.Combine(_tempDir, "vm.dpapi"), new DpapiSecretStore()).GetOrCreateCertificate();
        var settings = new AppSettings { LocalSendDownloadDir = _tempDir };
        var registry = new PeerRegistry(certInfo.Sha256Fingerprint);
        var selfInfo = new LocalSendDeviceInfo("PC", "2.1", "Win", "desktop", certInfo.Sha256Fingerprint, 53317, "https", false, false);
        await using var discovery = new LocalSendDiscoveryService(registry, () => selfInfo, certInfo.Certificate);
        using var client = new LocalSendClient(selfInfo, certInfo.Certificate);
        var tray = new FileTrayStore();
        var vm = new FloatingIsland.App.ViewModels.LocalSendTabViewModel(registry, discovery, client, tray, settings);

        // Passing a null peer path or invalid HTTP peer triggers error/exception path; IsSending must never stay stuck
        var badPeer = new LocalSendPeer("127.0.0.1", 53317, "http", "Bad", "2.1", "Win", "desktop", "fp", DateTimeOffset.UtcNow);
        var msg = await vm.QuickSendTextAsync("hello", badPeer);
        Assert.False(vm.IsSending);
        Assert.Contains("Error", msg, StringComparison.OrdinalIgnoreCase);

        var fileMsg = await vm.SendPathsInternalAsync(badPeer, new[] { Path.Combine(_tempDir, "missing.txt") });
        Assert.False(vm.IsSending);
        Assert.False(string.IsNullOrWhiteSpace(fileMsg));
    }

    [Fact]
    public async Task UpdateCoordinator_RefusesPortableSelfUpdateInDownloadsFolder()
    {
        var settingsPath = Path.Combine(_tempDir, "upd-settings.json");
        var settingsStore = new SettingsStore(settingsPath);
        var settings = new AppSettings();
        var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        var installInfo = new UpdateInstallLocationInfo(
            UpdateInstallKind.Portable,
            downloads,
            Path.Combine(downloads, "FloatingIsland.exe"),
            RequiresElevation: false);

        using var coord = new FloatingIsland.App.Services.UpdateCoordinator(
            settings,
            settingsStore,
            installInfo: installInfo,
            currentVersionOverride: new SemVer(2, 4, 0));

        var release = new UpdateReleaseInfo(
            Version: "2.4.2",
            ParsedVersion: new SemVer(2, 4, 2),
            TagName: "v2.4.2",
            HtmlUrl: "https://github.com/Nam13999927/FloatingIsland/releases/tag/v2.4.2",
            Body: "Notes",
            SetupAssetName: "FloatingIsland-v2.4.2-Setup.exe",
            SetupAssetUrl: "https://github.com/Nam13999927/FloatingIsland/releases/download/v2.4.2/FloatingIsland-v2.4.2-Setup.exe",
            ZipAssetName: "FloatingIsland-v2.4.2-win-x64.zip",
            ZipAssetUrl: "https://github.com/Nam13999927/FloatingIsland/releases/download/v2.4.2/FloatingIsland-v2.4.2-win-x64.zip",
            ChecksumsAssetUrl: "https://github.com/Nam13999927/FloatingIsland/releases/download/v2.4.2/SHA256SUMS.txt");

        var prop = typeof(FloatingIsland.App.Services.UpdateCoordinator).GetProperty("AvailableRelease");
        prop!.SetValue(coord, release);

        await coord.StartUpdateAsync();
        Assert.Equal(UpdateStatusState.Error, coord.Status);
        Assert.Contains("Downloads", coord.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GracefulShutdownSignalListener_InvokesCallbackWhenEventSignaled()
    {
        string eventName = $@"Local\FloatingIsland.TestShutdown.{Guid.NewGuid():N}";
        using var invoked = new ManualResetEventSlim(false);
        using var listener = new FloatingIsland.App.Services.GracefulShutdownSignalListener(
            () => invoked.Set(),
            eventName);

        using var sender = EventWaitHandle.OpenExisting(eventName);
        sender.Set();

        Assert.True(invoked.Wait(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public void GracefulShutdownSignalListener_ResetsPreSignaledEventAndDoesNotFireAfterDispose()
    {
        string eventName = $@"Local\FloatingIsland.TestShutdown.{Guid.NewGuid():N}";
        using var preExisting = new EventWaitHandle(initialState: true, EventResetMode.AutoReset, eventName);
        using var invoked = new ManualResetEventSlim(false);

        var listener = new FloatingIsland.App.Services.GracefulShutdownSignalListener(
            () => invoked.Set(),
            eventName);

        Assert.False(invoked.Wait(TimeSpan.FromMilliseconds(150)));

        listener.Dispose();
        preExisting.Set();

        Assert.False(invoked.Wait(TimeSpan.FromMilliseconds(150)));
    }
}
