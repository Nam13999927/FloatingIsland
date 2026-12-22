using System.Management;

namespace FloatingIsland.Platform.SystemFlyouts;

public sealed class BrightnessMonitorService : IDisposable
{
    private readonly object _gate = new();
    private ManagementEventWatcher? _watcher;
    private Timer? _debounceTimer;
    private bool _started;
    private bool _supported = true;
    private int _currentPercent;
    private int _pendingEmitPercent;
    private bool _disposed;
    private int _generation;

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
        int gen;
        lock (_gate)
        {
            if (_disposed || _started || !_supported)
                return;
            _started = true;
            gen = ++_generation;
        }

        ManagementEventWatcher? watcher = null;
        try
        {
            int initial = ReadInitialBrightness();
            lock (_gate)
            {
                _currentPercent = initial;
            }

            var scope = new ManagementScope(@"\\.\root\WMI");
            var query = new WqlEventQuery("SELECT * FROM WmiMonitorBrightnessEvent");
            watcher = new ManagementEventWatcher(scope, query);
            watcher.EventArrived += OnBrightnessEventArrived;
            watcher.Start();

            bool keep;
            lock (_gate)
            {
                if (_started && !_disposed && _generation == gen)
                {
                    _watcher = watcher;
                    keep = true;
                }
                else
                {
                    keep = false;
                }
            }

            if (!keep)
            {
                watcher.EventArrived -= OnBrightnessEventArrived;
                try { watcher.Stop(); } catch { }
                try { watcher.Dispose(); } catch { }
            }
        }
        catch
        {
            if (watcher is not null)
            {
                watcher.EventArrived -= OnBrightnessEventArrived;
                try { watcher.Stop(); } catch { }
                try { watcher.Dispose(); } catch { }
            }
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
        Timer? timer;
            lock (_gate)
            {
                if (!_started && _watcher is null)
                    return;
                _started = false;
                _generation++;
                timer = _debounceTimer;
                _debounceTimer = null;
            }
        timer?.Dispose();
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
            lock (_gate)
            {
                if (!_started || pct == _currentPercent)
                    return;

                _currentPercent = pct;
                _pendingEmitPercent = pct;
                if (_debounceTimer is null)
                    _debounceTimer = new Timer(_ => FlushDebounced(), null, 25, Timeout.Infinite);
                else
                    _debounceTimer.Change(25, Timeout.Infinite);
            }
        }
        catch
        {
            // Ignore malformed WMI event payloads
        }
    }

    private void FlushDebounced()
    {
        int pct;
        lock (_gate)
        {
            if (!_started || _disposed)
                return;
            pct = _pendingEmitPercent;
        }
        BrightnessChanged?.Invoke(pct);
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
