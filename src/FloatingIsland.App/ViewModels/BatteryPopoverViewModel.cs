using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.SystemFlyouts;

namespace FloatingIsland.App.ViewModels;

public sealed partial class BatteryRingItemViewModel : ObservableObject
{
    public string Key { get; }

    [ObservableProperty] private string _name;
    [ObservableProperty] private string _percentText;
    [ObservableProperty] private int _percent;
    [ObservableProperty] private BatteryDeviceKind _kind;
    [ObservableProperty] private bool _isLow;
    [ObservableProperty] private bool _isCharging;
    [ObservableProperty] private bool _isDimmed;
    [ObservableProperty] private double _opacity;
    [ObservableProperty] private string _tooltipText;
    [ObservableProperty] private string _iconResourceKey;

    public BatteryRingItemViewModel(
        string key,
        string name,
        string percentText,
        int percent,
        BatteryDeviceKind kind,
        bool isLow,
        bool isCharging,
        bool isDimmed,
        double opacity,
        string tooltipText,
        string iconResourceKey)
    {
        Key = key;
        _name = name;
        _percentText = percentText;
        _percent = percent;
        _kind = kind;
        _isLow = isLow;
        _isCharging = isCharging;
        _isDimmed = isDimmed;
        _opacity = opacity;
        _tooltipText = tooltipText;
        _iconResourceKey = iconResourceKey;
    }

    internal void Update(
        string name,
        string percentText,
        int percent,
        BatteryDeviceKind kind,
        bool isLow,
        bool isCharging,
        bool isDimmed,
        double opacity,
        string tooltipText,
        string iconResourceKey)
    {
        Name = name;
        PercentText = percentText;
        Percent = percent;
        Kind = kind;
        IsLow = isLow;
        IsCharging = isCharging;
        IsDimmed = isDimmed;
        Opacity = opacity;
        TooltipText = tooltipText;
        IconResourceKey = iconResourceKey;
    }
}

public sealed partial class BatteryPopoverViewModel : ObservableObject
{
    [ObservableProperty] private bool _isVisible;
    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private string _connectedCountText = "0 connected";
    [ObservableProperty] private int _representativePercent = 100;
    [ObservableProperty] private bool _isAnyDeviceLow;
    [ObservableProperty] private bool _isRepresentativeCharging;
    [ObservableProperty] private bool _isAnyDeviceCharging;
    [ObservableProperty] private string _buttonTooltip = "Battery";
    [ObservableProperty] private string _buttonAutomationName = "Battery";
    [ObservableProperty] private string _footerWarningText = string.Empty;
    [ObservableProperty] private bool _hasFooterWarning;
    [ObservableProperty] private bool _hasLaptopBattery;
    [ObservableProperty] private bool _enableLowBatteryAlerts = true;
    [ObservableProperty] private bool _showLaptop = true;

    public ObservableCollection<BatteryRingItemViewModel> Devices { get; } = new();

    public event Action? OpenRequested;
    public event Action? CloseRequested;
    public event Action? OpenBatterySettingsRequested;
    public event Action? RefreshRequested;
    public event Action<bool>? LowBatteryAlertsToggled;
    public event Action<bool>? ShowLaptopToggled;

    public void UpdateDevices(IReadOnlyList<BatteryDeviceSnapshot> devices, bool hasLaptopBattery, AppSettings settings)
    {
        HasLaptopBattery = hasLaptopBattery;
        EnableLowBatteryAlerts = settings.EnableLowBatteryAlerts;
        ShowLaptop = settings.BatteryShowLaptop;

        if (!settings.EnableBatteryMonitor || devices.Count == 0)
        {
            if (Devices.Count > 0)
                Devices.Clear();
            IsVisible = false;
            IsAnyDeviceLow = false;
            IsRepresentativeCharging = false;
            IsAnyDeviceCharging = false;
            HasFooterWarning = false;
            FooterWarningText = string.Empty;
            ConnectedCountText = "0 connected";
            ButtonTooltip = "Battery";
            ButtonAutomationName = "Battery, no devices connected";
            if (IsOpen)
                ClosePopover();
            return;
        }

        var incomingKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in devices)
            incomingKeys.Add(d.Key);

        for (int i = Devices.Count - 1; i >= 0; i--)
        {
            if (!incomingKeys.Contains(Devices[i].Key))
                Devices.RemoveAt(i);
        }

        for (int i = 0; i < devices.Count; i++)
        {
            var d = devices[i];
            bool isDimmed = d.IsDimmed || !d.IsLive || d.IsAsleep || (d.IsCharging && !d.IsChargeKnown);
            bool showCharging = d.IsCharging && d.IsChargeKnown;
            string percentText = d.Percent >= 0 ? $"{d.Percent}%" : "—";
            int percent = Math.Clamp(d.Percent, 0, 100);
            double opacity = isDimmed ? 0.55 : 1.0;
            string tooltip = BuildDeviceTooltip(d, showCharging);
            string iconKey = ResolveIconKey(d.Kind);

            int existingIndex = -1;
            for (int j = 0; j < Devices.Count; j++)
            {
                if (string.Equals(Devices[j].Key, d.Key, StringComparison.OrdinalIgnoreCase))
                {
                    existingIndex = j;
                    break;
                }
            }

            if (existingIndex >= 0)
            {
                var existing = Devices[existingIndex];
                existing.Update(d.Name, percentText, percent, d.Kind, d.IsLow, showCharging, isDimmed, opacity, tooltip, iconKey);
                if (existingIndex != i)
                    Devices.Move(existingIndex, i);
            }
            else
            {
                Devices.Insert(i, new BatteryRingItemViewModel(
                    d.Key,
                    d.Name,
                    percentText,
                    percent,
                    d.Kind,
                    d.IsLow,
                    showCharging,
                    isDimmed,
                    opacity,
                    tooltip,
                    iconKey));
            }
        }

        IsVisible = true;
        ConnectedCountText = $"{devices.Count} connected";

        var rep = BatterySnapshotNormalizer.SelectRepresentative(devices);
        if (rep is not null)
        {
            RepresentativePercent = Math.Clamp(rep.Percent, 0, 100);
            var chargingDevices = devices.Where(d => d.IsCharging && d.IsChargeKnown).ToList();
            IsRepresentativeCharging = rep.IsCharging && rep.IsChargeKnown;
            IsAnyDeviceCharging = chargingDevices.Count > 0;

            var lowDevices = devices.Where(d => d.IsLow).ToList();
            IsAnyDeviceLow = lowDevices.Count > 0;

            if (lowDevices.Count == 1)
            {
                FooterWarningText = $"{lowDevices[0].Name} low ({lowDevices[0].Percent}%)";
                HasFooterWarning = true;
            }
            else if (lowDevices.Count > 1)
            {
                FooterWarningText = $"{lowDevices.Count} devices low";
                HasFooterWarning = true;
            }
            else
            {
                FooterWarningText = string.Empty;
                HasFooterWarning = false;
            }

            string statusSuffix = rep.IsFull
                ? " · Full"
                : IsRepresentativeCharging
                    ? (rep.Detail.Contains("cắm nguồn", StringComparison.OrdinalIgnoreCase) ? " · Đang cắm nguồn" : " · Charging")
                    : (!rep.IsLive || rep.IsAsleep ? FormatUpdatedSuffix(rep.LastReadingAtUtc) : string.Empty);

            string otherChargingSuffix = string.Empty;
            string spokeOtherCharging = string.Empty;
            if (!IsRepresentativeCharging && chargingDevices.Count > 0)
            {
                if (chargingDevices.Count == 1)
                {
                    var ch = chargingDevices[0];
                    otherChargingSuffix = ch.Detail.Contains("cắm nguồn", StringComparison.OrdinalIgnoreCase)
                        ? $" · {ch.Name} đang cắm nguồn"
                        : $" · {ch.Name} charging";
                    spokeOtherCharging = $", {ch.Name} charging";
                }
                else
                {
                    otherChargingSuffix = $" · {chargingDevices.Count} charging";
                    spokeOtherCharging = $", {chargingDevices.Count} devices charging";
                }
            }

            ButtonTooltip = $"Battery — {rep.Name} {rep.Percent}%{statusSuffix}{otherChargingSuffix}";

            string spokeCharging = IsRepresentativeCharging ? ", charging" : spokeOtherCharging;
            string spokeLow = IsAnyDeviceLow ? ", low battery" : string.Empty;
            ButtonAutomationName = $"Battery, {devices.Count} connected. Lowest: {rep.Name}, {rep.Percent} percent{spokeCharging}{spokeLow}";
        }
    }

    [RelayCommand]
    private void TogglePopover()
    {
        if (IsOpen)
            ClosePopover();
        else
            OpenPopover();
    }

    public void OpenPopover()
    {
        if (!IsVisible || IsOpen)
            return;
        IsOpen = true;
        OpenRequested?.Invoke();
        RefreshRequested?.Invoke();
    }

    [RelayCommand]
    public void ClosePopover()
    {
        if (!IsOpen)
            return;
        IsOpen = false;
        CloseRequested?.Invoke();
    }

    [RelayCommand]
    private void OpenBatterySettings()
    {
        ClosePopover();
        OpenBatterySettingsRequested?.Invoke();
    }

    [RelayCommand]
    private void ToggleLowAlerts()
    {
        bool next = !EnableLowBatteryAlerts;
        EnableLowBatteryAlerts = next;
        LowBatteryAlertsToggled?.Invoke(next);
    }

    [RelayCommand]
    private void ToggleShowLaptop()
    {
        bool next = !ShowLaptop;
        ShowLaptop = next;
        ShowLaptopToggled?.Invoke(next);
    }

    public static string ResolveIconKey(BatteryDeviceKind kind) => kind switch
    {
        BatteryDeviceKind.Laptop => "IconLaptop",
        BatteryDeviceKind.Headset => "IconHeadphones",
        BatteryDeviceKind.Mouse => "IconMouse",
        BatteryDeviceKind.Keyboard => "IconKeyboard",
        BatteryDeviceKind.Gamepad => "IconGamepad",
        _ => "IconBatteryDeviceGeneric"
    };

    private static string BuildDeviceTooltip(BatteryDeviceSnapshot d, bool showCharging)
    {
        var parts = new List<string> { $"{d.Name} — {d.Percent}%" };
        if (!string.IsNullOrWhiteSpace(d.Via))
            parts.Add(d.Via);
        if (!string.IsNullOrWhiteSpace(d.Detail))
            parts.Add(d.Detail);
        if (d.IsFull)
            parts.Add("Full");
        else if (showCharging && !d.Detail.Contains("cắm nguồn", StringComparison.OrdinalIgnoreCase))
            parts.Add("Charging");
        else if (d.IsAsleep)
            parts.Add("Sleeping");
        else if (!d.IsLive || d.IsDimmed)
            parts.Add("Last known");

        if (d.LastReadingAtUtc is DateTimeOffset ts)
        {
            var local = ts.ToLocalTime();
            parts.Add($"Updated {local:HH:mm}");
        }

        parts.Add($"Low alert: ≤ {d.EffectiveLowThreshold}%");
        return string.Join(" · ", parts);
    }

    private static string FormatUpdatedSuffix(DateTimeOffset? ts) =>
        ts.HasValue ? $" · Updated {ts.Value.ToLocalTime():HH:mm}" : string.Empty;
}
