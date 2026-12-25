using FloatingIsland.Core.Capture;
using FloatingIsland.Core.LocalSend;
using FloatingIsland.Core.Notch;
using Xunit;

namespace FloatingIsland.Tests.Notch;

public sealed class WaveBInteractionAndL10nTests
{
    [Theory]
    [InlineData(ActivityClickSurface.Satellite)]
    [InlineData(ActivityClickSurface.HeaderChip)]
    [InlineData(ActivityClickSurface.NotchInline)]
    public void FocusPrimaryClick_PausesOrResumes_OnAllThreeSurfaces(ActivityClickSurface surface)
    {
        var outcome = ActivityInteractionPolicy.ResolvePrimaryClick(surface, SatelliteActivityKind.FocusTimer);
        Assert.Equal(ActivityClickOutcome.ToggleFocusPause, outcome);
    }

    [Theory]
    [InlineData(ActivityClickSurface.Satellite)]
    [InlineData(ActivityClickSurface.HeaderChip)]
    [InlineData(ActivityClickSurface.NotchInline)]
    public void FocusSecondaryClick_OpensContextMenu_OnAllThreeSurfaces(ActivityClickSurface surface)
    {
        var outcome = ActivityInteractionPolicy.ResolveSecondaryClick(surface, SatelliteActivityKind.FocusTimer);
        Assert.Equal(ActivityClickOutcome.OpenFocusContextMenu, outcome);
    }

    [Theory]
    [InlineData(ActivityClickSurface.Satellite)]
    [InlineData(ActivityClickSurface.HeaderChip)]
    [InlineData(ActivityClickSurface.NotchInline)]
    public void MediaSecondaryClick_OpensLyrics(ActivityClickSurface surface)
    {
        var outcome = ActivityInteractionPolicy.ResolveSecondaryClick(surface, SatelliteActivityKind.Media);
        Assert.Equal(ActivityClickOutcome.OpenMediaLyrics, outcome);
    }

    [Fact]
    public void FormatFocusInlineTooltip_ReflectsRunningAndPausedStates()
    {
        Assert.Equal(
            "Focus 24:59 — click to pause · right-click for menu",
            ActivityInteractionPolicy.FormatFocusInlineTooltip("24:59", isPaused: false));

        Assert.Equal(
            "Focus 12:30 (Paused) — click to resume · right-click for menu",
            ActivityInteractionPolicy.FormatFocusInlineTooltip("12:30", isPaused: true));
    }

    [Fact]
    public void CaptureUiLabels_UseConciseEnglish()
    {
        Assert.Equal("Screenshot", CaptureUiLabels.ScreenshotModeLabel);
        Assert.Equal("Record", CaptureUiLabels.RecordModeLabel);

        Assert.Equal("Compact", CaptureUiLabels.FormatQualityLabel("Compact"));
        Assert.Equal("High", CaptureUiLabels.FormatQualityLabel("High"));
        Assert.Equal("Standard", CaptureUiLabels.FormatQualityLabel("Standard"));
        Assert.Equal("Standard", CaptureUiLabels.FormatQualityLabel(null));

        Assert.Equal("Unassigned", CaptureUiLabels.FormatHotkeyHint(null));
        Assert.Equal("Unassigned", CaptureUiLabels.FormatHotkeyHint("   "));
        Assert.Equal("Ctrl+Shift+S", CaptureUiLabels.FormatHotkeyHint("Ctrl+Shift+S"));
    }

    [Fact]
    public async Task LocalSendClient_EmptyFilesError_UsesEnglishWithoutVietnameseDiacritics()
    {
        var peer = new LocalSendPeer(
            IpAddress: "127.0.0.1",
            Port: 53317,
            Protocol: "https",
            Alias: "Pixel",
            Version: "2.1",
            DeviceModel: "Android",
            DeviceType: "mobile",
            Fingerprint: "fp-test",
            LastSeen: DateTimeOffset.UtcNow);
        var self = new LocalSendDeviceInfo("PC", "2.1", "Windows", "desktop", "self-fp", 53317, "https", Download: false);
        var client = new LocalSendClient(() => self);

        var result = await client.SendFilesAsync(peer, Array.Empty<string>());
        Assert.Equal(TransferStatus.Failed, result.Status);
        Assert.Equal("No valid files to send.", result.ErrorMessage);
    }
}
