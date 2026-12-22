namespace FloatingIsland.Core.SystemFlyouts;

public sealed class BluetoothBatteryAlertTracker
{
    public const int LowThreshold = 20;
    public const int ResetThreshold = 25;

    private readonly Dictionary<string, int> _connected = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _lowAlerted = new(StringComparer.OrdinalIgnoreCase);
    private bool _initialized;

    public IReadOnlyList<BluetoothBatteryEvent> Update(IReadOnlyList<BluetoothBatteryDevice> current)
    {
        var events = new List<BluetoothBatteryEvent>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var device in current)
        {
            if (string.IsNullOrWhiteSpace(device.Id))
                continue;

            int pct = Math.Clamp(device.BatteryPercent, 0, 100);
            var normalized = device with { BatteryPercent = pct };
            seen.Add(normalized.Id);

            bool isNewlyConnected = !_connected.ContainsKey(normalized.Id);
            if (_initialized && isNewlyConnected)
                events.Add(new BluetoothBatteryEvent(normalized, BluetoothBatteryEventKind.Connected));

            if (pct >= ResetThreshold)
            {
                _lowAlerted.Remove(normalized.Id);
            }
            else if (pct < LowThreshold && _lowAlerted.Add(normalized.Id))
            {
                events.Add(new BluetoothBatteryEvent(normalized, BluetoothBatteryEventKind.LowBattery));
            }

            _connected[normalized.Id] = pct;
        }

        // Clean up disconnected devices so a later reconnect alerts cleanly
        var disconnected = _connected.Keys.Where(id => !seen.Contains(id)).ToList();
        foreach (var id in disconnected)
        {
            _connected.Remove(id);
            _lowAlerted.Remove(id);
        }

        _initialized = true;
        return events;
    }
}
