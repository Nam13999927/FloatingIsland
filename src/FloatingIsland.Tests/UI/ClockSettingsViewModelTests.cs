using System.Windows;
using FloatingIsland.App.ViewModels;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.LocalSend;
using FloatingIsland.Core.Security;
using FloatingIsland.Core.Theme;

namespace FloatingIsland.Tests.UI;

public sealed class ClockSettingsViewModelTests
{
    private static readonly object AppInitLock = new();

    private static (SettingsViewModel Vm, AppSettings Settings, SettingsStore Store, string Dir) CreateVm(AppSettings? seed = null)
    {
        var dir = Path.Combine(Path.GetTempPath(), "fi-ui-clk-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var settings = seed ?? new AppSettings();
        var storePath = Path.Combine(dir, "settings.json");
        var settingsStore = new SettingsStore(storePath);
        var secretStore = new DpapiSecretStore();
        var certInfo = new LocalSendCertificateProvider(Path.Combine(dir, "cert.dpapi"), secretStore).GetOrCreateCertificate();
        var peers = new PeerRegistry(certInfo.Sha256Fingerprint);
        var trusted = new TrustedDeviceStore(settings, () => { });
        var server = new LocalSendServer(settings, certInfo, peers, trusted);
        var discovery = new LocalSendDiscoveryService(peers, server.BuildSelfInfo, certInfo.Certificate);
        var vm = new SettingsViewModel(settings, settingsStore, server, discovery, peers);
        return (vm, settings, settingsStore, dir);
    }

    private static void Cleanup(SettingsViewModel vm, string dir)
    {
        try { vm.Dispose(); } catch { }
        try { Directory.Delete(dir, true); } catch { }
    }

    private static void RunOnStaThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                lock (AppInitLock)
                {
                    if (!UriParser.IsKnownScheme("pack"))
                    {
                        _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
                    }
                    if (Application.Current is null)
                    {
                        try
                        {
                            _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                        }
                        catch (InvalidOperationException)
                        {
                            // Another parallel WPF test fixture already initialized Application in this AppDomain.
                        }
                    }
                }

                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [Fact]
    public void SelectClockStyle_ResetsWeightStepToZeroAndPersists()
    {
        var (vm, settings, store, dir) = CreateVm();
        try
        {
            Assert.Equal(ClockFaceStyle.Default, vm.SelectedClockStyle);
            Assert.Equal(8, vm.ClockStyleOptions.Count);
            Assert.Equal(8, vm.ClockPresetColorOptions.Count);
            Assert.Equal(2, vm.ClockMaterialOptions.Count);
            Assert.Equal(2, vm.ClockPreviewSurfaceOptions.Count);

            // Drag weight slider to step 2 on Default
            vm.ClockWeightSliderValue = 2;
            Assert.Equal(2, vm.ClockWeightStep);
            Assert.Equal(2, settings.ClockWeightStep);

            // Switch from Default to Rounded via command
            vm.SelectClockStyleCommand.Execute(ClockFaceStyle.Rounded);

            Assert.Equal(ClockFaceStyle.Rounded, vm.SelectedClockStyle);
            Assert.Equal(0, vm.ClockWeightStep);
            Assert.Equal(3.0, vm.ClockWeightSliderValue);
            Assert.Equal(700, ClockFaceMath.ResolveWeight(vm.SelectedClockStyle, vm.ClockWeightStep, ClockFaceSurfaceKind.Preview36));
            Assert.True(vm.ClockStyleOptions.Single(o => o.Style == ClockFaceStyle.Rounded).IsSelected);
            Assert.False(vm.ClockStyleOptions.Single(o => o.Style == ClockFaceStyle.Default).IsSelected);

            Assert.Equal(ClockFaceStyle.Rounded, settings.ClockStyle);
            Assert.Equal(0, settings.ClockWeightStep);

            var reloaded = store.Load();
            Assert.Equal(ClockFaceStyle.Rounded, reloaded.ClockStyle);
            Assert.Equal(0, reloaded.ClockWeightStep);
        }
        finally
        {
            Cleanup(vm, dir);
        }
    }

    [Fact]
    public void SelectRails_DisablesWeightSlider()
    {
        var (vm, _, _, dir) = CreateVm();
        try
        {
            foreach (var spec in ClockFaceCatalog.Styles)
            {
                vm.SelectClockStyleCommand.Execute(spec.Style);
                bool expectedEnabled = spec.Style != ClockFaceStyle.Rails;
                Assert.Equal(expectedEnabled, vm.IsClockWeightSliderEnabled);
            }
        }
        finally
        {
            Cleanup(vm, dir);
        }
    }

    [Fact]
    public void ColorShadeAndMaterial_UpdateAndPersist()
    {
        var (vm, settings, store, dir) = CreateVm();
        try
        {
            vm.ClockColorHex = "#7DD3FC";
            vm.ClockColorShade = 0.55;
            vm.SelectedClockMaterial = ClockFaceMaterial.Glass;

            Assert.Equal("#7DD3FC", settings.ClockColorHex);
            Assert.Equal(0.55, settings.ClockColorShade, precision: 3);
            Assert.Equal(ClockFaceMaterial.Glass, settings.ClockMaterial);

            vm.Dispose();

            var reloaded = store.Load();
            Assert.Equal("#7DD3FC", reloaded.ClockColorHex);
            Assert.Equal(0.55, reloaded.ClockColorShade, precision: 3);
            Assert.Equal(ClockFaceMaterial.Glass, reloaded.ClockMaterial);
        }
        finally
        {
            Cleanup(vm, dir);
        }
    }

    [Fact]
    public void IsClockColorContrastClamped_TracksActiveIslandTheme()
    {
        var (vm, _, _, dir) = CreateVm();
        try
        {
            // Dark #101018 is clamped lighter on both Obsidian (ratio ~1.04 < 4.5)
            // and LiquidGlass worst-case #6B6B6B (enforced L_fg > L_bg polarity).
            // Mid-gray #606068 is also clamped lighter on LiquidGlass.
            vm.ClockColorHex = "#101018";
            vm.ClockColorShade = 0.75;

            vm.SelectedTheme = IslandTheme.Obsidian;
            ClockFaceMath.ResolveEffectiveColor("#101018", 0.75, ClockFaceMaterial.Solid, IslandTheme.Obsidian, out bool expectedObsidianDark);
            Assert.True(expectedObsidianDark);
            Assert.True(vm.IsClockColorContrastClamped);
            Assert.Equal("#101018", vm.ClockColorHex);

            vm.SelectedTheme = IslandTheme.LiquidGlass;
            Assert.True(vm.IsClockColorContrastClamped);
            Assert.Equal("#101018", vm.ClockColorHex);

            vm.ClockColorHex = "#606068";
            ClockFaceMath.ResolveEffectiveColor("#606068", 0.75, ClockFaceMaterial.Solid, IslandTheme.LiquidGlass, out bool expectedLiquidMidGray);
            Assert.True(expectedLiquidMidGray);
            Assert.True(vm.IsClockColorContrastClamped);
            Assert.Equal("#606068", vm.ClockColorHex);

            // Cyan #7DD3FC passes contrast on both Obsidian and LiquidGlass.
            vm.ClockColorHex = "#7DD3FC";
            vm.SelectedTheme = IslandTheme.Obsidian;
            Assert.False(vm.IsClockColorContrastClamped);
            Assert.Equal("#7DD3FC", vm.ClockColorHex);

            vm.SelectedTheme = IslandTheme.LiquidGlass;
            Assert.False(vm.IsClockColorContrastClamped);
            Assert.Equal("#7DD3FC", vm.ClockColorHex);
        }
        finally
        {
            Cleanup(vm, dir);
        }
    }

    [Fact]
    public void ClockPreviewDateTypography_MatchesStyleStretchAndInterFallback()
    {
        RunOnStaThread(() =>
        {
            var (vm, _, _, dir) = CreateVm();
            try
            {
                vm.SelectClockStyleCommand.Execute(ClockFaceStyle.Condensed);
                Assert.Equal(FontStretches.Condensed, vm.ClockPreviewDateFontStretch);
                Assert.NotNull(vm.ClockPreviewDateFontFamily);

                vm.SelectClockStyleCommand.Execute(ClockFaceStyle.Stencil);
                Assert.Equal(FontStretches.Normal, vm.ClockPreviewDateFontStretch);
                Assert.Contains("Inter", vm.ClockPreviewDateFontFamily.Source, StringComparison.OrdinalIgnoreCase);

                vm.SelectClockStyleCommand.Execute(ClockFaceStyle.Rails);
                Assert.Equal(FontStretches.Normal, vm.ClockPreviewDateFontStretch);
                Assert.Contains("Inter", vm.ClockPreviewDateFontFamily.Source, StringComparison.OrdinalIgnoreCase);

                vm.ResetClockColorCommand.Execute(null);
                Assert.Equal(ClockFaceMath.DefaultColorHex, vm.ClockColorHex);
                Assert.Equal(ClockFaceMath.DefaultShade, vm.ClockColorShade, precision: 3);
                Assert.Contains("Wireless-Device-Battery-Monitor", vm.FontLicensesSummary, StringComparison.Ordinal);
                Assert.Contains("JetBrains Mono", vm.FontLicensesSummary, StringComparison.Ordinal);
            }
            finally
            {
                Cleanup(vm, dir);
            }
        });
    }

    [Fact]
    public void ClockControls_InstantiateAndApplyTemplateWithoutXamlError()
    {
        RunOnStaThread(() =>
        {
            var host = new System.Windows.Controls.Grid();
            host.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/FloatingIsland;component/Theme/DesignTokens.xaml")
            });
            host.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/FloatingIsland;component/Theme/LucideIcons.xaml")
            });
            host.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/FloatingIsland;component/Theme/Styles.xaml")
            });

            var slider = new FloatingIsland.App.Controls.TaperedWeightSlider
            {
                Width = 220,
                Height = 32,
                Value = 3
            };
            var popover = new FloatingIsland.App.Controls.ClockColorPickerPopover();
            host.Children.Add(slider);
            host.Children.Add(popover);

            Assert.True(slider.ApplyTemplate());
            Assert.True(popover.ApplyTemplate());
            host.Measure(new Size(260, 80));
            host.Arrange(new Rect(0, 0, 260, 80));
            host.UpdateLayout();
            Assert.Equal(1.0, slider.Minimum);
            Assert.Equal(5.0, slider.Maximum);
            Assert.Equal(3.0, slider.Value);

            Assert.NotNull(popover.FindName("ColorPopup"));
            Assert.NotNull(popover.FindName("SvSurface"));
            Assert.NotNull(popover.FindName("HueSlider"));
            Assert.NotNull(popover.FindName("HexInputBox"));
            Assert.False(popover.IsOpen);
            popover.ColorHex = "#7DD3FC";
            Assert.Equal("#7DD3FC", popover.ColorHex);
            popover.IsColorContrastClamped = true;
            Assert.True(popover.IsColorContrastClamped);

            Assert.NotNull(host.TryFindResource("PillFocusVisualStyle"));
            Assert.NotNull(host.TryFindResource("RoundedFocusVisualStyle"));
            Assert.NotNull(host.TryFindResource("SubtleActionPillStyle"));
            Assert.NotNull(host.TryFindResource("DarkTextBoxStyle"));
            Assert.NotNull(host.TryFindResource("AppFontFamily"));
        });
    }

    [Fact]
    public void ShowClockPreviewDate_HiddenInUltraThin24_AndCommandsEmitSingleVisualSettingsChanged()
    {
        var (vm, _, _, dir) = CreateVm();
        try
        {
            vm.ShowClockDateOnPill = true;
            vm.SelectedClockPreviewSurface = ClockFaceSurfaceKind.Preview36;
            Assert.True(vm.ShowClockPreviewDate);

            vm.SelectedClockPreviewSurface = ClockFaceSurfaceKind.Preview24;
            Assert.False(vm.ShowClockPreviewDate);

            int visualEvents = 0;
            vm.VisualSettingsChanged += () => visualEvents++;

            vm.SelectClockStyleCommand.Execute(ClockFaceStyle.Serif);
            Assert.Equal(1, visualEvents);

            visualEvents = 0;
            vm.SelectClockPresetColorCommand.Execute("#7DD3FC");
            Assert.Equal(1, visualEvents);

            visualEvents = 0;
            vm.ResetClockColorCommand.Execute(null);
            Assert.Equal(1, visualEvents);
        }
        finally
        {
            Cleanup(vm, dir);
        }
    }
}
