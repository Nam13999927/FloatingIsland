using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace FloatingIsland.Platform.SystemFlyouts;

internal sealed class VolumeNotificationThrottle
{
    public const long DefaultIntervalMs = 25;

    private readonly long _intervalMs;
    private long _lastEmitMs;
    private bool _hasEmitted;
    private bool _hasPending;
    private bool _timerArmed;
    private int _pendingPercent;
    private bool _pendingMuted;

    public VolumeNotificationThrottle(long intervalMs = DefaultIntervalMs)
    {
        _intervalMs = Math.Max(1, intervalMs);
    }

    public (bool EmitNow, bool ArmTimer, int DelayMs) OnChange(int percent, bool muted, bool muteToggled, long nowMs)
    {
        long elapsed = _hasEmitted ? nowMs - _lastEmitMs : _intervalMs;
        if (muteToggled || elapsed >= _intervalMs)
        {
            _hasEmitted = true;
            _lastEmitMs = nowMs;
            _hasPending = false;
            _timerArmed = false;
            return (true, false, 0);
        }

        _pendingPercent = percent;
        _pendingMuted = muted;
        _hasPending = true;

        if (!_timerArmed)
        {
            _timerArmed = true;
            int remaining = (int)Math.Max(5, _intervalMs - Math.Max(0, elapsed));
            return (false, true, remaining);
        }

        return (false, false, 0);
    }

    public bool TryFlush(long nowMs, out int percent, out bool muted)
    {
        if (!_hasPending)
        {
            _timerArmed = false;
            percent = 0;
            muted = false;
            return false;
        }

        _hasPending = false;
        _timerArmed = false;
        _hasEmitted = true;
        _lastEmitMs = nowMs;
        percent = _pendingPercent;
        muted = _pendingMuted;
        return true;
    }

    public void Reset()
    {
        _hasEmitted = false;
        _hasPending = false;
        _timerArmed = false;
        _lastEmitMs = 0;
        _pendingPercent = 0;
        _pendingMuted = false;
    }
}

public sealed class VolumeMonitorService : IDisposable, IMMNotificationClient
{
    private static readonly int[] ReattachRetryDelaysMs = [250, 600, 1500];

    private readonly object _gate = new();
    private readonly VolumeNotificationThrottle _throttle = new(VolumeNotificationThrottle.DefaultIntervalMs);
    private MMDeviceEnumerator? _enumerator;
    private MMDevice? _device;
    private string? _attachedDeviceId;
    private Timer? _debounceTimer;
    private bool _started;
    private bool _baselineCaptured;
    private int _currentPercent;
    private bool _isMuted;
    private bool _disposed;
    private int _generation;
    private int _attachToken;
    private CancellationTokenSource? _reattachCts;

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
            _throttle.Reset();
            gen = ++_generation;
        }

        MMDeviceEnumerator? enumerator = null;
        try
        {
            enumerator = new MMDeviceEnumerator();
            enumerator.RegisterEndpointNotificationCallback(this);
            bool attached;
            int token = 0;
            lock (_gate)
            {
                if (_started && !_disposed && _generation == gen)
                {
                    _enumerator = enumerator;
                    token = ++_attachToken;
                    attached = true;
                }
                else
                {
                    attached = false;
                }
            }

            if (attached)
            {
                AttachDefaultRenderDevice(retryAttempt: 0, expectedToken: token);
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
        CancellationTokenSource? reattachCts;
        lock (_gate)
        {
            if (!_started && _enumerator is null)
                return;
            _started = false;
            _generation++;
            _attachToken++;
            reattachCts = _reattachCts;
            _reattachCts = null;
            _throttle.Reset();
            enumerator = _enumerator;
            _enumerator = null;
            timer = _debounceTimer;
            _debounceTimer = null;
        }

        if (reattachCts is not null)
        {
            try { reattachCts.Cancel(); } catch { }
            reattachCts.Dispose();
        }
        timer?.Dispose();
        DetachDevice();
        if (enumerator is not null)
        {
            try { enumerator.UnregisterEndpointNotificationCallback(this); } catch { }
            try { enumerator.Dispose(); } catch { }
        }
    }

    public void HandleSystemResume()
    {
        bool active;
        lock (_gate) active = _started && !_disposed;
        if (active)
            ScheduleReattach(300, retryAttempt: 0);
    }

    private void ScheduleReattach(int delayMs, int retryAttempt, int? expectedRetryToken = null)
    {
        int gen;
        int token;
        CancellationTokenSource? oldCts;
        CancellationTokenSource newCts;
        lock (_gate)
        {
            if (!_started || _disposed)
                return;
            if (expectedRetryToken.HasValue && _attachToken != expectedRetryToken.Value)
                return;
            gen = _generation;
            token = ++_attachToken;
            oldCts = _reattachCts;
            newCts = new CancellationTokenSource();
            _reattachCts = newCts;
        }

        if (oldCts is not null)
        {
            try { oldCts.Cancel(); } catch { }
            oldCts.Dispose();
        }

        CancellationToken ct = newCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                if (delayMs > 0)
                    await Task.Delay(delayMs, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                return;
            }

            lock (_gate)
            {
                if (!_started || _disposed || _generation != gen || _attachToken != token)
                    return;
            }

            AttachDefaultRenderDevice(retryAttempt, token);
        });
    }

    private void AttachDefaultRenderDevice(int retryAttempt, int expectedToken)
    {
        MMDeviceEnumerator? enumerator;
        int gen;
        lock (_gate)
        {
            if (!_started || _disposed || _attachToken != expectedToken)
                return;
            enumerator = _enumerator;
            gen = _generation;
        }
        if (enumerator is null)
            return;

        try
        {
            MMDevice? device = null;
            try
            {
                device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            }
            catch (COMException)
            {
                device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console);
            }

            int pct = Math.Clamp((int)Math.Round(device.AudioEndpointVolume.MasterVolumeLevelScalar * 100f), 0, 100);
            bool muted = device.AudioEndpointVolume.Mute;
            string? deviceId = null;
            try { deviceId = device.ID; } catch { }

            device.AudioEndpointVolume.OnVolumeNotification += OnVolumeNotification;

            bool keep;
            MMDevice? previousDevice = null;
            lock (_gate)
            {
                if (_started && !_disposed && _generation == gen && _attachToken == expectedToken)
                {
                    previousDevice = _device;
                    _device = device;
                    _attachedDeviceId = deviceId;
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

            if (keep)
            {
                DisposeDeviceSafe(previousDevice);
            }
            else
            {
                DisposeDeviceSafe(device);
            }
        }
        catch (COMException)
        {
            if (retryAttempt == 0)
                DetachDeviceIfToken(expectedToken);

            if (retryAttempt < ReattachRetryDelaysMs.Length)
                ScheduleReattach(ReattachRetryDelaysMs[retryAttempt], retryAttempt + 1, expectedToken);
        }
        catch
        {
            // Ignore restricted audio environments
        }
    }

    private void DetachDeviceIfToken(int expectedToken)
    {
        MMDevice? dev;
        lock (_gate)
        {
            if (_attachToken != expectedToken)
                return;
            dev = _device;
            _device = null;
            _attachedDeviceId = null;
        }

        DisposeDeviceSafe(dev);
    }

    private void DetachDevice()
    {
        MMDevice? dev;
        lock (_gate)
        {
            dev = _device;
            _device = null;
            _attachedDeviceId = null;
        }

        DisposeDeviceSafe(dev);
    }

    private void DisposeDeviceSafe(MMDevice? dev)
    {
        if (dev is null)
            return;
        try { dev.AudioEndpointVolume.OnVolumeNotification -= OnVolumeNotification; } catch { }
        try { dev.Dispose(); } catch { }
    }

    private void OnVolumeNotification(AudioVolumeNotificationData data)
    {
        int pct = Math.Clamp((int)Math.Round(data.MasterVolume * 100f), 0, 100);
        bool muted = data.Muted;
        bool emitImmediate;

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

            long nowMs = Environment.TickCount64;
            var (emitNow, armTimer, delayMs) = _throttle.OnChange(pct, muted, muteToggled, nowMs);
            emitImmediate = emitNow;

            if (emitImmediate)
            {
                _debounceTimer?.Change(Timeout.Infinite, Timeout.Infinite);
            }
            else if (armTimer)
            {
                if (_debounceTimer is null)
                    _debounceTimer = new Timer(_ => FlushDebounced(), null, delayMs, Timeout.Infinite);
                else
                    _debounceTimer.Change(delayMs, Timeout.Infinite);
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
            if (!_throttle.TryFlush(Environment.TickCount64, out pct, out muted))
                return;
        }
        VolumeChanged?.Invoke(pct, muted);
    }

    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (flow != DataFlow.Render || role is not (Role.Multimedia or Role.Console))
            return;
        ScheduleReattach(0, retryAttempt: 0);
    }

    public void OnDeviceStateChanged(string deviceId, DeviceState newState)
    {
        bool shouldReattach;
        lock (_gate)
        {
            shouldReattach = _started && !_disposed &&
                (_device is null ||
                 newState == DeviceState.Active ||
                 (!string.IsNullOrEmpty(_attachedDeviceId) &&
                  string.Equals(deviceId, _attachedDeviceId, StringComparison.OrdinalIgnoreCase)));
        }
        if (shouldReattach)
            ScheduleReattach(120, retryAttempt: 0);
    }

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
