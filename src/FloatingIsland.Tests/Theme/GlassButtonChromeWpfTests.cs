using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FloatingIsland.App.Controls;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Theme;
using Xunit.Abstractions;

namespace FloatingIsland.Tests.Theme;

public sealed class GlassButtonChromeWpfTests
{
    private readonly ITestOutputHelper _output;

    public GlassButtonChromeWpfTests(ITestOutputHelper output)
    {
        _output = output;
    }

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

    [Fact]
    public void GlassBorder_InsideSelectionTrack_SuppressesSelfGlassWhenScopeEnabled_AndRestoresWhenDisabled()
    {
        RunOnStaThread(() =>
        {
            var itemBorder = new GlassBorder
            {
                Variant = GlassSurfaceVariant.Tab,
                IsActiveSurface = true,
                Background = Brushes.SlateGray,
                Width = 80,
                Height = 28
            };
            var indicatorBorder = new GlassBorder
            {
                Variant = GlassSurfaceVariant.Tab,
                IsActiveSurface = true,
                IsTrackIndicator = true,
                Width = 80,
                Height = 28
            };
            var host = new Grid
            {
                Children = { indicatorBorder, itemBorder }
            };
            GlassButtonChrome.SetIsInsideSelectionTrack(host, true);
            GlassButtonChrome.SetIsScopeEnabled(host, true);

            Assert.True(GlassButtonChrome.GetIsInsideSelectionTrack(itemBorder));
            host.Measure(new Size(80, 28));
            host.Arrange(new Rect(0, 0, 80, 28));
            host.UpdateLayout();

            var onRender = typeof(GlassBorder).GetMethod("OnRender", BindingFlags.Instance | BindingFlags.NonPublic)!;

            // Tracked item draws ONLY a transparent hit-test rect (no double glass, no flat NavActiveBgBrush) when scope enabled.
            var itemVisual = new DrawingVisual();
            using (var dc = itemVisual.RenderOpen())
                onRender.Invoke(itemBorder, [dc]);
            Assert.False(itemVisual.ContentBounds.IsEmpty, "Tracked item must emit a transparent hit-test surface.");
            Assert.False(HasVisibleDrawing(itemVisual), "Tracked item should suppress visible drawing while scope is enabled.");

            // Shared track indicator DOES draw glass.
            var indicatorVisual = new DrawingVisual();
            using (var dc = indicatorVisual.RenderOpen())
                onRender.Invoke(indicatorBorder, [dc]);
            Assert.True(HasVisibleDrawing(indicatorVisual), "Track indicator pill must draw visible glass.");

            // When scope is disabled, tracked item restores its normal flat base fill rendering.
            GlassButtonChrome.SetIsScopeEnabled(host, false);
            var restoredVisual = new DrawingVisual();
            using (var dc = restoredVisual.RenderOpen())
                onRender.Invoke(itemBorder, [dc]);
            Assert.True(HasVisibleDrawing(restoredVisual), "Tracked item must restore flat fill when scope is disabled.");
        });
    }

    [Fact]
    public void GlassBorder_KeyboardFocus_ActivatesStandaloneGlassSurface()
    {
        RunOnStaThread(() =>
        {
            var border = new GlassBorder
            {
                Variant = GlassSurfaceVariant.Secondary,
                Width = 80,
                Height = 28
            };
            GlassButtonChrome.SetIsScopeEnabled(border, true);
            border.Measure(new Size(80, 28));
            border.Arrange(new Rect(0, 0, 80, 28));
            border.UpdateLayout();

            var onRender = typeof(GlassBorder).GetMethod("OnRender", BindingFlags.Instance | BindingFlags.NonPublic)!;

            // Rest state: strictly flat (no visible glass drawn, only optional transparent hit-test rect).
            var restVisual = new DrawingVisual();
            using (var dc = restVisual.RenderOpen())
                onRender.Invoke(border, [dc]);
            Assert.False(HasVisibleDrawing(restVisual));

            // Simulate host keyboard focus.
            var focusField = typeof(GlassBorder).GetField("_isKeyboardFocused", BindingFlags.Instance | BindingFlags.NonPublic)!;
            focusField.SetValue(border, true);

            var focusedVisual = new DrawingVisual();
            using (var dc = focusedVisual.RenderOpen())
                onRender.Invoke(border, [dc]);
            Assert.True(HasVisibleDrawing(focusedVisual));
        });
    }

    private static bool HasVisibleDrawing(DrawingVisual visual) =>
        HasVisibleDrawing(visual.Drawing);

    private static bool HasVisibleDrawing(Drawing? drawing)
    {
        if (drawing is null)
            return false;

        if (drawing is DrawingGroup group)
        {
            if (group.Opacity <= 0.0)
                return false;
            foreach (var child in group.Children)
            {
                if (HasVisibleDrawing(child))
                    return true;
            }
            return false;
        }

        if (drawing is GeometryDrawing geo)
        {
            if (IsVisibleBrush(geo.Brush))
                return true;
            if (geo.Pen is not null && geo.Pen.Thickness > 0.0 && IsVisibleBrush(geo.Pen.Brush))
                return true;
            return false;
        }

        return true;
    }

    private static bool IsVisibleBrush(Brush? brush)
    {
        if (brush is null || brush.Opacity <= 0.0)
            return false;

        if (brush is SolidColorBrush scb)
            return scb.Color.A > 0;

        if (brush is GradientBrush gb)
        {
            foreach (var stop in gb.GradientStops)
            {
                if (stop.Color.A > 0)
                    return true;
            }
            return false;
        }

        return true;
    }

    [Fact]
    public void GlassBorder_RepeatedRenderAtSteadyState_CachesResourcesWithMinimalAllocations()
    {
        RunOnStaThread(() =>
        {
            var border = new GlassBorder
            {
                Variant = GlassSurfaceVariant.Tab,
                IsActiveSurface = true,
                CornerRadius = new CornerRadius(12),
                Width = 84,
                Height = 28
            };
            GlassButtonChrome.SetIsScopeEnabled(border, true);
            GlassButtonChrome.SetIsLiquidGlassTheme(border, false);
            GlassButtonChrome.SetReduceTransparency(border, false);

            border.Measure(new Size(84, 28));
            border.Arrange(new Rect(0, 0, 84, 28));
            border.UpdateLayout();

            var onRender = typeof(GlassBorder).GetMethod("OnRender", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var visual = new DrawingVisual();
            var args = new object[1];

            // Warmup both render path and WPF DrawingContext pool.
            for (int i = 0; i < 20; i++)
            {
                using var dc = visual.RenderOpen();
                args[0] = dc;
                onRender.Invoke(border, args);
            }

            var bodyField = typeof(GlassBorder).GetField("_cachedBodyBrush", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var rimField = typeof(GlassBorder).GetField("_cachedRimPen", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var clipField = typeof(GlassBorder).GetField("_cachedClipGeom", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var firstBody = bodyField.GetValue(border);
            var firstRim = rimField.GetValue(border);
            var firstClip = clipField.GetValue(border);
            Assert.NotNull(firstBody);
            Assert.NotNull(firstRim);
            Assert.NotNull(firstClip);

            const int iterations = 500;
            // Measure empty RenderOpen baseline separately to isolate GlassBorder + RenderData command buffer overhead.
            long emptyBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < iterations; i++)
            {
                using var dc = visual.RenderOpen();
            }
            long emptyAfter = GC.GetAllocatedBytesForCurrentThread();

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < iterations; i++)
            {
                using var dc = visual.RenderOpen();
                args[0] = dc;
                onRender.Invoke(border, args);
            }
            long after = GC.GetAllocatedBytesForCurrentThread();

            Assert.Same(firstBody, bodyField.GetValue(border));
            Assert.Same(firstRim, rimField.GetValue(border));
            Assert.Same(firstClip, clipField.GetValue(border));

            double totalBytesPerRender = (after - before) / (double)iterations;
            double deltaBytesPerRender = ((after - before) - (emptyAfter - emptyBefore)) / (double)iterations;
            _output.WriteLine($"GlassBorder OnRender total: {totalBytesPerRender:F1} bytes/render | delta vs empty RenderOpen: {deltaBytesPerRender:F1} bytes/render (baseline total was 4688.0 bytes/render)");
            Assert.True(totalBytesPerRender < 750.0, $"Expected cached steady-state render total < 750 B/render (baseline 4688 B), got {totalBytesPerRender:F1} B/render.");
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
