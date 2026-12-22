using FloatingIsland.Platform.SystemFlyouts;
using Xunit;

namespace FloatingIsland.Tests;

public sealed class MicPrivacyServiceTests
{
    [Theory]
    [InlineData(100L, 0L, true)]
    [InlineData(100L, null, true)]
    [InlineData(200L, 150L, true)]
    [InlineData(100L, 100L, false)]
    [InlineData(100L, 200L, false)]
    [InlineData(0L, 0L, false)]
    [InlineData(null, 0L, false)]
    [InlineData(null, null, false)]
    public void IsConsentEntryActive_HandlesAllTimestampCombinations(object? start, object? stop, bool expected)
    {
        Assert.Equal(expected, MicPrivacyService.IsConsentEntryActive(start, stop));
    }

    [Fact]
    public void MergeActiveMicSources_DeduplicatesCaseInsensitivelyAndDropsBlanks()
    {
        var merged = MicPrivacyService.MergeActiveMicSources(
            new[] { "Discord", "  ", "msedge" },
            new[] { "discord", "VALORANT-Win64-Shipping", "MsEdge" });

        Assert.Equal(new[] { "Discord", "msedge", "VALORANT-Win64-Shipping" }, merged);
    }

    [Fact]
    public void ComputeEffectiveMutedState_OnlyMutedWhenAllActiveDevicesAreMuted()
    {
        // Active unmuted headset + muted unused mic => NOT muted (yellow dot stays visible)
        Assert.False(MicPrivacyService.ComputeEffectiveMutedState(new[] { true, false }, () => true));
        Assert.True(MicPrivacyService.ComputeEffectiveMutedState(new[] { true, true }, () => false));
        Assert.True(MicPrivacyService.ComputeEffectiveMutedState(Array.Empty<bool>(), () => true));
        Assert.False(MicPrivacyService.ComputeEffectiveMutedState(Array.Empty<bool>(), () => false));
    }

    [Fact]
    public void ComputeDefaultMutedFromRoles_DoesNotHideDotWhenOnlyOneRoleIsMuted()
    {
        Assert.False(MicPrivacyService.ComputeDefaultMutedFromRoles(false, true));
        Assert.False(MicPrivacyService.ComputeDefaultMutedFromRoles(true, false));
        Assert.True(MicPrivacyService.ComputeDefaultMutedFromRoles(true, true));
        Assert.True(MicPrivacyService.ComputeDefaultMutedFromRoles(null, true));
        Assert.False(MicPrivacyService.ComputeDefaultMutedFromRoles(false, null));
        Assert.False(MicPrivacyService.ComputeDefaultMutedFromRoles(null, null));
    }

    [Fact]
    public void PollOnce_TracksStateTransitionsAndGameModeReset()
    {
        var apps = new List<string>();
        bool muted = false;
        int notifications = 0;

        using var service = new MicPrivacyService(() => apps, () => muted);
        service.StateChanged += () => notifications++;

        service.PollOnce();
        Assert.False(service.IsMicInUse);
        Assert.Equal(0, notifications);

        apps = new List<string> { "Discord" };
        service.PollOnce();
        Assert.True(service.IsMicInUse);
        Assert.False(service.IsMuted);
        Assert.Equal("Discord", service.ActiveAppsSummary);
        Assert.Equal(1, notifications);

        muted = true;
        service.PollOnce();
        Assert.True(service.IsMicInUse);
        Assert.True(service.IsMuted);
        Assert.Equal(2, notifications);

        service.SetPollingActive(false);
        Assert.False(service.IsMicInUse);
        Assert.Equal(string.Empty, service.ActiveAppsSummary);
        Assert.Equal(3, notifications);
    }
}
