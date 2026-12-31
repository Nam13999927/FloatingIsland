using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using FloatingIsland.Core.LocalSend;

namespace FloatingIsland.Platform.SystemFlyouts;

public sealed record NetworkCandidate(string Name, int Category, int Connectivity);

public sealed class WindowsNetworkProfileService : INetworkProfileService
{
    public const int CategoryPublic = 0;
    public const int CategoryPrivate = 1;
    public const int CategoryDomain = 2;

    public const int ConnectivityIpv4Subnet = 0x10;
    public const int ConnectivityIpv4Local = 0x20;
    public const int ConnectivityIpv4Internet = 0x40;
    public const int ConnectivityIpv6Subnet = 0x100;
    public const int ConnectivityIpv6Local = 0x200;
    public const int ConnectivityIpv6Internet = 0x400;

    private static readonly Guid NetworkListManagerClsid = new("DCB00C01-570F-4A9B-8D69-199FDBA5723B");

    private readonly object _gate = new();
    private Timer? _debounceTimer;
    private bool _disposed;
    private NetworkProfileSnapshot _current = new(NetworkTrustLevel.Unknown, null);

    public NetworkProfileSnapshot Current
    {
        get
        {
            lock (_gate) return _current;
        }
    }

    public event Action<NetworkProfileSnapshot>? ProfileChanged;

    public WindowsNetworkProfileService()
    {
        Refresh();
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
    }

    public static NetworkProfileSnapshot Classify(IEnumerable<NetworkCandidate> candidates)
    {
        var active = candidates
            .Where(c => c.Connectivity != 0)
            .ToList();

        var internet = active
            .Where(c => (c.Connectivity & (ConnectivityIpv4Internet | ConnectivityIpv6Internet)) != 0)
            .ToList();

        if (internet.Count > 0)
            return PickSnapshot(internet);

        var local = active
            .Where(c => (c.Connectivity & (ConnectivityIpv4Local | ConnectivityIpv6Local)) != 0)
            .ToList();

        if (local.Count > 0)
            return PickSnapshot(local);

        var subnet = active
            .Where(c => (c.Connectivity & (ConnectivityIpv4Subnet | ConnectivityIpv6Subnet)) != 0)
            .ToList();

        if (subnet.Count > 0)
            return PickSnapshot(subnet);

        return new NetworkProfileSnapshot(NetworkTrustLevel.Unknown, null);
    }

    private static NetworkProfileSnapshot PickSnapshot(IReadOnlyList<NetworkCandidate> list)
    {
        var pub = list.FirstOrDefault(c => c.Category == CategoryPublic);
        if (pub is not null)
            return new NetworkProfileSnapshot(NetworkTrustLevel.Public, pub.Name);

        var priv = list.FirstOrDefault(c => c.Category is CategoryPrivate or CategoryDomain);
        if (priv is not null)
            return new NetworkProfileSnapshot(NetworkTrustLevel.Private, priv.Name);

        return new NetworkProfileSnapshot(NetworkTrustLevel.Unknown, list[0].Name);
    }

    public void Refresh()
    {
        lock (_gate)
        {
            if (_disposed) return;
        }

        var snapshot = ReadWindowsNetworkProfile();
        bool changed;
        lock (_gate)
        {
            if (_disposed) return;
            changed = snapshot != _current;
            _current = snapshot;
        }

        if (changed)
            ProfileChanged?.Invoke(snapshot);
    }

    private void OnNetworkChanged(object? sender, EventArgs e) => ScheduleRefresh();
    private void OnNetworkAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e) => ScheduleRefresh();

    private void ScheduleRefresh()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _debounceTimer ??= new Timer(_ => Refresh(), null, Timeout.Infinite, Timeout.Infinite);
            _debounceTimer.Change(500, Timeout.Infinite);
        }
    }

    private static NetworkProfileSnapshot ReadWindowsNetworkProfile()
    {
        object? managerObj = null;
        object? networksObj = null;
        try
        {
            var type = Type.GetTypeFromCLSID(NetworkListManagerClsid);
            if (type is null)
                return new NetworkProfileSnapshot(NetworkTrustLevel.Unknown, null);

            managerObj = Activator.CreateInstance(type);
            if (managerObj is null)
                return new NetworkProfileSnapshot(NetworkTrustLevel.Unknown, null);

            dynamic manager = managerObj;
            // NLM_ENUM_NETWORK_CONNECTED = 1
            networksObj = manager.GetNetworks(1);
            var candidates = new List<NetworkCandidate>();
            System.Collections.IEnumerator? enumerator = null;
            try
            {
                enumerator = (networksObj as System.Collections.IEnumerable)?.GetEnumerator();
                if (enumerator is not null)
                {
                    while (enumerator.MoveNext())
                    {
                        dynamic? net = enumerator.Current;
                        if (net is null)
                            continue;
                        try
                        {
                            string name = Convert.ToString(net.GetName()) ?? string.Empty;
                            int category = Convert.ToInt32(net.GetCategory());
                            int connectivity = Convert.ToInt32(net.GetConnectivity());
                            candidates.Add(new NetworkCandidate(name, category, connectivity));
                        }
                        finally
                        {
                            ReleaseComObjectSafe(net);
                        }
                    }
                }
            }
            finally
            {
                ReleaseComObjectSafe(enumerator);
            }

            return Classify(candidates);
        }
        catch
        {
            return new NetworkProfileSnapshot(NetworkTrustLevel.Unknown, null);
        }
        finally
        {
            ReleaseComObjectSafe(networksObj);
            ReleaseComObjectSafe(managerObj);
        }
    }

    private static void ReleaseComObjectSafe(object? obj)
    {
        try
        {
            if (obj is not null && Marshal.IsComObject(obj))
                Marshal.ReleaseComObject(obj);
        }
        catch
        {
            // Ignore release errors
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _debounceTimer?.Dispose();
            _debounceTimer = null;
        }
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
    }
}
