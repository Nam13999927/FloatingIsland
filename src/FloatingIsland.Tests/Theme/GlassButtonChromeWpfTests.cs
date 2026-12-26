using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FloatingIsland.App.Controls;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Theme;

namespace FloatingIsland.Tests.Theme;

public sealed class GlassButtonChromeWpfTests
{
    [Fact]
    public void ApplyToWindow_InheritsScopeIntoNestedGlassBorder()
    {
        RunOnStaThread(() =>
        {
            var glassBorder = new GlassBorder { Variant = GlassSurfaceVariant.Secondary };
            var window = new Window
            {
                Content = new Grid
                {
                    Children =
                    {
                        new Border
                        {
                            Child = glassBorder
                        }
                    }
                }
            };

            GlassButtonChrome.ApplyToWindow(
                window,
                LiquidGlassButtonStyleMath.ResolveScope(
                    buttonsEnabled: true,
                    theme: IslandTheme.LiquidGlass,
                    isHighContrast: false,
                    reduceTransparency: false));

            Assert.True(GlassButtonChrome.GetIsScopeEnabled(glassBorder));
            Assert.True(GlassButtonChrome.GetIsLiquidGlassTheme(glassBorder));
            Assert.False(GlassButtonChrome.GetReduceTransparency(glassBorder));
        });
    }

    [Fact]
    public void UnscopedWindow_KeepsGlassScopeDisabled()
    {
        RunOnStaThread(() =>
        {
            var glassBorder = new GlassBorder { Variant = GlassSurfaceVariant.Secondary };
            _ = new Window
            {
                Content = new Grid
                {
                    Children = { glassBorder }
                }
            };

            Assert.False(GlassButtonChrome.GetIsScopeEnabled(glassBorder));
            Assert.False(GlassButtonChrome.GetIsLiquidGlassTheme(glassBorder));
            Assert.False(GlassButtonChrome.GetReduceTransparency(glassBorder));
        });
    }

    [Fact]
    public void ApplyToWindow_HighContrastForcesScopeDisabled()
    {
        RunOnStaThread(() =>
        {
            var glassBorder = new GlassBorder { Variant = GlassSurfaceVariant.Primary };
            var window = new Window
            {
                Content = new Border { Child = glassBorder }
            };

            GlassButtonChrome.ApplyToWindow(
                window,
                LiquidGlassButtonStyleMath.ResolveScope(
                    buttonsEnabled: true,
                    theme: IslandTheme.LiquidGlass,
                    isHighContrast: true,
                    reduceTransparency: true));

            Assert.False(GlassButtonChrome.GetIsScopeEnabled(window));
            Assert.False(GlassButtonChrome.GetIsScopeEnabled(glassBorder));
            Assert.True(GlassButtonChrome.GetReduceTransparency(glassBorder));
        });
    }

    [Fact]
    public void GlassBorder_DoesNotOverwriteCustomRenderTransform()
    {
        RunOnStaThread(() =>
        {
            var customTransform = new TranslateTransform(4, 2);
            var glassBorder = new GlassBorder
            {
                Variant = GlassSurfaceVariant.Secondary,
                RenderTransform = customTransform
            };
            var window = new Window
            {
                Content = new Grid
                {
                    Children = { glassBorder }
                }
            };

            GlassButtonChrome.ApplyToWindow(
                window,
                LiquidGlassButtonStyleMath.ResolveScope(
                    buttonsEnabled: true,
                    theme: IslandTheme.Obsidian,
                    isHighContrast: false,
                    reduceTransparency: false));

            // Toggle scope off/on and ensure caller transform reference is untouched.
            GlassButtonChrome.ApplyToWindow(
                window,
                LiquidGlassButtonStyleMath.ResolveScope(
                    buttonsEnabled: false,
                    theme: IslandTheme.Obsidian,
                    isHighContrast: false,
                    reduceTransparency: false));

            GlassButtonChrome.ApplyToWindow(
                window,
                LiquidGlassButtonStyleMath.ResolveScope(
                    buttonsEnabled: true,
                    theme: IslandTheme.LiquidGlass,
                    isHighContrast: false,
                    reduceTransparency: false));

            Assert.Same(customTransform, glassBorder.RenderTransform);
        });
    }

    private static void RunOnStaThread(Action action)
    {
        ExceptionDispatchInfo? captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        captured?.Throw();
    }
}
