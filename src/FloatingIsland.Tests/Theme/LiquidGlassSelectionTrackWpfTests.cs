using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using FloatingIsland.App.Controls;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Theme;

namespace FloatingIsland.Tests.Theme;

public sealed class LiquidGlassSelectionTrackWpfTests
{
    [Fact]
    public void Track_HidesIndicatorWhenScopeDisabled_AndInheritsScopeIntoVisualChild()
    {
        RunOnStaThread(() =>
        {
            var (window, track, btn1, _) = CreateTrackWindow(scopeEnabled: false);
            try
            {
                Assert.False(track.IndicatorPill.IsHitTestVisible);
                Assert.False(GlassButtonChrome.GetIsScopeEnabled(track.IndicatorPill));
                Assert.Equal(Visibility.Collapsed, track.IndicatorPill.Visibility);

                GlassButtonChrome.ApplyToWindow(
                    window,
                    LiquidGlassButtonStyleMath.ResolveScope(true, IslandTheme.LiquidGlass, false, false));
                track.UpdateLayout();

                Assert.True(GlassButtonChrome.GetIsScopeEnabled(track.IndicatorPill));
                Assert.True(GlassButtonChrome.GetIsLiquidGlassTheme(track.IndicatorPill));
                Assert.True(GlassButtonChrome.GetIsInsideSelectionTrack(btn1));
                Assert.Equal(Visibility.Visible, track.IndicatorPill.Visibility);

                GlassButtonChrome.ApplyToWindow(
                    window,
                    LiquidGlassButtonStyleMath.ResolveScope(true, IslandTheme.LiquidGlass, isHighContrast: true, false));
                track.UpdateLayout();

                Assert.False(GlassButtonChrome.GetIsScopeEnabled(track.IndicatorPill));
                Assert.Equal(Visibility.Collapsed, track.IndicatorPill.Visibility);
                Assert.False(track.IsAnimating);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Track_SnapsOnInitialLayout_ToSelectedItemBounds()
    {
        RunOnStaThread(() =>
        {
            var (window, track, btn1, _) = CreateTrackWindow(scopeEnabled: true);
            try
            {
                Assert.Equal(Visibility.Visible, track.IndicatorPill.Visibility);
                Assert.False(track.IsAnimating);
                Assert.Equal(0.0, track.CurrentPillRect.X, 1);
                Assert.Equal(btn1.ActualWidth, track.CurrentPillRect.Width, 1);
                Assert.Equal(btn1.ActualHeight, track.CurrentPillRect.Height, 1);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Track_SelectionChange_StartsSpringAnimation_AndRetargetsOnDynamicWidthChange()
    {
        RunOnStaThread(() =>
        {
            var (window, track, btn1, btn2) = CreateTrackWindow(scopeEnabled: true);
            try
            {
                Assert.Equal(60.0, track.CurrentPillRect.Width, 1);

                LiquidGlassSelectionTrack.SetIsItemSelected(btn1, false);
                LiquidGlassSelectionTrack.SetIsItemSelected(btn2, true);
                track.UpdateLayout();

                if (SystemParameters.ClientAreaAnimation)
                    Assert.True(track.IsAnimating, "Expected spring animation to start when visible selection changes.");

                // Simulate dynamic width change without changing selection (e.g. "Agent · Review").
                btn2.Width = 108;
                track.UpdateLayout();

                WaitUntilSettled(track);

                Assert.False(track.IsAnimating);
                Assert.Equal(btn1.ActualWidth, track.CurrentPillRect.X, 1);
                Assert.Equal(108.0, track.CurrentPillRect.Width, 1);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Track_SnapsOnVisibilityFalseToTrue_InsteadOfSlidingFromStalePosition()
    {
        RunOnStaThread(() =>
        {
            var (window, track, btn1, btn2) = CreateTrackWindow(scopeEnabled: true);
            try
            {
                Assert.Equal(0.0, track.CurrentPillRect.X, 1);

                track.Visibility = Visibility.Collapsed;
                track.UpdateLayout();

                LiquidGlassSelectionTrack.SetIsItemSelected(btn1, false);
                LiquidGlassSelectionTrack.SetIsItemSelected(btn2, true);

                track.Visibility = Visibility.Visible;
                track.UpdateLayout();

                Assert.False(track.IsAnimating);
                Assert.Equal(btn1.ActualWidth, track.CurrentPillRect.X, 1);
                Assert.Equal(btn2.ActualWidth, track.CurrentPillRect.Width, 1);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Track_IdleAfterSettle_HasZeroRenderCallbacks()
    {
        RunOnStaThread(() =>
        {
            var (window, track, _, _) = CreateTrackWindow(scopeEnabled: true);
            try
            {
                Assert.False(track.IsAnimating);

                int before = track.RenderTickCount;
                PumpDispatcherFor(TimeSpan.FromMilliseconds(200));
                int after = track.RenderTickCount;

                Assert.Equal(before, after);
                Assert.False(track.IsAnimating);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Track_ButtonsInsideTrack_HitTestFullBoundsWhenScopeEnabled()
    {
        RunOnStaThread(() =>
        {
            var template = new ControlTemplate(typeof(Button));
            var glassFactory = new FrameworkElementFactory(typeof(GlassBorder));
            glassFactory.SetValue(GlassBorder.VariantProperty, GlassSurfaceVariant.Tab);
            glassFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
            glassFactory.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            var textFactory = new FrameworkElementFactory(typeof(TextBlock));
            textFactory.SetValue(TextBlock.TextProperty, "A");
            textFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            textFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            glassFactory.AppendChild(textFactory);
            template.VisualTree = glassFactory;

            var btn1 = new Button { Width = 80, Height = 32, Template = template };
            var btn2 = new Button { Width = 80, Height = 32, Template = template };
            LiquidGlassSelectionTrack.SetIsItemSelected(btn1, true);

            var panel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Children = { btn1, btn2 }
            };
            var track = new LiquidGlassSelectionTrack
            {
                PillCornerRadius = new CornerRadius(11),
                Child = panel
            };
            var window = new Window
            {
                Width = 300,
                Height = 80,
                Left = -20000,
                Top = -20000,
                ShowActivated = false,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Opacity = 0.0,
                ShowInTaskbar = false,
                Content = track
            };

            GlassButtonChrome.ApplyToWindow(
                window,
                LiquidGlassButtonStyleMath.ResolveScope(true, IslandTheme.Obsidian, false, false));

            try
            {
                window.Show();
                window.UpdateLayout();
                PumpDispatcherFor(TimeSpan.FromMilliseconds(20));

                var hit1 = VisualTreeHelper.HitTest(track, new Point(4, 4));
                var hit2 = VisualTreeHelper.HitTest(track, new Point(84, 4));

                Assert.NotNull(hit1?.VisualHit);
                Assert.NotNull(hit2?.VisualHit);
                Assert.True(IsSameOrDescendantOf(hit1!.VisualHit, btn1), $"Expected hit inside btn1, got {hit1.VisualHit.GetType().Name}.");
                Assert.True(IsSameOrDescendantOf(hit2!.VisualHit, btn2), $"Expected hit inside btn2, got {hit2.VisualHit.GetType().Name}.");
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static bool IsSameOrDescendantOf(DependencyObject? visual, DependencyObject ancestor)
    {
        var current = visual;
        while (current is not null)
        {
            if (ReferenceEquals(current, ancestor))
                return true;
            current = current is Visual ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current);
        }
        return false;
    }

    private static (Window Window, LiquidGlassSelectionTrack Track, Button Btn1, Button Btn2) CreateTrackWindow(bool scopeEnabled)
    {
        var btn1 = new Button { Width = 60, Height = 28 };
        var btn2 = new Button { Width = 72, Height = 28 };
        LiquidGlassSelectionTrack.SetIsItemSelected(btn1, true);

        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { btn1, btn2 }
        };
        var track = new LiquidGlassSelectionTrack
        {
            PillCornerRadius = new CornerRadius(11),
            Child = panel
        };
        var window = new Window
        {
            Width = 300,
            Height = 80,
            Left = -20000,
            Top = -20000,
            ShowActivated = false,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Opacity = 0.0,
            ShowInTaskbar = false,
            Content = track
        };

        GlassButtonChrome.ApplyToWindow(
            window,
            LiquidGlassButtonStyleMath.ResolveScope(scopeEnabled, IslandTheme.Obsidian, false, false));

        window.Show();
        window.UpdateLayout();
        PumpDispatcherFor(TimeSpan.FromMilliseconds(20));
        return (window, track, btn1, btn2);
    }

    private sealed class CountingStackPanel : StackPanel
    {
        public int ArrangeCount { get; private set; }

        protected override Size ArrangeOverride(Size arrangeSize)
        {
            ArrangeCount++;
            return base.ArrangeOverride(arrangeSize);
        }
    }

    [Fact]
    public void Track_HorizontalSlide_DoesNotRearrangeChildPanel()
    {
        RunOnStaThread(() =>
        {
            var panel = new CountingStackPanel { Orientation = Orientation.Horizontal };
            var btn1 = new Button { Width = 60, Height = 32, Content = "A" };
            var btn2 = new Button { Width = 60, Height = 32, Content = "B" };
            LiquidGlassSelectionTrack.SetIsItemSelected(btn1, true);
            panel.Children.Add(btn1);
            panel.Children.Add(btn2);

            var track = new LiquidGlassSelectionTrack
            {
                Child = panel,
                PillCornerRadius = new CornerRadius(12)
            };
            var window = new Window
            {
                Width = 300,
                Height = 80,
                Left = -20000,
                Top = -20000,
                ShowActivated = false,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Opacity = 0.0,
                ShowInTaskbar = false,
                Content = track
            };

            GlassButtonChrome.ApplyToWindow(
                window,
                LiquidGlassButtonStyleMath.ResolveScope(true, IslandTheme.LiquidGlass, false, false));

            try
            {
                window.Show();
                window.UpdateLayout();
                PumpDispatcherFor(TimeSpan.FromMilliseconds(20));

                int arrangeBefore = panel.ArrangeCount;
                int layoutUpdatedCount = 0;
                void OnLayoutUpdated(object? s, EventArgs e) => layoutUpdatedCount++;
                track.LayoutUpdated += OnLayoutUpdated;
                try
                {
                    LiquidGlassSelectionTrack.SetIsItemSelected(btn1, false);
                    LiquidGlassSelectionTrack.SetIsItemSelected(btn2, true);
                    WaitUntilSettled(track);
                }
                finally
                {
                    track.LayoutUpdated -= OnLayoutUpdated;
                }

                Assert.True(track.CurrentPillRect.X > 30.0, $"Expected pill to slide toward btn2, got X={track.CurrentPillRect.X}");
                if (SystemParameters.ClientAreaAnimation)
                {
                    Assert.True(track.RenderTickCount > 0, "Expected spring render ticks during horizontal slide.");
                    Assert.True(
                        layoutUpdatedCount <= 1,
                        $"Expected <=1 LayoutUpdated across {track.RenderTickCount} slide ticks (was 55 before GPU transform fix), got {layoutUpdatedCount}.");
                }
                Assert.Equal(arrangeBefore, panel.ArrangeCount);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Track_UnsubscribesLayoutUpdatedOnUnload()
    {
        RunOnStaThread(() =>
        {
            var (window, track, _, _) = CreateTrackWindow(scopeEnabled: true);
            window.Close();
            PumpDispatcherFor(TimeSpan.FromMilliseconds(20));

            // Verify LayoutUpdated backing field has no handler after unload
            var field = typeof(LiquidGlassSelectionTrack).GetField(
                "_subscribedLayoutUpdated",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(field);
            Assert.False((bool)field!.GetValue(track)!);
        });
    }

    private static void WaitUntilSettled(LiquidGlassSelectionTrack track)
    {
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (track.IsAnimating && DateTime.UtcNow < deadline)
        {
            PumpDispatcherFor(TimeSpan.FromMilliseconds(25));
        }
    }

    private static void PumpDispatcherFor(TimeSpan duration)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = duration };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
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
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        captured?.Throw();
    }
}
