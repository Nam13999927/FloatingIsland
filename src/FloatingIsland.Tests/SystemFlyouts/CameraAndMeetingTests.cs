using FloatingIsland.Core.SystemFlyouts;
using FloatingIsland.Platform.SystemFlyouts;

namespace FloatingIsland.Tests.SystemFlyouts;

public sealed class CameraAndMeetingTests
{
    [Fact]
    public void CameraPrivacyService_PollsAndClearsOnDeactivate()
    {
        var apps = new List<string> { "Zoom" };
        using var service = new CameraPrivacyService(() => apps);
        int changes = 0;
        service.StateChanged += () => changes++;

        service.PollOnce();
        Assert.True(service.IsCameraInUse);
        Assert.Equal(new[] { "Zoom" }, service.ActiveCameraApps);
        Assert.Equal("Zoom", service.ActiveAppsSummary);
        Assert.True(changes > 0);

        service.SetPollingActive(false);
        Assert.False(service.IsCameraInUse);
        Assert.Empty(service.ActiveCameraApps);
        Assert.Equal(string.Empty, service.ActiveAppsSummary);
    }

    [Fact]
    public void MeetingDetector_MicOnlyDiscordVoice_ReturnsMeeting()
    {
        var detector = new MeetingDetector();
        var result = detector.Evaluate(new[] { "Discord" }, Array.Empty<string>());

        Assert.True(result.IsInMeeting);
        Assert.Equal("Discord", result.AppDisplayName);
        Assert.True(result.HasMic);
        Assert.False(result.HasCamera);
        Assert.NotNull(result.StartedAtUtc);
    }

    [Fact]
    public void MeetingDetector_CameraOnlyTeams_ReturnsMeeting()
    {
        var detector = new MeetingDetector();
        var result = detector.Evaluate(Array.Empty<string>(), new[] { "ms-teams" });

        Assert.True(result.IsInMeeting);
        Assert.Equal("Teams", result.AppDisplayName);
        Assert.False(result.HasMic);
        Assert.True(result.HasCamera);
    }

    [Fact]
    public void MeetingDetector_ExcludesObs64AndFloatingIsland_ReturnsNotInMeeting()
    {
        var detector = new MeetingDetector();
        var result = detector.Evaluate(new[] { "obs64", "FloatingIsland" }, new[] { "obs64.exe" });

        Assert.False(result.IsInMeeting);
        Assert.Null(result.StartedAtUtc);
    }

    [Fact]
    public void MeetingDetector_TracksSessionStartAndResetsOnLeave()
    {
        var now = new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
        var detector = new MeetingDetector(() => now);

        var first = detector.Evaluate(new[] { "Zoom" }, Array.Empty<string>());
        now = now.AddMinutes(3);
        var second = detector.Evaluate(new[] { "Zoom" }, new[] { "Zoom" });

        Assert.Equal(first.StartedAtUtc, second.StartedAtUtc);
        Assert.True(second.HasCamera);

        var ended = detector.Evaluate(Array.Empty<string>(), Array.Empty<string>());
        Assert.False(ended.IsInMeeting);
        Assert.Null(ended.StartedAtUtc);
    }

    [Fact]
    public void MeetingDetector_NormalizesExeSuffixAndCase()
    {
        var detector = new MeetingDetector();
        Assert.Equal("Teams", detector.Evaluate(new[] { @"C:\Apps\ms-teams.exe" }, Array.Empty<string>()).AppDisplayName);
        Assert.Equal("Webex", detector.Evaluate(Array.Empty<string>(), new[] { "CiscoCollabHost.exe" }).AppDisplayName);
    }

    [Theory]
    [InlineData("MSTeams", "Teams")]
    [InlineData("5319275A.WhatsAppDesktop", "WhatsApp")]
    [InlineData("Microsoft.SkypeApp", "Skype")]
    [InlineData("TelegramMessengerLLP.TelegramDesktop", "Telegram")]
    [InlineData("91750D7E.Slack", "Slack")]
    [InlineData("SomePub.WhatsAppDesktop", "WhatsApp")]
    public void MeetingDetector_MatchesWindows11StoreMsixPackageNames(string packageName, string expectedDisplay)
    {
        var detector = new MeetingDetector();
        var result = detector.Evaluate(Array.Empty<string>(), new[] { packageName });

        Assert.True(result.IsInMeeting);
        Assert.Equal(expectedDisplay, result.AppDisplayName);
        Assert.True(result.HasCamera);
    }
}
