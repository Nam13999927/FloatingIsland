using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FloatingIsland.App.Views;
using FloatingIsland.Core.Notch;

namespace FloatingIsland.Tests.Notch;

public sealed class NotchWindowZeroLayoutTests
{
    [Fact]
    public void TargetContentSizeCalculator_SubtractsNotchEarsAndMargins_AndClampsNonNegative()
    {
        // Pill mode (earInset = 0)
        var pillExpanded = TargetContentSizeCalculator.Compute(620, 260, earInset: 0, marginLeftRight: 32, marginTopBottom: 32);
        Assert.Equal(588.0, pillExpanded.Width, 2);
        Assert.Equal(228.0, pillExpanded.Height, 2);

        // Notch mode (earInset = 12 => 24 total horizontal ear inset, shell width already includes ear*2)
        var notchExpanded = TargetContentSizeCalculator.Compute(644, 260, earInset: 12, marginLeftRight: 32, marginTopBottom: 32);
        Assert.Equal(588.0, notchExpanded.Width, 2);
        Assert.Equal(228.0, notchExpanded.Height, 2);

        // DropToSend (margin 12 all sides => 24x24)
        var dropSize = TargetContentSizeCalculator.Compute(400, 180, earInset: 12, marginLeftRight: 24, marginTopBottom: 24);
        Assert.Equal(352.0, dropSize.Width, 2);
        Assert.Equal(156.0, dropSize.Height, 2);

        // Clamp negative inputs safely
        var clamped = TargetContentSizeCalculator.Compute(10, 10, earInset: 12, marginLeftRight: 32, marginTopBottom: 32);
        Assert.Equal(0.0, clamped.Width, 2);
        Assert.Equal(0.0, clamped.Height, 2);
    }

    [Fact]
    public void TargetContentSizeCalculator_RecomputesCleanly_OnLyricsHeightHintOrTabSwitch()
    {
        var compact = TargetContentSizeCalculator.Compute(620, 210, earInset: 0, marginLeftRight: 32, marginTopBottom: 32);
        var lyricsOpen = TargetContentSizeCalculator.Compute(620, 340, earInset: 0, marginLeftRight: 32, marginTopBottom: 32);
        var midMorphSwitchTab = TargetContentSizeCalculator.Compute(460, 240, earInset: 0, marginLeftRight: 32, marginTopBottom: 32);

        Assert.Equal(178.0, compact.Height, 2);
        Assert.Equal(308.0, lyricsOpen.Height, 2);
        Assert.Equal(428.0, midMorphSwitchTab.Width, 2);
        Assert.Equal(208.0, midMorphSwitchTab.Height, 2);
    }

    [Fact]
    public void MorphCacheHelper_ClearsExpandedAndShadowCaches_AndResetsScale()
    {
        RunOnStaThread(() =>
        {
            var expanded = new Grid { CacheMode = new BitmapCache { RenderAtScale = 1.25, EnableClearType = true } };
            var shadow = new Border { Width = 620, Height = 260, CacheMode = new BitmapCache { RenderAtScale = 1.25 } };
            var shadowScale = new ScaleTransform(0.5, 0.25);

            MorphCacheHelper.ResetElementCache(expanded);
            MorphCacheHelper.ResetShadowCache(shadow, shadowScale, restingWidth: 132, restingHeight: 36);

            Assert.Null(expanded.CacheMode);
            Assert.Null(shadow.CacheMode);
            Assert.Equal(1.0, shadowScale.ScaleX, 4);
            Assert.Equal(1.0, shadowScale.ScaleY, 4);
            Assert.Equal(132.0, shadow.Width, 2);
            Assert.Equal(36.0, shadow.Height, 2);
        });
    }

    [Fact]
    public void ComputeTrailingEarInset_RestoresNotchGuard_AndZeroInPillMode()
    {
        Assert.Equal(6.0, MorphCacheHelper.ComputeEarInset(FloatingIsland.Core.Config.IslandShape.Notch, 132.0, 36.0, 6.0), 2);
        Assert.Equal(0.0, MorphCacheHelper.ComputeEarInset(FloatingIsland.Core.Config.IslandShape.Pill, 132.0, 36.0, 6.0), 2);
        Assert.Equal(0.0, MorphCacheHelper.ComputeEarInset(FloatingIsland.Core.Config.IslandShape.Notch, 3.0, 36.0, 6.0), 2);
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
