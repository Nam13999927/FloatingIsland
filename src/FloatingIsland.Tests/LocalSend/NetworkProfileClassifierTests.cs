using FloatingIsland.Core.LocalSend;
using FloatingIsland.Platform.SystemFlyouts;

namespace FloatingIsland.Tests.LocalSend;

public sealed class NetworkProfileClassifierTests
{
    [Fact]
    public void Classify_PublicNoTrafficVpnWithPrivateInternetWifi_ReturnsPrivate()
    {
        var candidates = new[]
        {
            new NetworkCandidate("Radmin VPN", WindowsNetworkProfileService.CategoryPublic, Connectivity: 0),
            new NetworkCandidate("THANGLIEN", WindowsNetworkProfileService.CategoryPrivate, WindowsNetworkProfileService.ConnectivityIpv4Internet)
        };

        var result = WindowsNetworkProfileService.Classify(candidates);
        Assert.Equal(NetworkTrustLevel.Private, result.TrustLevel);
        Assert.Equal("THANGLIEN", result.NetworkName);
    }

    [Fact]
    public void Classify_PublicInternetBeatsPrivateInternet()
    {
        var candidates = new[]
        {
            new NetworkCandidate("Home", WindowsNetworkProfileService.CategoryPrivate, WindowsNetworkProfileService.ConnectivityIpv4Internet),
            new NetworkCandidate("Cafe Wi-Fi", WindowsNetworkProfileService.CategoryPublic, WindowsNetworkProfileService.ConnectivityIpv4Internet)
        };

        var result = WindowsNetworkProfileService.Classify(candidates);
        Assert.Equal(NetworkTrustLevel.Public, result.TrustLevel);
        Assert.Equal("Cafe Wi-Fi", result.NetworkName);
    }

    [Fact]
    public void Classify_DomainInternetCountsAsPrivate()
    {
        var candidates = new[]
        {
            new NetworkCandidate("CorpNet", WindowsNetworkProfileService.CategoryDomain, WindowsNetworkProfileService.ConnectivityIpv6Internet)
        };

        var result = WindowsNetworkProfileService.Classify(candidates);
        Assert.Equal(NetworkTrustLevel.Private, result.TrustLevel);
    }

    [Fact]
    public void Classify_NoInternetFallsBackToLocalNetwork()
    {
        var candidates = new[]
        {
            new NetworkCandidate("OfflineLAN", WindowsNetworkProfileService.CategoryPublic, WindowsNetworkProfileService.ConnectivityIpv4Local)
        };

        var result = WindowsNetworkProfileService.Classify(candidates);
        Assert.Equal(NetworkTrustLevel.Public, result.TrustLevel);
        Assert.Equal("OfflineLAN", result.NetworkName);
    }

    [Fact]
    public void Classify_AllNoTrafficReturnsUnknown()
    {
        var candidates = new[]
        {
            new NetworkCandidate("VPN", WindowsNetworkProfileService.CategoryPublic, 0),
            new NetworkCandidate("Idle", WindowsNetworkProfileService.CategoryPublic, 0x1)
        };

        var result = WindowsNetworkProfileService.Classify(candidates);
        Assert.Equal(NetworkTrustLevel.Unknown, result.TrustLevel);
        Assert.Null(result.NetworkName);
    }

    [Fact]
    public void Classify_CaptivePortalPublicSubnet_ReturnsPublic()
    {
        var candidates = new[]
        {
            new NetworkCandidate("Airport Wi-Fi", WindowsNetworkProfileService.CategoryPublic, WindowsNetworkProfileService.ConnectivityIpv4Subnet)
        };

        var result = WindowsNetworkProfileService.Classify(candidates);
        Assert.Equal(NetworkTrustLevel.Public, result.TrustLevel);
        Assert.Equal("Airport Wi-Fi", result.NetworkName);
    }
}
