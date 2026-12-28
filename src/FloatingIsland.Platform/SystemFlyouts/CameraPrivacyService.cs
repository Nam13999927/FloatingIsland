using Microsoft.Win32;

namespace FloatingIsland.Platform.SystemFlyouts;

public sealed class CameraPrivacyService : IDisposable
{
    private const string ConsentStorePath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam";

    private readonly object _gate = new();
    private readonly Func<List<string>> _readActiveApps;
    private readonly bool _useDefaultReader;
    private CancellationTokenSource? _cts;
    private Task? _pollTask;
    private RegistryKeyChangeMonitor? _hkcuMonitor;
    private RegistryKeyChangeMonitor? _hklmMonitor;
    private Timer? _debounceTimer;
    private bool _pollingActive = true;
    private bool _isCameraInUse;
    private string[] _activeApps = Array.Empty<string>();
    private string _activeAppsSummary = string.Empty;
    private bool _disposed;

    public CameraPrivacyService(Func<List<string>>? readActiveApps = null)
    {
        _useDefaultReader = readActiveApps is null;
        _readActiveApps = readActiveApps ?? ReadActiveCameraApps;
    }

    public bool IsCameraInUse
    {
        get { lock (_gate) return _isCameraInUse; }
    }

    public IReadOnlyList<string> ActiveCameraApps
    {
        get { lock (_gate) return _activeApps; }
    }

    public string ActiveAppsSummary
    {
        get { lock (_gate) return _activeAppsSummary; }
    }

    public event Action? StateChanged;

    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _cts is not null)
                return;
            var cts = new CancellationTokenSource();
            _cts = cts;
            var ct = cts.Token;

            if (_useDefaultReader)
            {
                _debounceTimer = new Timer(_ => PollOnce(), null, Timeout.Infinite, Timeout.Infinite);
                _hkcuMonitor = new RegistryKeyChangeMonitor(RegistryHive.CurrentUser, ConsentStorePath, ScheduleDebouncedPoll);
                _hklmMonitor = new RegistryKeyChangeMonitor(RegistryHive.LocalMachine, ConsentStorePath, ScheduleDebouncedPoll);
            }

            _pollTask = Task.Run(() => PollLoopAsync(cts, ct));
        }
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        RegistryKeyChangeMonitor? hkcu;
        RegistryKeyChangeMonitor? hklm;
        Timer? debounce;
        lock (_gate)
        {
            cts = _cts;
            _cts = null;
            _pollTask = null;
            hkcu = _hkcuMonitor;
            hklm = _hklmMonitor;
            debounce = _debounceTimer;
            _hkcuMonitor = null;
            _hklmMonitor = null;
            _debounceTimer = null;
        }

        hkcu?.Dispose();
        hklm?.Dispose();
        debounce?.Dispose();

        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
        }
    }

    private void ScheduleDebouncedPoll()
    {
        lock (_gate)
        {
            if (_disposed || !_pollingActive)
                return;
            try { _debounceTimer?.Change(100, Timeout.Infinite); }
            catch (ObjectDisposedException) { }
        }
    }

    internal void NotifyRegistryChangedForTest() => PollOnce();

    public void SetPollingActive(bool active)
    {
        bool changed;
        lock (_gate)
        {
            changed = _pollingActive != active;
            _pollingActive = active;
            if (!active && (_isCameraInUse || _activeApps.Length > 0))
            {
                _isCameraInUse = false;
                _activeApps = Array.Empty<string>();
                _activeAppsSummary = string.Empty;
                changed = true;
            }
        }

        if (changed && !active)
            StateChanged?.Invoke();
    }

    private async Task PollLoopAsync(CancellationTokenSource cts, CancellationToken ct)
    {
        bool watchingBoth = _hkcuMonitor?.IsWatching == true || _hklmMonitor?.IsWatching == true;
        var interval = watchingBoth ? TimeSpan.FromSeconds(15) : TimeSpan.FromMilliseconds(1500);
        using var timer = new PeriodicTimer(interval);
        try
        {
            PollOnce();
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                PollOnce();
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown
        }
        finally
        {
            cts.Dispose();
        }
    }

    internal void PollOnce()
    {
        bool active;
        lock (_gate) active = _pollingActive && !_disposed;
        if (!active)
            return;

        var raw = _readActiveApps() ?? new List<string>();
        var distinct = new List<string>();
        foreach (var item in raw)
        {
            if (string.IsNullOrWhiteSpace(item))
                continue;
            var trimmed = item.Trim();
            if (!distinct.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                distinct.Add(trimmed);
        }

        bool inUse = distinct.Count > 0;
        string summary = inUse ? string.Join(", ", distinct.Take(3)) : string.Empty;

        bool changed;
        lock (_gate)
        {
            if (!_pollingActive || _disposed)
                return;

            changed = inUse != _isCameraInUse ||
                      !_activeApps.SequenceEqual(distinct, StringComparer.OrdinalIgnoreCase) ||
                      !string.Equals(summary, _activeAppsSummary, StringComparison.Ordinal);

            _isCameraInUse = inUse;
            _activeApps = distinct.Count == 0 ? Array.Empty<string>() : distinct.ToArray();
            _activeAppsSummary = summary;
        }

        if (changed)
            StateChanged?.Invoke();
    }

    private static List<string> ReadActiveCameraApps()
    {
        var active = new List<string>();
        ScanConsentHive(Registry.CurrentUser, active);
        ScanConsentHive(Registry.LocalMachine, active);
        return active;
    }

    private static void ScanConsentHive(RegistryKey hive, List<string> active)
    {
        try
        {
            using var root = hive.OpenSubKey(ConsentStorePath, writable: false);
            if (root is null)
                return;

            foreach (var subName in root.GetSubKeyNames())
            {
                if (string.Equals(subName, "NonPackaged", StringComparison.OrdinalIgnoreCase))
                {
                    using var nonPackaged = root.OpenSubKey(subName, writable: false);
                    if (nonPackaged is null) continue;
                    foreach (var npName in nonPackaged.GetSubKeyNames())
                    {
                        using var appKey = nonPackaged.OpenSubKey(npName, writable: false);
                        if (appKey is not null &&
                            MicPrivacyService.IsConsentEntryActive(appKey.GetValue("LastUsedTimeStart"), appKey.GetValue("LastUsedTimeStop")))
                        {
                            var exe = Path.GetFileNameWithoutExtension(npName.Replace('#', '\\'));
                            if (!string.IsNullOrWhiteSpace(exe) && !active.Contains(exe, StringComparer.OrdinalIgnoreCase))
                                active.Add(exe);
                        }
                    }
                }
                else
                {
                    using var appKey = root.OpenSubKey(subName, writable: false);
                    if (appKey is not null &&
                        MicPrivacyService.IsConsentEntryActive(appKey.GetValue("LastUsedTimeStart"), appKey.GetValue("LastUsedTimeStop")))
                    {
                        var friendly = subName.Split('_')[0];
                        if (!string.IsNullOrWhiteSpace(friendly) && !active.Contains(friendly, StringComparer.OrdinalIgnoreCase))
                            active.Add(friendly);
                    }
                }
            }
        }
        catch
        {
            // Ignore registry access issues
        }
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
