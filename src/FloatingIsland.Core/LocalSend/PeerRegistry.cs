using System.Collections.Concurrent;

namespace FloatingIsland.Core.LocalSend;

public sealed class PeerRegistry
{
    private readonly string _selfFingerprint;
    private readonly ConcurrentDictionary<string, (LocalSendPeer Peer, bool IsTlsVerified)> _peers = new(StringComparer.OrdinalIgnoreCase);

    public event Action? PeersChanged;

    public PeerRegistry(string selfFingerprint)
    {
        _selfFingerprint = selfFingerprint;
    }

    public void Upsert(LocalSendPeer peer, bool isTlsVerified = false)
    {
        ArgumentNullException.ThrowIfNull(peer);
        if (string.IsNullOrWhiteSpace(peer.Fingerprint))
            return;

        if (string.Equals(peer.Fingerprint, _selfFingerprint, StringComparison.OrdinalIgnoreCase))
            return;

        string normalizedProtocol = string.IsNullOrWhiteSpace(peer.Protocol)
            ? "https"
            : peer.Protocol.Trim().ToLowerInvariant();
        if (normalizedProtocol is not ("https" or "http"))
            return;

        var normalizedPeer = peer with { Protocol = normalizedProtocol };
        bool accepted = false;
        _peers.AddOrUpdate(
            normalizedPeer.Fingerprint,
            _ =>
            {
                accepted = true;
                return (normalizedPeer, isTlsVerified);
            },
            (_, existing) =>
            {
                // Never allow unverified announcements to hijack a TLS-verified peer
                if (existing.IsTlsVerified && !isTlsVerified)
                    return existing;

                // Never allow unverified downgrade from HTTPS to cleartext HTTP
                if (!isTlsVerified &&
                    string.Equals(existing.Peer.Protocol, "https", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(normalizedPeer.Protocol, "http", StringComparison.OrdinalIgnoreCase))
                {
                    return existing;
                }

                accepted = true;
                return (normalizedPeer, isTlsVerified || existing.IsTlsVerified);
            });

        if (accepted)
            PeersChanged?.Invoke();
    }

    public void PruneStale(TimeSpan maxAge, DateTimeOffset now)
    {
        bool removed = false;
        foreach (var kvp in _peers)
        {
            if (now - kvp.Value.Peer.LastSeen > maxAge)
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
            .Select(v => v.Peer)
            .OrderBy(p => p.Alias, StringComparer.OrdinalIgnoreCase)
            .ToArray();
}
