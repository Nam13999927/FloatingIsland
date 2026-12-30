using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FloatingIsland.App.Controls;
using FloatingIsland.App.Services;
using FloatingIsland.Core.Agents;
using FloatingIsland.Core.Clipboard;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.LocalSend;
using FloatingIsland.Core.Notch;
using FloatingIsland.Core.Security;
using FloatingIsland.Core.SystemFlyouts;
using FloatingIsland.Core.Telegram;
using FloatingIsland.Core.Theme;
using FloatingIsland.Core.UI;
using FloatingIsland.Core.Updates;
using FloatingIsland.Platform.Media;
using FloatingIsland.Platform.SystemFlyouts;
using FloatingIsland.Platform.Windowing;
using Microsoft.Win32;

namespace FloatingIsland.App.ViewModels;

public sealed partial class ClockStyleOptionItemViewModel : ObservableObject
{
    public ClockFaceStyle Style { get; }
    public string DisplayName { get; }
    public string NarratorNameVi { get; }

    [ObservableProperty] private bool _isSelected;

    public ClockStyleOptionItemViewModel(ClockFaceStyleSpec spec)
    {
        Style = spec.Style;
        DisplayName = spec.DisplayName;
        NarratorNameVi = spec.NarratorNameVi;
    }
}

public sealed partial class ClockPresetColorOptionItemViewModel : ObservableObject
{
    public string NameVi { get; }
    public string Hex { get; }
    public Brush SwatchBrush { get; }

    [ObservableProperty] private bool _isSelected;

    public ClockPresetColorOptionItemViewModel(ClockFacePresetColor preset)
    {
        NameVi = preset.NameVi;
        Hex = preset.Hex;
        ClockFaceMath.TryParseHexColor(preset.Hex, out var color);
        var brush = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
        brush.Freeze();
        SwatchBrush = brush;
    }
}

public sealed record OpenSourceLicenseItem(string Name, string License);

public enum SettingsSection
{
    DynamicIsland,
    LocalSend,
    Clipboard,
    Capture,
    SystemFlyouts,
    Battery,
    AiAgents,
    Telegram,
    About
}

public sealed partial class BatteryDeviceRuleItemViewModel : ObservableObject
{
    private readonly Action _onChanged;
    private readonly Action<BatteryDeviceRuleItemViewModel> _onRemove;
    private bool _suppressChange;

    public string Key { get; }
    public string Name { get; }
    public BatteryDeviceKind Kind { get; }
    public string IconResourceKey => BatteryPopoverViewModel.ResolveIconKey(Kind);
    public string Via { get; }
    public bool IsOnline { get; private set; }
    public string StatusText { get; private set; }
    public bool CanRemove => !IsOnline || !string.Equals(Key, "system:laptop", StringComparison.OrdinalIgnoreCase);
    public ObservableCollection<string> LowOptions { get; } = new();
    public ObservableCollection<string> CriticalOptions { get; } = new();

    private readonly int _defaultLow;
    private int? _currentPercent;
    private bool _isCharging;
    [ObservableProperty] private bool _alertsEnabled;
    [ObservableProperty] private int? _lowThresholdPercent;
    [ObservableProperty] private int? _criticalThresholdPercent;
    [ObservableProperty] private string _selectedLowOption = string.Empty;
    [ObservableProperty] private string _selectedCriticalOption = string.Empty;

    public BatteryDeviceRuleItemViewModel(
        string key,
        string name,
        BatteryDeviceKind kind,
        string via,
        bool isOnline,
        int? currentPercent,
        bool alertsEnabled,
        int? lowThreshold,
        int? criticalThreshold,
        int defaultLow,
        Action onChanged,
        Action<BatteryDeviceRuleItemViewModel> onRemove,
        bool isCharging = false)
    {
        Key = key;
        Name = name;
        Kind = kind;
        Via = via;
        IsOnline = isOnline;
        _currentPercent = currentPercent;
        _isCharging = isCharging;
        _defaultLow = defaultLow;
        _onChanged = onChanged;
        _onRemove = onRemove;

        _suppressChange = true;
        _alertsEnabled = alertsEnabled;
        StatusText = FormatStatusText(isOnline, currentPercent, isCharging, alertsEnabled);
        _lowThresholdPercent = lowThreshold;
        RebuildLowOptions(defaultLow, lowThreshold);
        _selectedLowOption = lowThreshold.HasValue ? $"{lowThreshold.Value}%" : LowOptions[0];

        int effectiveLow = lowThreshold ?? defaultLow;
        int? clampedCrit = ClampCritical(criticalThreshold, effectiveLow);
        _criticalThresholdPercent = clampedCrit;
        RebuildCriticalOptions(effectiveLow);
        _selectedCriticalOption = clampedCrit.HasValue ? $"{clampedCrit.Value}%" : CriticalOptions[0];
        _suppressChange = false;
    }

    public void UpdateRuntimeState(bool isOnline, int? currentPercent, bool isCharging = false)
    {
        bool wasOnline = IsOnline;
        _currentPercent = currentPercent;
        _isCharging = isCharging;
        string nextStatus = FormatStatusText(isOnline, currentPercent, isCharging, AlertsEnabled);
        IsOnline = isOnline;
        if (!string.Equals(StatusText, nextStatus, StringComparison.Ordinal))
        {
            StatusText = nextStatus;
            OnPropertyChanged(nameof(StatusText));
        }
        if (wasOnline != isOnline)
        {
            OnPropertyChanged(nameof(IsOnline));
            OnPropertyChanged(nameof(CanRemove));
        }
    }

    partial void OnAlertsEnabledChanged(bool value)
    {
        string nextStatus = FormatStatusText(IsOnline, _currentPercent, _isCharging, value);
        if (!string.Equals(StatusText, nextStatus, StringComparison.Ordinal))
        {
            StatusText = nextStatus;
            OnPropertyChanged(nameof(StatusText));
        }
        if (!_suppressChange) _onChanged();
    }

    partial void OnSelectedLowOptionChanged(string value)
    {
        if (_suppressChange) return;
        _suppressChange = true;
        LowThresholdPercent = ParsePercentOption(value);
        int effectiveLow = LowThresholdPercent ?? _defaultLow;
        var clamped = ClampCritical(CriticalThresholdPercent, effectiveLow);
        CriticalThresholdPercent = clamped;
        RebuildCriticalOptions(effectiveLow);
        SelectedCriticalOption = clamped.HasValue ? $"{clamped.Value}%" : CriticalOptions[0];
        _suppressChange = false;
        _onChanged();
    }

    partial void OnSelectedCriticalOptionChanged(string value)
    {
        if (_suppressChange) return;
        int effectiveLow = LowThresholdPercent ?? _defaultLow;
        CriticalThresholdPercent = ClampCritical(ParsePercentOption(value), effectiveLow);
        _onChanged();
    }

    private void RebuildLowOptions(int defaultLow, int? currentLow)
    {
        LowOptions.Clear();
        LowOptions.Add($"Mặc định ({defaultLow}%)");
        var values = new SortedSet<int> { 5, 10, 15, 20, 25, 30, 35, 40, 45, 50 };
        if (currentLow is >= 5 and <= 50)
            values.Add(currentLow.Value);
        foreach (var v in values)
            LowOptions.Add($"{v}%");
    }

    private void RebuildCriticalOptions(int effectiveLow)
    {
        CriticalOptions.Clear();
        CriticalOptions.Add(effectiveLow <= 5 ? "Tắt (Warning = 5%)" : "Tự động / Mặc định");
        var values = new SortedSet<int> { 5, 8, 10, 12, 15, 20, 25, 30 };
        if (CriticalThresholdPercent is >= 5 and <= 49)
            values.Add(CriticalThresholdPercent.Value);
        foreach (var v in values)
        {
            if (v < effectiveLow)
                CriticalOptions.Add($"{v}%");
        }
    }

    private static int? ClampCritical(int? crit, int effectiveLow)
    {
        if (!crit.HasValue || effectiveLow <= 5)
            return null;
        return Math.Clamp(crit.Value, 5, effectiveLow - 1);
    }

    private static string FormatStatusText(bool isOnline, int? pct, bool isCharging, bool showOnIsland)
    {
        string baseText = !isOnline || !pct.HasValue
            ? "Ngoại tuyến"
            : (isCharging ? $"{pct.Value}% · Đang sạc" : $"{pct.Value}%");
        return showOnIsland ? baseText : $"{baseText} · Đã ẩn";
    }

    [RelayCommand]
    private void Remove() => _onRemove(this);

    private static int? ParsePercentOption(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || !text.EndsWith('%') || text.StartsWith("Mặc định", StringComparison.OrdinalIgnoreCase))
            return null;
        return int.TryParse(text.TrimEnd('%'), out int v) ? v : null;
    }
}

public sealed partial class CustomBatteryDriverItemViewModel : ObservableObject
{
    private readonly Func<string, bool, bool> _onSetEnabled;
    private readonly Func<string, Task<BatteryCustomDriverTestResult>> _onTest;
    private readonly Action<CustomBatteryDriverItemViewModel> _onDelete;
    private bool _suppress;

    public string FilePath { get; }
    public string Id { get; }
    public string Name { get; }
    public BatteryDeviceKind Kind { get; }
    public string IconResourceKey => BatteryPopoverViewModel.ResolveIconKey(Kind);
    public string SummaryText { get; }

    [ObservableProperty] private bool _enabled;
    [ObservableProperty] private bool _isTesting;
    [ObservableProperty] private string _testResultText = string.Empty;

    public CustomBatteryDriverItemViewModel(
        CustomBatteryDriverEntry entry,
        Func<string, bool, bool> onSetEnabled,
        Func<string, Task<BatteryCustomDriverTestResult>> onTest,
        Action<CustomBatteryDriverItemViewModel> onDelete)
    {
        FilePath = entry.FilePath;
        Id = entry.Definition.Id;
        Name = entry.Definition.Name;
        Kind = entry.Definition.Kind;
        var pids = string.Join(", ", entry.Definition.Match.Pids.Select(p => $"0x{p:X4}"));
        var modeLabel = entry.Definition.Mode == "family" ? $"family:{entry.Definition.Family}" : entry.Definition.Mode;
        SummaryText = $"0x{entry.Definition.Match.Vid:X4}:{pids} · {modeLabel}";

        _onSetEnabled = onSetEnabled;
        _onTest = onTest;
        _onDelete = onDelete;

        _suppress = true;
        _enabled = entry.Definition.Enabled;
        _suppress = false;
    }

    partial void OnEnabledChanged(bool value)
    {
        if (_suppress) return;
        _onSetEnabled(FilePath, value);
    }

    [RelayCommand]
    private async Task TestAsync()
    {
        if (IsTesting) return;
        IsTesting = true;
        TestResultText = "Đang kiểm tra…";
        try
        {
            var res = await _onTest(FilePath);
            if (res.Ok)
            {
                if (res.Asleep == true)
                    TestResultText = "OK — Thiết bị đang ngủ";
                else if (res.Percent.HasValue)
                    TestResultText = res.Charging == true ? $"OK — {res.Percent.Value}% · Đang sạc" : $"OK — {res.Percent.Value}%";
                else
                    TestResultText = "OK";
            }
            else
            {
                TestResultText = res.Error ?? "Không đọc được pin.";
            }
        }
        finally
        {
            IsTesting = false;
        }
    }

    [RelayCommand]
    private void Delete() => _onDelete(this);
}

public sealed record DeviceCandidateItem(string Fingerprint, string Alias, string DisplayLabel);

public sealed partial class SettingsViewModel : ObservableObject, IDisposable
{
    private readonly AppSettings _settings;
    private readonly SettingsStore _settingsStore;
    private readonly LocalSendServer _localSendServer;
    private readonly LocalSendDiscoveryService _discoveryService;
    private readonly PeerRegistry _peerRegistry;
    private readonly TrustedDeviceStore? _trustedDeviceStore;
    private readonly ClipboardHistoryStore? _clipboardStore;
    private readonly HookConfigManager? _hookConfigManager;
    private readonly CodexSessionWatcher? _codexWatcher;
    private readonly TelegramNotifier? _telegramNotifier;
    private readonly DpapiSecretStore? _secretStore;
    private readonly UpdateCoordinator? _updateCoordinator;
    private readonly NowTabViewModel? _nowTabVm;
    private readonly AgentSessionStore? _agentSessionStore;
    private readonly BatteryMonitorService? _batteryMonitorService;
    private readonly DispatcherTimer _visualSaveTimer;
    private bool _isLoading = true;
    private bool _initialAntigravityHookEnabled;
    private bool _antigravityHookModified;
    private bool _initialClaudeCodeHookEnabled;
    private bool _claudeCodeHookModified;
    private bool _isSyncingClockWeight;
    private bool _suppressVisualLive;

    public ObservableCollection<ClockStyleOptionItemViewModel> ClockStyleOptions { get; } =
        new(ClockFaceCatalog.Styles.Select(spec => new ClockStyleOptionItemViewModel(spec)));

    public ObservableCollection<ClockPresetColorOptionItemViewModel> ClockPresetColorOptions { get; } =
        new(ClockFaceCatalog.PresetColors.Select(preset => new ClockPresetColorOptionItemViewModel(preset)));

    public IReadOnlyList<SegmentOption> ClockMaterialOptions { get; } = new[]
    {
        new SegmentOption("Thủy tinh", ClockFaceMaterial.Glass),
        new SegmentOption("Khối", ClockFaceMaterial.Solid)
    };

    public IReadOnlyList<SegmentOption> ClockPreviewSurfaceOptions { get; } = new[]
    {
        new SegmentOption("Bình thường (36)", ClockFaceSurfaceKind.Preview36),
        new SegmentOption("Siêu mỏng (24)", ClockFaceSurfaceKind.Preview24)
    };

    public IReadOnlyList<OpenSourceLicenseItem> OpenSourceLicenseItems { get; } = new[]
    {
        new OpenSourceLicenseItem("Wireless-Device-Battery-Monitor (krisgfx9)", "GPL-3.0"),
        new OpenSourceLicenseItem("Inter", "SIL OFL 1.1"),
        new OpenSourceLicenseItem("Nunito", "SIL OFL 1.1"),
        new OpenSourceLicenseItem("Big Shoulders Stencil", "SIL OFL 1.1"),
        new OpenSourceLicenseItem("Source Serif 4 18pt", "SIL OFL 1.1"),
        new OpenSourceLicenseItem("Roboto Slab", "Apache 2.0"),
        new OpenSourceLicenseItem("JetBrains Mono", "SIL OFL 1.1"),
        new OpenSourceLicenseItem("Barlow Condensed", "SIL OFL 1.1")
    };

    public string FontLicensesSummary { get; } =
        "Wireless-Device-Battery-Monitor (GPL-3.0) · Inter (SIL OFL 1.1) · Nunito (SIL OFL 1.1) · " +
        "Big Shoulders Stencil (SIL OFL 1.1) · Source Serif 4 18pt (SIL OFL 1.1) · " +
        "Roboto Slab (Apache 2.0) · JetBrains Mono (SIL OFL 1.1) · Barlow Condensed (SIL OFL 1.1)";

    public IReadOnlyList<SegmentOption> ShapeOptions { get; } = new[]
    {
        new SegmentOption("Pill", IslandShape.Pill),
        new SegmentOption("Notch", IslandShape.Notch)
    };

    public IReadOnlyList<SegmentOption> ThemeOptions { get; } = new[]
    {
        new SegmentOption("Obsidian", IslandTheme.Obsidian),
        new SegmentOption("Midnight Glass", IslandTheme.MidnightGlass),
        new SegmentOption("Adaptive Tint", IslandTheme.AdaptiveTint),
        new SegmentOption("Liquid Glass", IslandTheme.LiquidGlass)
    };

    public IReadOnlyList<SegmentOption> LiquidGlassStyleOptions { get; } = new[]
    {
        new SegmentOption("Crystal", LiquidGlassStyle.Crystal),
        new SegmentOption("Smoky", LiquidGlassStyle.Smoky)
    };

    public sealed record HoldToHideKeyOption(HoldToHideKey Key, string Label);

    public IReadOnlyList<HoldToHideKeyOption> HoldToHideKeyOptions { get; } = new[]
    {
        new HoldToHideKeyOption(HoldToHideKey.Z, "Phím Z (Mặc định)"),
        new HoldToHideKeyOption(HoldToHideKey.LeftAlt, "Alt trái"),
        new HoldToHideKeyOption(HoldToHideKey.LeftCtrl, "Ctrl trái"),
        new HoldToHideKeyOption(HoldToHideKey.LeftShift, "Shift trái"),
        new HoldToHideKeyOption(HoldToHideKey.CapsLock, "CapsLock")
    };

    public IReadOnlyList<SegmentOption> DisplayModeOptions { get; } = new[]
    {
        new SegmentOption("Dải mỏng", NotchDisplayMode.AutoSlim),
        new SegmentOption("Luôn hiện", NotchDisplayMode.AlwaysFullPill),
        new SegmentOption("Tự ẩn", NotchDisplayMode.MakeRoom)
    };

    public IReadOnlyList<SegmentOption> ScaleModeOptions { get; } = new[]
    {
        new SegmentOption("Tự động", true),
        new SegmentOption("Tùy chỉnh", false)
    };

    public IReadOnlyList<SegmentOption> FpsOptions { get; } = new[]
    {
        new SegmentOption("30 fps", 30),
        new SegmentOption("60 fps", 60)
    };

    public IReadOnlyList<SegmentOption> RecordingQualityOptions { get; } = new[]
    {
        new SegmentOption("Nhẹ", "Compact"),
        new SegmentOption("Chuẩn", "Standard"),
        new SegmentOption("Cao", "High")
    };

    private SettingsSectionId _activeSection = SettingsSectionId.General;
    private SettingsSubPageId _activeSubPage = SettingsSubPageId.None;

    public SettingsSectionId ActiveSection
    {
        get => _activeSection;
        set => NavigateTo(value, _activeSubPage, persist: false);
    }

    public SettingsSubPageId ActiveSubPage
    {
        get => _activeSubPage;
        set => NavigateTo(_activeSection, value, persist: false);
    }

    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private bool _rememberLastSettingsSection = true;

    public ObservableCollection<SettingsSearchEntry> SearchResults { get; } = new();

    public bool IsAtRootPage => ActiveSubPage == SettingsSubPageId.None;
    public bool IsInSubPage => ActiveSubPage != SettingsSubPageId.None;
    public string WindowTitle => SettingsNavigationRouter.GetWindowTitle(ActiveSection, ActiveSubPage);
    public string ActivePageTitle => SettingsNavigationRouter.GetDisplayTitle(ActiveSection, ActiveSubPage);
    public string ActiveParentTitle => ActiveSubPage != SettingsSubPageId.None
        ? SettingsNavigationRouter.GetSectionTitle(SettingsNavigationRouter.GetParentSection(ActiveSubPage))
        : string.Empty;
    public bool HasSearchQuery => !string.IsNullOrWhiteSpace(SearchQuery);
    public bool HasNoSearchResults => HasSearchQuery && SearchResults.Count == 0;
    public string LocalSendDevicesSummaryText
    {
        get
        {
            int count = MyDevices.Count + TrustedDevices.Count;
            return count == 0 ? "Chưa có" : $"{count} thiết bị";
        }
    }
    public string TelegramStatusSummaryText => TelegramEnabled ? "Đang bật" : "Tắt";
    public string CustomDriversSummaryText => CustomBatteryDrivers.Count > 0 ? $"{CustomBatteryDrivers.Count} driver" : string.Empty;
    public bool HasCustomDriversSummary => CustomBatteryDrivers.Count > 0;

    // Live Visual Settings
    [ObservableProperty] private object _selectedIslandShape = IslandShape.Notch;
    [ObservableProperty] private object _selectedTheme = IslandTheme.Obsidian;
    [ObservableProperty] private object _selectedLiquidGlassStyle = LiquidGlassStyle.Crystal;
    [ObservableProperty] private double _liquidGlassRefraction = LiquidGlassSettingsClamp.DefaultRefraction;
    [ObservableProperty] private double _liquidGlassBlur = LiquidGlassSettingsClamp.DefaultBlur;
    [ObservableProperty] private bool _liquidGlassMorphingEnabled = true;
    [ObservableProperty] private bool _liquidGlassButtonsEnabled;
    [ObservableProperty] private string _liquidGlassFallbackReason = string.Empty;
    [ObservableProperty] private object _selectedDisplayMode = NotchDisplayMode.MakeRoom;
    [ObservableProperty] private bool _gameModeManualEnabled;
    [ObservableProperty] private bool _hideOnExclusiveFullscreen;
    [ObservableProperty] private bool _holdToHideEnabled = true;
    [ObservableProperty] private HoldToHideKey _selectedHoldToHideKey = HoldToHideKey.Z;
    [ObservableProperty] private bool _showCopyToastOnIsland;
    [ObservableProperty] private bool _lyricsSyncEnabled;
    [ObservableProperty] private bool _showLyricsOnPill;
    [ObservableProperty] private bool _enableEstimatedWordSweep = true;
    [ObservableProperty] private bool _enableMusicSpectrum;
    [ObservableProperty] private bool _use24HourClock;
    [ObservableProperty] private bool _showClockSeconds;
    [ObservableProperty] private bool _showClockDateOnPill;
    [ObservableProperty] private ClockFaceStyle _selectedClockStyle = ClockFaceStyle.Default;
    [ObservableProperty] private int _clockWeightStep;
    [ObservableProperty] private double _clockWeightSliderValue = 4.0;
    [ObservableProperty] private string _clockColorHex = ClockFaceMath.DefaultColorHex;
    [ObservableProperty] private double _clockColorShade = ClockFaceMath.DefaultShade;
    [ObservableProperty] private object _selectedClockMaterial = ClockFaceMaterial.Solid;
    [ObservableProperty] private object _selectedClockPreviewSurface = ClockFaceSurfaceKind.Preview36;
    [ObservableProperty] private string _clockPreviewTime = "12:00";
    [ObservableProperty] private string _clockPreviewDate = string.Empty;
    [ObservableProperty] private bool _isHighContrastActive;
    [ObservableProperty] private bool _isReduceTransparencyActive;
    [ObservableProperty] private double _animationSpeed;
    [ObservableProperty] private object _selectedScaleMode = true;
    [ObservableProperty] private double _islandScale = 1.0;
    [ObservableProperty] private string? _selectedMonitorDeviceName;

    public bool IsClockWeightSliderEnabled => SelectedClockStyle != ClockFaceStyle.Rails;
    public bool IsRailsClockStyleSelected => SelectedClockStyle == ClockFaceStyle.Rails;
    public ClockFaceMaterial ActiveClockMaterial => SelectedClockMaterial is ClockFaceMaterial mat ? mat : ClockFaceMaterial.Solid;
    public ClockFaceSurfaceKind ActiveClockPreviewSurface => SelectedClockPreviewSurface is ClockFaceSurfaceKind surf ? surf : ClockFaceSurfaceKind.Preview36;
    public bool IsClockPreviewUltraThin => ActiveClockPreviewSurface == ClockFaceSurfaceKind.Preview24;
    public bool ShowClockPreviewDate => ShowClockDateOnPill && !IsClockPreviewUltraThin;
    public IslandTheme ActiveIslandThemeForPreview => SelectedTheme is IslandTheme theme ? theme : IslandTheme.Obsidian;

    public bool IsCustomClockColorSelected =>
        !ClockPresetColorOptions.Any(p => string.Equals(p.Hex, ClockColorHex, StringComparison.OrdinalIgnoreCase));

    public bool IsClockColorContrastClamped
    {
        get
        {
            ClockFaceMath.ResolveEffectiveColor(
                ClockColorHex,
                ClockColorShade,
                ActiveClockMaterial,
                ActiveIslandThemeForPreview,
                out bool wasClamped);
            return wasClamped;
        }
    }

    public FontFamily ClockPreviewDateFontFamily => ClockFontRegistry.GetDateFontFamily(SelectedClockStyle);

    public FontStretch ClockPreviewDateFontStretch
    {
        get
        {
            ClockFaceStyleSpec spec = ClockFaceCatalog.Get(SelectedClockStyle);
            return spec.UsesInterDateFallback
                ? FontStretches.Normal
                : ClockFontRegistry.GetFontStretch(SelectedClockStyle);
        }
    }

    public Brush ClockPreviewDateBrush
    {
        get
        {
            if (IsHighContrastActive)
                return SystemColors.WindowTextBrush;

            ArgbColor effective = ClockFaceMath.ResolveEffectiveColor(
                ClockColorHex,
                ClockColorShade,
                ActiveClockMaterial,
                ActiveIslandThemeForPreview,
                out _);
            byte alpha = ActiveIslandThemeForPreview == IslandTheme.LiquidGlass ? (byte)0xE0 : (byte)0xB8;
            var brush = new SolidColorBrush(Color.FromArgb(alpha, effective.R, effective.G, effective.B));
            brush.Freeze();
            return brush;
        }
    }

    public bool IsManualScaleSelected => !Equals(SelectedScaleMode, true);
    public bool IsLiquidGlassSelected => Equals(SelectedTheme, IslandTheme.LiquidGlass);

    public string LiquidGlassStatusNotice
    {
        get
        {
            if (!IsLiquidGlassSelected)
                return string.Empty;

            if (!string.IsNullOrWhiteSpace(LiquidGlassFallbackReason))
                return LiquidGlassFallbackReason;

            if (!_settings.HideIslandFromCapture)
                return "Lưu ý: Khi bật Liquid Glass, đảo sẽ tự động ẩn khỏi ảnh chụp và quay màn hình để tránh lặp hình.";

            return string.Empty;
        }
    }

    public bool HasLiquidGlassStatusNotice => !string.IsNullOrWhiteSpace(LiquidGlassStatusNotice);

    public void SetLiquidGlassFallbackReason(string? reason)
    {
        LiquidGlassFallbackReason = reason ?? string.Empty;
        OnPropertyChanged(nameof(LiquidGlassStatusNotice));
        OnPropertyChanged(nameof(HasLiquidGlassStatusNotice));
    }

    public string ScaleStatusCaption
    {
        get
        {
            if (IsManualScaleSelected)
                return "Áp cố định một tỉ lệ cho cả thanh đảo thu gọn và bảng mở rộng.";

            var target = MonitorInfoHelper.GetMonitorOrPrimary(_settings.SelectedMonitorDeviceName);
            var auto = IslandScaleCalculator.ComputeAutoScales(target.Bounds.Width, target.Bounds.Height, target.DpiScale);
            return $"Đang áp dụng: Thu gọn {Math.Round(auto.CollapsedScale * 100.0):0}% · Bảng mở rộng {Math.Round(auto.PanelScale * 100.0):0}% (tự điều chỉnh theo màn hình).";
        }
    }

    public bool IsPreviewPill => Equals(SelectedIslandShape, IslandShape.Pill);

    // Lyrics per-device, per-app & per-track offsets (live bound to NowTabViewModel)
    public string CurrentOutputDeviceName
    {
        get
        {
            var raw = _nowTabVm?.CurrentDeviceName;
            return string.IsNullOrWhiteSpace(raw) ||
                   string.Equals(raw, AudioOutputDeviceMonitor.DefaultDeviceNameFallback, StringComparison.OrdinalIgnoreCase)
                ? "Thiết bị âm thanh mặc định"
                : raw;
        }
    }
    public string DeviceLyricsOffsetLabel => _nowTabVm?.CurrentDeviceOffsetLabel ?? "0.0s";
    public bool HasActiveAppForLyrics => _nowTabVm?.HasActiveAppForLyrics ?? false;
    public string CurrentAppLyricsLabel => _nowTabVm?.CurrentAppOffsetDisplayName ?? string.Empty;
    public string AppLyricsOffsetLabel => _nowTabVm?.CurrentAppOffsetLabel ?? "0.0s";
    public bool HasActiveTrackForLyrics => _nowTabVm?.HasActiveTrackForLyrics ?? false;
    public string CurrentTrackLyricsLabel => _nowTabVm?.CurrentTrackDisplayLabel ?? string.Empty;
    public string TrackLyricsOffsetLabel => _nowTabVm?.CurrentTrackOffsetLabel ?? "0.0s";
    public bool IsCurrentTrackLyricsDisabled => _nowTabVm?.IsCurrentTrackLyricsDisabled ?? false;
    public string ToggleTrackLyricsLabel => IsCurrentTrackLyricsDisabled ? "Bật lại" : "Tắt bài này";

    // LocalSend Settings
    [ObservableProperty] private string _deviceAlias = string.Empty;
    [ObservableProperty] private int _localSendPort;
    [ObservableProperty] private bool _localSendEnabled;
    [ObservableProperty] private string _localSendDownloadDir = string.Empty;
    [ObservableProperty] private bool _autoAcceptTrustedFingerprints;
    [ObservableProperty] private bool _onlyAcceptTrustedDevices;
    [ObservableProperty] private bool _autoAcceptMyDevices = true;
    [ObservableProperty] private bool _hideIncomingTransferPreview = true;
    [ObservableProperty] private DeviceCandidateItem? _selectedCandidateForMyDevice;
    [ObservableProperty] private string _selectedCandidateFingerprintFull = string.Empty;
    [ObservableProperty] private bool _hasMyDevices;
    [ObservableProperty] private bool _hasTrustedDevices;
    [ObservableProperty] private bool _hasCandidateDevices;
    [ObservableProperty] private string _serverStatusText = string.Empty;
    [ObservableProperty] private bool _isPortWarning;

    // Clipboard Settings
    [ObservableProperty] private bool _clipboardPersistToDisk;
    [ObservableProperty] private int _clipboardMaxItems;
    [ObservableProperty] private int _clipboardMaxDiskSizeMb;
    [ObservableProperty] private string _clipboardStatusText = string.Empty;

    // AI Agents & Hooks
    [ObservableProperty] private bool _antigravityHookEnabled;
    [ObservableProperty] private bool _codexHookEnabled;
    [ObservableProperty] private bool _codexSessionWatcherEnabled;
    [ObservableProperty] private bool _claudeCodeHookEnabled;
    [ObservableProperty] private string _hookStatusText = string.Empty;
    [ObservableProperty] private string _lastHookEventText = "Sự kiện hook gần nhất: Chưa nhận sự kiện nào";

    // Telegram Bot
    [ObservableProperty] private bool _telegramEnabled;
    [ObservableProperty] private string _telegramChatId = string.Empty;
    [ObservableProperty] private bool _telegramNotifyOnWorking;
    [ObservableProperty] private bool _telegramNotifyOnDone;
    [ObservableProperty] private int _telegramDebounceSeconds;
    [ObservableProperty] private bool _hasSavedTelegramToken;
    [ObservableProperty] private string _telegramTokenInput = string.Empty;
    [ObservableProperty] private string _telegramStatusText = string.Empty;

    // Stage 3: Capture & Recording
    [ObservableProperty] private string _captureSaveDir = string.Empty;
    [ObservableProperty] private bool _autoSaveScreenshotPng;
    [ObservableProperty] private bool _hideIslandFromCapture;
    [ObservableProperty] private object _selectedRecordingFps = 30;
    [ObservableProperty] private object _selectedRecordingQuality = "Standard";
    [ObservableProperty] private string _screenshotHotkey = "Ctrl+Shift+S";
    [ObservableProperty] private string _recordHotkey = "Ctrl+Shift+R";
    [ObservableProperty] private string _screenshotHotkeyStatus = string.Empty;
    [ObservableProperty] private string _recordHotkeyStatus = string.Empty;

    // Stage 3: System Flyouts & Startup
    [ObservableProperty] private bool _enableVolumeFlyout;
    [ObservableProperty] private bool _enableBrightnessFlyout;
    [ObservableProperty] private bool _enableMicPrivacyIndicator;
    [ObservableProperty] private bool _enableCameraPrivacyIndicator;
    [ObservableProperty] private bool _maskSensitivePreviewsByDefault;
    [ObservableProperty] private bool _startWithWindows;

    // Battery Monitor Settings
    [ObservableProperty] private bool _enableBatteryMonitor = true;
    [ObservableProperty] private bool _enableExternalBatteryGateway = true;
    [ObservableProperty] private bool _batteryShowLaptop = true;
    [ObservableProperty] private bool _enableLowBatteryAlerts = true;
    [ObservableProperty] private int _batteryDefaultLowThresholdPercent = 20;
    [ObservableProperty] private int _batteryDefaultCriticalThresholdPercent = 10;
    [ObservableProperty] private string _batteryHelperStatus = "Chưa khởi động";
    [ObservableProperty] private string _batteryDiagStatus = string.Empty;
    [ObservableProperty] private bool _hasBatteryLaptopHardware;
    [ObservableProperty] private bool _hasNoBatteryDeviceRules = true;
    [ObservableProperty] private int _removedBatteryDeviceCount;
    [ObservableProperty] private bool _hasRemovedBatteryDevices;
    [ObservableProperty] private string _removedBatteryDevicesText = string.Empty;
    [ObservableProperty] private bool _hasNoCustomBatteryDrivers = true;
    [ObservableProperty] private string _customDriverStatusText = string.Empty;
    public string ExternalPipeDisplayPath => $@"\\.\pipe\{_batteryMonitorService?.ExternalPipeName ?? ExternalBatteryPipeServer.DefaultPipeName}";
    public ObservableCollection<BatteryDeviceRuleItemViewModel> BatteryDeviceRules { get; } = new();
    public ObservableCollection<CustomBatteryDriverItemViewModel> CustomBatteryDrivers { get; } = new();
    private CustomBatteryDriverStore _customDriverStore = new();
    public event Action? BatterySettingsChanged;

    // Self-Update (About Page)
    [ObservableProperty] private bool _autoCheckUpdates = true;
    public ObservableCollection<ReleaseNoteLine> UpdateReleaseNotes { get; } = new();
    public string CurrentVersionDisplay => $"v{_updateCoordinator?.CurrentVersionText ?? UpdateCoordinator.ReadCurrentAppVersion().ToNormalizedString()}";
    public bool HasUpdateAvailable => _updateCoordinator?.AvailableRelease is not null;
    public bool HasUpdateBadge => _updateCoordinator?.HasUpdateBadge ?? false;
    public string AvailableVersionDisplay => _updateCoordinator?.AvailableRelease is not null ? $"v{_updateCoordinator.AvailableRelease.Version}" : string.Empty;
    public string LastUpdateCheckDisplay => FormatLastCheckTime(_updateCoordinator?.LastCheckUtc ?? _settings.LastUpdateCheckUtc);
    public bool IsCheckingUpdate => _updateCoordinator?.Status == UpdateStatusState.Checking;
    public bool IsDownloadingUpdate => _updateCoordinator?.Status == UpdateStatusState.Downloading;
    public bool IsUpdatingNow => _updateCoordinator?.IsUpdating ?? false;
    public bool CanCheckForUpdates => !IsCheckingUpdate && !IsUpdatingNow;
    public bool CanStartUpdate => HasUpdateAvailable && !IsUpdatingNow;
    public bool CanSkipUpdate => HasUpdateAvailable && !IsUpdatingNow;
    public bool RequiresUacWarning => _updateCoordinator?.RequiresUacWarning ?? false;
    public bool ShowUpdateStatusMessage => !string.IsNullOrWhiteSpace(UpdateStatusMessage);
    public bool ShowUpdateErrorMessage => !string.IsNullOrWhiteSpace(UpdateErrorMessage);
    public bool CanOpenDownloadedFolder => _updateCoordinator?.CanOpenDownloadedFolder ?? false;
    public double UpdateDownloadProgress => _updateCoordinator?.DownloadProgress ?? 0;
    public string UpdateDownloadPercentText => $"{Math.Clamp(Math.Round(UpdateDownloadProgress), 0, 100):0}%";
    public string UpdateStatusMessage => _updateCoordinator?.StatusMessage ?? string.Empty;
    public string UpdateErrorMessage => _updateCoordinator?.ErrorMessage ?? string.Empty;

    public event Action? Stage3SettingsChanged;
    public void SetHotkeyStatuses(string? screenshotError, string? recordError)
    {
        ScreenshotHotkeyStatus = screenshotError ?? string.Empty;
        RecordHotkeyStatus = recordError ?? string.Empty;
    }

    public void SyncHotkeysFromSettings(string screenshotHotkey, string recordHotkey)
    {
        ScreenshotHotkey = screenshotHotkey;
        RecordHotkey = recordHotkey;
    }

    public ObservableCollection<MonitorBounds> Monitors { get; } = new();
    public ObservableCollection<LocalSendPeer> Peers { get; } = new();
    public ObservableCollection<TrustedDeviceEntry> MyDevices { get; } = new();
    public ObservableCollection<TrustedDeviceEntry> TrustedDevices { get; } = new();
    public ObservableCollection<DeviceCandidateItem> CandidateDevices { get; } = new();

    public event Action? VisualSettingsChanged;
    public event Action? SettingsApplied;
    public event Action? ExitApplicationRequested;
    public event Action? ClearTokenBoxRequested;
    public event Action? NavigationChanged;

    public SettingsViewModel(
        AppSettings settings,
        SettingsStore settingsStore,
        LocalSendServer localSendServer,
        LocalSendDiscoveryService discoveryService,
        PeerRegistry peerRegistry,
        ClipboardHistoryStore? clipboardStore = null,
        HookConfigManager? hookConfigManager = null,
        CodexSessionWatcher? codexWatcher = null,
        TelegramNotifier? telegramNotifier = null,
        DpapiSecretStore? secretStore = null,
        UpdateCoordinator? updateCoordinator = null,
        TrustedDeviceStore? trustedDeviceStore = null,
        NowTabViewModel? nowTabVm = null,
        AgentSessionStore? agentSessionStore = null,
        BatteryMonitorService? batteryMonitorService = null)
    {
        _settings = settings;
        _settingsStore = settingsStore;
        _localSendServer = localSendServer;
        _discoveryService = discoveryService;
        _peerRegistry = peerRegistry;
        _trustedDeviceStore = trustedDeviceStore;
        _clipboardStore = clipboardStore;
        _hookConfigManager = hookConfigManager;
        _codexWatcher = codexWatcher;
        _telegramNotifier = telegramNotifier;
        _secretStore = secretStore;
        _updateCoordinator = updateCoordinator;
        _nowTabVm = nowTabVm;
        _agentSessionStore = agentSessionStore;
        _batteryMonitorService = batteryMonitorService;

        if (_batteryMonitorService is not null)
        {
            _batteryMonitorService.DevicesChanged += OnBatteryServiceChanged;
            _batteryMonitorService.HelperStatusChanged += HandleBatteryHelperStatusChanged;
        }

        if (_nowTabVm is not null)
            _nowTabVm.LyricsTimingSettingsChanged += OnLyricsTimingSettingsChanged;
        if (_agentSessionStore is not null)
            _agentSessionStore.LastHookEventChanged += OnLastHookEventChanged;

        _peerRegistry.PeersChanged += OnPeersChanged;
        if (_trustedDeviceStore is not null)
            _trustedDeviceStore.DevicesChanged += OnTrustedDevicesChanged;

        if (_updateCoordinator is not null)
        {
            _updateCoordinator.StateChanged += OnUpdateStateChanged;
            RefreshUpdateReleaseNotes();
        }

        _visualSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _visualSaveTimer.Tick += (_, _) =>
        {
            _visualSaveTimer.Stop();
            _settingsStore.Save(_settings);
        };

        LoadFromSettings();
        RefreshMonitorsAndPeers();
        RefreshServerStatus();
        RefreshHookStatus();
        RefreshLastHookEvent();
        _isLoading = false;
    }

    private void LoadFromSettings()
    {
        SelectedIslandShape = _settings.IslandShape;
        SelectedTheme = _settings.Theme;
        SelectedLiquidGlassStyle = _settings.LiquidGlassStyle;
        LiquidGlassRefraction = LiquidGlassSettingsClamp.ClampUnit(_settings.LiquidGlassRefraction, LiquidGlassSettingsClamp.DefaultRefraction);
        LiquidGlassBlur = LiquidGlassSettingsClamp.ClampUnit(_settings.LiquidGlassBlur, LiquidGlassSettingsClamp.DefaultBlur);
        LiquidGlassMorphingEnabled = _settings.LiquidGlassMorphingEnabled;
        LiquidGlassButtonsEnabled = _settings.LiquidGlassButtonsEnabled;
        SelectedDisplayMode = _settings.DisplayMode;
        GameModeManualEnabled = _settings.GameModeManualEnabled;
        HideOnExclusiveFullscreen = _settings.HideOnExclusiveFullscreen;
        HoldToHideEnabled = _settings.HoldToHideEnabled;
        SelectedHoldToHideKey = _settings.HoldToHideKey;
        ShowCopyToastOnIsland = _settings.ShowCopyToastOnIsland;
        LyricsSyncEnabled = _settings.LyricsSyncEnabled;
        ShowLyricsOnPill = _settings.ShowLyricsOnPill;
        EnableEstimatedWordSweep = _settings.EnableEstimatedWordSweep;
        EnableMusicSpectrum = _settings.EnableMusicSpectrum;
        Use24HourClock = _settings.Use24HourClock;
        ShowClockSeconds = _settings.ShowClockSeconds;
        ShowClockDateOnPill = _settings.ShowClockDateOnPill;
        ClockFaceSettingsClamp.Normalize(_settings);
        SelectedClockStyle = _settings.ClockStyle;
        ClockWeightStep = _settings.ClockWeightStep;
        SyncClockWeightSliderFromStep();
        ClockColorHex = _settings.ClockColorHex;
        ClockColorShade = _settings.ClockColorShade;
        SelectedClockMaterial = _settings.ClockMaterial;
        SyncClockStyleSelectionStates();
        SyncClockPresetSelectionStates();
        SyncAccessibilityState();
        RefreshClockPreviewTime();
        AnimationSpeed = _settings.AnimationSpeed;
        SelectedScaleMode = _settings.AutoIslandScale;
        IslandScale = Math.Clamp(_settings.IslandScale, IslandScaleCalculator.MinScale, IslandScaleCalculator.MaxScale);
        SelectedMonitorDeviceName = string.IsNullOrWhiteSpace(_settings.SelectedMonitorDeviceName)
            ? MonitorInfoHelper.AutoPrimaryDeviceName
            : _settings.SelectedMonitorDeviceName;

        DeviceAlias = _settings.DeviceAlias;
        LocalSendPort = _settings.LocalSendPort;
        LocalSendEnabled = _settings.LocalSendEnabled;
        LocalSendDownloadDir = _settings.LocalSendDownloadDir;
        AutoAcceptTrustedFingerprints = _settings.AutoAcceptTrustedFingerprints;
        OnlyAcceptTrustedDevices = _settings.OnlyAcceptTrustedDevices;
        AutoAcceptMyDevices = _settings.AutoAcceptMyDevices;
        HideIncomingTransferPreview = _settings.HideIncomingTransferPreview;

        ClipboardPersistToDisk = _settings.ClipboardPersistToDisk;
        ClipboardMaxItems = _settings.ClipboardMaxItems;
        ClipboardMaxDiskSizeMb = _settings.ClipboardMaxDiskSizeMb;

        AntigravityHookEnabled = _hookConfigManager?.IsAntigravityHookInstalled() ?? _settings.AntigravityHookEnabled;
        _initialAntigravityHookEnabled = AntigravityHookEnabled;
        _antigravityHookModified = false;
        CodexHookEnabled = _hookConfigManager?.IsCodexHookInstalled() ?? _settings.CodexHookEnabled;
        CodexSessionWatcherEnabled = _settings.CodexSessionWatcherEnabled;
        ClaudeCodeHookEnabled = _hookConfigManager?.IsClaudeCodeHookInstalled() ?? _settings.ClaudeCodeHookEnabled;
        _initialClaudeCodeHookEnabled = ClaudeCodeHookEnabled;
        _claudeCodeHookModified = false;

        TelegramEnabled = _settings.TelegramEnabled;
        TelegramChatId = _settings.TelegramChatId;
        TelegramNotifyOnWorking = _settings.TelegramNotifyOnWorking;
        TelegramNotifyOnDone = _settings.TelegramNotifyOnDone;
        TelegramDebounceSeconds = _settings.TelegramDebounceSeconds;
        HasSavedTelegramToken = !string.IsNullOrWhiteSpace(_settings.TelegramBotTokenProtected);

        CaptureSaveDir = _settings.CaptureSaveDir;
        AutoSaveScreenshotPng = _settings.AutoSaveScreenshotPng;
        HideIslandFromCapture = _settings.HideIslandFromCapture;
        SelectedRecordingFps = _settings.RecordingFps >= 60 ? 60 : 30;
        SelectedRecordingQuality = _settings.RecordingQuality is "Compact" or "High" ? _settings.RecordingQuality : "Standard";
        ScreenshotHotkey = _settings.ScreenshotHotkey;
        RecordHotkey = _settings.RecordHotkey;

        EnableVolumeFlyout = _settings.EnableVolumeFlyout;
        EnableBrightnessFlyout = _settings.EnableBrightnessFlyout;
        EnableMicPrivacyIndicator = _settings.EnableMicPrivacyIndicator;
        EnableCameraPrivacyIndicator = _settings.EnableCameraPrivacyIndicator;
        MaskSensitivePreviewsByDefault = _settings.MaskSensitivePreviewsByDefault;
        EnableBatteryMonitor = _settings.EnableBatteryMonitor;
        EnableExternalBatteryGateway = _settings.EnableExternalBatteryGateway;
        BatteryShowLaptop = _settings.BatteryShowLaptop;
        EnableLowBatteryAlerts = _settings.EnableLowBatteryAlerts;
        BatteryDefaultLowThresholdPercent = Math.Clamp(_settings.BatteryDefaultLowThresholdPercent, 5, 50);
        BatteryDefaultCriticalThresholdPercent = Math.Clamp(_settings.BatteryDefaultCriticalThresholdPercent, 5, 30);
        HasBatteryLaptopHardware = _batteryMonitorService?.HasLaptopBattery ?? false;
        BatteryHelperStatus = _batteryMonitorService?.HelperStatus ?? "Không khả dụng";
        RebuildBatteryDeviceRules();
        RefreshCustomDrivers();
        StartWithWindows = WindowsStartupService.IsEnabled();
        _settings.StartWithWindows = StartWithWindows;
        AutoCheckUpdates = _settings.AutoCheckUpdates;

        RememberLastSettingsSection = _settings.RememberLastSettingsSection;
        var initial = SettingsNavigationRouter.ResolveInitialDestination(
            _settings.RememberLastSettingsSection,
            _settings.LastSettingsSection,
            null);
        _activeSection = initial.Section;
        _activeSubPage = initial.SubPage;
        NotifyNavigationProperties();
    }

    private void NotifyNavigationProperties()
    {
        OnPropertyChanged(nameof(IsAtRootPage));
        OnPropertyChanged(nameof(IsInSubPage));
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(ActivePageTitle));
        OnPropertyChanged(nameof(ActiveParentTitle));
    }

    private void NavigateTo(SettingsSectionId section, SettingsSubPageId subPage, bool persist)
    {
        bool sectionChanged = _activeSection != section;
        bool subPageChanged = _activeSubPage != subPage;
        if (!sectionChanged && !subPageChanged)
            return;

        _activeSection = section;
        _activeSubPage = subPage;

        if (sectionChanged)
            OnPropertyChanged(nameof(ActiveSection));
        if (subPageChanged)
            OnPropertyChanged(nameof(ActiveSubPage));
        NotifyNavigationProperties();

        if (persist && !_isLoading && _settings.RememberLastSettingsSection)
        {
            var nextKey = section.ToString();
            if (!string.Equals(_settings.LastSettingsSection, nextKey, StringComparison.Ordinal))
            {
                _settings.LastSettingsSection = nextKey;
                try { _settingsStore.Save(_settings); } catch { }
            }
        }

        NavigationChanged?.Invoke();
    }

    partial void OnRememberLastSettingsSectionChanged(bool value)
    {
        if (_isLoading) return;
        _settings.RememberLastSettingsSection = value;
        if (value)
            _settings.LastSettingsSection = ActiveSection.ToString();
        try { _settingsStore.Save(_settings); } catch { }
    }

    partial void OnSearchQueryChanged(string value)
    {
        SearchResults.Clear();
        if (!string.IsNullOrWhiteSpace(value))
        {
            foreach (var match in SettingsSearchIndex.Search(value))
                SearchResults.Add(match);
        }
        OnPropertyChanged(nameof(HasSearchQuery));
        OnPropertyChanged(nameof(HasNoSearchResults));
    }

    partial void OnTelegramEnabledChanged(bool value) => OnPropertyChanged(nameof(TelegramStatusSummaryText));

    public void ApplyDeepLink(SettingsSection legacySection)
    {
        var dest = SettingsNavigationRouter.ResolveDeepLink(legacySection.ToString());
        if (!string.IsNullOrEmpty(SearchQuery))
            SearchQuery = string.Empty;
        NavigateTo(dest.Section, dest.SubPage, persist: false);
    }

    partial void OnSelectedIslandShapeChanged(object value)
    {
        OnPropertyChanged(nameof(IsPreviewPill));
        ApplyVisualLive();
    }

    partial void OnAntigravityHookEnabledChanged(bool value)
    {
        if (!_isLoading)
            _antigravityHookModified = true;
    }

    partial void OnClaudeCodeHookEnabledChanged(bool value)
    {
        if (!_isLoading)
            _claudeCodeHookModified = true;
    }

    partial void OnSelectedThemeChanged(object value)
    {
        OnPropertyChanged(nameof(IsLiquidGlassSelected));
        OnPropertyChanged(nameof(LiquidGlassStatusNotice));
        OnPropertyChanged(nameof(HasLiquidGlassStatusNotice));
        OnPropertyChanged(nameof(ActiveIslandThemeForPreview));
        OnPropertyChanged(nameof(IsClockColorContrastClamped));
        OnPropertyChanged(nameof(ClockPreviewDateBrush));
        ApplyVisualLive();
    }
    partial void OnSelectedLiquidGlassStyleChanged(object value) => ApplyVisualLive();
    partial void OnLiquidGlassRefractionChanged(double value) => ApplyVisualLive();
    partial void OnLiquidGlassBlurChanged(double value) => ApplyVisualLive();
    partial void OnLiquidGlassMorphingEnabledChanged(bool value) => ApplyVisualLive();
    partial void OnLiquidGlassButtonsEnabledChanged(bool value) => ApplyVisualLive();
    partial void OnLiquidGlassFallbackReasonChanged(string value)
    {
        OnPropertyChanged(nameof(LiquidGlassStatusNotice));
        OnPropertyChanged(nameof(HasLiquidGlassStatusNotice));
    }
    partial void OnSelectedDisplayModeChanged(object value) => ApplyVisualLive();
    partial void OnGameModeManualEnabledChanged(bool value) => ApplyVisualLive();
    partial void OnHideOnExclusiveFullscreenChanged(bool value) => ApplyVisualLive();
    partial void OnHoldToHideEnabledChanged(bool value) => ApplyVisualLive();
    partial void OnSelectedHoldToHideKeyChanged(HoldToHideKey value) => ApplyVisualLive();
    partial void OnShowCopyToastOnIslandChanged(bool value) => ApplyVisualLive();
    partial void OnLyricsSyncEnabledChanged(bool value) => ApplyVisualLive();
    partial void OnShowLyricsOnPillChanged(bool value) => ApplyVisualLive();
    partial void OnEnableEstimatedWordSweepChanged(bool value) => ApplyVisualLive();
    partial void OnEnableMusicSpectrumChanged(bool value) => ApplyVisualLive();
    partial void OnUse24HourClockChanged(bool value)
    {
        RefreshClockPreviewTime();
        ApplyVisualLive();
    }
    partial void OnShowClockSecondsChanged(bool value)
    {
        RefreshClockPreviewTime();
        ApplyVisualLive();
    }
    partial void OnShowClockDateOnPillChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowClockPreviewDate));
        ApplyVisualLive();
    }

    partial void OnSelectedClockStyleChanged(ClockFaceStyle value)
    {
        SyncClockStyleSelectionStates();
        if (!_isLoading)
        {
            _isSyncingClockWeight = true;
            try
            {
                ClockWeightStep = 0;
            }
            finally
            {
                _isSyncingClockWeight = false;
            }
        }
        SyncClockWeightSliderFromStep();
        OnPropertyChanged(nameof(IsClockWeightSliderEnabled));
        OnPropertyChanged(nameof(IsRailsClockStyleSelected));
        OnPropertyChanged(nameof(ClockPreviewDateFontFamily));
        OnPropertyChanged(nameof(ClockPreviewDateFontStretch));
        ApplyVisualLive();
    }

    partial void OnClockWeightStepChanged(int value)
    {
        if (_isSyncingClockWeight)
            return;

        SyncClockWeightSliderFromStep();
        if (!_isLoading)
            ApplyVisualLive();
    }

    partial void OnClockWeightSliderValueChanged(double value)
    {
        if (_isLoading || _isSyncingClockWeight || SelectedClockStyle == ClockFaceStyle.Rails)
            return;

        var spec = ClockFaceCatalog.Get(SelectedClockStyle);
        int step = Math.Clamp((int)Math.Round(value), 1, spec.StaticWeights.Length);
        _isSyncingClockWeight = true;
        try
        {
            ClockWeightSliderValue = step;
            ClockWeightStep = step;
        }
        finally
        {
            _isSyncingClockWeight = false;
        }

        ApplyVisualLive();
    }

    partial void OnClockColorHexChanged(string value)
    {
        SyncClockPresetSelectionStates();
        OnPropertyChanged(nameof(IsCustomClockColorSelected));
        OnPropertyChanged(nameof(IsClockColorContrastClamped));
        OnPropertyChanged(nameof(ClockPreviewDateBrush));
        ApplyVisualLive();
    }

    partial void OnClockColorShadeChanged(double value)
    {
        OnPropertyChanged(nameof(IsClockColorContrastClamped));
        OnPropertyChanged(nameof(ClockPreviewDateBrush));
        ApplyVisualLive();
    }

    partial void OnSelectedClockMaterialChanged(object value)
    {
        OnPropertyChanged(nameof(ActiveClockMaterial));
        OnPropertyChanged(nameof(IsClockColorContrastClamped));
        OnPropertyChanged(nameof(ClockPreviewDateBrush));
        ApplyVisualLive(saveImmediately: !_isLoading);
    }

    partial void OnSelectedClockPreviewSurfaceChanged(object value)
    {
        OnPropertyChanged(nameof(ActiveClockPreviewSurface));
        OnPropertyChanged(nameof(IsClockPreviewUltraThin));
        OnPropertyChanged(nameof(ShowClockPreviewDate));
    }

    partial void OnIsHighContrastActiveChanged(bool value) => OnPropertyChanged(nameof(ClockPreviewDateBrush));
    partial void OnAnimationSpeedChanged(double value) => ApplyVisualLive();
    partial void OnSelectedScaleModeChanged(object value)
    {
        OnPropertyChanged(nameof(IsManualScaleSelected));
        OnPropertyChanged(nameof(ScaleStatusCaption));
        ApplyVisualLive();
    }
    partial void OnIslandScaleChanged(double value) => ApplyVisualLive();
    partial void OnSelectedMonitorDeviceNameChanged(string? value)
    {
        ApplyVisualLive();
        OnPropertyChanged(nameof(ScaleStatusCaption));
    }
    partial void OnStartWithWindowsChanged(bool value)
    {
        if (_isLoading) return;
        _settings.StartWithWindows = value;
        WindowsStartupService.SetEnabled(value);
        _settingsStore.Save(_settings);
    }
    partial void OnHideIslandFromCaptureChanged(bool value)
    {
        ApplyStage3Live();
        OnPropertyChanged(nameof(LiquidGlassStatusNotice));
        OnPropertyChanged(nameof(HasLiquidGlassStatusNotice));
    }
    partial void OnAutoSaveScreenshotPngChanged(bool value) => ApplyStage3Live();
    partial void OnSelectedRecordingFpsChanged(object value) => ApplyStage3Live();
    partial void OnSelectedRecordingQualityChanged(object value) => ApplyStage3Live();
    partial void OnEnableVolumeFlyoutChanged(bool value) => ApplyStage3Live();
    partial void OnEnableBrightnessFlyoutChanged(bool value) => ApplyStage3Live();
    partial void OnEnableMicPrivacyIndicatorChanged(bool value) => ApplyStage3Live();
    partial void OnEnableCameraPrivacyIndicatorChanged(bool value) => ApplyStage3Live();
    partial void OnMaskSensitivePreviewsByDefaultChanged(bool value) => ApplyStage3Live();
    partial void OnEnableBatteryMonitorChanged(bool value) => ApplyBatteryLive();
    partial void OnEnableExternalBatteryGatewayChanged(bool value) => ApplyBatteryLive();
    partial void OnBatteryShowLaptopChanged(bool value) => ApplyBatteryLive();
    partial void OnEnableLowBatteryAlertsChanged(bool value) => ApplyBatteryLive();
    partial void OnBatteryDefaultLowThresholdPercentChanged(int value)
    {
        if (_isLoading) return;
        int clampedLow = Math.Clamp(value, 5, 50);
        if (clampedLow != value)
        {
            BatteryDefaultLowThresholdPercent = clampedLow;
            return;
        }
        if (BatteryDefaultCriticalThresholdPercent >= clampedLow)
            BatteryDefaultCriticalThresholdPercent = Math.Max(5, clampedLow - 1);
        ApplyBatteryLive();
        RebuildBatteryDeviceRules(forceRecreate: true);
    }
    partial void OnBatteryDefaultCriticalThresholdPercentChanged(int value)
    {
        if (_isLoading) return;
        int maxCrit = Math.Max(5, Math.Min(30, BatteryDefaultLowThresholdPercent - 1));
        int clamped = Math.Clamp(value, 5, maxCrit);
        if (clamped != value)
        {
            BatteryDefaultCriticalThresholdPercent = clamped;
            return;
        }
        ApplyBatteryLive();
    }

    private void ApplyBatteryLive()
    {
        if (_isLoading) return;
        _settings.EnableBatteryMonitor = EnableBatteryMonitor;
        _settings.EnableExternalBatteryGateway = EnableExternalBatteryGateway;
        _settings.BatteryShowLaptop = BatteryShowLaptop;
        _settings.EnableLowBatteryAlerts = EnableLowBatteryAlerts;
        _settings.BatteryDefaultLowThresholdPercent = Math.Clamp(BatteryDefaultLowThresholdPercent, 5, 50);
        _settings.BatteryDefaultCriticalThresholdPercent = Math.Clamp(BatteryDefaultCriticalThresholdPercent, 5, 30);
        _batteryMonitorService?.UpdateSettings(_settings);
        BatterySettingsChanged?.Invoke();
        _visualSaveTimer.Stop();
        _visualSaveTimer.Start();
    }

    private void OnBatteryServiceChanged()
    {
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            HasBatteryLaptopHardware = _batteryMonitorService?.HasLaptopBattery ?? false;
            RebuildBatteryDeviceRules();
        });
    }

    private void HandleBatteryHelperStatusChanged(string status)
    {
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => BatteryHelperStatus = status);
    }

    private void RebuildBatteryDeviceRules(bool forceRecreate = false)
    {
        var prefMap = _settings.BatteryDevicePreferences
            .Where(p => !string.IsNullOrWhiteSpace(p.Key))
            .GroupBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var known = _batteryMonitorService?.KnownDevices ?? Array.Empty<RawBatteryDeviceReading>();

        var desired = new List<(string Key, string Name, BatteryDeviceKind Kind, string Via, bool IsOnline, int? Pct, bool IsCharging, BatteryDevicePreference? Pref)>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var k in known)
        {
            if (string.IsNullOrWhiteSpace(k.Key) || !seenKeys.Add(k.Key))
                continue;
            prefMap.TryGetValue(k.Key, out var pref);
            if (pref is not null && pref.IsRemoved)
                continue;
            bool isOnline = k.IsConnected && k.Percent is >= 0 and <= 100;
            int? pct = isOnline ? k.Percent : null;
            bool isCharging = isOnline && k.IsCharging && k.IsChargeKnown;
            desired.Add((k.Key, k.Name, k.Kind, k.Via, isOnline, pct, isCharging, pref));
        }

        foreach (var pref in prefMap.Values)
        {
            if (pref.IsRemoved || !seenKeys.Add(pref.Key))
                continue;
            desired.Add((pref.Key, string.IsNullOrWhiteSpace(pref.LastKnownName) ? pref.Key : pref.LastKnownName, pref.Kind, pref.Via, false, null, false, pref));
        }

        UpdateRemovedBatterySummary(prefMap.Values);

        if (forceRecreate)
        {
            BatteryDeviceRules.Clear();
            foreach (var d in desired)
                AddRuleItem(d.Key, d.Name, d.Kind, d.Via, d.IsOnline, d.Pct, d.IsCharging, d.Pref);
            HasNoBatteryDeviceRules = BatteryDeviceRules.Count == 0;
            return;
        }

        // Update existing entries in place to keep open ComboBox dropdowns intact during periodic polls.
        var existingByKey = BatteryDeviceRules
            .GroupBy(r => r.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var desiredKeys = new HashSet<string>(desired.Select(d => d.Key), StringComparer.OrdinalIgnoreCase);
        for (int i = BatteryDeviceRules.Count - 1; i >= 0; i--)
        {
            if (!desiredKeys.Contains(BatteryDeviceRules[i].Key))
                BatteryDeviceRules.RemoveAt(i);
        }

        foreach (var d in desired)
        {
            if (existingByKey.TryGetValue(d.Key, out var existing))
                existing.UpdateRuntimeState(d.IsOnline, d.Pct, d.IsCharging);
            else
                AddRuleItem(d.Key, d.Name, d.Kind, d.Via, d.IsOnline, d.Pct, d.IsCharging, d.Pref);
        }

        HasNoBatteryDeviceRules = BatteryDeviceRules.Count == 0;
    }

    private void UpdateRemovedBatterySummary(IEnumerable<BatteryDevicePreference> prefs)
    {
        int removedCount = prefs.Count(p => p.IsRemoved);
        RemovedBatteryDeviceCount = removedCount;
        HasRemovedBatteryDevices = removedCount > 0;
        RemovedBatteryDevicesText = removedCount > 0
            ? $"Đã xóa {removedCount} thiết bị khỏi danh sách."
            : string.Empty;
    }

    private void AddRuleItem(string key, string name, BatteryDeviceKind kind, string via, bool isOnline, int? pct, bool isCharging, BatteryDevicePreference? pref)
    {
        BatteryDeviceRules.Add(new BatteryDeviceRuleItemViewModel(
            key, name, kind, via, isOnline, pct,
            alertsEnabled: pref?.EffectiveShowOnIsland ?? true,
            lowThreshold: pref?.LowThresholdPercent,
            criticalThreshold: pref?.CriticalThresholdPercent,
            defaultLow: BatteryDefaultLowThresholdPercent,
            onChanged: SaveBatteryDeviceRulePreferences,
            onRemove: RemoveBatteryRule,
            isCharging: isCharging));
    }

    private void SaveBatteryDeviceRulePreferences()
    {
        var map = _settings.BatteryDevicePreferences
            .Where(p => !string.IsNullOrWhiteSpace(p.Key))
            .GroupBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var item in BatteryDeviceRules)
        {
            bool isDefault = item.AlertsEnabled && item.LowThresholdPercent is null && item.CriticalThresholdPercent is null;
            if (isDefault && !map.ContainsKey(item.Key))
                continue;

            map[item.Key] = new BatteryDevicePreference
            {
                Key = item.Key,
                LastKnownName = item.Name,
                Kind = item.Kind,
                Via = item.Via,
                AlertsEnabled = item.AlertsEnabled,
                ShowOnIsland = item.AlertsEnabled,
                IsRemoved = false,
                LowThresholdPercent = item.LowThresholdPercent,
                CriticalThresholdPercent = item.CriticalThresholdPercent
            };
        }

        _settings.BatteryDevicePreferences = map.Values.ToList();
        _batteryMonitorService?.UpdateSettings(_settings);
        BatterySettingsChanged?.Invoke();
        _visualSaveTimer.Stop();
        _visualSaveTimer.Start();
    }

    private void RemoveBatteryRule(BatteryDeviceRuleItemViewModel item)
    {
        bool isKnownByRuntime = _batteryMonitorService?.KnownDevices
            .Any(k => string.Equals(k.Key, item.Key, StringComparison.OrdinalIgnoreCase)) ?? false;

        _batteryMonitorService?.RemoveExternalDevice(item.Key);

        // Replace with a new list reference instead of mutating in place while BatteryMonitorService reads it.
        var map = _settings.BatteryDevicePreferences
            .Where(p => !string.IsNullOrWhiteSpace(p.Key))
            .GroupBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        if (!isKnownByRuntime)
        {
            map.Remove(item.Key);
        }
        else
        {
            map[item.Key] = new BatteryDevicePreference
            {
                Key = item.Key,
                LastKnownName = item.Name,
                Kind = item.Kind,
                Via = item.Via,
                AlertsEnabled = false,
                ShowOnIsland = false,
                IsRemoved = true,
                LowThresholdPercent = item.LowThresholdPercent,
                CriticalThresholdPercent = item.CriticalThresholdPercent
            };
        }

        _settings.BatteryDevicePreferences = map.Values.ToList();
        BatteryDeviceRules.Remove(item);
        HasNoBatteryDeviceRules = BatteryDeviceRules.Count == 0;
        UpdateRemovedBatterySummary(_settings.BatteryDevicePreferences);
        _batteryMonitorService?.UpdateSettings(_settings);
        BatterySettingsChanged?.Invoke();
        _visualSaveTimer.Stop();
        _visualSaveTimer.Start();
    }

    [RelayCommand]
    private void RestoreRemovedBatteryDevices()
    {
        var updated = new List<BatteryDevicePreference>(_settings.BatteryDevicePreferences.Count);
        foreach (var p in _settings.BatteryDevicePreferences)
        {
            if (!p.IsRemoved)
            {
                updated.Add(p);
                continue;
            }

            if (p.LowThresholdPercent.HasValue || p.CriticalThresholdPercent.HasValue)
            {
                updated.Add(new BatteryDevicePreference
                {
                    Key = p.Key,
                    LastKnownName = p.LastKnownName,
                    Kind = p.Kind,
                    Via = p.Via,
                    AlertsEnabled = true,
                    ShowOnIsland = true,
                    IsRemoved = false,
                    LowThresholdPercent = p.LowThresholdPercent,
                    CriticalThresholdPercent = p.CriticalThresholdPercent
                });
            }
        }

        _settings.BatteryDevicePreferences = updated;
        _batteryMonitorService?.UpdateSettings(_settings);
        BatterySettingsChanged?.Invoke();
        RebuildBatteryDeviceRules();
        _visualSaveTimer.Stop();
        _visualSaveTimer.Start();
    }

    public void AttachCustomBatteryDriverStore(CustomBatteryDriverStore store)
    {
        _customDriverStore = store;
        RefreshCustomDrivers();
    }

    public void RefreshCustomDrivers()
    {
        CustomBatteryDrivers.Clear();
        foreach (var entry in _customDriverStore.ListDrivers())
        {
            CustomBatteryDrivers.Add(new CustomBatteryDriverItemViewModel(
                entry,
                onSetEnabled: (path, enabled) =>
                {
                    bool ok = _customDriverStore.SetEnabled(path, enabled);
                    if (ok)
                    {
                        _ = _batteryMonitorService?.ReloadCustomDriversAsync();
                        CustomDriverStatusText = enabled ? "Đã bật driver tùy chỉnh." : "Đã tắt driver tùy chỉnh.";
                    }
                    return ok;
                },
                onTest: path => _batteryMonitorService is not null
                    ? _batteryMonitorService.TestCustomDriverAsync(path)
                    : Task.FromResult(new BatteryCustomDriverTestResult(false, 0, null, null, null, null, "Dịch vụ pin chưa sẵn sàng.")),
                onDelete: item =>
                {
                    if (_customDriverStore.Delete(item.FilePath))
                    {
                        CustomBatteryDrivers.Remove(item);
                        HasNoCustomBatteryDrivers = CustomBatteryDrivers.Count == 0;
                        OnPropertyChanged(nameof(CustomDriversSummaryText));
                        OnPropertyChanged(nameof(HasCustomDriversSummary));
                        _ = _batteryMonitorService?.ReloadCustomDriversAsync();
                        CustomDriverStatusText = $"Đã xóa driver '{item.Name}'.";
                    }
                }));
        }
        HasNoCustomBatteryDrivers = CustomBatteryDrivers.Count == 0;
        OnPropertyChanged(nameof(CustomDriversSummaryText));
        OnPropertyChanged(nameof(HasCustomDriversSummary));
    }

    public bool ImportCustomDriverFromPath(string sourcePath)
    {
        var result = _customDriverStore.ImportFromFile(sourcePath);
        if (!result.Ok)
        {
            CustomDriverStatusText = result.Error ?? "Không nhập được file driver.";
            return false;
        }

        if (result.Entry is not null)
        {
            string prefix = $"custom:{result.Entry.Definition.Id}:";
            bool clearedRemoved = false;
            var updatedPrefs = new List<BatteryDevicePreference>(_settings.BatteryDevicePreferences.Count);
            foreach (var p in _settings.BatteryDevicePreferences)
            {
                if (p.IsRemoved && p.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    clearedRemoved = true;
                    continue;
                }
                updatedPrefs.Add(p);
            }
            if (clearedRemoved)
            {
                _settings.BatteryDevicePreferences = updatedPrefs;
                _batteryMonitorService?.UpdateSettings(_settings);
                BatterySettingsChanged?.Invoke();
                UpdateRemovedBatterySummary(_settings.BatteryDevicePreferences);
                _visualSaveTimer.Stop();
                _visualSaveTimer.Start();
            }
        }

        RefreshCustomDrivers();
        _ = _batteryMonitorService?.ReloadCustomDriversAsync();
        CustomDriverStatusText = result.OverwroteExisting
            ? $"Đã cập nhật driver '{result.Entry!.Definition.Name}'."
            : $"Đã nhập driver '{result.Entry!.Definition.Name}'.";
        return true;
    }

    [RelayCommand]
    private void CreateSampleCustomDriver()
    {
        var path = _customDriverStore.CreateSampleFile();
        RefreshCustomDrivers();
        CustomDriverStatusText = $"Đã tạo file mẫu: {System.IO.Path.GetFileName(path)} (mặc định tắt).";
    }

    [RelayCommand]
    private void OpenCustomDriversFolder()
    {
        OpenOrCreateFolder(_customDriverStore.DriversDirectory);
    }

    [RelayCommand]
    private void OpenExternalBatteryFolder()
    {
        OpenOrCreateFolder(_batteryMonitorService?.ExternalDirectory ?? ExternalBatteryFileSource.GetDefaultDirectory());
    }

    [RelayCommand]
    private void CopyExternalPipeName()
    {
        try
        {
            System.Windows.Clipboard.SetText(ExternalPipeDisplayPath);
            CustomDriverStatusText = "Đã sao chép tên Named Pipe.";
        }
        catch (Exception ex)
        {
            CustomDriverStatusText = $"Không sao chép được: {ex.Message}";
        }
    }

    private static void OpenOrCreateFolder(string path)
    {
        try
        {
            System.IO.Directory.CreateDirectory(path);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch { }
    }

    [RelayCommand]
    private async Task RefreshBatteryNowAsync()
    {
        if (_batteryMonitorService is null)
            return;
        BatteryDiagStatus = "Đang làm mới…";
        await _batteryMonitorService.RequestRefreshAsync(force: true);
        BatteryDiagStatus = "Đã làm mới.";
    }

    [RelayCommand]
    private async Task CopyHidDiagnosticsAsync()
    {
        if (_batteryMonitorService is null)
            return;
        BatteryDiagStatus = "Đang thu thập chẩn đoán HID…";
        var text = await _batteryMonitorService.DumpHidDiagnosticsAsync();
        try
        {
            System.Windows.Clipboard.SetText(text);
            BatteryDiagStatus = "Đã sao chép chẩn đoán HID vào clipboard.";
        }
        catch (Exception ex)
        {
            BatteryDiagStatus = $"Không sao chép được: {ex.Message}";
        }
    }

    private void ApplyStage3Live()
    {
        if (_isLoading) return;
        _settings.HideIslandFromCapture = HideIslandFromCapture;
        _settings.AutoSaveScreenshotPng = AutoSaveScreenshotPng;
        _settings.RecordingFps = SelectedRecordingFps is int f && f >= 60 ? 60 : 30;
        _settings.RecordingQuality = SelectedRecordingQuality is string q && q is "Compact" or "High" ? q : "Standard";
        _settings.EnableVolumeFlyout = EnableVolumeFlyout;
        _settings.EnableBrightnessFlyout = EnableBrightnessFlyout;
        _settings.EnableMicPrivacyIndicator = EnableMicPrivacyIndicator;
        _settings.EnableCameraPrivacyIndicator = EnableCameraPrivacyIndicator;
        _settings.MaskSensitivePreviewsByDefault = MaskSensitivePreviewsByDefault;
        Stage3SettingsChanged?.Invoke();
        _visualSaveTimer.Stop();
        _visualSaveTimer.Start();
    }

    [RelayCommand]
    private void BrowseCaptureDir()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Chọn thư mục lưu ảnh chụp và video quay",
            InitialDirectory = System.IO.Directory.Exists(CaptureSaveDir) ? CaptureSaveDir : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)
        };
        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            CaptureSaveDir = dialog.FolderName;
            _settings.CaptureSaveDir = dialog.FolderName;
            _settingsStore.Save(_settings);
        }
    }

    [RelayCommand]
    private void OpenCaptureDir()
    {
        try
        {
            System.IO.Directory.CreateDirectory(CaptureSaveDir);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(CaptureSaveDir) { UseShellExecute = true });
        }
        catch { }
    }

    [RelayCommand]
    private void ResetLiquidGlassDefaults()
    {
        bool wasLoading = _isLoading;
        _isLoading = true;
        try
        {
            LiquidGlassSettingsClamp.ResetToDefaults(_settings);
            SelectedLiquidGlassStyle = _settings.LiquidGlassStyle;
            LiquidGlassRefraction = _settings.LiquidGlassRefraction;
            LiquidGlassBlur = _settings.LiquidGlassBlur;
            LiquidGlassMorphingEnabled = _settings.LiquidGlassMorphingEnabled;
        }
        finally
        {
            _isLoading = wasLoading;
        }
        ApplyVisualLive();
    }

    [RelayCommand]
    private void SelectClockStyle(ClockFaceStyle style)
    {
        if (!Enum.IsDefined(style))
            return;

        bool prevSuppress = _suppressVisualLive;
        _suppressVisualLive = true;
        try
        {
            if (SelectedClockStyle == style)
            {
                _isSyncingClockWeight = true;
                try
                {
                    ClockWeightStep = 0;
                }
                finally
                {
                    _isSyncingClockWeight = false;
                }
                SyncClockWeightSliderFromStep();
            }
            else
            {
                SelectedClockStyle = style;
            }
        }
        finally
        {
            _suppressVisualLive = prevSuppress;
        }

        ApplyVisualLive(saveImmediately: true);
    }

    [RelayCommand]
    private void SelectClockPresetColor(string? hex)
    {
        if (!ClockFaceMath.TryParseHexColor(hex, out var parsed))
            return;

        bool prevSuppress = _suppressVisualLive;
        _suppressVisualLive = true;
        try
        {
            ClockColorHex = $"#{parsed.R:X2}{parsed.G:X2}{parsed.B:X2}";
        }
        finally
        {
            _suppressVisualLive = prevSuppress;
        }

        ApplyVisualLive(saveImmediately: true);
    }

    [RelayCommand]
    private void ResetClockColor()
    {
        bool prevSuppress = _suppressVisualLive;
        _suppressVisualLive = true;
        try
        {
            ClockColorHex = ClockFaceMath.DefaultColorHex;
            ClockColorShade = ClockFaceMath.DefaultShade;
        }
        finally
        {
            _suppressVisualLive = prevSuppress;
        }

        ApplyVisualLive(saveImmediately: true);
    }

    [RelayCommand]
    private void OpenFontLicensesFolder()
    {
        try
        {
            string fontsDir = Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts");
            if (Directory.Exists(fontsDir))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = fontsDir,
                    UseShellExecute = true
                });
            }
        }
        catch
        {
            // Non-fatal if shell explorer cannot open the directory.
        }
    }

    public void RefreshClockPreviewTime()
    {
        DateTime now = DateTime.Now;
        string fmt = Use24HourClock
            ? (ShowClockSeconds ? "HH:mm:ss" : "HH:mm")
            : (ShowClockSeconds ? "hh:mm:ss tt" : "hh:mm tt");
        ClockPreviewTime = now.ToString(fmt);
        ClockPreviewDate = now.ToString("ddd, dd/MM");
    }

    public void SyncAccessibilityState()
    {
        IsHighContrastActive = SystemParameters.HighContrast;
        IsReduceTransparencyActive = IsWindowsTransparencyReduced();
    }

    private static bool IsWindowsTransparencyReduced()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("EnableTransparency") is int val && val == 0)
                return true;
        }
        catch
        {
            // Default to transparency enabled if registry cannot be read.
        }
        return false;
    }

    private void SyncClockStyleSelectionStates()
    {
        foreach (var item in ClockStyleOptions)
            item.IsSelected = item.Style == SelectedClockStyle;
    }

    private void SyncClockPresetSelectionStates()
    {
        foreach (var item in ClockPresetColorOptions)
            item.IsSelected = string.Equals(item.Hex, ClockColorHex, StringComparison.OrdinalIgnoreCase);
    }

    private void SyncClockWeightSliderFromStep()
    {
        var spec = ClockFaceCatalog.Get(SelectedClockStyle);
        double target = spec.UsesVectorRails || ClockWeightStep <= 0
            ? spec.DefaultWeightStep
            : Math.Clamp(ClockWeightStep, 1, spec.StaticWeights.Length);

        _isSyncingClockWeight = true;
        try
        {
            ClockWeightSliderValue = target;
        }
        finally
        {
            _isSyncingClockWeight = false;
        }
    }

    private void ApplyVisualLive(bool saveImmediately = false)
    {
        if (_isLoading || _suppressVisualLive)
            return;

        if (SelectedIslandShape is IslandShape shape)
            _settings.IslandShape = shape;
        if (SelectedTheme is IslandTheme theme)
            _settings.Theme = theme;
        if (SelectedLiquidGlassStyle is LiquidGlassStyle glassStyle)
            _settings.LiquidGlassStyle = glassStyle;
        _settings.LiquidGlassRefraction = Math.Round(LiquidGlassSettingsClamp.ClampUnit(LiquidGlassRefraction, LiquidGlassSettingsClamp.DefaultRefraction) * 20.0) / 20.0;
        _settings.LiquidGlassBlur = Math.Round(LiquidGlassSettingsClamp.ClampUnit(LiquidGlassBlur, LiquidGlassSettingsClamp.DefaultBlur) * 20.0) / 20.0;
        _settings.LiquidGlassMorphingEnabled = LiquidGlassMorphingEnabled;
        _settings.LiquidGlassButtonsEnabled = LiquidGlassButtonsEnabled;
        if (SelectedDisplayMode is NotchDisplayMode mode)
            _settings.DisplayMode = mode;

        _settings.GameModeManualEnabled = GameModeManualEnabled;
        _settings.HideOnExclusiveFullscreen = HideOnExclusiveFullscreen;
        _settings.HoldToHideEnabled = HoldToHideEnabled;
        _settings.HoldToHideKey = Enum.IsDefined(SelectedHoldToHideKey) ? SelectedHoldToHideKey : HoldToHideKey.Z;
        _settings.ShowCopyToastOnIsland = ShowCopyToastOnIsland;
        _settings.LyricsSyncEnabled = LyricsSyncEnabled;
        _settings.ShowLyricsOnPill = ShowLyricsOnPill;
        _settings.EnableEstimatedWordSweep = EnableEstimatedWordSweep;
        _settings.EnableMusicSpectrum = EnableMusicSpectrum;
        _settings.AdaptiveSpectrumColors = true;
        _settings.Use24HourClock = Use24HourClock;
        _settings.ShowClockSeconds = ShowClockSeconds;
        _settings.ShowClockDateOnPill = ShowClockDateOnPill;
        _settings.ClockStyle = Enum.IsDefined(SelectedClockStyle) ? SelectedClockStyle : ClockFaceStyle.Default;
        _settings.ClockWeightStep = Math.Clamp(ClockWeightStep, 0, 5);
        _settings.ClockColorHex = ClockFaceMath.TryParseHexColor(ClockColorHex, out var validClockColor)
            ? $"#{validClockColor.R:X2}{validClockColor.G:X2}{validClockColor.B:X2}"
            : ClockFaceMath.DefaultColorHex;
        _settings.ClockColorShade = LiquidGlassSettingsClamp.ClampUnit(ClockColorShade, ClockFaceMath.DefaultShade);
        _settings.ClockMaterial = ActiveClockMaterial;
        _settings.AnimationSpeed = Math.Clamp(AnimationSpeed, 0.5, 2.0);
        _settings.AutoIslandScale = SelectedScaleMode is bool auto ? auto : true;
        _settings.IslandScale = Math.Clamp(Math.Round(IslandScale * 20.0) / 20.0, IslandScaleCalculator.MinScale, IslandScaleCalculator.MaxScale);
        _settings.SelectedMonitorDeviceName = string.IsNullOrWhiteSpace(SelectedMonitorDeviceName)
            ? null
            : SelectedMonitorDeviceName;
        _settings.MonitorSelectionVersion = 2;

        OnPropertyChanged(nameof(ScaleStatusCaption));
        OnPropertyChanged(nameof(IsLiquidGlassSelected));
        OnPropertyChanged(nameof(LiquidGlassStatusNotice));
        OnPropertyChanged(nameof(HasLiquidGlassStatusNotice));
        VisualSettingsChanged?.Invoke();

        _visualSaveTimer.Stop();
        if (saveImmediately)
        {
            try { _settingsStore.Save(_settings); } catch { }
        }
        else
        {
            _visualSaveTimer.Start();
        }
    }

    public void SyncGameModeFromExternal(bool enabled)
    {
        bool wasLoading = _isLoading;
        _isLoading = true;
        try
        {
            GameModeManualEnabled = enabled;
        }
        finally
        {
            _isLoading = wasLoading;
        }
    }

    public void RefreshMonitorsAndPeers()
    {
        var all = MonitorInfoHelper.GetAllMonitors();
        var primary = all.FirstOrDefault(m => m.IsPrimary);

        Monitors.Clear();
        Monitors.Add(MonitorInfoHelper.CreateAutoPrimaryOption(primary));
        foreach (var m in all)
            Monitors.Add(m);

        var expectedSelection = string.IsNullOrWhiteSpace(_settings.SelectedMonitorDeviceName)
            ? MonitorInfoHelper.AutoPrimaryDeviceName
            : _settings.SelectedMonitorDeviceName;

        bool wasLoading = _isLoading;
        _isLoading = true;
        try
        {
            SelectedMonitorDeviceName = Monitors.Any(m => string.Equals(m.DeviceName, expectedSelection, StringComparison.OrdinalIgnoreCase))
                ? expectedSelection
                : MonitorInfoHelper.AutoPrimaryDeviceName;
        }
        finally
        {
            _isLoading = wasLoading;
        }
        OnPropertyChanged(nameof(ScaleStatusCaption));

        Peers.Clear();
        foreach (var p in _peerRegistry.GetPeers())
            Peers.Add(p);

        RefreshTrustedDeviceLists();
    }

    private void OnPeersChanged()
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            Peers.Clear();
            foreach (var p in _peerRegistry.GetPeers())
                Peers.Add(p);
            RefreshTrustedDeviceLists();
        });
    }

    private void OnTrustedDevicesChanged()
    {
        Application.Current?.Dispatcher.BeginInvoke(RefreshTrustedDeviceLists);
    }

    private void RefreshTrustedDeviceLists()
    {
        MyDevices.Clear();
        TrustedDevices.Clear();
        var mySet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (_trustedDeviceStore is not null)
        {
            foreach (var d in _trustedDeviceStore.GetByTier(DeviceTrustTier.MyDevice))
            {
                MyDevices.Add(d);
                mySet.Add(FingerprintFormatter.Normalize(d.Fingerprint));
            }
            foreach (var d in _trustedDeviceStore.GetByTier(DeviceTrustTier.Trusted))
                TrustedDevices.Add(d);
        }

        HasMyDevices = MyDevices.Count > 0;
        HasTrustedDevices = TrustedDevices.Count > 0;
        OnPropertyChanged(nameof(LocalSendDevicesSummaryText));

        var prevFp = SelectedCandidateForMyDevice?.Fingerprint;
        CandidateDevices.Clear();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in _peerRegistry.GetPeers())
        {
            var fp = FingerprintFormatter.Normalize(p.Fingerprint);
            if (fp.Length == 0 || mySet.Contains(fp) || !seen.Add(fp))
                continue;
            CandidateDevices.Add(new DeviceCandidateItem(fp, p.Alias, $"{p.Alias} · {FingerprintFormatter.ShortDisplay(fp)}"));
        }
        foreach (var t in TrustedDevices)
        {
            var fp = FingerprintFormatter.Normalize(t.Fingerprint);
            if (fp.Length == 0 || mySet.Contains(fp) || !seen.Add(fp))
                continue;
            CandidateDevices.Add(new DeviceCandidateItem(fp, t.Alias, $"{t.Alias} · {FingerprintFormatter.ShortDisplay(fp)}"));
        }

        HasCandidateDevices = CandidateDevices.Count > 0;
        SelectedCandidateForMyDevice = prevFp is not null
            ? CandidateDevices.FirstOrDefault(c => string.Equals(c.Fingerprint, prevFp, StringComparison.OrdinalIgnoreCase)) ?? CandidateDevices.FirstOrDefault()
            : CandidateDevices.FirstOrDefault();
    }

    partial void OnSelectedCandidateForMyDeviceChanged(DeviceCandidateItem? value)
    {
        SelectedCandidateFingerprintFull = value is null
            ? string.Empty
            : value.Fingerprint;
    }

    [RelayCommand]
    private void ConfirmAddMyDevice()
    {
        var candidate = SelectedCandidateForMyDevice;
        if (candidate is null || _trustedDeviceStore is null)
            return;
        _trustedDeviceStore.SetTier(
            candidate.Fingerprint,
            candidate.Alias,
            DeviceTrustTier.MyDevice);
        ServerStatusText = $"Đã thêm \"{candidate.Alias}\" vào Thiết bị của tôi.";
    }

    [RelayCommand]
    private void RemoveTrustedDevice(TrustedDeviceEntry? entry)
    {
        if (entry is null || _trustedDeviceStore is null)
            return;
        _trustedDeviceStore.SetTier(entry.Fingerprint, entry.Alias, DeviceTrustTier.Unknown);
    }

    public void RefreshServerStatus()
    {
        IsPortWarning = _localSendServer.Status is LocalSendServerStatus.PortInUse or LocalSendServerStatus.Error;
        int port = _localSendServer.ConfiguredPort > 0 ? _localSendServer.ConfiguredPort : _settings.LocalSendPort;
        ServerStatusText = _localSendServer.Status switch
        {
            LocalSendServerStatus.Running => $"Đang chạy HTTPS trên cổng {_localSendServer.ActualPort}",
            LocalSendServerStatus.PortInUse => $"Cổng {port} đang bị ứng dụng khác chiếm dụng. Hãy đổi cổng hoặc tắt chế độ nhận.",
            LocalSendServerStatus.Stopped => "Đã tắt chế độ nhận LocalSend",
            _ => string.IsNullOrWhiteSpace(_localSendServer.LastErrorDetail)
                ? "Lỗi khởi động LocalSend"
                : $"Không thể khởi động máy chủ LocalSend: {_localSendServer.LastErrorDetail}"
        };
    }

    public void RefreshHookStatus()
    {
        if (_hookConfigManager is null)
        {
            HookStatusText = "Quản lý hook chưa sẵn sàng.";
            return;
        }

        var ag = _hookConfigManager.IsAntigravityHookInstalled() ? "Đã gắn" : "Chưa gắn";
        var cdx = _hookConfigManager.IsCodexHookInstalled() ? "Đã gắn" : "Chưa gắn";
        var cc = _hookConfigManager.IsClaudeCodeHookInstalled() ? "Đã gắn" : "Chưa gắn";
        HookStatusText = $"Antigravity: {ag} · Codex: {cdx} · Claude Code: {cc} (chỉ đọc trạng thái phiên, không chặn lệnh)";
    }

    public void RefreshLastHookEvent()
    {
        LastHookEventText = FormatLastHookEvent(_agentSessionStore?.LastHookEvent);
    }

    internal static string FormatLastHookEvent(AgentHookDiagnosticEntry? entry)
    {
        if (entry is null)
            return "Sự kiện hook gần nhất: Chưa nhận sự kiện nào";

        var agentLabel = entry.Agent switch
        {
            AgentKind.Codex => "Codex",
            AgentKind.ClaudeCode => "Claude Code",
            _ => "Antigravity"
        };
        var localTime = entry.TimestampUtc.ToLocalTime().ToString("HH:mm:ss");
        var idlePart = entry.FullyIdle.HasValue
            ? $" · fullyIdle={entry.FullyIdle.Value.ToString().ToLowerInvariant()}"
            : string.Empty;
        return $"Sự kiện hook gần nhất: {localTime} · {agentLabel} · {entry.EventName} ({entry.SessionIdShort}){idlePart} → {entry.Outcome}";
    }

    private void OnLastHookEventChanged(AgentHookDiagnosticEntry entry)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(() => LastHookEventText = FormatLastHookEvent(entry));
            return;
        }

        LastHookEventText = FormatLastHookEvent(entry);
    }

    [RelayCommand]
    private void SelectSection(SettingsSectionId section) =>
        NavigateTo(section, SettingsSubPageId.None, persist: true);

    [RelayCommand]
    private void OpenSubPage(SettingsSubPageId subPage)
    {
        if (subPage == SettingsSubPageId.None)
        {
            NavigateTo(ActiveSection, SettingsSubPageId.None, persist: false);
            return;
        }
        NavigateTo(SettingsNavigationRouter.GetParentSection(subPage), subPage, persist: false);
    }

    [RelayCommand]
    private void NavigateBack()
    {
        if (ActiveSubPage == SettingsSubPageId.None) return;
        NavigateTo(ActiveSection, SettingsSubPageId.None, persist: false);
    }

    [RelayCommand]
    private void SelectSearchResult(SettingsSearchEntry? entry)
    {
        if (entry is null) return;
        NavigateTo(entry.Section, entry.SubPage, persist: true);
        SearchQuery = string.Empty;
    }

    [RelayCommand]
    private void ClearSearch() => SearchQuery = string.Empty;

    [RelayCommand]
    private void ExitApplication() => ExitApplicationRequested?.Invoke();

    [RelayCommand]
    private void BrowseDownloadFolder()
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Chọn thư mục lưu tệp nhận từ LocalSend",
            InitialDirectory = LocalSendDownloadDir
        };
        if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.FolderName))
            LocalSendDownloadDir = dlg.FolderName;
    }

    [RelayCommand]
    private async Task RefreshPeersAsync()
    {
        await _discoveryService.AnnounceAsync();
        RefreshMonitorsAndPeers();
    }

    [RelayCommand]
    private void CopyFirewallCommand()
    {
        int port = Math.Clamp(LocalSendPort, 1024, 65535);
        var exePath = Environment.ProcessPath ?? System.IO.Path.Combine(AppContext.BaseDirectory, "FloatingIsland.exe");
        var cmd =
            $"netsh advfirewall firewall add rule name=\"FloatingIsland LocalSend TCP\" dir=in action=allow protocol=TCP localport={port} profile=private && " +
            "netsh advfirewall firewall add rule name=\"FloatingIsland LocalSend UDP\" dir=in action=allow protocol=UDP localport=53317 profile=private && " +
            $"netsh advfirewall firewall add rule name=\"FloatingIsland QR Share\" dir=in action=allow program=\"{exePath}\" profile=private";
        try
        {
            Clipboard.SetText(cmd);
            ServerStatusText = "Đã sao chép lệnh mở tường lửa Windows (chỉ mạng riêng tư, gồm cổng QR) vào Clipboard.";
        }
        catch
        {
            ServerStatusText = "Không thể truy cập Clipboard — hãy thử lại sau giây lát.";
        }
    }

    [RelayCommand]
    private void ClearClipboardHistory()
    {
        _clipboardStore?.ClearAll();
        ClipboardTabViewModel.CleanupTempClipboardFiles();
        ClipboardStatusText = "Đã xóa toàn bộ lịch sử Clipboard.";
    }

    [RelayCommand]
    private void ClearTelegramToken()
    {
        _settings.TelegramBotTokenProtected = null;
        TelegramTokenInput = string.Empty;
        HasSavedTelegramToken = false;
        ClearTokenBoxRequested?.Invoke();
        _settingsStore.Save(_settings);
        TelegramStatusText = "Đã xóa mã Bot Token đã lưu.";
    }

    [RelayCommand]
    private async Task SendTelegramTestAsync()
    {
        if (_telegramNotifier is null)
        {
            TelegramStatusText = "Telegram Notifier chưa sẵn sàng.";
            return;
        }

        var token = !string.IsNullOrWhiteSpace(TelegramTokenInput)
            ? TelegramTokenInput.Trim()
            : _telegramNotifier.TryUnprotectToken();

        if (string.IsNullOrWhiteSpace(token))
        {
            TelegramStatusText = "Vui lòng nhập mã Telegram Bot Token trước khi gửi thử.";
            return;
        }

        TelegramStatusText = "Đang gửi tin nhắn thử...";
        var (_, message) = await _telegramNotifier.SendTestMessageAsync(token, TelegramChatId);
        TelegramStatusText = message;
    }

    [RelayCommand]
    private async Task SaveAndApplyAsync()
    {
        var newAlias = string.IsNullOrWhiteSpace(DeviceAlias) ? Environment.MachineName : DeviceAlias.Trim();
        bool aliasChanged = !string.Equals(_settings.DeviceAlias, newAlias, StringComparison.Ordinal);
        bool portOrEnableChanged = _settings.LocalSendPort != LocalSendPort ||
                                   _settings.LocalSendEnabled != LocalSendEnabled;

        ApplyVisualLive();
        _visualSaveTimer.Stop();

        _settings.DeviceAlias = newAlias;
        _settings.LocalSendPort = Math.Clamp(LocalSendPort, 1024, 65535);
        _settings.LocalSendEnabled = LocalSendEnabled;
        _settings.LocalSendDownloadDir = LocalSendDownloadDir;
        _settings.AutoAcceptTrustedFingerprints = AutoAcceptTrustedFingerprints;
        _settings.OnlyAcceptTrustedDevices = OnlyAcceptTrustedDevices;
        _settings.AutoAcceptMyDevices = AutoAcceptMyDevices;
        _settings.HideIncomingTransferPreview = HideIncomingTransferPreview;

        _settings.ClipboardPersistToDisk = ClipboardPersistToDisk;
        _settings.ClipboardMaxItems = Math.Clamp(ClipboardMaxItems, 10, 1000);
        _settings.ClipboardMaxDiskSizeMb = Math.Clamp(ClipboardMaxDiskSizeMb, 5, 500);
        _clipboardStore?.ApplySettings();
        ClipboardStatusText = ClipboardPersistToDisk
            ? $"Lưu cục bộ tối đa {_settings.ClipboardMaxItems} mục ({_settings.ClipboardMaxDiskSizeMb} MB)."
            : "Đang ở chế độ chỉ lưu RAM (xóa khi thoát).";

        _settings.AntigravityHookEnabled = AntigravityHookEnabled;
        if (AntigravityHookEnabled)
            _settings.AntigravityHookUserOptedOut = false;
        else if (_antigravityHookModified || _initialAntigravityHookEnabled)
            _settings.AntigravityHookUserOptedOut = true;
        _settings.CodexHookEnabled = CodexHookEnabled;
        _settings.CodexSessionWatcherEnabled = CodexSessionWatcherEnabled;
        _settings.ClaudeCodeHookEnabled = ClaudeCodeHookEnabled;
        if (ClaudeCodeHookEnabled)
            _settings.ClaudeCodeHookUserOptedOut = false;
        else if (_claudeCodeHookModified || _initialClaudeCodeHookEnabled)
            _settings.ClaudeCodeHookUserOptedOut = true;

        bool hookUpdateFailed = false;
        if (_hookConfigManager is not null)
        {
            try
            {
                if (AntigravityHookEnabled)
                    _hookConfigManager.InstallAntigravityHook();
                else if (_antigravityHookModified || _initialAntigravityHookEnabled)
                    _hookConfigManager.UninstallAntigravityHook();

                if (CodexHookEnabled)
                    _hookConfigManager.InstallCodexHook();
                else
                    _hookConfigManager.UninstallCodexHook();

                if (ClaudeCodeHookEnabled)
                    _hookConfigManager.InstallClaudeCodeHook();
                else if (_claudeCodeHookModified || _initialClaudeCodeHookEnabled)
                    _hookConfigManager.UninstallClaudeCodeHook();
            }
            catch (Exception ex)
            {
                hookUpdateFailed = true;
                HookStatusText = $"Lỗi cập nhật hook: {ex.Message}";
            }
        }
        if (!hookUpdateFailed)
        {
            _initialAntigravityHookEnabled = AntigravityHookEnabled;
            _antigravityHookModified = false;
            _initialClaudeCodeHookEnabled = ClaudeCodeHookEnabled;
            _claudeCodeHookModified = false;
            RefreshHookStatus();
        }

        if (_codexWatcher is not null)
        {
            if (CodexSessionWatcherEnabled)
                _codexWatcher.Start();
            else
                _codexWatcher.Stop();
        }

        _settings.TelegramEnabled = TelegramEnabled;
        _settings.TelegramChatId = TelegramChatId?.Trim() ?? string.Empty;
        _settings.TelegramNotifyOnWorking = TelegramNotifyOnWorking;
        _settings.TelegramNotifyOnDone = TelegramNotifyOnDone;
        _settings.TelegramDebounceSeconds = Math.Clamp(TelegramDebounceSeconds, 0, 300);

        _settings.CaptureSaveDir = string.IsNullOrWhiteSpace(CaptureSaveDir) ? _settings.CaptureSaveDir : CaptureSaveDir.Trim();
        _settings.AutoSaveScreenshotPng = AutoSaveScreenshotPng;
        _settings.HideIslandFromCapture = HideIslandFromCapture;
        _settings.RecordingFps = SelectedRecordingFps is int fpsVal && fpsVal >= 60 ? 60 : 30;
        _settings.RecordingQuality = SelectedRecordingQuality is string qVal && qVal is "Compact" or "High" ? qVal : "Standard";
        _settings.ScreenshotHotkey = ScreenshotHotkey?.Trim() ?? string.Empty;
        _settings.RecordHotkey = RecordHotkey?.Trim() ?? string.Empty;
        _settings.EnableVolumeFlyout = EnableVolumeFlyout;
        _settings.EnableBrightnessFlyout = EnableBrightnessFlyout;
        _settings.EnableMicPrivacyIndicator = EnableMicPrivacyIndicator;
        _settings.EnableCameraPrivacyIndicator = EnableCameraPrivacyIndicator;
        _settings.MaskSensitivePreviewsByDefault = MaskSensitivePreviewsByDefault;
        _settings.EnableBatteryMonitor = EnableBatteryMonitor;
        _settings.EnableExternalBatteryGateway = EnableExternalBatteryGateway;
        _settings.BatteryShowLaptop = BatteryShowLaptop;
        _settings.EnableLowBatteryAlerts = EnableLowBatteryAlerts;
        _settings.BatteryDefaultLowThresholdPercent = Math.Clamp(BatteryDefaultLowThresholdPercent, 5, 50);
        _settings.BatteryDefaultCriticalThresholdPercent = Math.Clamp(BatteryDefaultCriticalThresholdPercent, 5, 30);
        _settings.StartWithWindows = StartWithWindows;
        _settings.AutoCheckUpdates = AutoCheckUpdates;
        _updateCoordinator?.SyncAutoCheckSetting();
        WindowsStartupService.SetEnabled(StartWithWindows);

        if (!string.IsNullOrWhiteSpace(TelegramTokenInput) && _secretStore is not null)
        {
            _settings.TelegramBotTokenProtected = _secretStore.ProtectString(TelegramTokenInput.Trim());
            TelegramTokenInput = string.Empty;
            HasSavedTelegramToken = true;
            ClearTokenBoxRequested?.Invoke();
            TelegramStatusText = "Đã mã hóa và lưu Bot Token an toàn.";
        }

        _settingsStore.Save(_settings);

        if (portOrEnableChanged)
        {
            if (_settings.LocalSendEnabled)
                await _localSendServer.StartAsync(_settings.LocalSendPort);
            else
                await _localSendServer.StopAsync();
        }

        if ((portOrEnableChanged || aliasChanged) && _settings.LocalSendEnabled)
            await _discoveryService.AnnounceAsync();

        RefreshServerStatus();
        SettingsApplied?.Invoke();
    }

    partial void OnAutoCheckUpdatesChanged(bool value)
    {
        if (_isLoading)
            return;
        _settings.AutoCheckUpdates = value;
        _updateCoordinator?.SyncAutoCheckSetting();
        try { _settingsStore.Save(_settings); } catch { }
    }

    [RelayCommand]
    private async Task CheckForUpdatesAsync()
    {
        if (_updateCoordinator is not null)
            await _updateCoordinator.CheckForUpdatesAsync(isManual: true);
    }

    [RelayCommand]
    private async Task StartUpdateAsync()
    {
        if (_updateCoordinator is not null)
            await _updateCoordinator.StartUpdateAsync();
    }

    [RelayCommand]
    private void CancelUpdateDownload() => _updateCoordinator?.CancelDownload();

    [RelayCommand]
    private void SkipUpdate() => _updateCoordinator?.SkipCurrentRelease();

    [RelayCommand]
    private void OpenUpdateReleasePage() => _updateCoordinator?.OpenReleasePageInBrowser();

    [RelayCommand]
    private void OpenUpdateDownloadedFolder() => _updateCoordinator?.OpenDownloadedFolder();

    private void OnUpdateStateChanged()
    {
        RefreshUpdateReleaseNotes();
        OnPropertyChanged(nameof(HasUpdateAvailable));
        OnPropertyChanged(nameof(HasUpdateBadge));
        OnPropertyChanged(nameof(AvailableVersionDisplay));
        OnPropertyChanged(nameof(LastUpdateCheckDisplay));
        OnPropertyChanged(nameof(IsCheckingUpdate));
        OnPropertyChanged(nameof(IsDownloadingUpdate));
        OnPropertyChanged(nameof(IsUpdatingNow));
        OnPropertyChanged(nameof(CanCheckForUpdates));
        OnPropertyChanged(nameof(CanStartUpdate));
        OnPropertyChanged(nameof(CanSkipUpdate));
        OnPropertyChanged(nameof(RequiresUacWarning));
        OnPropertyChanged(nameof(ShowUpdateStatusMessage));
        OnPropertyChanged(nameof(ShowUpdateErrorMessage));
        OnPropertyChanged(nameof(CanOpenDownloadedFolder));
        OnPropertyChanged(nameof(UpdateDownloadProgress));
        OnPropertyChanged(nameof(UpdateDownloadPercentText));
        OnPropertyChanged(nameof(UpdateStatusMessage));
        OnPropertyChanged(nameof(UpdateErrorMessage));
    }

    private void RefreshUpdateReleaseNotes()
    {
        UpdateReleaseNotes.Clear();
        if (_updateCoordinator?.AvailableRelease is null)
            return;
        foreach (var line in ReleaseNotesFormatter.Format(_updateCoordinator.AvailableRelease.Body))
            UpdateReleaseNotes.Add(line);
    }

    private static string FormatLastCheckTime(DateTimeOffset? utc)
    {
        if (!utc.HasValue)
            return "Chưa kiểm tra";
        return utc.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm");
    }

    [RelayCommand]
    private void DecreaseDeviceLyricsOffset() => _nowTabVm?.AdjustDeviceOffset(-0.1);

    [RelayCommand]
    private void IncreaseDeviceLyricsOffset() => _nowTabVm?.AdjustDeviceOffset(0.1);

    [RelayCommand]
    private void ResetDeviceLyricsOffset() => _nowTabVm?.ResetDeviceOffset();

    [RelayCommand]
    private void DecreaseAppLyricsOffset() => _nowTabVm?.AdjustAppOffset(-0.1);

    [RelayCommand]
    private void IncreaseAppLyricsOffset() => _nowTabVm?.AdjustAppOffset(0.1);

    [RelayCommand]
    private void ResetAppLyricsOffset() => _nowTabVm?.ResetAppOffset();

    [RelayCommand]
    private void DecreaseTrackLyricsOffset() => _nowTabVm?.AdjustTrackOffset(-0.1);

    [RelayCommand]
    private void IncreaseTrackLyricsOffset() => _nowTabVm?.AdjustTrackOffset(0.1);

    [RelayCommand]
    private void ResetTrackLyricsOffset() => _nowTabVm?.ResetTrackOffset();

    [RelayCommand]
    private void ToggleCurrentTrackLyricsDisabled() => _nowTabVm?.ToggleCurrentTrackLyricsDisabled();

    private void OnLyricsTimingSettingsChanged()
    {
        OnPropertyChanged(nameof(CurrentOutputDeviceName));
        OnPropertyChanged(nameof(DeviceLyricsOffsetLabel));
        OnPropertyChanged(nameof(HasActiveAppForLyrics));
        OnPropertyChanged(nameof(CurrentAppLyricsLabel));
        OnPropertyChanged(nameof(AppLyricsOffsetLabel));
        OnPropertyChanged(nameof(HasActiveTrackForLyrics));
        OnPropertyChanged(nameof(CurrentTrackLyricsLabel));
        OnPropertyChanged(nameof(TrackLyricsOffsetLabel));
        OnPropertyChanged(nameof(IsCurrentTrackLyricsDisabled));
        OnPropertyChanged(nameof(ToggleTrackLyricsLabel));
    }

    public void Dispose()
    {
        _peerRegistry.PeersChanged -= OnPeersChanged;
        if (_nowTabVm is not null)
            _nowTabVm.LyricsTimingSettingsChanged -= OnLyricsTimingSettingsChanged;
        if (_agentSessionStore is not null)
            _agentSessionStore.LastHookEventChanged -= OnLastHookEventChanged;
        if (_trustedDeviceStore is not null)
            _trustedDeviceStore.DevicesChanged -= OnTrustedDevicesChanged;
        if (_updateCoordinator is not null)
            _updateCoordinator.StateChanged -= OnUpdateStateChanged;
        if (_batteryMonitorService is not null)
        {
            _batteryMonitorService.DevicesChanged -= OnBatteryServiceChanged;
            _batteryMonitorService.HelperStatusChanged -= HandleBatteryHelperStatusChanged;
        }
        if (_visualSaveTimer.IsEnabled)
        {
            _visualSaveTimer.Stop();
            try { _settingsStore.Save(_settings); } catch { }
        }
    }
}
