using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using FloatingIsland.Core.LocalSend;

namespace FloatingIsland.Tests.LocalSend;

public sealed class QrShareServiceTests : IDisposable
{
    private readonly string _tempDir;

    public QrShareServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"fi-qr-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void LanAddressResolver_PrefersRealWifiWithGatewayOverVirtualAdapters()
    {
        var candidates = new[]
        {
            new LanInterfaceCandidate("Radmin VPN", "Famatech Radmin VPN Ethernet Adapter", NetworkInterfaceType.Ethernet, OperationalStatus.Up, "26.10.20.30", false),
            new LanInterfaceCandidate("vEthernet (WSL)", "Hyper-V Virtual Ethernet Adapter", NetworkInterfaceType.Ethernet, OperationalStatus.Up, "172.24.0.1", false),
            new LanInterfaceCandidate("Wi-Fi", "Intel Wi-Fi 6 AX201", NetworkInterfaceType.Wireless80211, OperationalStatus.Up, "192.168.1.42", true)
        };

        Assert.Equal("192.168.1.42", LanAddressResolver.SelectBestLanIpv4(candidates));
    }

    [Fact]
    public void ClassifyTextPayload_Uses256ByteThresholdAndDirectUrl()
    {
        Assert.Equal(QrShareMode.DirectUrl, QrShareService.ClassifyTextPayload("https://example.com/a?b=1"));
        Assert.Equal(QrShareMode.DirectText, QrShareService.ClassifyTextPayload(new string('a', 256)));
        Assert.Equal(QrShareMode.LocalLongText, QrShareService.ClassifyTextPayload(new string('a', 257)));
        Assert.Equal(QrShareMode.DirectText, QrShareService.ClassifyTextPayload("https://a.com\nhttps://b.com"));
    }

    [Fact]
    public async Task StartTextOrUrlAsync_DirectUrlWorksOnPublicWifi()
    {
        await using var service = new QrShareService(() => "127.0.0.1");
        var res = await service.StartTextOrUrlAsync("https://apple.com", NetworkTrustLevel.Public);

        Assert.True(res.Success);
        Assert.NotNull(res.Session);
        Assert.NotNull(res.QrMatrix);
        Assert.Equal(QrShareMode.DirectUrl, res.Session!.Mode);
        Assert.False(res.Session.IsTokenizedHttp);
        Assert.Null(res.Session.ExpiresAtUtc);
    }

    [Fact]
    public async Task StartFilesAsync_AndLongText_BlockedOnPublicWifi()
    {
        var file = Path.Combine(_tempDir, "doc.txt");
        await File.WriteAllTextAsync(file, "secret");

        await using var service = new QrShareService(() => "127.0.0.1");
        var fileRes = await service.StartFilesAsync(new[] { file }, NetworkTrustLevel.Public);
        Assert.False(fileRes.Success);
        Assert.Contains("Public Wi-Fi", fileRes.ErrorMessage);

        var textRes = await service.StartTextOrUrlAsync(new string('x', 300), NetworkTrustLevel.Public);
        Assert.False(textRes.Success);
        Assert.Contains("Public Wi-Fi", textRes.ErrorMessage);
    }

    [Fact]
    public async Task SingleFileShare_HeadDoesNotClose_FullGetAutoCloses_InvalidToken404()
    {
        var file = Path.Combine(_tempDir, "hello.txt");
        await File.WriteAllTextAsync(file, "Hello QR Share!", new UTF8Encoding(false));

        var closedTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var service = new QrShareService(() => "127.0.0.1", TimeSpan.FromMinutes(2), TimeSpan.FromMilliseconds(50));
        service.SessionCompletedAutoClosed += reason => closedTcs.TrySetResult(reason);

        var res = await service.StartFilesAsync(new[] { file }, NetworkTrustLevel.Private);
        Assert.True(res.Success);
        var url = res.Session!.PayloadUrlOrText;

        using var http = new HttpClient();
        // Bad token -> 404
        var badUrl = url[..url.LastIndexOf('/')] + "/wrongtoken";
        var badResp = await http.GetAsync(badUrl);
        Assert.Equal(HttpStatusCode.NotFound, badResp.StatusCode);

        // HEAD probe -> 200, must NOT close session
        using var headReq = new HttpRequestMessage(HttpMethod.Head, $"{url}/dl/0");
        var headResp = await http.SendAsync(headReq);
        Assert.Equal(HttpStatusCode.OK, headResp.StatusCode);
        await Task.Delay(120);
        Assert.NotNull(service.CurrentSession);
        Assert.False(closedTcs.Task.IsCompleted);

        // Full GET -> exact bytes + auto-close
        var bytes = await http.GetByteArrayAsync($"{url}/dl/0");
        Assert.Equal("Hello QR Share!", Encoding.UTF8.GetString(bytes));

        var completed = await Task.WhenAny(closedTcs.Task, Task.Delay(2000));
        Assert.Same(closedTcs.Task, completed);
        Assert.Null(service.CurrentSession);
    }

    [Fact]
    public async Task MultiFileShare_OnlyClosesAfterAllFilesDownloaded()
    {
        var f1 = Path.Combine(_tempDir, "one.txt");
        var f2 = Path.Combine(_tempDir, "two.txt");
        await File.WriteAllTextAsync(f1, "111");
        await File.WriteAllTextAsync(f2, "222");

        var closedTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var service = new QrShareService(() => "127.0.0.1", TimeSpan.FromMinutes(2), TimeSpan.FromMilliseconds(50));
        service.SessionCompletedAutoClosed += reason => closedTcs.TrySetResult(reason);

        var res = await service.StartFilesAsync(new[] { f1, f2 }, NetworkTrustLevel.Private);
        Assert.True(res.Success);
        var url = res.Session!.PayloadUrlOrText;

        using var http = new HttpClient();
        // Download first file only -> stays open
        Assert.Equal("111", await http.GetStringAsync($"{url}/dl/0"));
        await Task.Delay(120);
        Assert.NotNull(service.CurrentSession);
        Assert.False(closedTcs.Task.IsCompleted);

        // Download second file -> now closes
        Assert.Equal("222", await http.GetStringAsync($"{url}/dl/1"));
        var completed = await Task.WhenAny(closedTcs.Task, Task.Delay(2000));
        Assert.Same(closedTcs.Task, completed);
        Assert.Null(service.CurrentSession);
    }

    [Fact]
    public async Task MultiFileShare_ZipDownloadClosesSession()
    {
        var f1 = Path.Combine(_tempDir, "a.txt");
        var f2 = Path.Combine(_tempDir, "b.txt");
        await File.WriteAllTextAsync(f1, "aaa");
        await File.WriteAllTextAsync(f2, "bbb");

        var closedTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var service = new QrShareService(() => "127.0.0.1", TimeSpan.FromMinutes(2), TimeSpan.FromMilliseconds(50));
        service.SessionCompletedAutoClosed += reason => closedTcs.TrySetResult(reason);

        var res = await service.StartFilesAsync(new[] { f1, f2 }, NetworkTrustLevel.Private);
        Assert.True(res.Success);
        var url = res.Session!.PayloadUrlOrText;

        using var http = new HttpClient();
        var zipBytes = await http.GetByteArrayAsync($"{url}/zip");
        Assert.True(zipBytes.Length > 20);

        var completed = await Task.WhenAny(closedTcs.Task, Task.Delay(2000));
        Assert.Same(closedTcs.Task, completed);
        Assert.Null(service.CurrentSession);
    }

    [Fact]
    public async Task LongUrlOver1024Bytes_ClassifiesAsLocalLongText_DoesNotThrow()
    {
        var longUrl = "https://example.com/oauth?state=" + new string('a', 3000);
        Assert.Equal(QrShareMode.LocalLongText, QrShareService.ClassifyTextPayload(longUrl));

        await using var service = new QrShareService(() => "127.0.0.1");
        var res = await service.StartTextOrUrlAsync(longUrl, NetworkTrustLevel.Private);
        Assert.True(res.Success);
        Assert.Equal(QrShareMode.LocalLongText, res.Session!.Mode);
        Assert.True(res.Session.IsTokenizedHttp);
    }

    [Fact]
    public async Task StartFilesAsync_RejectsFolderPathWithClearMessage()
    {
        var folder = Path.Combine(_tempDir, "subdir");
        Directory.CreateDirectory(folder);

        await using var service = new QrShareService(() => "127.0.0.1");
        var res = await service.StartFilesAsync(new[] { folder }, NetworkTrustLevel.Private);
        Assert.False(res.Success);
        Assert.Contains("Folders", res.ErrorMessage);
    }

    [Fact]
    public async Task ReplacingSession_IncrementsSessionIdWithoutEmittingNull()
    {
        var nullCount = 0;
        await using var service = new QrShareService(() => "127.0.0.1");
        service.SessionChanged += s => { if (s is null) Interlocked.Increment(ref nullCount); };

        var first = await service.StartTextOrUrlAsync("https://one.example", NetworkTrustLevel.Private);
        var second = await service.StartTextOrUrlAsync("https://two.example", NetworkTrustLevel.Private);

        Assert.True(first.Success);
        Assert.True(second.Success);
        Assert.True(second.Session!.SessionId > first.Session!.SessionId);
        Assert.Equal(0, nullCount);
        Assert.Equal("https://two.example", service.CurrentSession!.PayloadUrlOrText);
    }

    [Fact]
    public async Task LocalLongText_ServesHardeningHeadersAndHttpCopyFallback_AutoClosesOnDownload()
    {
        var longText = "Line 1\n" + new string('z', 320);
        var closedTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var service = new QrShareService(() => "127.0.0.1", TimeSpan.FromMinutes(2), TimeSpan.FromMilliseconds(50));
        service.SessionCompletedAutoClosed += reason => closedTcs.TrySetResult(reason);

        var res = await service.StartTextOrUrlAsync(longText, NetworkTrustLevel.Private);
        Assert.True(res.Success);
        var url = res.Session!.PayloadUrlOrText;

        using var http = new HttpClient();
        var htmlResp = await http.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, htmlResp.StatusCode);
        Assert.Equal("no-store", htmlResp.Headers.CacheControl?.ToString());
        Assert.Contains("nosniff", htmlResp.Headers.GetValues("X-Content-Type-Options"));
        Assert.Contains("no-referrer", htmlResp.Headers.GetValues("Referrer-Policy"));
        var html = await htmlResp.Content.ReadAsStringAsync();
        Assert.Contains("execCommand('copy')", html);
        Assert.Contains("textContent", html);

        var dlResp = await http.GetAsync($"{url}/dl/0");
        Assert.Equal(HttpStatusCode.OK, dlResp.StatusCode);
        Assert.Equal("no-store", dlResp.Headers.CacheControl?.ToString());
        Assert.Contains("nosniff", dlResp.Headers.GetValues("X-Content-Type-Options"));
        Assert.Contains("no-referrer", dlResp.Headers.GetValues("Referrer-Policy"));
        Assert.Equal(longText, await dlResp.Content.ReadAsStringAsync());

        var completed = await Task.WhenAny(closedTcs.Task, Task.Delay(2000));
        Assert.Same(closedTcs.Task, completed);
        Assert.Null(service.CurrentSession);
    }

    [Fact]
    public async Task ShortTtl_TriggersSessionExpiredAndStopsServer()
    {
        var expiredTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var service = new QrShareService(() => "127.0.0.1", TimeSpan.FromMilliseconds(150), TimeSpan.FromMilliseconds(50));
        service.SessionExpired += () => expiredTcs.TrySetResult(true);

        var res = await service.StartTextOrUrlAsync(new string('q', 300), NetworkTrustLevel.Private);
        Assert.True(res.Success);

        var done = await Task.WhenAny(expiredTcs.Task, Task.Delay(3000));
        Assert.Same(expiredTcs.Task, done);
        Assert.Null(service.CurrentSession);
    }

    [Fact]
    public async Task SingleFileShare_SecondDownloadImmediatelyRejectedDuringShutdownDelay()
    {
        var file = Path.Combine(_tempDir, "once.txt");
        await File.WriteAllTextAsync(file, "secret-once", new UTF8Encoding(false));

        await using var service = new QrShareService(() => "127.0.0.1", TimeSpan.FromMinutes(2), TimeSpan.FromMilliseconds(1500));
        var res = await service.StartFilesAsync(new[] { file }, NetworkTrustLevel.Private);
        Assert.True(res.Success);
        var url = res.Session!.PayloadUrlOrText;

        using var http = new HttpClient();
        var first = await http.GetAsync($"{url}/dl/0");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        // Immediately request a second download inside the 1.5s post-download shutdown delay window.
        var second = await http.GetAsync($"{url}/dl/0");
        Assert.Equal(HttpStatusCode.NotFound, second.StatusCode);
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("::1", true)]
    [InlineData("10.0.0.5", true)]
    [InlineData("172.16.5.4", true)]
    [InlineData("192.168.1.25", true)]
    [InlineData("169.254.10.2", true)]
    [InlineData("fe80::1", true)]
    [InlineData("fc00::1", true)]
    [InlineData("8.8.8.8", false)]
    [InlineData("1.1.1.1", false)]
    [InlineData("172.32.0.1", false)]
    [InlineData("2001:4860:4860::8888", false)]
    public void IsLanOrLoopbackAddress_AllowsOnlyPrivateAndLoopback(string ipText, bool expected)
    {
        Assert.Equal(expected, QrShareService.IsLanOrLoopbackAddress(IPAddress.Parse(ipText)));
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }
}
