using System.Diagnostics;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace FloatingIsland.Platform.SystemFlyouts;

public sealed class MicPrivacyService : IDisposable
{
    private const string ConsentStorePath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";

    private readonly object _gate = new();
    private readonly object _audioGate = new();
    private readonly Func<List<string>> _readActiveApps;
    private readonly Func<bool> _readDefaultMuted;
    private readonly bool _useDefaultSnapshotReader;
    private CancellationTokenSource? _cts;
    private Task? _pollTask;
    private RegistryKeyChangeMonitor? _hkcuMonitor;
    private RegistryKeyChangeMonitor? _hklmMonitor;
    private Timer? _debounceTimer;
    private MMDeviceEnumerator? _deviceEnumerator;
    private bool _pollingActive = true;
    private bool _isMicInUse;
    private bool _isMuted;
    private string[] _activeApps = Array.Empty<string>();
    private string _activeAppsSummary = string.Empty;
    private bool _disposed;

    internal static TimeSpan ComputePollInterval(bool isMicInUse) =>
        isMicInUse ? TimeSpan.FromMilliseconds(1500) : TimeSpan.FromSeconds(5);

    public MicPrivacyService(
        Func<List<string>>? readActiveApps = null,
        Func<bool>? readDefaultMuted = null)
    {
        _useDefaultSnapshotReader = readActiveApps is null && readDefaultMuted is null;
        _readActiveApps = readActiveApps ?? ReadActiveMicrophoneApps;
        _readDefaultMuted = readDefaultMuted ?? ReadDefaultMicMuted;
    }

    public bool IsMicInUse
    {
        get { lock (_gate) return _isMicInUse; }
    }

    public bool IsMuted
    {
        get { lock (_gate) return _isMuted; }
    }

    public IReadOnlyList<string> ActiveApps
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

            if (_useDefaultSnapshotReader)
            {
                _debounceTimer = new Timer(_ => PollOnce(), null, Timeout.Infinite, Timeout.Infinite);
                _hkcuMonitor = new RegistryKeyChangeMonitor(RegistryHive.CurrentUser, ConsentStorePath, ScheduleDebouncedPoll);
                _hklmMonitor = new RegistryKeyChangeMonitor(RegistryHive.LocalMachine, ConsentStorePath, ScheduleDebouncedPoll);
            }

            _pollTask = Task.Run(() => PollLoopAsync(cts));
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

        DisposeEnumerator();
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

    internal bool HasActiveEnumeratorForTest
    {
        get { lock (_audioGate) return _deviceEnumerator is not null; }
    }

    private MMDeviceEnumerator? GetOrCreateEnumeratorLocked()
    {
        bool unavailable;
        lock (_gate) unavailable = _disposed || _cts is null;
        if (unavailable)
            return null;

        _deviceEnumerator ??= new MMDeviceEnumerator();
        return _deviceEnumerator;
    }

    private void ResetEnumeratorLocked()
    {
        try { _deviceEnumerator?.Dispose(); } catch { }
        _deviceEnumerator = null;
    }

    private void DisposeEnumerator()
    {
        lock (_audioGate)
        {
            ResetEnumeratorLocked();
        }
    }

    public void SetPollingActive(bool active)
    {
        bool changed;
        lock (_gate)
        {
            changed = _pollingActive != active;
            _pollingActive = active;
            if (!active && (_isMicInUse || _activeApps.Length > 0))
            {
                _isMicInUse = false;
                _activeApps = Array.Empty<string>();
                _activeAppsSummary = string.Empty;
                changed = true;
            }
        }

        if (changed && !active)
            StateChanged?.Invoke();
    }

    public bool ToggleDefaultMicMute()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var activeDevices = new List<MMDevice>();
            try
            {
                foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
                {
                    if (HasActiveCaptureSession(device, out _))
                        activeDevices.Add(device);
                    else
                        device.Dispose();
                }

                if (activeDevices.Count > 0)
                {
                    var muteStates = new List<bool>();
                    foreach (var d in activeDevices)
                    {
                        try { muteStates.Add(d.AudioEndpointVolume.Mute); }
                        catch { }
                    }
                    bool allMuted = muteStates.Count > 0 && muteStates.All(m => m);
                    bool next = !allMuted;
                    foreach (var d in activeDevices)
                    {
                        try { d.AudioEndpointVolume.Mute = next; }
                        catch { }
                    }

                    lock (_gate) _isMuted = next;
                    StateChanged?.Invoke();
                    return next;
                }
            }
            finally
            {
                foreach (var d in activeDevices)
                    d.Dispose();
            }

            using var fallback = GetDefaultCaptureDevice(enumerator);
            if (fallback is null)
                return false;

            bool nextFallback = !fallback.AudioEndpointVolume.Mute;
            fallback.AudioEndpointVolume.Mute = nextFallback;

            lock (_gate)
            {
                _isMuted = nextFallback;
            }

            StateChanged?.Invoke();
            return nextFallback;
        }
        catch
        {
            return IsMuted;
        }
    }

    private async Task PollLoopAsync(CancellationTokenSource cts)
    {
        var ct = cts.Token;
        try
        {
            PollOnce();
            while (!ct.IsCancellationRequested)
            {
                bool active;
                lock (_gate) active = _isMicInUse;
                var delay = ComputePollInterval(active);
                await Task.Delay(delay, ct).ConfigureAwait(false);
                PollOnce();
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown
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

    internal void PollOnce()
    {
        bool active;
        lock (_gate) active = _pollingActive && !_disposed;
        if (!active)
            return;

        List<string> apps;
        bool muted;
        if (_useDefaultSnapshotReader)
        {
            var wasapi = ReadWasapiCaptureSnapshot();
            var registryApps = ReadActiveMicrophoneApps();
            apps = MergeActiveMicSources(wasapi.ActiveApps, registryApps);
            muted = ComputeEffectiveMutedState(wasapi.ActiveDeviceMuteStates, () => ReadDefaultMicMuted());
        }
        else
        {
            apps = _readActiveApps();
            muted = _readDefaultMuted();
        }

        bool inUse = apps.Count > 0;
        string summary = inUse ? string.Join(", ", apps.Take(3)) : string.Empty;

        bool changed;
        lock (_gate)
        {
            if (!_pollingActive || _disposed)
                return;
            changed = inUse != _isMicInUse || muted != _isMuted ||
                      !_activeApps.SequenceEqual(apps, StringComparer.OrdinalIgnoreCase) ||
                      !string.Equals(summary, _activeAppsSummary, StringComparison.Ordinal);
            _isMicInUse = inUse;
            _isMuted = muted;
            _activeApps = apps.Count == 0 ? Array.Empty<string>() : apps.ToArray();
            _activeAppsSummary = summary;
        }

        if (changed)
            StateChanged?.Invoke();
    }

    internal static bool IsConsentEntryActive(object? startRaw, object? stopRaw)
    {
        if (startRaw is null)
            return false;

        long start;
        try { start = Convert.ToInt64(startRaw); }
        catch { return false; }

        if (start <= 0)
            return false;

        if (stopRaw is null)
            return true;

        long stop;
        try { stop = Convert.ToInt64(stopRaw); }
        catch { return true; }

        return stop == 0 || start > stop;
    }

    internal static List<string> MergeActiveMicSources(IEnumerable<string> wasapiApps, IEnumerable<string> registryApps)
    {
        var merged = new List<string>();
        foreach (var name in wasapiApps.Concat(registryApps))
        {
            if (string.IsNullOrWhiteSpace(name))
                continue;
            string trimmed = name.Trim();
            if (!merged.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                merged.Add(trimmed);
        }
        return merged;
    }

    internal static bool ComputeEffectiveMutedState(IReadOnlyCollection<bool> activeDeviceMuteStates, Func<bool> fallbackDefaultMuted)
    {
        if (activeDeviceMuteStates.Count > 0)
            return activeDeviceMuteStates.All(m => m);

        return fallbackDefaultMuted();
    }

    internal static bool ComputeDefaultMutedFromRoles(bool? consoleMuted, bool? communicationsMuted)
    {
        if (consoleMuted.HasValue && communicationsMuted.HasValue)
            return consoleMuted.Value && communicationsMuted.Value;
        return consoleMuted ?? communicationsMuted ?? false;
    }

    private sealed record WasapiCaptureSnapshot(List<string> ActiveApps, List<bool> ActiveDeviceMuteStates);

    private WasapiCaptureSnapshot ReadWasapiCaptureSnapshot()
    {
        var activeApps = new List<string>();
        var deviceMuteStates = new List<bool>();
        lock (_audioGate)
        {
            try
            {
                var enumerator = GetOrCreateEnumeratorLocked();
                if (enumerator is null)
                    return new WasapiCaptureSnapshot(activeApps, deviceMuteStates);

                foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
                {
                    using (device)
                    {
                        if (!HasActiveCaptureSession(device, out var sessionApps))
                            continue;

                        deviceMuteStates.Add(ReadDeviceMutedSafe(device));
                        if (sessionApps.Count == 0)
                        {
                            if (!activeApps.Contains("Microphone", StringComparer.OrdinalIgnoreCase))
                                activeApps.Add("Microphone");
                        }
                        else
                        {
                            foreach (var name in sessionApps)
                            {
                                if (!activeApps.Contains(name, StringComparer.OrdinalIgnoreCase))
                                    activeApps.Add(name);
                            }
                        }
                    }
                }
            }
            catch
            {
                ResetEnumeratorLocked();
            }
        }

        return new WasapiCaptureSnapshot(activeApps, deviceMuteStates);
    }

    private static bool HasActiveCaptureSession(MMDevice device, out List<string> appNames)
    {
        appNames = new List<string>();
        bool anyActive = false;
        try
        {
            var sessions = device.AudioSessionManager.Sessions;
            for (int i = 0; i < sessions.Count; i++)
            {
                using var session = sessions[i];
                if (session.State != AudioSessionState.AudioSessionStateActive)
                    continue;

                anyActive = true;
                string? name = TryGetSessionAppName(session);
                if (!string.IsNullOrWhiteSpace(name) && !appNames.Contains(name, StringComparer.OrdinalIgnoreCase))
                    appNames.Add(name);
            }
        }
        catch
        {
            // Ignore session inspection issues per device
        }
        return anyActive;
    }

    private static string? TryGetSessionAppName(AudioSessionControl session)
    {
        try
        {
            uint pid = session.GetProcessID;
            if (pid > 0)
            {
                using var proc = Process.GetProcessById((int)pid);
                if (!string.IsNullOrWhiteSpace(proc.ProcessName))
                    return proc.ProcessName;
            }
        }
        catch
        {
            // Process may have exited between enumeration and lookup
        }

        try
        {
            if (!string.IsNullOrWhiteSpace(session.DisplayName) && !session.DisplayName.StartsWith('@'))
                return session.DisplayName;
        }
        catch
        {
            // Ignore display name lookup errors
        }

        return null;
    }

    private static bool ReadDeviceMutedSafe(MMDevice device)
    {
        try { return device.AudioEndpointVolume.Mute; }
        catch { return false; }
    }

    private static List<string> ReadActiveMicrophoneApps()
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
                        if (IsActivelyUsingMic(appKey))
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
                    if (IsActivelyUsingMic(appKey))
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

    private static bool IsActivelyUsingMic(RegistryKey? key)
    {
        if (key is null)
            return false;

        return IsConsentEntryActive(key.GetValue("LastUsedTimeStart"), key.GetValue("LastUsedTimeStop"));
    }

    private bool ReadDefaultMicMuted()
    {
        lock (_audioGate)
        {
            try
            {
                var enumerator = GetOrCreateEnumeratorLocked();
                if (enumerator is null)
                    return false;
                bool? consoleMuted = TryReadRoleMuted(enumerator, Role.Console);
                bool? commMuted = TryReadRoleMuted(enumerator, Role.Communications);
                return ComputeDefaultMutedFromRoles(consoleMuted, commMuted);
            }
            catch
            {
                ResetEnumeratorLocked();
                return false;
            }
        }
    }

    private static bool? TryReadRoleMuted(MMDeviceEnumerator enumerator, Role role)
    {
        try
        {
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, role);
            return device?.AudioEndpointVolume.Mute;
        }
        catch
        {
            return null;
        }
    }

    private static MMDevice? GetDefaultCaptureDevice(MMDeviceEnumerator enumerator)
    {
        try
        {
            return enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
        }
        catch
        {
            try
            {
                return enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            }
            catch
            {
                return null;
            }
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
