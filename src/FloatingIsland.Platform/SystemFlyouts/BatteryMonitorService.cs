using FloatingIsland.Core.Config;
using FloatingIsland.Core.SystemFlyouts;
using Windows.Devices.Enumeration;

namespace FloatingIsland.Platform.SystemFlyouts;

public sealed class BatteryMonitorService : IDisposable
{
    private const string BatteryPropertyKey = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    private const string IsConnectedPropertyKey = "System.Devices.Aep.IsConnected";
    private const string PnpConnectedPropertyKey = "System.Devices.Connected";
    private static readonly TimeSpan HelperSeedGraceWindow = TimeSpan.FromSeconds(15);

    private sealed record ExternalEntry(ExternalBatteryReading Reading, string SourceId, DateTimeOffset ReceivedUtc);

    private readonly object _gate = new();
    private readonly BatteryHelperClient _helper;
    private readonly ExternalBatteryFileSource _fileSource;
    private readonly ExternalBatteryPipeServer _pipeServer;
    private readonly Dictionary<string, ExternalEntry> _externalEntries = new(StringComparer.OrdinalIgnoreCase);
    private readonly BatteryAlertTracker _tracker = new();
    private AppSettings _settings;
    private CancellationTokenSource? _fallbackCts;
    private IReadOnlyList<RawBatteryDeviceReading> _lastHelperReadings = Array.Empty<RawBatteryDeviceReading>();
    private IReadOnlyList<BatteryDeviceSnapshot> _devices = Array.Empty<BatteryDeviceSnapshot>();
    private IReadOnlyList<RawBatteryDeviceReading> _knownDevices = Array.Empty<RawBatteryDeviceReading>();
    private bool _hasLaptopBattery;
    private bool _waitingForFirstHelperSnapshot;
    private DateTimeOffset? _helperWaitDeadlineUtc;
    private bool _started;
    private bool _disposed;

    public string CustomDriversDirectory { get; }
    public string ExternalDirectory => _fileSource.DirectoryPath;
    public string ExternalPipeName => _pipeServer.PipeName;

    public IReadOnlyList<BatteryDeviceSnapshot> Devices
    {
        get { lock (_gate) return _devices; }
    }

    public IReadOnlyList<RawBatteryDeviceReading> KnownDevices
    {
        get { lock (_gate) return _knownDevices; }
    }

    public bool HasLaptopBattery
    {
        get { lock (_gate) return _hasLaptopBattery; }
    }

    public string HelperStatus => _helper.HelperStatus;

    public event Action? DevicesChanged;
    public event Action<BatteryAlertEvent>? AlertRaised;
    public event Action<string>? HelperStatusChanged;

    public BatteryMonitorService(
        AppSettings settings,
        string? helperPath = null,
        string? customDriversDir = null,
        string? externalDir = null,
        string? externalPipeName = null)
    {
        _settings = settings;
        CustomDriversDirectory = Path.GetFullPath(customDriversDir ?? CustomBatteryDriverStore.GetDefaultDirectory());
        _helper = new BatteryHelperClient(helperPath, CustomDriversDirectory);
        _fileSource = new ExternalBatteryFileSource(externalDir);
        _pipeServer = new ExternalBatteryPipeServer(externalPipeName ?? ExternalBatteryPipeServer.DefaultPipeName);
        _waitingForFirstHelperSnapshot = _helper.HelperExists;
        if (_waitingForFirstHelperSnapshot)
            _helperWaitDeadlineUtc = DateTimeOffset.UtcNow + HelperSeedGraceWindow;
        _helper.SnapshotReceived += OnHelperSnapshot;
        _helper.StatusChanged += s => HelperStatusChanged?.Invoke(s);
        _helper.HelperStoppedWithError += NotifyHelperUnavailable;
        _fileSource.FileReadingsUpdated += (path, readings) => UpsertExternalReadings($"file:{path}", readings, DateTimeOffset.UtcNow);
        _fileSource.FileRemoved += path => RemoveExternalSource($"file:{path}");
        _pipeServer.ReadingsReceived += readings => UpsertExternalReadings("pipe", readings, DateTimeOffset.UtcNow);
        _pipeServer.KeyRemoved += RemoveExternalKey;
    }

    public void UpdateSettings(AppSettings settings)
    {
        bool shouldRunExternal;
        bool isStarted;
        lock (_gate)
        {
            _settings = settings;
            shouldRunExternal = _started && !_disposed && _settings.EnableBatteryMonitor && _settings.EnableExternalBatteryGateway;
            isStarted = _started;
            if (!_settings.EnableBatteryMonitor || !_settings.EnableExternalBatteryGateway)
                _externalEntries.Clear();
        }

        if (isStarted)
        {
            if (shouldRunExternal)
            {
                _fileSource.Start();
                _pipeServer.Start();
            }
            else
            {
                _fileSource.Stop();
                _pipeServer.Stop();
            }
        }

        RecomputeAndPublish(raiseAlerts: false);
    }

    public void Start()
    {
        bool startExternal;
        lock (_gate)
        {
            if (_disposed)
                return;

            _started = true;
            startExternal = _settings.EnableBatteryMonitor && _settings.EnableExternalBatteryGateway;

            if (_waitingForFirstHelperSnapshot)
                _helperWaitDeadlineUtc = DateTimeOffset.UtcNow + HelperSeedGraceWindow;

            // Always invoke Start() so a missing helper binary sets the fallback HelperStatus cleanly.
            _helper.Start();

            if (_fallbackCts is null)
            {
                var cts = new CancellationTokenSource();
                _fallbackCts = cts;
                _ = Task.Run(() => LaptopAndFallbackLoopAsync(cts));
            }
        }

        if (startExternal)
        {
            _fileSource.Start();
            _pipeServer.Start();
        }
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        lock (_gate)
        {
            _started = false;
            cts = _fallbackCts;
            _fallbackCts = null;
        }

        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
        }

        _fileSource.Stop();
        _pipeServer.Stop();
        _helper.Stop();
    }

    public Task ReloadCustomDriversAsync() => _helper.ReloadCustomDriversAsync();

    public Task<BatteryCustomDriverTestResult> TestCustomDriverAsync(string driverPath, CancellationToken ct = default) =>
        _helper.TestCustomDriverAsync(driverPath, ct);

    public async Task RequestRefreshAsync(bool force = false)
    {
        lock (_gate)
        {
            if (_disposed)
                return;
        }

        if (_helper.HelperExists)
        {
            await _helper.RequestRefreshAsync(force).ConfigureAwait(false);
        }
        else
        {
            await PollFallbackBluetoothAsync(CancellationToken.None).ConfigureAwait(false);
        }

        RecomputeAndPublish(raiseAlerts: true);
    }

    public Task<string> DumpHidDiagnosticsAsync(CancellationToken ct = default) =>
        _helper.DumpHidDiagnosticsAsync(ct);

    internal void NotifyHelperUnavailable()
    {
        bool shouldFinalize = false;
        lock (_gate)
        {
            if (_waitingForFirstHelperSnapshot)
            {
                _waitingForFirstHelperSnapshot = false;
                _helperWaitDeadlineUtc = null;
                shouldFinalize = true;
            }
        }

        if (shouldFinalize)
            RecomputeAndPublish(raiseAlerts: true, suppressAlertsOnly: true);
    }

    public void RemoveExternalDevice(string key)
    {
        if (!string.IsNullOrWhiteSpace(key))
            RemoveExternalKey(key);
    }

    internal void ApplyExternalReadingsForTest(string sourceId, IReadOnlyList<ExternalBatteryReading> readings, DateTimeOffset receivedUtc) =>
        UpsertExternalReadings(sourceId, readings, receivedUtc, nowUtcOverride: receivedUtc);

    internal void RemoveExternalSourceForTest(string sourceId) =>
        RemoveExternalSource(sourceId);

    internal void RemoveExternalKeyForTest(string key) =>
        RemoveExternalKey(key);

    internal void RecomputeAtForTest(DateTimeOffset nowUtc) =>
        RecomputeAndPublish(raiseAlerts: false, nowUtcOverride: nowUtc);

    private void UpsertExternalReadings(string sourceId, IReadOnlyList<ExternalBatteryReading> readings, DateTimeOffset receivedUtc, DateTimeOffset? nowUtcOverride = null)
    {
        bool changed = false;
        lock (_gate)
        {
            if (!_settings.EnableBatteryMonitor || !_settings.EnableExternalBatteryGateway)
                return;

            foreach (var r in readings)
            {
                if (string.IsNullOrWhiteSpace(r.Key))
                    continue;
                if (_externalEntries.TryGetValue(r.Key, out var existing))
                {
                    if (r.UpdatedAtUtc < existing.Reading.UpdatedAtUtc)
                        continue;
                    if (r.UpdatedAtUtc == existing.Reading.UpdatedAtUtc && receivedUtc < existing.ReceivedUtc)
                        continue;
                }
                _externalEntries[r.Key] = new ExternalEntry(r, sourceId, receivedUtc);
                changed = true;
            }
        }

        if (changed)
            RecomputeAndPublish(raiseAlerts: true, nowUtcOverride: nowUtcOverride);
    }

    private void RemoveExternalSource(string sourceId)
    {
        bool removed = false;
        lock (_gate)
        {
            var keys = _externalEntries
                .Where(kv => string.Equals(kv.Value.SourceId, sourceId, StringComparison.OrdinalIgnoreCase))
                .Select(kv => kv.Key)
                .ToList();
            foreach (var k in keys)
            {
                _externalEntries.Remove(k);
                removed = true;
            }
        }

        if (removed)
            RecomputeAndPublish(raiseAlerts: false);
    }

    private void RemoveExternalKey(string key)
    {
        bool removed;
        lock (_gate)
        {
            removed = _externalEntries.Remove(key);
        }

        if (removed)
            RecomputeAndPublish(raiseAlerts: false);
    }

    internal void ApplyTestReadings(IReadOnlyList<RawBatteryDeviceReading> readings, bool isHelperSnapshot)
    {
        bool suppressAlertsThisPass = false;
        lock (_gate)
        {
            _lastHelperReadings = readings;
            if (isHelperSnapshot && _waitingForFirstHelperSnapshot)
            {
                _waitingForFirstHelperSnapshot = false;
                suppressAlertsThisPass = true;
            }
        }
        RecomputeAndPublish(raiseAlerts: true, suppressAlertsOnly: suppressAlertsThisPass);
    }

    private void OnHelperSnapshot(BatteryHelperSnapshot snapshot)
    {
        bool suppressAlertsThisPass = false;
        lock (_gate)
        {
            _lastHelperReadings = snapshot.Devices;
            if (_waitingForFirstHelperSnapshot)
            {
                _waitingForFirstHelperSnapshot = false;
                suppressAlertsThisPass = true;
            }
        }
        RecomputeAndPublish(raiseAlerts: true, suppressAlertsOnly: suppressAlertsThisPass);
    }

    private async Task LaptopAndFallbackLoopAsync(CancellationTokenSource cts)
    {
        var ct = cts.Token;
        try
        {
            if (!_helper.HelperExists)
                await PollFallbackBluetoothAsync(ct).ConfigureAwait(false);

            RecomputeAndPublish(raiseAlerts: true);

            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
            int tick = 0;
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                tick++;
                if (!_helper.HelperExists && (tick % 2 == 0))
                    await PollFallbackBluetoothAsync(ct).ConfigureAwait(false);

                RecomputeAndPublish(raiseAlerts: true);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal stop
        }
        catch (ObjectDisposedException)
        {
            // Shutdown race guard
        }
        finally
        {
            cts.Dispose();
        }
    }

    private async Task PollFallbackBluetoothAsync(CancellationToken ct)
    {
        var list = new List<RawBatteryDeviceReading>();
        try
        {
            var props = new[] { BatteryPropertyKey, IsConnectedPropertyKey, PnpConnectedPropertyKey };
            var devices = await DeviceInformation.FindAllAsync(string.Empty, props, DeviceInformationKind.Device)
                .AsTask(ct).ConfigureAwait(false);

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
                string name = string.IsNullOrWhiteSpace(info.Name) ? "Bluetooth Device" : info.Name.Trim();
                list.Add(new RawBatteryDeviceReading(
                    Key: $"bt:{info.Id}",
                    Name: name,
                    Kind: GuessKind(name),
                    Via: "Bluetooth",
                    Percent: pct,
                    IsLive: true,
                    IsDimmed: false,
                    IsCharging: false,
                    IsChargeKnown: false,
                    IsFull: false,
                    IsAsleep: false,
                    IsConnected: true,
                    Detail: string.Empty,
                    LevelText: string.Empty,
                    State: "current",
                    Reason: "none",
                    LastReadingAtUtc: DateTimeOffset.UtcNow,
                    ReadingAgeSeconds: 0,
                    Batteries: Array.Empty<BatteryComponentReading>()));
            }
        }
        catch
        {
            return;
        }

        lock (_gate)
        {
            _lastHelperReadings = list
                .GroupBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .ToList();
        }
    }

    private void RecomputeAndPublish(bool raiseAlerts, bool suppressAlertsOnly = false, DateTimeOffset? nowUtcOverride = null)
    {
        IReadOnlyList<BatteryAlertEvent> alerts = Array.Empty<BatteryAlertEvent>();
        bool changed;
        var nowUtc = nowUtcOverride ?? DateTimeOffset.UtcNow;

        lock (_gate)
        {
            var laptop = SystemLaptopBatteryReader.Read();
            _hasLaptopBattery = laptop is not null;

            var combined = new List<RawBatteryDeviceReading>(_lastHelperReadings.Count + _externalEntries.Count + 1);
            if (laptop is not null && _settings.BatteryShowLaptop)
                combined.Add(laptop);
            combined.AddRange(_lastHelperReadings);

            if (_settings.EnableBatteryMonitor && _settings.EnableExternalBatteryGateway && _externalEntries.Count > 0)
            {
                var toEvict = new List<string>();
                foreach (var kv in _externalEntries)
                {
                    if (ExternalBatteryProtocol.EvaluateReading(kv.Value.Reading, nowUtc, out var extRaw) && extRaw is not null)
                        combined.Add(extRaw);
                    else
                        toEvict.Add(kv.Key);
                }
                foreach (var k in toEvict)
                    _externalEntries.Remove(k);
            }

            var prefMap = _settings.BatteryDevicePreferences
                .Where(p => !string.IsNullOrWhiteSpace(p.Key))
                .GroupBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var (visible, known) = BatterySnapshotNormalizer.NormalizeAndSort(
                combined,
                prefMap,
                _settings.BatteryDefaultLowThresholdPercent,
                _settings.BatteryDefaultCriticalThresholdPercent);

            changed = !DevicesEqual(_devices, visible) || !KnownDevicesEqual(_knownDevices, known);
            _devices = visible;
            _knownDevices = known;

            if (raiseAlerts && _settings.EnableBatteryMonitor)
            {
                if (_waitingForFirstHelperSnapshot &&
                    _helperWaitDeadlineUtc.HasValue &&
                    DateTimeOffset.UtcNow >= _helperWaitDeadlineUtc.Value)
                {
                    _waitingForFirstHelperSnapshot = false;
                    _helperWaitDeadlineUtc = null;
                    suppressAlertsOnly = true;
                }

                // Before the first helper snapshot arrives, keep _initialized=false (seedOnly=true).
                // On the first helper snapshot (or helper failure/timeout), finalize seeding with alerts disabled
                // so the very next live drop evaluates and fires alerts cleanly.
                bool alertsAllowed = !suppressAlertsOnly && _settings.EnableLowBatteryAlerts;
                bool keepUnseeded = _waitingForFirstHelperSnapshot;
                alerts = _tracker.Update(visible, alertsAllowed, seedOnly: keepUnseeded);
            }
        }

        if (changed)
            DevicesChanged?.Invoke();

        foreach (var alert in alerts)
            AlertRaised?.Invoke(alert);
    }

    private static bool KnownDevicesEqual(IReadOnlyList<RawBatteryDeviceReading> a, IReadOnlyList<RawBatteryDeviceReading> b)
    {
        if (a.Count != b.Count)
            return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (a[i].Key != b[i].Key ||
                a[i].Percent != b[i].Percent ||
                a[i].IsConnected != b[i].IsConnected ||
                a[i].IsCharging != b[i].IsCharging ||
                a[i].IsChargeKnown != b[i].IsChargeKnown ||
                a[i].Name != b[i].Name ||
                a[i].Via != b[i].Via)
            {
                return false;
            }
        }
        return true;
    }

    private static bool DevicesEqual(IReadOnlyList<BatteryDeviceSnapshot> a, IReadOnlyList<BatteryDeviceSnapshot> b)
    {
        if (a.Count != b.Count)
            return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (a[i].Key != b[i].Key ||
                a[i].Percent != b[i].Percent ||
                a[i].IsCharging != b[i].IsCharging ||
                a[i].IsChargeKnown != b[i].IsChargeKnown ||
                a[i].IsFull != b[i].IsFull ||
                a[i].IsLive != b[i].IsLive ||
                a[i].IsDimmed != b[i].IsDimmed ||
                a[i].IsAsleep != b[i].IsAsleep ||
                a[i].IsLow != b[i].IsLow ||
                a[i].IsCritical != b[i].IsCritical ||
                a[i].EffectiveLowThreshold != b[i].EffectiveLowThreshold ||
                a[i].EffectiveCriticalThreshold != b[i].EffectiveCriticalThreshold ||
                a[i].AlertsEnabled != b[i].AlertsEnabled ||
                !SameDisplayMinute(a[i].LastReadingAtUtc, b[i].LastReadingAtUtc) ||
                a[i].Name != b[i].Name ||
                a[i].Detail != b[i].Detail)
            {
                return false;
            }
        }
        return true;
    }

    private static bool SameDisplayMinute(DateTimeOffset? a, DateTimeOffset? b)
    {
        if (a is null && b is null)
            return true;
        if (a is null || b is null)
            return false;
        var la = a.Value.ToLocalTime();
        var lb = b.Value.ToLocalTime();
        return la.Year == lb.Year &&
               la.Month == lb.Month &&
               la.Day == lb.Day &&
               la.Hour == lb.Hour &&
               la.Minute == lb.Minute;
    }

    private static BatteryDeviceKind GuessKind(string name)
    {
        var lower = name.ToLowerInvariant();
        if (lower.Contains("mouse") || lower.Contains("mx master") || lower.Contains("viper") || lower.Contains("deathadder"))
            return BatteryDeviceKind.Mouse;
        if (lower.Contains("keyboard") || lower.Contains("keychron") || lower.Contains("aula"))
            return BatteryDeviceKind.Keyboard;
        if (lower.Contains("controller") || lower.Contains("dualsense") || lower.Contains("xbox"))
            return BatteryDeviceKind.Gamepad;
        if (lower.Contains("head") || lower.Contains("buds") || lower.Contains("airpods") || lower.Contains("arctis"))
            return BatteryDeviceKind.Headset;
        return BatteryDeviceKind.Other;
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
        _fileSource.Dispose();
        _pipeServer.Dispose();
        _helper.Dispose();
    }
}
