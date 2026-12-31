using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace FloatingIsland.Core.LocalSend;

public sealed class LocalSendDiscoveryService : IAsyncDisposable
{
    public const string MulticastAddress = "224.0.0.167";
    public const int MulticastPort = 53317;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly PeerRegistry _peerRegistry;
    private readonly Func<LocalSendDeviceInfo> _selfInfoFactory;
    private readonly X509Certificate2? _clientCertificate;
    private UdpClient? _udpListener;
    private CancellationTokenSource? _cts;
    private Task? _listenTask;
    private Task? _pruneTask;

    public LocalSendDiscoveryService(
        PeerRegistry peerRegistry,
        Func<LocalSendDeviceInfo> selfInfoFactory,
        X509Certificate2? clientCertificate = null)
    {
        _peerRegistry = peerRegistry;
        _selfInfoFactory = selfInfoFactory;
        _clientCertificate = clientCertificate;
    }

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        Stop();

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var ct = _cts.Token;

        try
        {
            _udpListener = new UdpClient(AddressFamily.InterNetwork);
            _udpListener.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            _udpListener.ExclusiveAddressUse = false;
            _udpListener.Client.Bind(new IPEndPoint(IPAddress.Any, MulticastPort));

            var multicastIp = IPAddress.Parse(MulticastAddress);
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || !nic.SupportsMulticast)
                    continue;

                var ipProps = nic.GetIPProperties();
                foreach (var addr in ipProps.UnicastAddresses)
                {
                    if (addr.Address.AddressFamily == AddressFamily.InterNetwork)
                    {
                        try
                        {
                            _udpListener.JoinMulticastGroup(multicastIp, addr.Address);
                        }
                        catch
                        {
                            // Ignore individual interface join failure
                        }
                    }
                }
            }

            _listenTask = Task.Run(() => ListenLoopAsync(ct), ct);
        }
        catch
        {
            // UDP 53317 may be unavailable or restricted; app continues gracefully
        }

        _pruneTask = Task.Run(() => PruneLoopAsync(ct), ct);
        return AnnounceAsync();
    }

    public async Task AnnounceAsync()
    {
        try
        {
            var info = _selfInfoFactory() with { Announce = true };
            var payload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(info, JsonOptions));
            var endpoint = new IPEndPoint(IPAddress.Parse(MulticastAddress), MulticastPort);

            bool sentAny = false;
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || !nic.SupportsMulticast)
                    continue;

                var ipProps = nic.GetIPProperties();
                foreach (var addr in ipProps.UnicastAddresses)
                {
                    if (addr.Address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(addr.Address))
                        continue;

                    try
                    {
                        using var sender = new UdpClient(new IPEndPoint(addr.Address, 0));
                        sender.MulticastLoopback = false;
                        await sender.SendAsync(payload, payload.Length, endpoint);
                        sentAny = true;
                    }
                    catch
                    {
                        // Ignore individual interface send failure
                    }
                }
            }

            if (!sentAny)
            {
                using var sender = new UdpClient(AddressFamily.InterNetwork);
                sender.MulticastLoopback = false;
                await sender.SendAsync(payload, payload.Length, endpoint);
            }
        }
        catch
        {
            // Ignore multicast send failure when offline
        }
    }

    public void Stop()
    {
        _cts?.Cancel();
        try { _udpListener?.Dispose(); } catch { }
        _udpListener = null;
        _cts?.Dispose();
        _cts = null;
    }

    public ValueTask DisposeAsync()
    {
        Stop();
        return ValueTask.CompletedTask;
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _udpListener is not null)
        {
            try
            {
                var result = await _udpListener.ReceiveAsync(ct);
                var info = JsonSerializer.Deserialize<LocalSendDeviceInfo>(result.Buffer, JsonOptions);
                if (info is null || string.IsNullOrWhiteSpace(info.Fingerprint))
                    continue;

                var selfFp = _selfInfoFactory().Fingerprint;
                if (string.Equals(info.Fingerprint, selfFp, StringComparison.OrdinalIgnoreCase))
                    continue;

                var remoteIp = result.RemoteEndPoint.Address.IsIPv4MappedToIPv6
                    ? result.RemoteEndPoint.Address.MapToIPv4().ToString()
                    : result.RemoteEndPoint.Address.ToString();

                var peer = new LocalSendPeer(
                    remoteIp,
                    info.Port,
                    string.IsNullOrWhiteSpace(info.Protocol) ? "https" : info.Protocol,
                    info.Alias,
                    info.Version,
                    info.DeviceModel,
                    info.DeviceType,
                    info.Fingerprint,
                    DateTimeOffset.UtcNow);

                _peerRegistry.Upsert(peer, isTlsVerified: false);

                if (info.Announce == true)
                {
                    await RespondRegisterAsync(peer, ct);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                await Task.Delay(250, ct).ConfigureAwait(false);
            }
        }
    }

    private async Task RespondRegisterAsync(LocalSendPeer peer, CancellationToken ct)
    {
        if (!string.Equals(peer.Protocol, "https", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(peer.Fingerprint))
        {
            return;
        }

        try
        {
            using var handler = new SocketsHttpHandler
            {
                UseProxy = false,
                SslOptions =
                {
                    RemoteCertificateValidationCallback = (_, cert, _, _) =>
                    {
                        if (cert is null)
                            return false;
                        using var owned = cert is System.Security.Cryptography.X509Certificates.X509Certificate2
                            ? null
                            : new System.Security.Cryptography.X509Certificates.X509Certificate2(cert);
                        var x509 = cert as System.Security.Cryptography.X509Certificates.X509Certificate2 ?? owned!;
                        return LocalSendClient.MatchesCertificateFingerprint(x509, peer.Fingerprint);
                    }
                }
            };
            if (_clientCertificate is not null)
            {
                handler.SslOptions.ClientCertificates = new X509CertificateCollection { _clientCertificate };
                handler.SslOptions.LocalCertificateSelectionCallback = (_, _, _, _, _) => _clientCertificate;
            }
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(3) };
            var host = peer.IpAddress.Trim();
            if (host.Contains(':') && !host.StartsWith('['))
                host = $"[{host}]";
            var url = $"https://{host}:{peer.Port}/api/localsend/v2/register";
            var json = JsonSerializer.Serialize(_selfInfoFactory(), JsonOptions);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            await http.PostAsync(url, content, ct);
        }
        catch
        {
            // Peer may be send-only or unreachable
        }
    }

    private async Task PruneLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(15), ct);
                _peerRegistry.PruneStale(TimeSpan.FromSeconds(60), DateTimeOffset.UtcNow);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
