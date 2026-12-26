namespace FloatingIsland.Core.SystemFlyouts;

public sealed class BatteryAlertTracker
{
    public const int DefaultLowThreshold = 20;
    public const int DefaultCriticalThreshold = 10;
    public const int HysteresisPoints = 5;

    private readonly HashSet<string> _lowLatched = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _criticalLatched = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _connectedKeys = new(StringComparer.OrdinalIgnoreCase);
    private bool _initialized;

    public static (int WarningPercent, int? CriticalPercent) ResolveThresholds(
        BatteryDevicePreference? pref,
        int defaultLow,
        int defaultCritical)
    {
        int clampedDefaultLow = Math.Clamp(defaultLow, 5, 50);
        int clampedDefaultCrit = Math.Clamp(defaultCritical, 5, 30);

        int warning = Math.Clamp(pref?.LowThresholdPercent ?? clampedDefaultLow, 5, 50);
        int? critical;

        if (pref?.CriticalThresholdPercent is int customCrit)
        {
            critical = warning > 5 ? Math.Clamp(customCrit, 5, warning - 1) : null;
        }
        else if (clampedDefaultCrit < warning)
        {
            critical = clampedDefaultCrit;
        }
        else
        {
            critical = warning >= 10 ? Math.Max(5, warning / 2) : null;
        }

        return (warning, critical);
    }

    public IReadOnlyList<BatteryAlertEvent> Update(
        IReadOnlyList<BatteryDeviceSnapshot> visible,
        bool globalAlertsEnabled,
        bool seedOnly = false)
    {
        var events = new List<BatteryAlertEvent>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var device in visible)
        {
            if (string.IsNullOrWhiteSpace(device.Key))
                continue;

            seen.Add(device.Key);
            int warning = Math.Clamp(device.EffectiveLowThreshold, 5, 50);
            int? critical = device.EffectiveCriticalThreshold;
            int pct = Math.Clamp(device.Percent, 0, 100);

            bool canEvaluate = device.IsLive && !device.IsDimmed && !device.IsAsleep && !device.IsCharging && !device.IsFull;
            bool allowAlert = _initialized && !seedOnly && globalAlertsEnabled && device.AlertsEnabled && canEvaluate;

            if (device.IsFull)
            {
                _lowLatched.Remove(device.Key);
                _criticalLatched.Remove(device.Key);
                continue;
            }

            if (canEvaluate)
            {
                if (pct >= warning + HysteresisPoints)
                    _lowLatched.Remove(device.Key);
                if (critical.HasValue && pct >= critical.Value + HysteresisPoints)
                    _criticalLatched.Remove(device.Key);
            }

            if (!_initialized || seedOnly)
            {
                // Seed latches silently on initial startup snapshot so launching the app never spams toasts.
                if (canEvaluate)
                {
                    if (critical.HasValue && pct <= critical.Value)
                    {
                        _criticalLatched.Add(device.Key);
                        _lowLatched.Add(device.Key);
                    }
                    else if (pct <= warning)
                    {
                        _lowLatched.Add(device.Key);
                    }
                }
                continue;
            }

            if (!allowAlert)
                continue;

            if (critical.HasValue && pct <= critical.Value)
            {
                if (_criticalLatched.Add(device.Key))
                {
                    _lowLatched.Add(device.Key);
                    events.Add(new BatteryAlertEvent(device, BatteryAlertKind.CriticalBattery, critical.Value));
                }
            }
            else if (pct <= warning)
            {
                if (_lowLatched.Add(device.Key))
                {
                    events.Add(new BatteryAlertEvent(device, BatteryAlertKind.LowBattery, warning));
                }
            }
        }

        // Clear transient latches for disconnected devices so a later reconnect re-evaluates cleanly.
        var disconnected = _connectedKeys.Where(k => !seen.Contains(k)).ToList();
        foreach (var k in disconnected)
        {
            _connectedKeys.Remove(k);
            _lowLatched.Remove(k);
            _criticalLatched.Remove(k);
        }

        foreach (var k in seen)
            _connectedKeys.Add(k);

        if (!seedOnly)
            _initialized = true;
        return events;
    }
}
