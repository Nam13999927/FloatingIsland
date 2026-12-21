using FloatingIsland.Core.LocalSend;

namespace FloatingIsland.Tests.LocalSend;

public sealed class PeerRegistryTests
{
    [Fact]
    public void Upsert_IgnoresSelfFingerprintAndUpdatesPeers()
    {
        var registry = new PeerRegistry("self-fp");
        var now = DateTimeOffset.UtcNow;

        registry.Upsert(new LocalSendPeer("192.168.1.10", 53317, "https", "Self", "2.1", "Windows", "desktop", "self-fp", now));
        Assert.Empty(registry.GetPeers());

        registry.Upsert(new LocalSendPeer("192.168.1.22", 53317, "https", "iPhone 15", "2.1", "iPhone", "mobile", "iphone-fp", now));
        Assert.Single(registry.GetPeers());
        Assert.Equal("iPhone 15", registry.GetPeers()[0].Alias);

        registry.Upsert(new LocalSendPeer("192.168.1.22", 53317, "https", "iPhone Pro", "2.1", "iPhone", "mobile", "iphone-fp", now.AddSeconds(5)));
        Assert.Single(registry.GetPeers());
        Assert.Equal("iPhone Pro", registry.GetPeers()[0].Alias);
    }

    [Fact]
    public void PruneStale_RemovesExpiredPeers()
    {
        var registry = new PeerRegistry("self-fp");
        var t0 = DateTimeOffset.UtcNow;

        registry.Upsert(new LocalSendPeer("192.168.1.20", 53317, "https", "Old", "2.1", "iPhone", "mobile", "fp-old", t0));
        registry.Upsert(new LocalSendPeer("192.168.1.21", 53317, "https", "Fresh", "2.1", "iPhone", "mobile", "fp-fresh", t0.AddSeconds(25)));

        registry.PruneStale(TimeSpan.FromSeconds(20), t0.AddSeconds(30));

        var peers = registry.GetPeers();
        Assert.Single(peers);
        Assert.Equal("Fresh", peers[0].Alias);
    }
}
