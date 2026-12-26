using System.Windows;
using FloatingIsland.Core.Theme;

namespace FloatingIsland.App.Controls;

public static class GlassButtonChrome
{
    public static readonly DependencyProperty IsScopeEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsScopeEnabled",
            typeof(bool),
            typeof(GlassButtonChrome),
            new FrameworkPropertyMetadata(
                false,
                FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsLiquidGlassThemeProperty =
        DependencyProperty.RegisterAttached(
            "IsLiquidGlassTheme",
            typeof(bool),
            typeof(GlassButtonChrome),
            new FrameworkPropertyMetadata(
                false,
                FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ReduceTransparencyProperty =
        DependencyProperty.RegisterAttached(
            "ReduceTransparency",
            typeof(bool),
            typeof(GlassButtonChrome),
            new FrameworkPropertyMetadata(
                false,
                FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty VariantProperty =
        DependencyProperty.RegisterAttached(
            "Variant",
            typeof(GlassSurfaceVariant),
            typeof(GlassButtonChrome),
            new FrameworkPropertyMetadata(GlassSurfaceVariant.Secondary));

    public static readonly DependencyProperty IsInsideSelectionTrackProperty =
        DependencyProperty.RegisterAttached(
            "IsInsideSelectionTrack",
            typeof(bool),
            typeof(GlassButtonChrome),
            new FrameworkPropertyMetadata(
                false,
                FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    public static bool GetIsScopeEnabled(DependencyObject obj) =>
        (bool)obj.GetValue(IsScopeEnabledProperty);

    public static void SetIsScopeEnabled(DependencyObject obj, bool value) =>
        obj.SetValue(IsScopeEnabledProperty, value);

    public static bool GetIsLiquidGlassTheme(DependencyObject obj) =>
        (bool)obj.GetValue(IsLiquidGlassThemeProperty);

    public static void SetIsLiquidGlassTheme(DependencyObject obj, bool value) =>
        obj.SetValue(IsLiquidGlassThemeProperty, value);

    public static bool GetReduceTransparency(DependencyObject obj) =>
        (bool)obj.GetValue(ReduceTransparencyProperty);

    public static void SetReduceTransparency(DependencyObject obj, bool value) =>
        obj.SetValue(ReduceTransparencyProperty, value);

    public static GlassSurfaceVariant GetVariant(DependencyObject obj) =>
        (GlassSurfaceVariant)obj.GetValue(VariantProperty);

    public static void SetVariant(DependencyObject obj, GlassSurfaceVariant value) =>
        obj.SetValue(VariantProperty, value);

    public static bool GetIsInsideSelectionTrack(DependencyObject obj) =>
        (bool)obj.GetValue(IsInsideSelectionTrackProperty);

    public static void SetIsInsideSelectionTrack(DependencyObject obj, bool value) =>
        obj.SetValue(IsInsideSelectionTrackProperty, value);

    public static void ApplyToWindow(DependencyObject target, GlassButtonScopeState scope)
    {
        ArgumentNullException.ThrowIfNull(target);
        SetIsScopeEnabled(target, scope.IsEnabled);
        SetIsLiquidGlassTheme(target, scope.IsLiquidGlassTheme);
        SetReduceTransparency(target, scope.ReduceTransparency);
    }
}
