using System.Windows;
using System.Windows.Media;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Theme;

namespace FloatingIsland.App.Services;

public sealed class IslandThemeService
{
    private IslandTheme? _lastTheme;
    private ArgbColor? _lastTint;

    public void Apply(IslandTheme theme, Color? tintOverride = null)
    {
        var app = Application.Current;
        if (app is null)
            return;

        if (!app.Dispatcher.CheckAccess())
        {
            app.Dispatcher.BeginInvoke(() => Apply(theme, tintOverride));
            return;
        }

        ArgbColor? resolvedTint = null;
        if (theme == IslandTheme.AdaptiveTint)
        {
            if (tintOverride.HasValue && tintOverride.Value.A > 0)
            {
                var c = tintOverride.Value;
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

        if (_lastTheme == theme && _lastTint == resolvedTint)
            return;

        _lastTheme = theme;
        _lastTint = resolvedTint;

        var p = ThemePaletteBuilder.Build(theme, resolvedTint);
        var res = app.Resources;

        SetBrush(res, "NotchBgBrush", p.NotchBg);
        SetBrush(res, "ShellRimBrush", p.ShellRim);
        SetBrush(res, "SidebarBgBrush", p.SidebarBg);
        SetBrush(res, "CardBgBrush", p.CardBg);
        SetBrush(res, "MediaCardBgBrush", p.MediaCardBg);
        SetBrush(res, "CardHoverBgBrush", p.CardHoverBg);
        SetBrush(res, "CardSelectedBgBrush", p.CardSelectedBg);
        SetBrush(res, "NavTrackBgBrush", p.NavTrackBg);
        SetBrush(res, "NavHoverBgBrush", p.NavHoverBg);
        SetBrush(res, "NavActiveBgBrush", p.NavActiveBg);
        SetBrush(res, "UtilityCircleBgBrush", p.UtilityCircleBg);
        SetBrush(res, "UtilityCircleHoverBgBrush", p.UtilityCircleHoverBg);
        SetBrush(res, "InputBgBrush", p.InputBg);
        SetBrush(res, "SettingsBgBrush", p.SettingsBg);
        SetBrush(res, "SettingsSidebarBrush", p.SettingsSidebar);
        SetBrush(res, "SettingsCardBrush", p.SettingsCard);
        SetBrush(res, "HairlineBrush", p.Hairline);
        SetBrush(res, "ShadowLayerFillBrush", p.ShadowLayerFill);
    }

    private static void SetBrush(ResourceDictionary resources, string key, ArgbColor color)
    {
        var brush = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B));
        brush.Freeze();
        resources[key] = brush;
    }
}
