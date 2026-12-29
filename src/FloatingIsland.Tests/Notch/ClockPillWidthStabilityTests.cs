using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using FloatingIsland.App.Controls;
using FloatingIsland.App.Services;
using FloatingIsland.App.ViewModels;
using FloatingIsland.App.Views;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.LocalSend;
using FloatingIsland.Core.Theme;
using FloatingIsland.Platform.Media;

namespace FloatingIsland.Tests.Notch;

public sealed class ClockPillWidthStabilityTests
{
    private static readonly object AppInitLock = new();

    [Fact]
    public void ComputeLockedClockPillWidths_AreInvariantAcrossMinuteAndSecondTicks()
    {
        RunOnStaThread(() =>
        {
            EnsureWpfApplicationPackUriSupport();

            var culture = CultureInfo.InvariantCulture;
            const string sampleDate = "Wed, 29/12";
            string[] minuteSamples24 = ["11:11", "08:08", "23:59"];
            string[] secondSamples24 = ["11:11:11", "08:08:08", "23:59:59"];
            string[] minuteSamples12 = ["11:11 AM", "08:08 AM", "12:59 AM", "08:08 PM", "12:59 PM"];
            string[] secondSamples12 = ["11:11:11 AM", "08:08:08 AM", "12:59:59 AM", "08:08:08 PM", "12:59:59 PM"];

            foreach (var spec in ClockFaceCatalog.Styles)
            {
                foreach (bool use24Hour in new[] { true, false })
                {
                    foreach (bool showSeconds in new[] { false, true })
                    {
                        double expectedFullPill = NotchWindow.ComputeLockedClockPillWidth(
                            isUltraThin: false,
                            showDate: false,
                            dateText: null,
                            use24Hour: use24Hour,
                            showSeconds: showSeconds,
                            culture: culture,
                            style: spec.Style,
                            weightStep: 0,
                            pixelsPerDip: 1.0);

                        double expectedFullPillWithDate = NotchWindow.ComputeLockedClockPillWidth(
                            isUltraThin: false,
                            showDate: true,
                            dateText: sampleDate,
                            use24Hour: use24Hour,
                            showSeconds: showSeconds,
                            culture: culture,
                            style: spec.Style,
                            weightStep: 0,
                            pixelsPerDip: 1.0);

                        double expectedUltraThin = NotchWindow.ComputeLockedClockPillWidth(
                            isUltraThin: true,
                            showDate: false,
                            dateText: null,
                            use24Hour: use24Hour,
                            showSeconds: showSeconds,
                            culture: culture,
                            style: spec.Style,
                            weightStep: 0,
                            pixelsPerDip: 1.0);

                        string[] samples = (use24Hour, showSeconds) switch
                        {
                            (true, false) => minuteSamples24,
                            (true, true) => secondSamples24,
                            (false, false) => minuteSamples12,
                            (false, true) => secondSamples12
                        };

                        var pillMeasuresByMeridiem = new Dictionary<string, double>(StringComparer.Ordinal);
                        var ultraMeasuresByMeridiem = new Dictionary<string, double>(StringComparer.Ordinal);

                        foreach (string sample in samples)
                        {
                            Assert.Equal(expectedFullPill, NotchWindow.ComputeLockedClockPillWidth(
                                false, false, null, use24Hour, showSeconds, culture, spec.Style, 0, 1.0));
                            Assert.Equal(expectedFullPillWithDate, NotchWindow.ComputeLockedClockPillWidth(
                                false, true, sampleDate, use24Hour, showSeconds, culture, spec.Style, 0, 1.0));
                            Assert.Equal(expectedUltraThin, NotchWindow.ComputeLockedClockPillWidth(
                                true, false, null, use24Hour, showSeconds, culture, spec.Style, 0, 1.0));

                            var pillControl = new ClockFaceText
                            {
                                Text = sample,
                                ClockStyle = spec.Style,
                                WeightStep = 0,
                                SurfaceKind = ClockFaceSurfaceKind.Pill36
                            };
                            pillControl.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

                            var ultraControl = new ClockFaceText
                            {
                                Text = sample,
                                ClockStyle = spec.Style,
                                WeightStep = 0,
                                SurfaceKind = ClockFaceSurfaceKind.UltraThin24
                            };
                            ultraControl.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

                            string meridiemKey = use24Hour ? "24h" : sample[^2..];
                            if (pillMeasuresByMeridiem.TryGetValue(meridiemKey, out double expectedPillMeasure))
                                Assert.Equal(expectedPillMeasure, pillControl.DesiredSize.Width, precision: 2);
                            else
                                pillMeasuresByMeridiem[meridiemKey] = pillControl.DesiredSize.Width;

                            if (ultraMeasuresByMeridiem.TryGetValue(meridiemKey, out double expectedUltraMeasure))
                                Assert.Equal(expectedUltraMeasure, ultraControl.DesiredSize.Width, precision: 2);
                            else
                                ultraMeasuresByMeridiem[meridiemKey] = ultraControl.DesiredSize.Width;
                        }
                    }
                }
            }
        });
    }

    [Fact]
    public void ComputeLockedClockPillWidths_RespectSpecCeilings()
    {
        RunOnStaThread(() =>
        {
            EnsureWpfApplicationPackUriSupport();

            var culture = CultureInfo.InvariantCulture;
            const string sampleDate = "Wed, 29/12";

            foreach (var spec in ClockFaceCatalog.Styles)
            {
                for (int weightStep = 0; weightStep <= 5; weightStep++)
                {
                    foreach (bool use24Hour in new[] { true, false })
                    {
                        foreach (bool showSeconds in new[] { false, true })
                        {
                            double clockOnly = NotchWindow.ComputeLockedClockPillWidth(
                                isUltraThin: false,
                                showDate: false,
                                dateText: null,
                                use24Hour: use24Hour,
                                showSeconds: showSeconds,
                                culture: culture,
                                style: spec.Style,
                                weightStep: weightStep,
                                pixelsPerDip: 1.0);

                            double clockWithDate = NotchWindow.ComputeLockedClockPillWidth(
                                isUltraThin: false,
                                showDate: true,
                                dateText: sampleDate,
                                use24Hour: use24Hour,
                                showSeconds: showSeconds,
                                culture: culture,
                                style: spec.Style,
                                weightStep: weightStep,
                                pixelsPerDip: 1.0);

                            double ultraThin = NotchWindow.ComputeLockedClockPillWidth(
                                isUltraThin: true,
                                showDate: false,
                                dateText: null,
                                use24Hour: use24Hour,
                                showSeconds: showSeconds,
                                culture: culture,
                                style: spec.Style,
                                weightStep: weightStep,
                                pixelsPerDip: 1.0);

                            Assert.InRange(clockOnly, 132.0, 196.0);
                            Assert.InRange(clockWithDate, 196.0, 284.0);
                            Assert.InRange(ultraThin, 96.0, 160.0);
                        }
                    }
                }
            }
        });
    }

    [Fact]
    public void NotchViewModel_SyncVisualSettings_PropagatesClockFaceAndDateFallback()
    {
        RunOnStaThread(() =>
        {
            EnsureWpfApplicationPackUriSupport();

            var settings = new AppSettings();
            using var mediaService = new MediaSessionService();
            using var spectrumService = new WasapiSpectrumService();
            using var nowVm = new NowTabViewModel(settings, mediaService, spectrumService);
            var localSendVm = CreateLocalSendViewModel(settings);
            var vm = new NotchViewModel(settings, nowVm, localSendVm);

            var interFamily = ClockFontRegistry.GetFontFamily(ClockFaceStyle.Default);

            settings.ClockStyle = ClockFaceStyle.Stencil;
            settings.ClockWeightStep = 3;
            settings.ClockColorHex = "#7DD3FC";
            settings.ClockColorShade = 0.5;
            settings.ClockMaterial = ClockFaceMaterial.Glass;
            settings.Theme = IslandTheme.MidnightGlass;
            settings.ShowClockDateOnPill = true;

            vm.SyncVisualSettings();

            Assert.Equal(ClockFaceStyle.Stencil, vm.ClockStyle);
            Assert.Equal(3, vm.ClockWeightStep);
            Assert.Equal("#7DD3FC", vm.ClockColorHex);
            Assert.Equal(0.5, vm.ClockColorShade, precision: 3);
            Assert.Equal(ClockFaceMaterial.Glass, vm.ClockMaterial);
            Assert.Equal(IslandTheme.MidnightGlass, vm.ActiveIslandTheme);
            Assert.True(vm.ShowClockDateOnPill);
            Assert.Same(interFamily, vm.ClockDateFontFamily);
            Assert.Equal(FontStretches.Normal, vm.ClockDateFontStretch);

            settings.ClockStyle = ClockFaceStyle.Rails;
            vm.SyncVisualSettings();

            Assert.Equal(ClockFaceStyle.Rails, vm.ClockStyle);
            Assert.Same(interFamily, vm.ClockDateFontFamily);
            Assert.Equal(FontStretches.Normal, vm.ClockDateFontStretch);

            settings.ClockStyle = ClockFaceStyle.Condensed;
            vm.SyncVisualSettings();

            Assert.Equal(ClockFaceStyle.Condensed, vm.ClockStyle);
            Assert.Same(ClockFontRegistry.GetDateFontFamily(ClockFaceStyle.Condensed), vm.ClockDateFontFamily);
            Assert.Equal(FontStretches.Condensed, vm.ClockDateFontStretch);
        });
    }

    [Fact]
    public void NotchViewModel_SyncAccessibilityState_UpdatesHighContrastAndDateBrush()
    {
        RunOnStaThread(() =>
        {
            EnsureWpfApplicationPackUriSupport();

            var settings = new AppSettings { ClockColorHex = "#7DD3FC" };
            using var mediaService = new MediaSessionService();
            using var spectrumService = new WasapiSpectrumService();
            using var nowVm = new NowTabViewModel(settings, mediaService, spectrumService);
            var localSendVm = CreateLocalSendViewModel(settings);
            var vm = new NotchViewModel(settings, nowVm, localSendVm);

            vm.SyncAccessibilityState(isHighContrast: true, reduceTransparency: true);

            Assert.True(vm.IsHighContrastActive);
            Assert.True(vm.IsReduceTransparencyActive);
            Assert.Same(SystemColors.WindowTextBrush, vm.ClockDateBrush);

            vm.SyncAccessibilityState(isHighContrast: false, reduceTransparency: false);

            Assert.False(vm.IsHighContrastActive);
            Assert.False(vm.IsReduceTransparencyActive);
            Assert.NotSame(SystemColors.WindowTextBrush, vm.ClockDateBrush);
            Assert.True(vm.ClockDateBrush.IsFrozen);
        });
    }

    private static LocalSendTabViewModel CreateLocalSendViewModel(AppSettings settings)
    {
        var peerRegistry = new PeerRegistry("test-fp");
        var selfInfo = new LocalSendDeviceInfo("TestPC", "2.1", "Windows", "desktop", "test-fp", 53317, "https", false);
        var discovery = new LocalSendDiscoveryService(peerRegistry, () => selfInfo);
        var client = new LocalSendClient(selfInfo);
        var tray = new FileTrayStore();
        return new LocalSendTabViewModel(peerRegistry, discovery, client, tray, settings);
    }

    private static void EnsureWpfApplicationPackUriSupport()
    {
        lock (AppInitLock)
        {
            if (Application.Current is null)
            {
                try
                {
                    _ = new Application();
                }
                catch (InvalidOperationException) when (Application.Current is not null)
                {
                    // Another parallel test fixture initialized WPF Application first.
                }
            }
        }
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
