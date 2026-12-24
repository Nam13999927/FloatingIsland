using System.Globalization;
using System.Text.Json;
using FloatingIsland.Core.Config;

namespace FloatingIsland.Core.Media;

/// <summary>
/// Persists additive lyrics timing offsets and per-track disables.
/// Sign convention: <c>lyricPosition = mediaPosition + DeviceOffset + AppOffset + TrackOffset</c>.
/// Positive (+) = lyrics appear EARLIER (use for Bluetooth / player latency).
/// Negative (-) = lyrics appear LATER.
/// </summary>
public sealed class LyricsOffsetStore
{
    public const int MaxDevices = 50;
    public const int MaxApps = 50;
    public const int MaxTracks = 500;
    public const int MaxDisabledTracks = 200;
    public const double MinOffsetSeconds = -5.0;
    public const double MaxOffsetSeconds = 5.0;
    public const double StepSeconds = 0.1;

    private readonly string _filePath;
    private readonly object _gate = new();
    private readonly Dictionary<string, OffsetEntry> _deviceOffsets = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, OffsetEntry> _appOffsets = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, OffsetEntry> _trackOffsets = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _disabledTracks = new(StringComparer.OrdinalIgnoreCase);

    public LyricsOffsetStore(string? filePath = null)
    {
        _filePath = filePath ?? Path.Combine(SettingsStore.GetDefaultAppDataDir(), "lyrics-offsets.json");
        Load();
    }

    public static string BuildTrackKey(string? title, string? artist, string? sourceAppId)
    {
        var t = (title ?? string.Empty).Trim().ToLowerInvariant();
        var a = (artist ?? string.Empty).Trim().ToLowerInvariant();
        var s = (sourceAppId ?? string.Empty).Trim().ToLowerInvariant();
        return $"{t}|{a}|{s}";
    }

    public static double NormalizeOffset(double seconds)
    {
        if (!double.IsFinite(seconds))
            return 0.0;
        double clamped = Math.Clamp(seconds, MinOffsetSeconds, MaxOffsetSeconds);
        double snapped = Math.Round(clamped / StepSeconds) * StepSeconds;
        return Math.Abs(snapped) < 0.001 ? 0.0 : Math.Round(snapped, 1);
    }

    public static string FormatOffsetLabel(double seconds)
    {
        double norm = NormalizeOffset(seconds);
        if (Math.Abs(norm) < 0.05)
            return "0.0s";
        string num = norm.ToString("0.0", CultureInfo.InvariantCulture);
        return norm > 0 ? $"+{num}s" : $"{num}s";
    }

    public double GetDeviceOffset(string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
            return 0.0;
        lock (_gate)
            return _deviceOffsets.TryGetValue(deviceId.Trim(), out var e) ? e.Seconds : 0.0;
    }

    public double SetDeviceOffset(string? deviceId, double seconds)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
            return 0.0;

        string key = deviceId.Trim();
        double norm = NormalizeOffset(seconds);
        lock (_gate)
        {
            if (norm == 0.0)
                _deviceOffsets.Remove(key);
            else
            {
                _deviceOffsets[key] = new OffsetEntry(norm, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                Trim(_deviceOffsets, MaxDevices);
            }
            SaveUnlocked();
        }
        return norm;
    }

    public double GetAppOffset(string? appId)
    {
        if (string.IsNullOrWhiteSpace(appId))
            return 0.0;
        lock (_gate)
            return _appOffsets.TryGetValue(appId.Trim(), out var e) ? e.Seconds : 0.0;
    }

    public double SetAppOffset(string? appId, double seconds)
    {
        if (string.IsNullOrWhiteSpace(appId))
            return 0.0;

        string key = appId.Trim();
        double norm = NormalizeOffset(seconds);
        lock (_gate)
        {
            if (norm == 0.0)
                _appOffsets.Remove(key);
            else
            {
                _appOffsets[key] = new OffsetEntry(norm, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                Trim(_appOffsets, MaxApps);
            }
            SaveUnlocked();
        }
        return norm;
    }

    public double GetTrackOffset(string? trackKey)
    {
        if (string.IsNullOrWhiteSpace(trackKey))
            return 0.0;
        lock (_gate)
            return _trackOffsets.TryGetValue(trackKey.Trim(), out var e) ? e.Seconds : 0.0;
    }

    public double SetTrackOffset(string? trackKey, double seconds)
    {
        if (string.IsNullOrWhiteSpace(trackKey))
            return 0.0;

        string key = trackKey.Trim();
        double norm = NormalizeOffset(seconds);
        lock (_gate)
        {
            if (norm == 0.0)
                _trackOffsets.Remove(key);
            else
            {
                _trackOffsets[key] = new OffsetEntry(norm, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                Trim(_trackOffsets, MaxTracks);
            }
            SaveUnlocked();
        }
        return norm;
    }

    public double GetTotalOffset(string? deviceId, string? trackKey) =>
        GetTotalOffset(deviceId, null, trackKey);

    public double GetTotalOffset(string? deviceId, string? appId, string? trackKey)
    {
        lock (_gate)
        {
            double dev = (!string.IsNullOrWhiteSpace(deviceId) && _deviceOffsets.TryGetValue(deviceId.Trim(), out var d))
                ? d.Seconds
                : 0.0;
            double app = (!string.IsNullOrWhiteSpace(appId) && _appOffsets.TryGetValue(appId.Trim(), out var a))
                ? a.Seconds
                : 0.0;
            double trk = (!string.IsNullOrWhiteSpace(trackKey) && _trackOffsets.TryGetValue(trackKey.Trim(), out var t))
                ? t.Seconds
                : 0.0;
            return Math.Round(dev + app + trk, 2);
        }
    }

    public bool IsTrackDisabled(string? trackKey)
    {
        if (string.IsNullOrWhiteSpace(trackKey))
            return false;
        lock (_gate)
            return _disabledTracks.ContainsKey(trackKey.Trim());
    }

    public void SetTrackDisabled(string? trackKey, bool disabled)
    {
        if (string.IsNullOrWhiteSpace(trackKey))
            return;

        string key = trackKey.Trim();
        lock (_gate)
        {
            if (!disabled)
                _disabledTracks.Remove(key);
            else
            {
                _disabledTracks[key] = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                TrimDisabled(_disabledTracks, MaxDisabledTracks);
            }
            SaveUnlocked();
        }
    }

    private static void Trim(Dictionary<string, OffsetEntry> dict, int maxEntries)
    {
        if (dict.Count <= maxEntries)
            return;

        var victims = dict
            .OrderBy(kv => kv.Value.LastUsedUnix)
            .Take(dict.Count - maxEntries)
            .Select(kv => kv.Key)
            .ToArray();
        foreach (var v in victims)
            dict.Remove(v);
    }

    private static void TrimDisabled(Dictionary<string, long> dict, int maxEntries)
    {
        if (dict.Count <= maxEntries)
            return;

        var victims = dict
            .OrderBy(kv => kv.Value)
            .Take(dict.Count - maxEntries)
            .Select(kv => kv.Key)
            .ToArray();
        foreach (var v in victims)
            dict.Remove(v);
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_filePath))
                return;

            var json = File.ReadAllText(_filePath);
            var dto = JsonSerializer.Deserialize<PersistedState>(json);
            if (dto is null)
                return;

            lock (_gate)
            {
                if (dto.Devices is not null)
                {
                    foreach (var kv in dto.Devices)
                    {
                        double norm = NormalizeOffset(kv.Value.Seconds);
                        if (norm != 0.0)
                            _deviceOffsets[kv.Key] = kv.Value with { Seconds = norm };
                    }
                }
                if (dto.Apps is not null)
                {
                    foreach (var kv in dto.Apps)
                    {
                        double norm = NormalizeOffset(kv.Value.Seconds);
                        if (norm != 0.0)
                            _appOffsets[kv.Key] = kv.Value with { Seconds = norm };
                    }
                }
                if (dto.Tracks is not null)
                {
                    foreach (var kv in dto.Tracks)
                    {
                        double norm = NormalizeOffset(kv.Value.Seconds);
                        if (norm != 0.0)
                            _trackOffsets[kv.Key] = kv.Value with { Seconds = norm };
                    }
                }
                if (dto.DisabledTracks is not null)
                {
                    foreach (var kv in dto.DisabledTracks)
                        _disabledTracks[kv.Key] = kv.Value;
                }
            }
        }
        catch
        {
            // Start cleanly if file is corrupted or unreadable
        }
    }

    private void SaveUnlocked()
    {
        string? temp = null;
        try
        {
            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var dto = new PersistedState(
                new Dictionary<string, OffsetEntry>(_deviceOffsets, StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, OffsetEntry>(_trackOffsets, StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, long>(_disabledTracks, StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, OffsetEntry>(_appOffsets, StringComparer.OrdinalIgnoreCase));

            temp = $"{_filePath}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(dto));
            File.Move(temp, _filePath, overwrite: true);
        }
        catch
        {
            try
            {
                if (temp is not null && File.Exists(temp))
                    File.Delete(temp);
            }
            catch { }
            // Offset persistence failures must never crash lyrics playback
        }
    }

    private sealed record OffsetEntry(double Seconds, long LastUsedUnix);

    private sealed record PersistedState(
        Dictionary<string, OffsetEntry>? Devices,
        Dictionary<string, OffsetEntry>? Tracks,
        Dictionary<string, long>? DisabledTracks,
        Dictionary<string, OffsetEntry>? Apps = null);
}
