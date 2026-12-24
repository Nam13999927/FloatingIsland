using FloatingIsland.Core.Config;

namespace FloatingIsland.Core.LocalSend;

public sealed class TrustedDeviceStore
{
    private readonly AppSettings _settings;
    private readonly Action? _persistAction;
    private readonly object _gate = new();

    public event Action? DevicesChanged;

    public TrustedDeviceStore(AppSettings settings, Action? persistAction = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _persistAction = persistAction;
        MigrateLegacyEntries();
    }

    private void MigrateLegacyEntries()
    {
        lock (_gate)
        {
            _settings.TrustedDevices ??= new List<TrustedDeviceEntry>();
            _settings.TrustedFingerprints ??= new List<string>();

            var known = new HashSet<string>(
                _settings.TrustedDevices
                    .Select(d => FingerprintFormatter.Normalize(d.Fingerprint))
                    .Where(f => f.Length > 0),
                StringComparer.OrdinalIgnoreCase);

            foreach (var raw in _settings.TrustedFingerprints)
            {
                var fp = FingerprintFormatter.Normalize(raw);
                if (fp.Length == 0 || !known.Add(fp))
                    continue;

                _settings.TrustedDevices.Add(new TrustedDeviceEntry(
                    fp,
                    "Trusted device",
                    DateTimeOffset.UtcNow,
                    DeviceTrustTier.Trusted));
            }

            SyncLegacyListUnsafe();
        }
    }

    public DeviceTrustTier GetTier(string? fingerprint)
    {
        var fp = FingerprintFormatter.Normalize(fingerprint);
        if (fp.Length == 0)
            return DeviceTrustTier.Unknown;

        lock (_gate)
        {
            var entry = _settings.TrustedDevices.FirstOrDefault(
                d => string.Equals(FingerprintFormatter.Normalize(d.Fingerprint), fp, StringComparison.OrdinalIgnoreCase));
            return entry?.Tier ?? DeviceTrustTier.Unknown;
        }
    }

    public TrustedDeviceEntry? FindAliasConflict(string? alias, string? fingerprint)
    {
        var trimmedAlias = alias?.Trim() ?? string.Empty;
        if (trimmedAlias.Length == 0 || string.Equals(trimmedAlias, "Trusted device", StringComparison.OrdinalIgnoreCase))
            return null;

        var fp = FingerprintFormatter.Normalize(fingerprint);
        lock (_gate)
        {
            return _settings.TrustedDevices.FirstOrDefault(d =>
                d.Tier != DeviceTrustTier.Unknown &&
                string.Equals(d.Alias?.Trim(), trimmedAlias, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(FingerprintFormatter.Normalize(d.Fingerprint), fp, StringComparison.OrdinalIgnoreCase));
        }
    }

    public IReadOnlyList<TrustedDeviceEntry> GetAll()
    {
        lock (_gate)
        {
            return _settings.TrustedDevices
                .OrderByDescending(d => d.Tier)
                .ThenBy(d => d.Alias, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public IReadOnlyList<TrustedDeviceEntry> GetByTier(DeviceTrustTier tier)
    {
        lock (_gate)
        {
            return _settings.TrustedDevices
                .Where(d => d.Tier == tier)
                .OrderBy(d => d.Alias, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public void SetTier(string? fingerprint, string? alias, DeviceTrustTier tier)
    {
        var fp = FingerprintFormatter.Normalize(fingerprint);
        if (fp.Length == 0)
            return;

        lock (_gate)
        {
            int idx = _settings.TrustedDevices.FindIndex(
                d => string.Equals(FingerprintFormatter.Normalize(d.Fingerprint), fp, StringComparison.OrdinalIgnoreCase));

            if (tier == DeviceTrustTier.Unknown)
            {
                if (idx >= 0)
                    _settings.TrustedDevices.RemoveAt(idx);
            }
            else
            {
                var safeAlias = string.IsNullOrWhiteSpace(alias) ? "Trusted device" : alias.Trim();
                if (idx >= 0)
                {
                    var existing = _settings.TrustedDevices[idx];
                    _settings.TrustedDevices[idx] = existing with
                    {
                        Fingerprint = fp,
                        Alias = safeAlias,
                        Tier = tier
                    };
                }
                else
                {
                    _settings.TrustedDevices.Add(new TrustedDeviceEntry(
                        fp,
                        safeAlias,
                        DateTimeOffset.UtcNow,
                        tier));
                }
            }

            SyncLegacyListUnsafe();
        }

        _persistAction?.Invoke();
        DevicesChanged?.Invoke();
    }

    private void SyncLegacyListUnsafe()
    {
        _settings.TrustedFingerprints = _settings.TrustedDevices
            .Where(d => d.Tier != DeviceTrustTier.Unknown)
            .Select(d => FingerprintFormatter.Normalize(d.Fingerprint))
            .Where(f => f.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
