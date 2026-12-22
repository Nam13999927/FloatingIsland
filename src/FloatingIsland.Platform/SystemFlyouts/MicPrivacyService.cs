using Microsoft.Win32;
using NAudio.CoreAudioApi;

namespace FloatingIsland.Platform.SystemFlyouts;

public sealed class MicPrivacyService : IDisposable
{
    private const string ConsentStorePath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";

    private readonly object _gate = new();
    private readonly Func<List<string>> _readActiveApps;
    private readonly Func<bool> _readDefaultMuted;
    private CancellationTokenSource? _cts;
    private Task? _pollTask;
    private bool _pollingActive = true;
    private bool _isMicInUse;
    private bool _isMuted;
    private string _activeAppsSummary = string.Empty;
    private bool _disposed;

    public MicPrivacyService(
        Func<List<string>>? readActiveApps = null,
        Func<bool>? readDefaultMuted = null)
    {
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
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _pollTask = Task.Run(() => PollLoopAsync(ct), ct);
        }
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        lock (_gate)
        {
            cts = _cts;
            _cts = null;
            _pollTask = null;
        }

        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
            cts.Dispose();
        }
    }

    public void SetPollingActive(bool active)
    {
        bool changed;
        lock (_gate)
        {
            changed = _pollingActive != active;
            _pollingActive = active;
            if (!active && _isMicInUse)
            {
                _isMicInUse = false;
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
            using var device = GetDefaultCaptureDevice(enumerator);
            if (device is null)
                return false;

            bool next = !device.AudioEndpointVolume.Mute;
            device.AudioEndpointVolume.Mute = next;

            lock (_gate)
            {
                _isMuted = next;
            }

            StateChanged?.Invoke();
            return next;
        }
        catch
        {
            return IsMuted;
        }
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(1500));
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
    }

    internal void PollOnce()
    {
        bool active;
        lock (_gate) active = _pollingActive && !_disposed;
        if (!active)
            return;

        var apps = _readActiveApps();
        bool inUse = apps.Count > 0;
        bool muted = _readDefaultMuted();
        string summary = inUse ? string.Join(", ", apps.Take(3)) : string.Empty;

        bool changed;
        lock (_gate)
        {
            if (!_pollingActive || _disposed)
                return;
            changed = inUse != _isMicInUse || muted != _isMuted || !string.Equals(summary, _activeAppsSummary, StringComparison.Ordinal);
            _isMicInUse = inUse;
            _isMuted = muted;
            _activeAppsSummary = summary;
        }

        if (changed)
            StateChanged?.Invoke();
    }

    private static List<string> ReadActiveMicrophoneApps()
    {
        var active = new List<string>();
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(ConsentStorePath, writable: false);
            if (root is null)
                return active;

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

        return active;
    }

    private static bool IsActivelyUsingMic(RegistryKey? key)
    {
        if (key is null)
            return false;

        var startRaw = key.GetValue("LastUsedTimeStart");
        var stopRaw = key.GetValue("LastUsedTimeStop");
        if (startRaw is null || stopRaw is null)
            return false;

        long start = Convert.ToInt64(startRaw);
        long stop = Convert.ToInt64(stopRaw);
        return start > 0 && stop == 0;
    }

    private static bool ReadDefaultMicMuted()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = GetDefaultCaptureDevice(enumerator);
            return device?.AudioEndpointVolume.Mute ?? false;
        }
        catch
        {
            return false;
        }
    }

    private static MMDevice? GetDefaultCaptureDevice(MMDeviceEnumerator enumerator)
    {
        try
        {
            return enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
        }
        catch
        {
            try
            {
                return enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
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
