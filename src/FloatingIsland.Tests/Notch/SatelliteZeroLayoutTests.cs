using System.Runtime.ExceptionServices;
using System.Windows.Controls;
using System.Windows.Media;
using FloatingIsland.App.Views;

namespace FloatingIsland.Tests.Notch;

public sealed class SatelliteZeroLayoutTests
{
    [Fact]
    public void Coalescer_FourChannelUpdatesInOneFrame_FlushExactlyOnce()
    {
        var coalescer = new SatelliteGeometryCoalescer();
        int flushCount = 0;

        // Simulate SatX, SatTop, SatWidth, SatHeight callbacks in the same spring frame
        coalescer.MarkDirty();
        coalescer.MarkDirty();
        coalescer.MarkDirty();
        coalescer.MarkDirty();

        Assert.True(coalescer.IsDirty);
        coalescer.FlushIfDirty(() => flushCount++);
        coalescer.FlushIfDirty(() => flushCount++);

        Assert.Equal(1, flushCount);
        Assert.False(coalescer.IsDirty);
    }

    [Fact]
    public void SatelliteShadowCache_ClearsOnSettleExitSnapAndReducedMotion()
    {
        RunOnStaThread(() =>
        {
            var shadow = new Border { Width = 140, Height = 36, CacheMode = new BitmapCache { RenderAtScale = 1.25 } };
            var scale = new ScaleTransform(0.75, 0.9);

            MorphCacheHelper.ResetShadowCache(shadow, scale, restingWidth: 96, restingHeight: 36);

            Assert.Null(shadow.CacheMode);
            Assert.Equal(1.0, scale.ScaleX, 4);
            Assert.Equal(1.0, scale.ScaleY, 4);
            Assert.Equal(96.0, shadow.Width, 2);
            Assert.Equal(36.0, shadow.Height, 2);
        });
    }

    [Fact]
    public void SatelliteFixedCanvas_CentersTransformAndNeverClipsShadowGrowth()
    {
        // SatelliteLayer canvas width = 320 (center = 160)
        double translateX = MorphCacheHelper.ComputeSatelliteCanvasTranslateX(satX: 450.0, satWidth: 36.0, canvasWidth: 320.0);
        // Pill left edge = translateX + (160 - 36/2) = 450
        Assert.Equal(450.0, translateX + (320.0 - 36.0) / 2.0, 2);

        // When growing from 36 to 112 inside a fixed 320px host, host >= target -> zero LayoutClip
        double translateXGrown = MorphCacheHelper.ComputeSatelliteCanvasTranslateX(satX: 450.0, satWidth: 112.0, canvasWidth: 320.0);
        Assert.Equal(450.0, translateXGrown + (320.0 - 112.0) / 2.0, 2);
    }

    private static void RunOnStaThread(Action action)
    {
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { captured = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (captured is not null)
            ExceptionDispatchInfo.Capture(captured).Throw();
    }
}
