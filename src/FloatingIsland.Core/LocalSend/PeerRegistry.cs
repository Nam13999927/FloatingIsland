using System.Collections.Concurrent;

namespace FloatingIsland.Core.LocalSend;

public sealed class PeerRegistry
{
    private readonly string _selfFingerprint;
    private readonly ConcurrentDictionary<string, LocalSendPeer> _peers = new(StringComparer.OrdinalIgnoreCase);

    public event Action? PeersChanged;

    public PeerRegistry(string selfFingerprint)
    {
        _selfFingerprint = selfFingerprint;
    }

    public void Upsert(LocalSendPeer peer)
    {
        ArgumentNullException.ThrowIfNull(peer);
        if (string.IsNullOrWhiteSpace(peer.Fingerprint))
            return;

        if (string.Equals(peer.Fingerprint, _selfFingerprint, StringComparison.OrdinalIgnoreCase))
            return;

        _peers[peer.Fingerprint] = peer;
        PeersChanged?.Invoke();
    }

    public void PruneStale(TimeSpan maxAge, DateTimeOffset now)
    {
        bool removed = false;
        foreach (var kvp in _peers)
        {
            if (now - kvp.Value.LastSeen > maxAge)
            {
                if (_peers.TryRemove(kvp.Key, out _))
                    removed = true;
            }
        }

        if (removed)
            PeersChanged?.Invoke();
    }

    public IReadOnlyList<LocalSendPeer> GetPeers() =>
        _peers.Values
            .OrderBy(p => p.Alias, StringComparer.OrdinalIgnoreCase)
            .ToArray();
}
