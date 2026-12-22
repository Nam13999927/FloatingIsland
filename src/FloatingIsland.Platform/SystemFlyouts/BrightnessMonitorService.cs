using System.Management;

namespace FloatingIsland.Platform.SystemFlyouts;

public sealed class BrightnessMonitorService : IDisposable
{
    private readonly object _gate = new();
    private ManagementEventWatcher? _watcher;
    private bool _started;
    private bool _supported = true;
    private int _currentPercent;
    private long _lastEmitTickMs;
    private bool _disposed;

    public bool IsSupported
    {
        get { lock (_gate) return _supported; }
    }

    public int CurrentPercent
    {
        get { lock (_gate) return _currentPercent; }
    }

    public event Action<int>? BrightnessChanged;

    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _started || !_supported)
                return;
            _started = true;
        }

        try
        {
            int initial = ReadInitialBrightness();
            lock (_gate)
            {
                _currentPercent = initial;
            }

            var scope = new ManagementScope(@"\\.\root\WMI");
            var query = new WqlEventQuery("SELECT * FROM WmiMonitorBrightnessEvent");
            var watcher = new ManagementEventWatcher(scope, query);
            watcher.EventArrived += OnBrightnessEventArrived;
            watcher.Start();

            lock (_gate)
            {
                _watcher = watcher;
            }
        }
        catch
        {
            // Desktop monitors without WMI brightness support — fail silently once
            lock (_gate)
            {
                _supported = false;
                _started = false;
            }
            DisposeWatcher();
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
        DisposeWatcher();
    }

    private static int ReadInitialBrightness()
    {
        using var searcher = new ManagementObjectSearcher(@"\\.\root\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
        foreach (ManagementBaseObject obj in searcher.Get())
        {
            using (obj)
            {
                if (obj["CurrentBrightness"] is byte b)
                    return Math.Clamp((int)b, 0, 100);
                if (obj["CurrentBrightness"] is not null)
                    return Math.Clamp(Convert.ToInt32(obj["CurrentBrightness"]), 0, 100);
            }
        }
        throw new ManagementException("WmiMonitorBrightness returned no instances.");
    }

    private void OnBrightnessEventArrived(object sender, EventArrivedEventArgs e)
    {
        try
        {
            var raw = e.NewEvent?["Brightness"];
            if (raw is null)
                return;

            int pct = Math.Clamp(Convert.ToInt32(raw), 0, 100);
            bool emit = false;

            lock (_gate)
            {
                if (!_started || pct == _currentPercent)
                    return;

                _currentPercent = pct;
                long now = Environment.TickCount64;
                if (now - _lastEmitTickMs >= 20)
                {
                    _lastEmitTickMs = now;
                    emit = true;
                }
            }

            if (emit)
                BrightnessChanged?.Invoke(pct);
        }
        catch
        {
            // Ignore malformed WMI event payloads
        }
    }

    private void DisposeWatcher()
    {
        ManagementEventWatcher? watcher;
        lock (_gate)
        {
            watcher = _watcher;
            _watcher = null;
        }

        if (watcher is not null)
        {
            watcher.EventArrived -= OnBrightnessEventArrived;
            try { watcher.Stop(); } catch { }
            try { watcher.Dispose(); } catch { }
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
