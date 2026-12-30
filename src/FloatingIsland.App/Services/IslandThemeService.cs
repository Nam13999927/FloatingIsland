using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Theme;
using Microsoft.Win32;

namespace FloatingIsland.App.Services;

public sealed class IslandThemeService : IDisposable
{
    private const string PersonalizeRegPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string EnableTransparencyValueName = "EnableTransparency";

    private IslandTheme _requestedTheme = IslandTheme.Obsidian;
    private Color? _requestedTintOverride;
    private IslandTheme? _lastTheme;
    private ArgbColor? _lastTint;
    private bool? _lastHighContrast;
    private bool? _lastReduceTransparency;
    private HighContrastSystemColors? _lastHcColors;
    private Windows.UI.ViewManagement.UISettings? _uiSettings;
    private volatile bool _disposed;

    public bool IsHighContrastActive { get; private set; }
    public bool IsReduceTransparencyActive { get; private set; }
    public event Action? EnvironmentStateChanged;

    public IslandThemeService()
    {
        SystemParameters.StaticPropertyChanged += OnSystemParametersPropertyChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        try
        {
            _uiSettings = new Windows.UI.ViewManagement.UISettings();
            _uiSettings.AdvancedEffectsEnabledChanged += OnAdvancedEffectsEnabledChanged;
        }
        catch
        {
            _uiSettings = null;
        }
    }

    public void Apply(IslandTheme theme, Color? tintOverride = null)
    {
        var app = Application.Current;
        if (app is null || _disposed)
            return;

        if (!app.Dispatcher.CheckAccess())
        {
            app.Dispatcher.BeginInvoke(() => Apply(theme, tintOverride));
            return;
        }

        _requestedTheme = theme;
        _requestedTintOverride = tintOverride;
        ApplyInternal(force: false);
    }

    private void OnSystemParametersPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) ||
            e.PropertyName is nameof(SystemParameters.HighContrast) or nameof(SystemParameters.WindowGlassColor))
        {
            ApplyInternal(force: e.PropertyName == nameof(SystemParameters.HighContrast));
        }
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.Color
            or UserPreferenceCategory.Accessibility
            or UserPreferenceCategory.General
            or UserPreferenceCategory.VisualStyle)
        {
            ApplyInternal(force: false);
        }
    }

    private void OnAdvancedEffectsEnabledChanged(Windows.UI.ViewManagement.UISettings sender, object args)
    {
        ApplyInternal(force: false);
    }

    private void ApplyInternal(bool force)
    {
        var app = Application.Current;
        if (app is null || _disposed)
            return;

        if (!app.Dispatcher.CheckAccess())
        {
            app.Dispatcher.BeginInvoke(() => ApplyInternal(force));
            return;
        }

        bool isHighContrast = SystemParameters.HighContrast;
        bool reduceTransparency = !IsTransparencyEnabled();
        bool envChanged = IsHighContrastActive != isHighContrast || IsReduceTransparencyActive != reduceTransparency;
        IsHighContrastActive = isHighContrast;
        IsReduceTransparencyActive = reduceTransparency;
        var theme = _requestedTheme;

        IslandThemePalette palette;
        if (isHighContrast)
        {
            var sys = ReadHighContrastSystemColors();
            if (!force && _lastHighContrast == true && _lastHcColors == sys)
                return;

            _lastHighContrast = true;
            _lastHcColors = sys;
            _lastTheme = theme;
            _lastReduceTransparency = reduceTransparency;
            palette = ThemePaletteBuilder.BuildHighContrast(sys);
        }
        else
        {
            ArgbColor? resolvedTint = null;
            if (theme == IslandTheme.AdaptiveTint)
            {
                if (_requestedTintOverride.HasValue && _requestedTintOverride.Value.A > 0)
                {
                    var c = _requestedTintOverride.Value;
                    resolvedTint = new ArgbColor(0xFF, c.R, c.G, c.B);
                }
                else
                {
                    var glass = SystemParameters.WindowGlassColor;
                    resolvedTint = glass.A > 0
                        ? new ArgbColor(0xFF, glass.R, glass.G, glass.B)
                        : ThemePaletteBuilder.DefaultAccentTint;
                }
            }

            if (!force &&
                _lastHighContrast == false &&
                _lastTheme == theme &&
                _lastTint == resolvedTint &&
                _lastReduceTransparency == reduceTransparency)
            {
                return;
            }

            _lastHighContrast = false;
            _lastHcColors = null;
            _lastTheme = theme;
            _lastTint = resolvedTint;
            _lastReduceTransparency = reduceTransparency;
            palette = ThemePaletteBuilder.Build(theme, resolvedTint, reduceTransparency);
        }

        var res = app.Resources;
        SetBrush(res, "NotchBgBrush", palette.NotchBg);
        SetBrush(res, "ShellRimBrush", palette.ShellRim);
        SetBrush(res, "ArtworkRimBrush", palette.ArtworkRim);
        SetBrush(res, "SidebarBgBrush", palette.SidebarBg);
        SetBrush(res, "CardBgBrush", palette.CardBg);
        SetBrush(res, "MediaCardBgBrush", palette.MediaCardBg);
        SetBrush(res, "CardHoverBgBrush", palette.CardHoverBg);
        SetBrush(res, "CardSelectedBgBrush", palette.CardSelectedBg);
        SetBrush(res, "NavTrackBgBrush", palette.NavTrackBg);
        SetBrush(res, "NavHoverBgBrush", palette.NavHoverBg);
        SetBrush(res, "NavActiveBgBrush", palette.NavActiveBg);
        SetBrush(res, "UtilityCircleBgBrush", palette.UtilityCircleBg);
        SetBrush(res, "UtilityCircleHoverBgBrush", palette.UtilityCircleHoverBg);
        SetBrush(res, "InputBgBrush", palette.InputBg);
        SetBrush(res, "SettingsBgBrush", palette.SettingsBg);
        SetBrush(res, "SettingsSidebarBrush", palette.SettingsSidebar);
        SetBrush(res, "SettingsCardBrush", palette.SettingsCard);
        SetBrush(res, "HairlineBrush", palette.Hairline);
        SetBrush(res, "ShadowLayerFillBrush", palette.ShadowLayerFill);
        SetBrush(res, "ToolTipBgBrush", palette.ToolTipBg);
        SetBrush(res, "ToolTipBorderBrush", palette.ToolTipBorder);
        SetBrush(res, "TextPrimaryBrush", palette.TextPrimary);
        SetBrush(res, "TextSecondaryBrush", palette.TextSecondary);
        SetBrush(res, "TextMutedBrush", palette.TextMuted);
        SetBrush(res, "SelectionFgBrush", palette.SelectionFg);
        SetBrush(res, "AccentPrimaryBrush", palette.AccentPrimary);
        SetBrush(res, "FocusRingBrush", palette.FocusRing);
        SetBrush(res, "FocusRingInnerBrush", palette.FocusRingInner);
        SetBrush(res, "PrimaryActionBgBrush", palette.PrimaryActionBg);
        SetBrush(res, "PrimaryActionFgBrush", palette.PrimaryActionFg);
        SetBrush(res, "AccentPrimaryFgBrush", palette.AccentPrimaryFg);
        SetBrush(res, "ToggleTrackCheckedBrush", palette.ToggleTrackChecked);
        SetBrush(res, "ToggleTrackUncheckedBrush", palette.ToggleTrackUnchecked);
        SetBrush(res, "ToggleThumbBrush", palette.ToggleThumb);

        if (envChanged || force)
            EnvironmentStateChanged?.Invoke();
    }

    private bool IsTransparencyEnabled()
    {
        bool regDisabled = false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeRegPath);
            if (key?.GetValue(EnableTransparencyValueName) is int regVal && regVal == 0)
                regDisabled = true;
        }
        catch
        {
            // Fall through to UISettings
        }

        if (regDisabled)
            return false;

        try
        {
            if (_uiSettings is not null && !_uiSettings.AdvancedEffectsEnabled)
                return false;
        }
        catch
        {
            // Default to enabled when OS API is unavailable
        }

        return true;
    }

    private static HighContrastSystemColors ReadHighContrastSystemColors() => new(
        Window: ToArgb(SystemColors.WindowColor),
        WindowText: ToArgb(SystemColors.WindowTextColor),
        Control: ToArgb(SystemColors.ControlColor),
        Highlight: ToArgb(SystemColors.HighlightColor),
        HighlightText: ToArgb(SystemColors.HighlightTextColor),
        GrayText: ToArgb(SystemColors.GrayTextColor),
        Border: ToArgb(SystemColors.ActiveBorderColor));

    private static ArgbColor ToArgb(Color c) => new(c.A, c.R, c.G, c.B);

    private static void SetBrush(ResourceDictionary resources, string key, ArgbColor color)
    {
        var brush = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B));
        brush.Freeze();
        resources[key] = brush;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        SystemParameters.StaticPropertyChanged -= OnSystemParametersPropertyChanged;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        if (_uiSettings is not null)
        {
            try
            {
                _uiSettings.AdvancedEffectsEnabledChanged -= OnAdvancedEffectsEnabledChanged;
            }
            catch
            {
                // Ignore teardown error from WinRT object
            }
            _uiSettings = null;
        }
    }
}
