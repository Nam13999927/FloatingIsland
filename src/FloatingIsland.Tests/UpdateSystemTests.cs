using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Notch;
using FloatingIsland.Core.Updates;
using FloatingIsland.Platform.Updates;
using Xunit;

namespace FloatingIsland.Tests;

public sealed class UpdateSystemTests : IDisposable
{
    private readonly string _tempRoot;

    public UpdateSystemTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"fi-update-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
                Directory.Delete(_tempRoot, true);
        }
        catch { }
    }

    [Theory]
    [InlineData("v2.0.0", "2.0.0", true)]
    [InlineData("2.1.3", "2.1.3", true)]
    [InlineData("2.0.0.0", "2.0.0", true)]
    [InlineData("2.0.0+abc123", "2.0.0", true)]
    [InlineData("1.0.2-beta.1", "1.0.2-beta.1", true)]
    [InlineData("invalid", "", false)]
    [InlineData("", "", false)]
    public void SemVer_ParsesAndComparesCorrectly(string raw, string expected, bool ok)
    {
        Assert.Equal(ok, SemVer.TryParse(raw, out var ver));
        if (ok)
            Assert.Equal(expected, ver.ToNormalizedString());
    }

    [Fact]
    public void SemVer_OrderingChecks()
    {
        Assert.True(SemVer.TryParse("v2.0.0", out var v2));
        Assert.True(SemVer.TryParse("v1.9.9", out var v199));
        Assert.True(SemVer.TryParse("v2.0.0-rc.1", out var v2rc));
        Assert.True(v2 > v199);
        Assert.True(v2 > v2rc);
        Assert.False(v199 > v2);
    }

    [Fact]
    public void Sha256SumsParser_ValidatesStrictly()
    {
        string h1 = new('a', 64);
        string h2 = new('B', 64);
        string sums = $"# comment\n{h1}  FloatingIsland-v2.0.0-Setup.exe\n{h2} *FloatingIsland-v2.0.0-win-x64.zip\nbadline\n";

        Assert.True(Sha256SumsParser.TryGetHashForAsset(sums, "FloatingIsland-v2.0.0-Setup.exe", out string out1));
        Assert.Equal(h1, out1);
        Assert.True(Sha256SumsParser.TryGetHashForAsset(sums, "floatingisland-v2.0.0-win-x64.zip", out string out2));
        Assert.Equal(h2.ToLowerInvariant(), out2);
        Assert.False(Sha256SumsParser.TryGetHashForAsset(sums, "missing.exe", out _));
        Assert.False(Sha256SumsParser.TryGetHashForAsset("zzzz  FloatingIsland-v2.0.0-Setup.exe", "FloatingIsland-v2.0.0-Setup.exe", out _));
    }

    [Fact]
    public void ReleaseNotesFormatter_StripsHtmlAndFormatsBullets()
    {
        string raw = "## Có gì mới\n- **Logo** mới `v2.0.0`\n<script>alert(1)</script>\nXem [chi tiết](https://example.com)";
        var lines = ReleaseNotesFormatter.Format(raw);
        Assert.Equal(3, lines.Count);
        Assert.True(lines[0].IsHeading);
        Assert.Equal("Có gì mới", lines[0].Text);
        Assert.True(lines[1].IsBullet);
        Assert.Equal("• Logo mới v2.0.0", lines[1].Text);
        Assert.DoesNotContain("<script>", string.Join(" ", lines.Select(l => l.Text)));
        Assert.Equal("Xem chi tiết", lines[2].Text);
    }

    [Fact]
    public void UpdateToastQueue_RespectsBusyStatesAndExpiry()
    {
        var queue = new UpdateToastQueue(TimeSpan.FromMinutes(5));
        var t0 = DateTimeOffset.UtcNow;
        queue.Enqueue("2.0.0", t0);

        Assert.False(queue.TryDequeueIfReady(true, false, false, false, false, false, false, t0.AddSeconds(1), out _));  // Game mode
        Assert.False(queue.TryDequeueIfReady(false, true, false, false, false, false, false, t0.AddSeconds(1), out _));  // Fullscreen
        Assert.False(queue.TryDequeueIfReady(false, false, true, false, false, false, false, t0.AddSeconds(1), out _));  // Expanded
        Assert.False(queue.TryDequeueIfReady(false, false, false, true, false, false, false, t0.AddSeconds(1), out _));  // Recording
        Assert.False(queue.TryDequeueIfReady(false, false, false, false, true, false, false, t0.AddSeconds(1), out _));  // Incoming
        Assert.False(queue.TryDequeueIfReady(false, false, false, false, false, true, false, t0.AddSeconds(1), out _));  // Drag
        Assert.False(queue.TryDequeueIfReady(false, false, false, false, false, false, true, t0.AddSeconds(1), out _));  // Active toast

        Assert.True(queue.TryDequeueIfReady(false, false, false, false, false, false, false, t0.AddSeconds(2), out string ver));
        Assert.Equal("2.0.0", ver);
        Assert.Null(queue.PendingVersion);

        // Expiry drops toast cleanly
        queue.Enqueue("2.1.0", t0);
        Assert.False(queue.TryDequeueIfReady(false, false, false, false, false, false, false, t0.AddMinutes(6), out _));
        Assert.Null(queue.PendingVersion);
    }

    [Fact]
    public async Task GitHubUpdateService_IgnoresDraftPrereleaseAndOfflineErrors()
    {
        string draftJson = """{"tag_name":"v2.0.0","draft":true,"prerelease":false,"assets":[]}""";
        using (var svc = new GitHubUpdateService(new StubHandler(_ => OkJson(draftJson))))
        {
            var res = await svc.CheckForUpdatesAsync(new SemVer(1, 0, 2));
            Assert.Equal(UpdateCheckOutcome.UpToDate, res.Outcome);
        }

        string preJson = """{"tag_name":"v2.0.0","draft":false,"prerelease":true,"assets":[]}""";
        using (var svc = new GitHubUpdateService(new StubHandler(_ => OkJson(preJson))))
        {
            var res = await svc.CheckForUpdatesAsync(new SemVer(1, 0, 2));
            Assert.Equal(UpdateCheckOutcome.UpToDate, res.Outcome);
        }

        using (var svc = new GitHubUpdateService(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden))))
        {
            var res = await svc.CheckForUpdatesAsync(new SemVer(1, 0, 2));
            Assert.Equal(UpdateCheckOutcome.FailedSilently, res.Outcome);
        }

        using (var svc = new GitHubUpdateService(new StubHandler(_ => throw new HttpRequestException("offline"))))
        {
            var res = await svc.CheckForUpdatesAsync(new SemVer(1, 0, 2));
            Assert.Equal(UpdateCheckOutcome.FailedSilently, res.Outcome);
        }
    }

    [Fact]
    public async Task GitHubUpdateService_MandatorySha256BlocksMissingOrWrongChecksumAndCleansUp()
    {
        byte[] payload = Encoding.UTF8.GetBytes("fake-installer-payload");
        string realHash = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
        string wrongHash = new('0', 64);

        // Missing SHA256SUMS.txt URL
        var noSumsRelease = new UpdateReleaseInfo(
            "2.0.0", new SemVer(2, 0, 0), "v2.0.0", "https://github.com/Nam13999927/FloatingIsland/releases/tag/v2.0.0",
            "Notes", "FloatingIsland-v2.0.0-Setup.exe", "https://github.com/a/Setup.exe", null, null, null);
        using (var svc = new GitHubUpdateService(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)), allowCustomDownloadHostForTests: true))
        {
            var r = await svc.DownloadAndVerifyAsync(noSumsRelease, UpdateInstallKind.InnoPerUser, _tempRoot);
            Assert.False(r.Success);
            Assert.Contains("SHA256SUMS.txt", r.ErrorMessage);
        }

        // Wrong checksum -> deletes file immediately
        var wrongSumRelease = noSumsRelease with { ChecksumsAssetUrl = "https://github.com/a/SHA256SUMS.txt" };
        using (var svc = new GitHubUpdateService(new StubHandler(req =>
        {
            if (req.RequestUri!.AbsoluteUri.EndsWith("SHA256SUMS.txt"))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"{wrongHash}  FloatingIsland-v2.0.0-Setup.exe") };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) };
        }), allowCustomDownloadHostForTests: true))
        {
            var dlDir = Path.Combine(_tempRoot, "wrong");
            var r = await svc.DownloadAndVerifyAsync(wrongSumRelease, UpdateInstallKind.InnoPerUser, dlDir);
            Assert.False(r.Success);
            Assert.Empty(Directory.GetFiles(dlDir));
        }

        // Valid checksum -> succeeds
        using (var svc = new GitHubUpdateService(new StubHandler(req =>
        {
            if (req.RequestUri!.AbsoluteUri.EndsWith("SHA256SUMS.txt"))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"{realHash}  FloatingIsland-v2.0.0-Setup.exe") };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) };
        }), allowCustomDownloadHostForTests: true))
        {
            var dlDir = Path.Combine(_tempRoot, "valid");
            var r = await svc.DownloadAndVerifyAsync(wrongSumRelease, UpdateInstallKind.InnoPerUser, dlDir);
            Assert.True(r.Success);
            Assert.Equal(realHash, r.VerifiedSha256);
            Assert.True(File.Exists(r.FilePath));
        }
    }

    [Fact]
    public async Task GitHubUpdateService_CancelDownloadDeletesPartialFile()
    {
        var dlDir = Path.Combine(_tempRoot, "cancel");
        string dummyHash = new('a', 64);
        var release = new UpdateReleaseInfo(
            "2.0.0", new SemVer(2, 0, 0), "v2.0.0", "https://github.com/test",
            "", "FloatingIsland-v2.0.0-Setup.exe", "https://github.com/a/Setup.exe",
            null, null, "https://github.com/a/SHA256SUMS.txt");

        using var cts = new CancellationTokenSource();
        using var svc = new GitHubUpdateService(new StubHandler(req =>
        {
            if (req.RequestUri!.AbsoluteUri.EndsWith("SHA256SUMS.txt"))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"{dummyHash}  FloatingIsland-v2.0.0-Setup.exe") };
            cts.Cancel();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[1024]) };
        }), allowCustomDownloadHostForTests: true);

        var r = await svc.DownloadAndVerifyAsync(release, UpdateInstallKind.InnoPerUser, dlDir, ct: cts.Token);
        Assert.False(r.Success);
        Assert.True(r.Cancelled);
        Assert.True(!Directory.Exists(dlDir) || Directory.GetFiles(dlDir).Length == 0);
    }

    [Fact]
    public void UpdateBackupCleanupService_DeletesOnlyAfterNewVersionStarts()
    {
        string backupDir = Path.Combine(_tempRoot, "FloatingIsland_backup_v1.9.9_abc123");
        Directory.CreateDirectory(backupDir);
        File.WriteAllText(Path.Combine(backupDir, "old.txt"), "old");

        string markerPath = Path.Combine(_tempRoot, "pending-backup-cleanup.json");
        File.WriteAllText(markerPath,
            $$"""{"BackupPath":"{{backupDir.Replace("\\", "\\\\")}}","ExpectedVersion":"2.0.0","SessionId":"abc123","CreatedUtc":"2026-12-23T00:00:00Z"}""");

        // Old version boot MUST NOT delete backup
        Assert.False(UpdateBackupCleanupService.TryCleanupPendingBackup(new SemVer(1, 9, 9), markerPath));
        Assert.True(Directory.Exists(backupDir));
        Assert.True(File.Exists(markerPath));

        // New version boot DOES delete backup and marker
        Assert.True(UpdateBackupCleanupService.TryCleanupPendingBackup(new SemVer(2, 0, 0), markerPath));
        Assert.False(Directory.Exists(backupDir));
        Assert.False(File.Exists(markerPath));
    }

    [Fact]
    public void ToastCountdownTimer_HoverPausesAndResumesRemainingTime_WithoutResetting()
    {
        var timer = new ToastCountdownTimer();
        var t0 = DateTimeOffset.UtcNow;
        timer.Start(TimeSpan.FromSeconds(6), t0);

        // Run for 2s -> 4s remaining
        Assert.False(timer.Tick(t0.AddSeconds(2), isPaused: false));
        Assert.Equal(TimeSpan.FromSeconds(4), timer.Remaining);

        // Hover starts at t=2 (freezes at 4s) and stays hovered for 10s -> still 4s remaining!
        Assert.False(timer.Tick(t0.AddSeconds(2), isPaused: true));
        Assert.False(timer.Tick(t0.AddSeconds(12), isPaused: true));
        Assert.Equal(TimeSpan.FromSeconds(4), timer.Remaining);

        // Leave hover at t=12 and advance 3s -> 1s remaining (NOT reset to 6s!)
        Assert.False(timer.Tick(t0.AddSeconds(12), isPaused: false));
        Assert.False(timer.Tick(t0.AddSeconds(15), isPaused: false));
        Assert.Equal(TimeSpan.FromSeconds(1), timer.Remaining);

        // Advance final 1s -> expires
        Assert.True(timer.Tick(t0.AddSeconds(16), isPaused: false));
        Assert.False(timer.IsActive);

        // Dismiss clears immediately
        timer.Start(TimeSpan.FromSeconds(6), t0);
        timer.Clear();
        Assert.False(timer.IsActive);
        Assert.Equal(TimeSpan.Zero, timer.Remaining);
    }

    [Fact]
    public void Settings_LastNotifiedAndSkippedVersion_ControlBadgeAndOneShotToast()
    {
        var settings = new AppSettings { LastNotifiedUpdateVersion = "2.0.0", SkippedUpdateVersion = "2.0.0" };

        static bool ShouldToast(AppSettings s, string ver) =>
            !string.Equals(s.SkippedUpdateVersion, ver, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(s.LastNotifiedUpdateVersion, ver, StringComparison.OrdinalIgnoreCase);

        static bool ShouldShowBadge(AppSettings s, string ver) =>
            !string.Equals(s.SkippedUpdateVersion, ver, StringComparison.OrdinalIgnoreCase);

        // Same version after restart: neither toast nor badge
        Assert.False(ShouldToast(settings, "2.0.0"));
        Assert.False(ShouldShowBadge(settings, "2.0.0"));

        // Newer version 2.1.0: both badge and one-shot toast allowed
        Assert.True(ShouldToast(settings, "2.1.0"));
        Assert.True(ShouldShowBadge(settings, "2.1.0"));
    }

    [Fact]
    public void UpdateSupervisorLauncher_MapsUacCancel1223ToUacCancelled()
    {
        var r = UpdateSupervisorLauncher.MapWin32LaunchError(1223, "The operation was canceled by the user.", "sid1", "log", "sig");
        Assert.Equal(SupervisorLaunchStatus.UacCancelled, r.Status);
        Assert.Contains("UAC", r.Reason);

        var rOther = UpdateSupervisorLauncher.MapWin32LaunchError(5, "Access denied", "sid2", "log", "sig");
        Assert.Equal(SupervisorLaunchStatus.HelperLaunchFailed, rOther.Status);
        Assert.Contains("5", rOther.Reason);
    }

    [Fact]
    public void InstallTypeDetector_MatchesNormalizedPaths()
    {
        Assert.True(InstallTypeDetector.MatchesInnoInstallLocation(@"C:\Users\Test\AppData\Local\Programs\FloatingIsland\", @"C:\Users\Test\AppData\Local\Programs\FloatingIsland"));
        Assert.False(InstallTypeDetector.MatchesInnoInstallLocation(@"C:\Other\Dir", @"C:\Users\Test\AppData\Local\Programs\FloatingIsland"));
        Assert.Equal(@"D:\", InstallTypeDetector.NormalizeDir(@"D:\"));
        Assert.True(InstallTypeDetector.IsProtectedProgramFilesPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "FloatingIsland")));
        Assert.False(InstallTypeDetector.IsProtectedProgramFilesPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "FloatingIsland")));
    }

    [Fact]
    public void UpdateBackupCleanupService_RejectsUnsafeFolderNamesAndMismatchedSessionId()
    {
        Assert.True(UpdateBackupCleanupService.IsSafeBackupPath(@"C:\Temp\FloatingIsland_backup_v1.9.9_abc123", "abc123"));
        Assert.False(UpdateBackupCleanupService.IsSafeBackupPath(@"C:\", "abc123"));
        Assert.False(UpdateBackupCleanupService.IsSafeBackupPath(@"C:\Temp\my_backup_v1_folder", "abc123"));
        Assert.False(UpdateBackupCleanupService.IsSafeBackupPath(@"C:\Temp\FloatingIsland_backup_v1.9.9_other", "abc123"));
    }

    [Fact]
    public void UpdateSupervisorLauncher_Quote_HandlesTrailingBackslashesAndEmbeddedQuotes()
    {
        Assert.Equal("\"\"", UpdateSupervisorLauncher.Quote(string.Empty));
        Assert.Equal("\"D:\\\\\"", UpdateSupervisorLauncher.Quote(@"D:\"));
        Assert.Equal("\"C:\\My App\\\\\"", UpdateSupervisorLauncher.Quote(@"C:\My App\"));
        Assert.Equal("\"a\\\\\\\"b\"", UpdateSupervisorLauncher.Quote("a\\\"b"));
    }

    [Fact]
    public async Task GitHubUpdateService_Rejects404OrOversizedChecksums()
    {
        var release = new UpdateReleaseInfo(
            "2.0.0", new SemVer(2, 0, 0), "v2.0.0", "https://github.com/test",
            "", "FloatingIsland-v2.0.0-Setup.exe", "https://github.com/a/Setup.exe",
            null, null, "https://github.com/a/SHA256SUMS.txt");

        using (var svc404 = new GitHubUpdateService(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)), allowCustomDownloadHostForTests: true))
        {
            var r = await svc404.DownloadAndVerifyAsync(release, UpdateInstallKind.InnoPerUser, Path.Combine(_tempRoot, "cs404"));
            Assert.False(r.Success);
            Assert.Contains("404", r.ErrorMessage);
        }

        using (var svcBig = new GitHubUpdateService(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(new string('x', 70_000))
        }), allowCustomDownloadHostForTests: true))
        {
            var r = await svcBig.DownloadAndVerifyAsync(release, UpdateInstallKind.InnoPerUser, Path.Combine(_tempRoot, "csbig"));
            Assert.False(r.Success);
            Assert.Contains("64 KB", r.ErrorMessage);
        }
    }

    [Fact]
    public void ToastCountdownTimer_UnpausedToPausedTransition_DeductsElapsedSliceBeforeFreezing()
    {
        var timer = new ToastCountdownTimer();
        var t0 = DateTimeOffset.UtcNow;
        timer.Start(TimeSpan.FromSeconds(6), t0);

        // Immediately hover after 2s without an intermediate unpaused tick
        Assert.False(timer.Tick(t0.AddSeconds(2), isPaused: true));
        Assert.Equal(TimeSpan.FromSeconds(4), timer.Remaining);

        // Stay hovered for 10s -> frozen at 4s
        Assert.False(timer.Tick(t0.AddSeconds(12), isPaused: true));
        Assert.Equal(TimeSpan.FromSeconds(4), timer.Remaining);

        // Resume and tick 4s -> expires
        Assert.False(timer.Tick(t0.AddSeconds(13), isPaused: false));
        Assert.Equal(TimeSpan.FromSeconds(4), timer.Remaining);
        Assert.True(timer.Tick(t0.AddSeconds(17), isPaused: false));
    }

    private static HttpResponseMessage OkJson(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> fn) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(fn(request));
    }
}
