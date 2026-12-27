namespace FloatingIsland.Core.SystemFlyouts;

public static class BatterySnapshotNormalizer
{
    public static int KindSortOrder(BatteryDeviceKind kind) => kind switch
    {
        BatteryDeviceKind.Laptop => 0,
        BatteryDeviceKind.Headset => 1,
        BatteryDeviceKind.Mouse => 2,
        BatteryDeviceKind.Keyboard => 3,
        BatteryDeviceKind.Gamepad => 4,
        _ => 5
    };

    public static (IReadOnlyList<BatteryDeviceSnapshot> VisibleDevices, IReadOnlyList<RawBatteryDeviceReading> KnownDevices) NormalizeAndSort(
        IEnumerable<RawBatteryDeviceReading> raw,
        IReadOnlyDictionary<string, BatteryDevicePreference> prefs,
        int defaultLow,
        int defaultCritical)
    {
        var known = new List<RawBatteryDeviceReading>();
        var visible = new List<BatteryDeviceSnapshot>();

        foreach (var entry in raw)
        {
            if (string.IsNullOrWhiteSpace(entry.Key))
                continue;

            var expanded = ExpandMultiBattery(entry);
            known.AddRange(expanded);

            foreach (var item in expanded)
            {
                if (!item.IsConnected || item.Percent < 0 || item.Percent > 100)
                    continue;

                prefs.TryGetValue(item.Key, out var pref);
                if (pref is not null && (pref.IsRemoved || !pref.EffectiveShowOnIsland))
                    continue;
                var (warning, critical) = BatteryAlertTracker.ResolveThresholds(pref, defaultLow, defaultCritical);
                bool alertsEnabled = pref?.AlertsEnabled ?? true;
                bool isCharging = item.IsCharging && item.IsChargeKnown;
                bool isFull = item.IsFull;
                bool isLow = !isCharging && !isFull && item.Percent <= warning;
                bool isCritical = critical.HasValue && !isCharging && !isFull && item.Percent <= critical.Value;

                visible.Add(new BatteryDeviceSnapshot(
                    Key: item.Key,
                    Name: string.IsNullOrWhiteSpace(item.Name) ? item.Key : item.Name.Trim(),
                    Kind: item.Kind,
                    Via: item.Via ?? string.Empty,
                    Percent: item.Percent,
                    IsLive: item.IsLive,
                    IsDimmed: item.IsDimmed,
                    IsCharging: isCharging,
                    IsChargeKnown: item.IsChargeKnown,
                    IsFull: isFull,
                    IsAsleep: item.IsAsleep,
                    IsConnected: item.IsConnected,
                    Detail: item.Detail ?? string.Empty,
                    LevelText: item.LevelText ?? string.Empty,
                    State: item.State ?? string.Empty,
                    Reason: item.Reason ?? string.Empty,
                    LastReadingAtUtc: item.LastReadingAtUtc,
                    ReadingAgeSeconds: item.ReadingAgeSeconds,
                    EffectiveLowThreshold: warning,
                    EffectiveCriticalThreshold: critical,
                    IsLow: isLow,
                    IsCritical: isCritical,
                    AlertsEnabled: alertsEnabled));
            }
        }

        visible.Sort(CompareVisible);
        return (visible, known);
    }

    public static BatteryDeviceSnapshot? SelectRepresentative(IReadOnlyList<BatteryDeviceSnapshot> visible)
    {
        if (visible.Count == 0)
            return null;

        // Prefer lowest visible non-charging/non-full device currently at or below its effective warning threshold.
        BatteryDeviceSnapshot? bestLow = null;
        BatteryDeviceSnapshot? bestAny = null;

        foreach (var d in visible)
        {
            if (d.IsLow)
            {
                if (bestLow is null || d.Percent < bestLow.Percent)
                    bestLow = d;
            }

            if (bestAny is null || d.Percent < bestAny.Percent)
                bestAny = d;
        }

        return bestLow ?? bestAny;
    }

    private static IReadOnlyList<RawBatteryDeviceReading> ExpandMultiBattery(RawBatteryDeviceReading entry)
    {
        if (entry.Batteries is null || entry.Batteries.Count == 0)
            return new[] { entry };

        var buds = new List<BatteryComponentReading>();
        BatteryComponentReading? caseComp = null;

        foreach (var c in entry.Batteries)
        {
            var name = c.Name?.Trim() ?? string.Empty;
            if (name.Contains("case", StringComparison.OrdinalIgnoreCase))
            {
                caseComp = c;
            }
            else if (c.Percent >= 0 && c.Percent <= 100)
            {
                buds.Add(c);
            }
        }

        if (buds.Count == 0 && caseComp is null)
            return new[] { entry };

        var result = new List<RawBatteryDeviceReading>(2);
        if (buds.Count > 0)
        {
            int minPercent = buds.Min(b => b.Percent);
            bool anyCharging = buds.Any(b => b.IsCharging);
            bool allFull = buds.All(b => b.IsFull);
            var detailParts = buds.Select(b =>
            {
                string label = b.Name.StartsWith("L", StringComparison.OrdinalIgnoreCase) ? "L"
                    : b.Name.StartsWith("R", StringComparison.OrdinalIgnoreCase) ? "R"
                    : b.Name.Trim();
                return $"{label} {b.Percent}%";
            });
            string detail = string.Join(" · ", detailParts);

            result.Add(entry with
            {
                Percent = minPercent,
                IsCharging = anyCharging || entry.IsCharging,
                IsFull = allFull,
                Detail = string.IsNullOrWhiteSpace(detail) ? entry.Detail : detail,
                Batteries = Array.Empty<BatteryComponentReading>()
            });
        }
        else
        {
            result.Add(entry with { Batteries = Array.Empty<BatteryComponentReading>() });
        }

        if (caseComp is { Percent: >= 0 and <= 100 })
        {
            result.Add(entry with
            {
                Key = $"{entry.Key}#case",
                Name = $"{entry.Name.Trim()} Case",
                Percent = caseComp.Percent,
                IsCharging = caseComp.IsCharging,
                IsFull = caseComp.IsFull,
                Detail = string.Empty,
                Batteries = Array.Empty<BatteryComponentReading>()
            });
        }

        return result;
    }

    private static int CompareVisible(BatteryDeviceSnapshot a, BatteryDeviceSnapshot b)
    {
        int kindCmp = KindSortOrder(a.Kind).CompareTo(KindSortOrder(b.Kind));
        if (kindCmp != 0)
            return kindCmp;

        string baseA = StripCaseSuffix(a.Key);
        string baseB = StripCaseSuffix(b.Key);
        if (string.Equals(baseA, baseB, StringComparison.OrdinalIgnoreCase))
        {
            bool aIsCase = a.Key.EndsWith("#case", StringComparison.OrdinalIgnoreCase);
            bool bIsCase = b.Key.EndsWith("#case", StringComparison.OrdinalIgnoreCase);
            if (aIsCase != bIsCase)
                return aIsCase ? 1 : -1;
        }

        int nameCmp = string.Compare(StripCaseSuffixName(a.Name), StripCaseSuffixName(b.Name), StringComparison.OrdinalIgnoreCase);
        if (nameCmp != 0)
            return nameCmp;

        return string.Compare(a.Key, b.Key, StringComparison.OrdinalIgnoreCase);
    }

    private static string StripCaseSuffix(string key) =>
        key.EndsWith("#case", StringComparison.OrdinalIgnoreCase) ? key[..^5] : key;

    private static string StripCaseSuffixName(string name) =>
        name.EndsWith(" Case", StringComparison.OrdinalIgnoreCase) ? name[..^5] : name;
}
