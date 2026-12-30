using System.Runtime.InteropServices;
using FloatingIsland.App.Controls;
using FloatingIsland.App.ViewModels;
using FloatingIsland.App.Views;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Notch;
using FloatingIsland.Platform.Media;
using NAudio.Wave;

namespace FloatingIsland.Tests.Platform;

public sealed class SpectrumOptimizationTests
{
    [Fact]
    public void WasapiSpectrumService_ThrottlesEmitToApprox30Hz()
    {
        var session = new FakeCaptureSession();
        using var service = new WasapiSpectrumService(() => session, reconnectDelayMs: 50, deviceSwitchDebounceMs: 10, minEmitIntervalMs: 33);

        int emitCount = 0;
        service.SpectrumUpdated += _ => Interlocked.Increment(ref emitCount);
        service.Start();

        // Prime ring buffer >= 256 frames (512 stereo float samples = 4096 bytes)
        var samples = new float[512 * 2];
        for (int i = 0; i < 512; i++)
        {
            float v = MathF.Sin(2f * MathF.PI * i / 32f) * 0.4f;
            samples[i * 2] = v;
            samples[i * 2 + 1] = v;
        }
        byte[] bytes = MemoryMarshal.AsBytes(samples.AsSpan()).ToArray();

        for (int i = 0; i < 10; i++)
            session.Push(bytes);

        // 10 immediate callbacks should only emit once (throttled to >= 33 ms)
        Assert.Equal(1, emitCount);
    }

    [Fact]
    public void WasapiSpectrumService_EmitsDistinctArrayInstances()
    {
        var session = new FakeCaptureSession();
        using var service = new WasapiSpectrumService(() => session, reconnectDelayMs: 50, deviceSwitchDebounceMs: 10, minEmitIntervalMs: 0);

        var emitted = new List<float[]>();
        service.SpectrumUpdated += arr => emitted.Add(arr);
        service.Start();

        var samples = new float[512 * 2];
        for (int i = 0; i < 512; i++)
        {
            float v = MathF.Sin(2f * MathF.PI * i / 32f) * 0.4f;
            samples[i * 2] = v;
            samples[i * 2 + 1] = v;
        }
        byte[] bytes = MemoryMarshal.AsBytes(samples.AsSpan()).ToArray();

        session.Push(bytes);
        session.Push(bytes);
        session.Push(bytes);

        Assert.Equal(3, emitted.Count);
        Assert.NotSame(emitted[0], emitted[1]);
        Assert.NotSame(emitted[1], emitted[2]);
        Assert.NotSame(emitted[0], emitted[2]);
    }

    [Fact]
    public void WasapiSpectrumService_LivePipelineEmitsSixBandsAndSixZerosOnStop()
    {
        var session = new FakeCaptureSession();
        using var service = new WasapiSpectrumService(() => session, reconnectDelayMs: 50, deviceSwitchDebounceMs: 10, minEmitIntervalMs: 0);

        float[]? last = null;
        service.SpectrumUpdated += arr => last = arr;
        service.Start();

        var samples = new float[512 * 2];
        for (int i = 0; i < 512; i++)
        {
            float v = MathF.Sin(2f * MathF.PI * 440f * i / 48000f) * 0.4f;
            samples[i * 2] = v;
            samples[i * 2 + 1] = v;
        }
        session.Push(MemoryMarshal.AsBytes(samples.AsSpan()).ToArray());

        Assert.NotNull(last);
        Assert.Equal(WasapiSpectrumService.LiveBandCount, last!.Length);
        Assert.Equal(6, last.Length);
        Assert.Contains(last, v => v > 0.05f);

        service.Stop();
        Assert.NotNull(last);
        Assert.Equal(6, last!.Length);
        Assert.All(last, v => Assert.Equal(0f, v));
    }

    [Fact]
    public void WasapiSpectrumService_Pcm16LiveCapture_EmitsSixNonZeroBands()
    {
        var session = new FakeCaptureSession(new WaveFormat(48000, 16, 2));
        using var service = new WasapiSpectrumService(() => session, reconnectDelayMs: 50, deviceSwitchDebounceMs: 10, minEmitIntervalMs: 0);

        float[]? last = null;
        service.SpectrumUpdated += arr => last = arr;
        service.Start();

        var samples = new short[2048 * 2];
        for (int i = 0; i < 2048; i++)
        {
            short v = (short)(MathF.Sin(2f * MathF.PI * 250f * i / 48000f) * 16000f);
            samples[i * 2] = v;
            samples[i * 2 + 1] = v;
        }
        session.Push(MemoryMarshal.AsBytes(samples.AsSpan()).ToArray());

        Assert.NotNull(last);
        Assert.Equal(WasapiSpectrumService.LiveBandCount, last!.Length);
        Assert.Contains(last, v => v > 0.05f);
    }

    [Fact]
    public void NowTabViewModel_VisibilityGate_StopsAndRestartsSpectrumService()
    {
        var session = new FakeCaptureSession();
        using var spectrum = new WasapiSpectrumService(() => session, reconnectDelayMs: 50, deviceSwitchDebounceMs: 10, minEmitIntervalMs: 0);
        using var media = new MediaSessionService();
        var settings = new AppSettings { EnableMusicSpectrum = true };
        using var vm = new NowTabViewModel(settings, media, spectrum);

        Assert.True(vm.IsSpectrumVisible);
        vm.SetSpectrumVisible(false);
        Assert.False(vm.IsSpectrumVisible);
        Assert.False(spectrum.IsRunning);

        // Simulate active playback while spectrum is hidden -> must NOT start WASAPI
        vm.ApplyPlaybackStateForSpectrumTest(hasSession: true, isPlaying: true);
        Assert.False(spectrum.IsRunning);

        // Making any spectrum host visible must immediately start WASAPI
        vm.SetSpectrumVisible(true);
        Assert.True(spectrum.IsRunning);

        // Hiding again must stop WASAPI immediately
        vm.SetSpectrumVisible(false);
        Assert.False(spectrum.IsRunning);
    }

    [Fact]
    public void SpectrumBars_ShouldInvalidateBars_ComparesAgainstLastRenderedLevels()
    {
        ReadOnlySpan<float> lastRendered = new[] { 0.50f, 0.50f, 0.50f, 0.50f };
        // Small delta < 0.25 px over a 12 px tall bar (0.01 * 12 = 0.12 px)
        ReadOnlySpan<float> tinyDelta = new[] { 0.49f, 0.50f, 0.50f, 0.50f };
        Assert.False(SpectrumBars.ShouldInvalidateBars(tinyDelta, lastRendered, barMaxHeightPx: 12.0, colorsChanged: false, pixelThreshold: 0.25));

        // Slow release tail accumulated from lastRendered: 0.03 * 12 = 0.36 px >= 0.25 px -> MUST invalidate
        ReadOnlySpan<float> accumulatedDelta = new[] { 0.47f, 0.50f, 0.50f, 0.50f };
        Assert.True(SpectrumBars.ShouldInvalidateBars(accumulatedDelta, lastRendered, barMaxHeightPx: 12.0, colorsChanged: false, pixelThreshold: 0.25));

        // Color change always invalidates even with zero height delta
        Assert.True(SpectrumBars.ShouldInvalidateBars(lastRendered, lastRendered, barMaxHeightPx: 12.0, colorsChanged: true, pixelThreshold: 0.25));
    }

    [Fact]
    public void SpectrumBars_FrameGate_CapsAt60HzWithoutDropping60HzDisplays()
    {
        // 8 ms apart (120/144 Hz tick) -> skip
        Assert.False(SpectrumBars.ShouldRunRenderTick(TimeSpan.FromMilliseconds(8)));
        // 16 ms apart (60 Hz tick with slight VSync jitter) -> allow (1/65s = 15.38ms)
        Assert.True(SpectrumBars.ShouldRunRenderTick(TimeSpan.FromMilliseconds(16)));
        // 33 ms apart -> allow
        Assert.True(SpectrumBars.ShouldRunRenderTick(TimeSpan.FromMilliseconds(33)));
    }

    [Fact]
    public void NotchWindow_ShouldSpectrumBeVisible_CoversAllFourRealHosts()
    {
        // Hidden or GameMode -> never visible
        Assert.False(NotchWindow.ShouldSpectrumBeVisible(
            windowVisible: false, isGameMode: false, isPillShape: true,
            state: NotchVisualState.FullPill, activeOuterMode: OuterPillMode.Media,
            activeSatellite: SatelliteActivityKind.None, activeTab: NotchTabKind.Now,
            isMusicSpectrumEnabled: true, showSpectrumOnUltraThin: true,
            hasMedia: true, isLyricsPaneSelected: true, hasSyncedLyrics: false, hasPlainLyrics: false));

        Assert.False(NotchWindow.ShouldSpectrumBeVisible(
            windowVisible: true, isGameMode: true, isPillShape: true,
            state: NotchVisualState.FullPill, activeOuterMode: OuterPillMode.Media,
            activeSatellite: SatelliteActivityKind.None, activeTab: NotchTabKind.Now,
            isMusicSpectrumEnabled: true, showSpectrumOnUltraThin: true,
            hasMedia: true, isLyricsPaneSelected: true, hasSyncedLyrics: false, hasPlainLyrics: false));

        // Host 1: Satellite media (visible ONLY in Pill shape + collapsed drag-strip state)
        Assert.True(NotchWindow.ShouldSpectrumBeVisible(
            windowVisible: true, isGameMode: false, isPillShape: true,
            state: NotchVisualState.AutoHidden, activeOuterMode: OuterPillMode.Clock,
            activeSatellite: SatelliteActivityKind.Media, activeTab: NotchTabKind.Now,
            isMusicSpectrumEnabled: true, showSpectrumOnUltraThin: false,
            hasMedia: true, isLyricsPaneSelected: false, hasSyncedLyrics: true, hasPlainLyrics: false));

        // Satellite media collapsed in Notch shape or Expanded state -> false
        Assert.False(NotchWindow.ShouldSpectrumBeVisible(
            windowVisible: true, isGameMode: false, isPillShape: false,
            state: NotchVisualState.AutoHidden, activeOuterMode: OuterPillMode.Clock,
            activeSatellite: SatelliteActivityKind.Media, activeTab: NotchTabKind.Now,
            isMusicSpectrumEnabled: true, showSpectrumOnUltraThin: false,
            hasMedia: true, isLyricsPaneSelected: false, hasSyncedLyrics: true, hasPlainLyrics: false));

        Assert.False(NotchWindow.ShouldSpectrumBeVisible(
            windowVisible: true, isGameMode: false, isPillShape: true,
            state: NotchVisualState.Expanded, activeOuterMode: OuterPillMode.Clock,
            activeSatellite: SatelliteActivityKind.Media, activeTab: NotchTabKind.Clipboard,
            isMusicSpectrumEnabled: true, showSpectrumOnUltraThin: false,
            hasMedia: true, isLyricsPaneSelected: false, hasSyncedLyrics: true, hasPlainLyrics: false));

        // Host 2: UltraThinStrip
        Assert.True(NotchWindow.ShouldSpectrumBeVisible(
            windowVisible: true, isGameMode: false, isPillShape: true,
            state: NotchVisualState.UltraThinStrip, activeOuterMode: OuterPillMode.Clock,
            activeSatellite: SatelliteActivityKind.None, activeTab: NotchTabKind.Now,
            isMusicSpectrumEnabled: true, showSpectrumOnUltraThin: true,
            hasMedia: true, isLyricsPaneSelected: false, hasSyncedLyrics: true, hasPlainLyrics: false));

        // Host 3: FullPill OuterSpectrumBars
        Assert.True(NotchWindow.ShouldSpectrumBeVisible(
            windowVisible: true, isGameMode: false, isPillShape: true,
            state: NotchVisualState.FullPill, activeOuterMode: OuterPillMode.Media,
            activeSatellite: SatelliteActivityKind.None, activeTab: NotchTabKind.Now,
            isMusicSpectrumEnabled: true, showSpectrumOnUltraThin: false,
            hasMedia: true, isLyricsPaneSelected: false, hasSyncedLyrics: true, hasPlainLyrics: false));

        // Host 4: Expanded Now tab empty-lyrics fallback
        Assert.True(NotchWindow.ShouldSpectrumBeVisible(
            windowVisible: true, isGameMode: false, isPillShape: false,
            state: NotchVisualState.Expanded, activeOuterMode: OuterPillMode.Media,
            activeSatellite: SatelliteActivityKind.None, activeTab: NotchTabKind.Now,
            isMusicSpectrumEnabled: true, showSpectrumOnUltraThin: false,
            hasMedia: true, isLyricsPaneSelected: true, hasSyncedLyrics: false, hasPlainLyrics: false));

        // Expanded Now tab WITH synced lyrics (no fallback spectrum) -> false
        Assert.False(NotchWindow.ShouldSpectrumBeVisible(
            windowVisible: true, isGameMode: false, isPillShape: false,
            state: NotchVisualState.Expanded, activeOuterMode: OuterPillMode.Media,
            activeSatellite: SatelliteActivityKind.None, activeTab: NotchTabKind.Now,
            isMusicSpectrumEnabled: true, showSpectrumOnUltraThin: false,
            hasMedia: true, isLyricsPaneSelected: true, hasSyncedLyrics: true, hasPlainLyrics: false));
    }

    private sealed class FakeCaptureSession : ILoopbackCaptureSession
    {
        public FakeCaptureSession(WaveFormat? waveFormat = null)
        {
            WaveFormat = waveFormat ?? WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
        }

        public string? DeviceId => "fake-device";
        public WaveFormat WaveFormat { get; }
        public event EventHandler<WaveInEventArgs>? DataAvailable;
        public event EventHandler<StoppedEventArgs>? RecordingStopped { add { } remove { } }
        public void StartRecording() { }
        public void StopRecording() { }
        public void Dispose() { }
        public void Push(byte[] bytes) => DataAvailable?.Invoke(this, new WaveInEventArgs(bytes, bytes.Length));
    }
}
