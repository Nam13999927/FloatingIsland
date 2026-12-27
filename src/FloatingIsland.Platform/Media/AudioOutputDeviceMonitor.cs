using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace FloatingIsland.Platform.Media;

/// <summary>
/// Lightweight observer for the default Windows audio render device so
/// per-device lyrics offsets switch automatically even when Volume Flyout is disabled.
/// Never queries COM endpoints synchronously inside IMMNotificationClient callbacks.
/// </summary>
public sealed class AudioOutputDeviceMonitor : IDisposable, IMMNotificationClient
{
    public const string DefaultDeviceIdFallback = "default";
    public const string DefaultDeviceNameFallback = "Default audio output";

    private readonly object _gate = new();
    private MMDeviceEnumerator? _enumerator;
    private CancellationTokenSource? _refreshCts;
    private bool _started;
    private bool _disposed;

    public string CurrentDeviceId { get; private set; } = DefaultDeviceIdFallback;
    public string CurrentDeviceName { get; private set; } = DefaultDeviceNameFallback;

    public event Action<string, string>? DefaultDeviceChanged;

    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _started)
                return;
            _started = true;
            try
            {
                _enumerator = new MMDeviceEnumerator();
                _enumerator.RegisterEndpointNotificationCallback(this);
            }
            catch
            {
                _enumerator = null;
            }
        }

        ScheduleRefresh(delayMs: 0);
    }

    public void Stop()
    {
        MMDeviceEnumerator? enumerator;
        CancellationTokenSource? cts;
        lock (_gate)
        {
            if (!_started && _enumerator is null)
                return;
            _started = false;
            enumerator = _enumerator;
            _enumerator = null;
            cts = _refreshCts;
            _refreshCts = null;
        }

        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
            cts.Dispose();
        }
        if (enumerator is not null)
        {
            try { enumerator.UnregisterEndpointNotificationCallback(this); } catch { }
            try { enumerator.Dispose(); } catch { }
        }
    }

    private void ScheduleRefresh(int delayMs)
    {
        CancellationTokenSource? oldCts;
        CancellationTokenSource newCts;
        lock (_gate)
        {
            if (_disposed || !_started)
                return;
            oldCts = _refreshCts;
            newCts = new CancellationTokenSource();
            _refreshCts = newCts;
        }

        if (oldCts is not null)
        {
            try { oldCts.Cancel(); } catch { }
            oldCts.Dispose();
        }

        var token = newCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                if (delayMs > 0)
                    await Task.Delay(delayMs, token).ConfigureAwait(false);
                if (token.IsCancellationRequested)
                    return;
                QueryDefaultDevice();
            }
            catch (OperationCanceledException) { }
            catch { }
        }, token);
    }

    private void QueryDefaultDevice()
    {
        lock (_gate)
        {
            if (_disposed || !_started)
                return;
        }

        string id = DefaultDeviceIdFallback;
        string name = DefaultDeviceNameFallback;
        try
        {
            // Short-lived MTA-safe enumerator avoids STA/Dispose races with the notification RCW.
            using var queryEnumerator = new MMDeviceEnumerator();
            MMDevice? device = null;
            try
            {
                device = queryEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            }
            catch (COMException)
            {
                device = queryEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console);
            }

            if (device is not null)
            {
                using (device)
                {
                    if (!string.IsNullOrWhiteSpace(device.ID))
                        id = device.ID;
                    if (!string.IsNullOrWhiteSpace(device.FriendlyName))
                        name = device.FriendlyName;
                }
            }
        }
        catch
        {
            // Keep fallback identity if audio endpoint query fails transiently
        }

        bool changed;
        lock (_gate)
        {
            if (_disposed || !_started)
                return;
            changed = !string.Equals(CurrentDeviceId, id, StringComparison.OrdinalIgnoreCase) ||
                      !string.Equals(CurrentDeviceName, name, StringComparison.Ordinal);
            CurrentDeviceId = id;
            CurrentDeviceName = name;
        }

        if (changed)
            DefaultDeviceChanged?.Invoke(id, name);
    }

    public void HandleSystemResume()
    {
        lock (_gate)
        {
            if (_disposed || !_started)
                return;
        }

        ScheduleRefresh(delayMs: 300);
    }

    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (flow == DataFlow.Render && role is Role.Multimedia or Role.Console)
            ScheduleRefresh(delayMs: 80);
    }

    public void OnDeviceStateChanged(string deviceId, DeviceState newState) => ScheduleRefresh(delayMs: 120);
    public void OnDeviceAdded(string pwstrDeviceId) { }
    public void OnDeviceRemoved(string deviceId) => ScheduleRefresh(delayMs: 120);
    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }

    public void Dispose()
    {
        lock (_gate)
            _disposed = true;
        Stop();
    }
}
