using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace FloatingIsland.Platform.SystemFlyouts;

public sealed class VolumeMonitorService : IDisposable, IMMNotificationClient
{
    private readonly object _gate = new();
    private MMDeviceEnumerator? _enumerator;
    private MMDevice? _device;
    private Timer? _debounceTimer;
    private bool _started;
    private bool _baselineCaptured;
    private int _currentPercent;
    private bool _isMuted;
    private int _pendingEmitPercent;
    private bool _pendingEmitMuted;
    private bool _disposed;
    private int _generation;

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
        int gen;
        lock (_gate)
        {
            if (_disposed || _started)
                return;
            _started = true;
            gen = ++_generation;
        }

        MMDeviceEnumerator? enumerator = null;
        try
        {
            enumerator = new MMDeviceEnumerator();
            enumerator.RegisterEndpointNotificationCallback(this);
            bool attached;
            lock (_gate)
            {
                if (_started && !_disposed && _generation == gen)
                {
                    _enumerator = enumerator;
                    attached = true;
                }
                else
                {
                    attached = false;
                }
            }

            if (attached)
            {
                AttachDefaultRenderDevice();
            }
            else
            {
                try { enumerator.UnregisterEndpointNotificationCallback(this); } catch { }
                try { enumerator.Dispose(); } catch { }
            }
        }
        catch
        {
            if (enumerator is not null)
            {
                try { enumerator.UnregisterEndpointNotificationCallback(this); } catch { }
                try { enumerator.Dispose(); } catch { }
            }
        }
    }

    public void Stop()
    {
        MMDeviceEnumerator? enumerator;
        Timer? timer;
        lock (_gate)
        {
            if (!_started && _enumerator is null)
                return;
            _started = false;
            _generation++;
            enumerator = _enumerator;
            _enumerator = null;
            timer = _debounceTimer;
            _debounceTimer = null;
        }

        timer?.Dispose();
        DetachDevice();
        if (enumerator is not null)
        {
            try { enumerator.UnregisterEndpointNotificationCallback(this); } catch { }
            try { enumerator.Dispose(); } catch { }
        }
    }

    private void AttachDefaultRenderDevice()
    {
        DetachDevice();
        MMDeviceEnumerator? enumerator;
        int gen;
        lock (_gate)
        {
            if (!_started || _disposed) return;
            enumerator = _enumerator;
            gen = _generation;
        }
        if (enumerator is null)
            return;

        try
        {
            var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            int pct = Math.Clamp((int)Math.Round(device.AudioEndpointVolume.MasterVolumeLevelScalar * 100f), 0, 100);
            bool muted = device.AudioEndpointVolume.Mute;

            device.AudioEndpointVolume.OnVolumeNotification += OnVolumeNotification;

            bool keep;
            lock (_gate)
            {
                if (_started && !_disposed && _generation == gen)
                {
                    _device = device;
                    _currentPercent = pct;
                    _isMuted = muted;
                    _baselineCaptured = true;
                    keep = true;
                }
                else
                {
                    keep = false;
                }
            }

            if (!keep)
            {
                try { device.AudioEndpointVolume.OnVolumeNotification -= OnVolumeNotification; } catch { }
                device.Dispose();
            }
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
        bool emitImmediate = false;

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

            bool muteToggled = muted != _isMuted;
            _currentPercent = pct;
            _isMuted = muted;
            _pendingEmitPercent = pct;
            _pendingEmitMuted = muted;

            if (muteToggled)
            {
                _debounceTimer?.Change(Timeout.Infinite, Timeout.Infinite);
                emitImmediate = true;
            }
            else
            {
                // Trailing-edge debounce so rapid slider drags always emit the final settled value
                if (_debounceTimer is null)
                    _debounceTimer = new Timer(_ => FlushDebounced(), null, 25, Timeout.Infinite);
                else
                    _debounceTimer.Change(25, Timeout.Infinite);
            }
        }

        if (emitImmediate)
            VolumeChanged?.Invoke(pct, muted);
    }

    private void FlushDebounced()
    {
        int pct;
        bool muted;
        lock (_gate)
        {
            if (!_started || _disposed)
                return;
            pct = _pendingEmitPercent;
            muted = _pendingEmitMuted;
        }
        VolumeChanged?.Invoke(pct, muted);
    }

    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (flow != DataFlow.Render || role != Role.Multimedia)
            return;
        bool active;
        lock (_gate) active = _started && !_disposed;
        if (active)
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
