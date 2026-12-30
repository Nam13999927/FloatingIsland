using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using FloatingIsland.App.Controls;
using FloatingIsland.Core.Media;

namespace FloatingIsland.Tests.Media;

public sealed class LyricsCanvasLifecycleTests
{
    private static IReadOnlyList<LyricLine> CreateSampleLines() =>
    [
        new(TimeSpan.FromSeconds(1), "Xin chào", TimeSpan.FromSeconds(2.5), new[]
        {
            new LyricWord("Xin", 0, 3, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1.5)),
            new LyricWord("chào", 4, 4, TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(2.2))
        }),
        new(TimeSpan.FromSeconds(3), "Người ơi", TimeSpan.FromSeconds(4.5), new[]
        {
            new LyricWord("Người", 0, 5, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3.5)),
            new LyricWord("ơi", 6, 2, TimeSpan.FromSeconds(3.5), TimeSpan.FromSeconds(4.2))
        }),
        new(TimeSpan.FromSeconds(5), "Đừng khóc", TimeSpan.FromSeconds(6.5), new[]
        {
            new LyricWord("Đừng", 0, 4, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5.5)),
            new LyricWord("khóc", 5, 4, TimeSpan.FromSeconds(5.5), TimeSpan.FromSeconds(6.2))
        })
    ];

    [Fact]
    public void LyricsCanvas_SetLinesWhileInactive_DefersLayoutUntilActive()
    {
        RunOnStaThread(() =>
        {
            var canvas = new LyricsCanvas
            {
                IsWordSynced = true,
                IsVisuallyActive = false,
                Lines = CreateSampleLines()
            };
            canvas.Arrange(new Rect(0, 0, 260, 200));

            Assert.Equal(0, canvas.CachedBlockCount);
            Assert.True(canvas.IsLayoutDirty);

            canvas.IsVisuallyActive = true;
            Assert.Equal(3, canvas.CachedBlockCount);
            Assert.False(canvas.IsLayoutDirty);
        });
    }

    [Fact]
    public void LyricsCanvas_ReactivateBeforeReleaseTimer_CancelsTimerAndPreservesCache()
    {
        RunOnStaThread(() =>
        {
            var canvas = new LyricsCanvas
            {
                IsWordSynced = true,
                Lines = CreateSampleLines()
            };
            canvas.Arrange(new Rect(0, 0, 260, 200));
            canvas.IsVisuallyActive = true;
            Assert.Equal(3, canvas.CachedBlockCount);

            canvas.IsVisuallyActive = false;
            Assert.True(canvas.IsCacheReleaseTimerRunning);

            canvas.IsVisuallyActive = true;
            Assert.False(canvas.IsCacheReleaseTimerRunning);
            Assert.Equal(3, canvas.CachedBlockCount);

            canvas.TriggerInactiveCacheReleaseForTests();
            Assert.Equal(3, canvas.CachedBlockCount);
        });
    }

    [Fact]
    public void LyricsCanvas_InactiveCacheRelease_ClearsBlocksAndRaisesCacheReleased()
    {
        RunOnStaThread(() =>
        {
            int releaseCount = 0;
            var canvas = new LyricsCanvas
            {
                IsWordSynced = true,
                Lines = CreateSampleLines()
            };
            canvas.CacheReleased += () => releaseCount++;
            canvas.Arrange(new Rect(0, 0, 260, 200));
            canvas.IsVisuallyActive = true;
            Assert.Equal(3, canvas.CachedBlockCount);

            canvas.IsVisuallyActive = false;
            Assert.True(canvas.IsCacheReleaseTimerRunning);

            canvas.TriggerInactiveCacheReleaseForTests();
            Assert.False(canvas.IsCacheReleaseTimerRunning);
            Assert.Equal(0, canvas.CachedBlockCount);
            Assert.True(canvas.IsLayoutDirty);
            Assert.Equal(1, releaseCount);

            canvas.IsVisuallyActive = true;
            Assert.Equal(3, canvas.CachedBlockCount);
            Assert.False(canvas.IsLayoutDirty);
        });
    }

    [Fact]
    public void LyricsCanvas_ResetForNewTrack_StopsPendingReleaseTimer()
    {
        RunOnStaThread(() =>
        {
            var canvas = new LyricsCanvas
            {
                IsWordSynced = true,
                Lines = CreateSampleLines()
            };
            canvas.Arrange(new Rect(0, 0, 260, 200));
            canvas.IsVisuallyActive = true;
            canvas.IsVisuallyActive = false;
            Assert.True(canvas.IsCacheReleaseTimerRunning);

            canvas.ResetForNewTrack();
            Assert.False(canvas.IsCacheReleaseTimerRunning);
            Assert.Equal(0, canvas.CachedBlockCount);
        });
    }

    [Fact]
    public void LyricsCanvas_ActiveWipeRender_EmitsZeroOpacityMaskNodes()
    {
        RunOnStaThread(() =>
        {
            var canvas = new LyricsCanvas
            {
                IsWordSynced = true,
                IsPlaying = true,
                ReducedMotion = false,
                PositionProvider = () => TimeSpan.FromMilliseconds(1250),
                Lines = CreateSampleLines()
            };
            canvas.Arrange(new Rect(0, 0, 260, 200));
            canvas.IsVisuallyActive = true;

            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
                canvas.RenderForTests(dc);

            Assert.NotNull(dv.Drawing);
            Assert.False(ContainsOpacityMask(dv.Drawing!));
        });
    }

    [Fact]
    public void PillLyricStrip_NonOverflowingActiveWipeRender_EmitsZeroOpacityMaskNodes()
    {
        RunOnStaThread(() =>
        {
            var strip = new PillLyricStrip
            {
                IsWordSynced = true,
                IsPlaying = true,
                ReducedMotion = false,
                PositionProvider = () => TimeSpan.FromMilliseconds(1250),
                Lines = CreateSampleLines()
            };
            strip.Arrange(new Rect(0, 0, 220, 24));
            strip.IsVisuallyActive = true;

            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
                strip.RenderForTests(dc);

            Assert.NotNull(dv.Drawing);
            Assert.False(ContainsOpacityMask(dv.Drawing!));
        });
    }

    private static bool ContainsOpacityMask(Drawing drawing)
    {
        if (drawing is DrawingGroup g)
        {
            if (g.OpacityMask is not null)
                return true;
            foreach (var child in g.Children)
            {
                if (ContainsOpacityMask(child))
                    return true;
            }
        }
        return false;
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
