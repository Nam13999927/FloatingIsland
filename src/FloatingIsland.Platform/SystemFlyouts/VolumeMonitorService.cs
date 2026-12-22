using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace FloatingIsland.Platform.SystemFlyouts;

public sealed class VolumeMonitorService : IDisposable, IMMNotificationClient
{
    private readonly object _gate = new();
    private MMDeviceEnumerator? _enumerator;
    private MMDevice? _device;
    private bool _started;
    private bool _baselineCaptured;
    private int _currentPercent;
    private bool _isMuted;
    private long _lastEmitTickMs;
    private bool _disposed;

    public int CurrentPercent
    {
        get { lock (_gate) return _currentPercent; }
    }

    public bool IsMuted
    {
        get { lock (_gate) return _isMuted; }
    }

    public event Action<int, bool>? VolumeChanged;

    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _started)
                return;
            _started = true;
        }

        try
        {
            _enumerator = new MMDeviceEnumerator();
            _enumerator.RegisterEndpointNotificationCallback(this);
            AttachDefaultRenderDevice();
        }
        catch
        {
            // No audio subsystem available — stay dormant safely
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (!_started)
                return;
            _started = false;
        }

        DetachDevice();
        if (_enumerator is not null)
        {
            try { _enumerator.UnregisterEndpointNotificationCallback(this); } catch { }
            try { _enumerator.Dispose(); } catch { }
            _enumerator = null;
        }
    }

    private void AttachDefaultRenderDevice()
    {
        DetachDevice();
        if (_enumerator is null)
            return;

        try
        {
            var device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            int pct = Math.Clamp((int)Math.Round(device.AudioEndpointVolume.MasterVolumeLevelScalar * 100f), 0, 100);
            bool muted = device.AudioEndpointVolume.Mute;

            lock (_gate)
            {
                _device = device;
                _currentPercent = pct;
                _isMuted = muted;
                _baselineCaptured = true;
            }

            device.AudioEndpointVolume.OnVolumeNotification += OnVolumeNotification;
        }
        catch (COMException)
        {
            // No active playback device
        }
        catch
        {
            // Ignore restricted audio environments
        }
    }

    private void DetachDevice()
    {
        MMDevice? dev;
        lock (_gate)
        {
            dev = _device;
            _device = null;
        }

        if (dev is not null)
        {
            try { dev.AudioEndpointVolume.OnVolumeNotification -= OnVolumeNotification; } catch { }
            try { dev.Dispose(); } catch { }
        }
    }

    private void OnVolumeNotification(AudioVolumeNotificationData data)
    {
        int pct = Math.Clamp((int)Math.Round(data.MasterVolume * 100f), 0, 100);
        bool muted = data.Muted;
        bool shouldEmit = false;

        lock (_gate)
        {
            if (!_started || !_baselineCaptured)
            {
                _currentPercent = pct;
                _isMuted = muted;
                return;
            }

            if (pct == _currentPercent && muted == _isMuted)
                return;

            long now = Environment.TickCount64;
            bool muteToggled = muted != _isMuted;
            _currentPercent = pct;
            _isMuted = muted;

            if (muteToggled || now - _lastEmitTickMs >= 20)
            {
                _lastEmitTickMs = now;
                shouldEmit = true;
            }
        }

        if (shouldEmit)
            VolumeChanged?.Invoke(pct, muted);
    }

    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (flow == DataFlow.Render && role == Role.Multimedia && _started)
            AttachDefaultRenderDevice();
    }

    public void OnDeviceStateChanged(string deviceId, DeviceState newState) { }
    public void OnDeviceAdded(string pwstrDeviceId) { }
    public void OnDeviceRemoved(string deviceId) { }
    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }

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
