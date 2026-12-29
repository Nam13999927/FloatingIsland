using System.Windows.Media;
using System.Windows.Media.Imaging;
using FloatingIsland.App.ViewModels;
using FloatingIsland.App.Views;
using FloatingIsland.Core.Capture;
using FloatingIsland.Core.Clipboard;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.LocalSend;
using FloatingIsland.Core.Security;
using FloatingIsland.Platform.Capture;
using FloatingIsland.Platform.LiquidGlass;

namespace FloatingIsland.Tests.UI;

public sealed class LazyMemoryOptimizationTests : IDisposable
{
    private readonly string _tempDir;

    public LazyMemoryOptimizationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"fi-mem-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    private static byte[] CreateTinyPngBytes(byte blue = 255)
    {
        var wb = new WriteableBitmap(2, 2, 96, 96, PixelFormats.Bgra32, null);
        byte[] pixels = new byte[2 * 2 * 4];
        pixels[0] = blue; pixels[3] = 255;
        wb.WritePixels(new System.Windows.Int32Rect(0, 0, 2, 2), pixels, 8, 0);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(wb));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    [Fact]
    public async Task LazyScreenRecorderService_DoesNotInvokeFactoryUntilStartAsync()
    {
        int factoryCalls = 0;
        var fakeInner = new FakeRecorder();
        var lazy = new LazyScreenRecorderService(() =>
        {
            factoryCalls++;
            return fakeInner;
        });

        RecordingState? observedState = null;
        lazy.StateChanged += s => observedState = s;

        Assert.False(lazy.IsInnerCreated);
        Assert.Equal(RecordingState.Idle, lazy.State);
        Assert.Equal(TimeSpan.Zero, lazy.Elapsed);
        Assert.Equal(0, factoryCalls);

        // Dispose without ever starting must NOT create inner recorder
        lazy.Dispose();
        Assert.Equal(0, factoryCalls);

        // StartAsync on fresh lazy instance creates inner recorder once and forwards events
        using var lazy2 = new LazyScreenRecorderService(() =>
        {
            factoryCalls++;
            return fakeInner;
        });
        lazy2.StateChanged += s => observedState = s;
        await lazy2.StartAsync(new RecordingRequest(
            Path.Combine(_tempDir, "out.mp4"), null, null, false, false, 30, RecordingQualityPreset.Standard));

        Assert.True(lazy2.IsInnerCreated);
        Assert.Equal(1, factoryCalls);
        Assert.Equal(RecordingState.Recording, observedState);
        Assert.Equal(RecordingState.Recording, lazy2.State);
    }

    [Fact]
    public async Task ClipboardTabViewModel_DefersThumbnailDecodeUntilIsTabActive()
    {
        var settings = new AppSettings { ClipboardPersistToDisk = true, ClipboardCapturePaused = false };
        var store = new ClipboardHistoryStore(settings, Path.Combine(_tempDir, "clip"));
        var png = CreateTinyPngBytes();

        // Add first image BEFORE creating view model
        var first = store.AddImage(png, png, "AppA");
        Assert.NotNull(first);
        Assert.Null(first!.ImagePngBytes);
        Assert.Null(first.ThumbnailPngBytes);

        var certInfo = new LocalSendCertificateProvider(Path.Combine(_tempDir, "cert.dpapi"), new DpapiSecretStore()).GetOrCreateCertificate();
        var peers = new PeerRegistry(certInfo.Sha256Fingerprint);
        await using var discovery = new LocalSendDiscoveryService(peers, () => new LocalSendDeviceInfo("PC", "2.1", "Win", "desktop", certInfo.Sha256Fingerprint, 53317, "https", false, false), certInfo.Certificate);
        using var client = new LocalSendClient(() => new LocalSendDeviceInfo("PC", "2.1", "Win", "desktop", certInfo.Sha256Fingerprint, 53317, "https", false, false), certInfo.Certificate);
        var localSendVm = new LocalSendTabViewModel(peers, discovery, client, new FileTrayStore(), settings);
        var clipVm = new ClipboardTabViewModel(store, localSendVm);

        // Tab is NOT active yet -> no items/thumbnails decoded on startup
        Assert.False(clipVm.IsTabActive);
        Assert.Empty(clipVm.Items);

        // Add second image while tab is still closed
        var png2 = CreateTinyPngBytes(blue: 128);
        var second = store.AddImage(png2, png2, "AppB");
        Assert.NotNull(second);
        Assert.Empty(clipVm.Items);

        // Activate tab -> both images appear with decoded thumbnails
        clipVm.SetTabActive(true);
        Assert.True(clipVm.IsTabActive);
        Assert.Equal(2, clipVm.Items.Count);
        Assert.All(clipVm.Items, item => Assert.NotNull(item.Thumbnail));

        // Reopen without dirty changes -> keeps existing item instances and refreshes relative times
        var existingFirst = clipVm.Items[0];
        existingFirst.RelativeTimeText = "stale";
        clipVm.SetTabActive(false);
        clipVm.SetTabActive(true);
        Assert.Same(existingFirst, clipVm.Items[0]);
        Assert.Equal("now", clipVm.Items[0].RelativeTimeText);
    }

    [Fact]
    public void ClipboardHistoryStore_PersistDisabled_KeepsImagesInRamAndWritesNoFiles()
    {
        string root = Path.Combine(_tempDir, "clip-ram");
        var settings = new AppSettings { ClipboardPersistToDisk = false, ClipboardCapturePaused = false };
        var store = new ClipboardHistoryStore(settings, root);
        var png = CreateTinyPngBytes();

        var entry = store.AddImage(png, png, "RamApp");
        Assert.NotNull(entry);
        Assert.NotNull(entry!.ImagePngBytes);
        Assert.Equal(png, entry.ImagePngBytes);
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public void ShouldTriggerOptimizedGc_OnlyWhenHeapAbove25Mb()
    {
        const long mb25 = 25L * 1024 * 1024;
        Assert.False(NotchWindow.ShouldTriggerOptimizedGc(mb25 - 1));
        Assert.False(NotchWindow.ShouldTriggerOptimizedGc(mb25));
        Assert.True(NotchWindow.ShouldTriggerOptimizedGc(mb25 + 1));
    }

    [Fact]
    public void ShouldRunPostSettingsCompactingGc_RequiresAllGuardsClear()
    {
        Assert.True(FloatingIsland.App.App.ShouldRunPostSettingsCompactingGc(
            isSettingsWindowOpen: false,
            isShuttingDown: false,
            isRecording: false,
            isNotchBusy: false));

        Assert.False(FloatingIsland.App.App.ShouldRunPostSettingsCompactingGc(
            isSettingsWindowOpen: true,
            isShuttingDown: false,
            isRecording: false,
            isNotchBusy: false));

        Assert.False(FloatingIsland.App.App.ShouldRunPostSettingsCompactingGc(
            isSettingsWindowOpen: false,
            isShuttingDown: true,
            isRecording: false,
            isNotchBusy: false));

        Assert.False(FloatingIsland.App.App.ShouldRunPostSettingsCompactingGc(
            isSettingsWindowOpen: false,
            isShuttingDown: false,
            isRecording: true,
            isNotchBusy: false));

        Assert.False(FloatingIsland.App.App.ShouldRunPostSettingsCompactingGc(
            isSettingsWindowOpen: false,
            isShuttingDown: false,
            isRecording: false,
            isNotchBusy: true));
    }

    [Fact]
    public void LiquidGlassRenderer_TrimGraphicsMemory_WhenUninitializedOrDisposed_ReturnsFalseWithoutThrowing()
    {
        var renderer = new LiquidGlassRenderer();
        Assert.False(renderer.TrimGraphicsMemory());
        renderer.Dispose();
        Assert.False(renderer.TrimGraphicsMemory());
    }

    private sealed class FakeRecorder : IScreenRecorderService
    {
        public RecordingState State { get; private set; } = RecordingState.Idle;
        public TimeSpan Elapsed => TimeSpan.Zero;
        public event Action<RecordingState>? StateChanged;
        public event Action<CaptureResultInfo>? RecordingCompleted { add { } remove { } }
        public event Action<string>? RecordingFailed { add { } remove { } }
        public event Action<string>? RecordingWarning { add { } remove { } }

        public Task StartAsync(RecordingRequest request, CancellationToken ct = default)
        {
            State = RecordingState.Recording;
            StateChanged?.Invoke(State);
            return Task.CompletedTask;
        }
        public void Pause() { }
        public void Resume() { }
        public Task StopAsync(CancellationToken ct = default) => Task.CompletedTask;
        public void Dispose() { }
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }
}
