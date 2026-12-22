using FloatingIsland.Core.SystemFlyouts;
using Windows.Devices.Enumeration;

namespace FloatingIsland.Platform.SystemFlyouts;

public sealed class BluetoothBatteryService : IDisposable
{
    private const string BatteryPropertyKey = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    private const string IsConnectedPropertyKey = "System.Devices.Aep.IsConnected";
    private const string PnpConnectedPropertyKey = "System.Devices.Connected";

    private readonly object _gate = new();
    private readonly BluetoothBatteryAlertTracker _tracker = new();
    private IReadOnlyList<BluetoothBatteryDevice> _devices = Array.Empty<BluetoothBatteryDevice>();
    private CancellationTokenSource? _cts;
    private bool _disposed;

    public IReadOnlyList<BluetoothBatteryDevice> Devices
    {
        get { lock (_gate) return _devices; }
    }

    public event Action<BluetoothBatteryEvent>? AlertRaised;
    public event Action? DevicesChanged;

    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _cts is not null)
                return;
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _ = Task.Run(() => PollLoopAsync(ct), ct);
        }
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        lock (_gate)
        {
            cts = _cts;
            _cts = null;
        }

        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
            cts.Dispose();
        }
    }

    public async Task RefreshAsync(CancellationToken ct = default)
    {
        var queried = new List<BluetoothBatteryDevice>();
        try
        {
            var props = new[] { BatteryPropertyKey, IsConnectedPropertyKey, PnpConnectedPropertyKey };
            var devices = await DeviceInformation.FindAllAsync(
                string.Empty,
                props,
                DeviceInformationKind.Device).AsTask(ct).ConfigureAwait(false);

            var rawList = new List<(string Id, string Name, int BatteryPercent)>();

            foreach (var info in devices)
            {
                if (!info.Properties.TryGetValue(BatteryPropertyKey, out var rawBattery) || rawBattery is null)
                    continue;

                bool isConnected = true;
                if (info.Properties.TryGetValue(PnpConnectedPropertyKey, out var pnpConn) && pnpConn is bool b1)
                    isConnected = b1;
                else if (info.Properties.TryGetValue(IsConnectedPropertyKey, out var aepConn) && aepConn is bool b2)
                    isConnected = b2;

                if (!isConnected)
                    continue;

                int pct = Math.Clamp(Convert.ToInt32(rawBattery), 0, 100);
                string name = string.IsNullOrWhiteSpace(info.Name) ? "Thiết bị Bluetooth" : info.Name.Trim();
                rawList.Add((info.Id, name, pct));
            }

            queried.AddRange(DeduplicateByCanonicalName(rawList));
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch
        {
            // Transient WinRT error — keep previous tracker state intact to avoid false reconnect/low-battery storms
            return;
        }

        IReadOnlyList<BluetoothBatteryEvent> alerts;
        bool changed;
        lock (_gate)
        {
            changed = !DevicesEqual(_devices, queried);
            _devices = queried;
            alerts = _tracker.Update(queried);
        }

        if (changed)
            DevicesChanged?.Invoke();

        foreach (var alert in alerts)
            AlertRaised?.Invoke(alert);
    }

    public static IReadOnlyList<BluetoothBatteryDevice> DeduplicateByCanonicalName(
        IEnumerable<(string Id, string Name, int BatteryPercent)> entries)
    {
        return entries
            .OrderBy(e => e.Id, StringComparer.OrdinalIgnoreCase)
            .GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var first = g.First();
                return new BluetoothBatteryDevice(
                    Id: first.Id,
                    Name: first.Name,
                    BatteryPercent: Math.Clamp(first.BatteryPercent, 0, 100),
                    Category: GuessCategory(first.Name));
            })
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        try
        {
            await RefreshAsync(ct).ConfigureAwait(false);
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(60));
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                await RefreshAsync(ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown
        }
    }

    private static bool DevicesEqual(IReadOnlyList<BluetoothBatteryDevice> a, IReadOnlyList<BluetoothBatteryDevice> b)
    {
        if (a.Count != b.Count)
            return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (!string.Equals(a[i].Id, b[i].Id, StringComparison.OrdinalIgnoreCase) ||
                a[i].BatteryPercent != b[i].BatteryPercent ||
                !string.Equals(a[i].Name, b[i].Name, StringComparison.Ordinal))
            {
                return false;
            }
        }
        return true;
    }

    private static string GuessCategory(string name)
    {
        var lower = name.ToLowerInvariant();
        if (lower.Contains("mouse") || lower.Contains("mx master") || lower.Contains("viper"))
            return "Mouse";
        if (lower.Contains("keyboard") || lower.Contains("keychron"))
            return "Keyboard";
        return "Audio";
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
        }
        Stop();
    }
}
