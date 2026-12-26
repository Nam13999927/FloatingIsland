using System.Windows;
using System.Windows.Media;

namespace FloatingIsland.App.Views;

internal static class MorphCacheHelper
{
    public static void ApplyTemporaryElementCache(FrameworkElement element, double dpiScale, bool enableClearType)
    {
        double scale = Math.Clamp(dpiScale, 1.0, 4.0);
        if (element.CacheMode is BitmapCache existing &&
            Math.Abs(existing.RenderAtScale - scale) < 0.01 &&
            existing.EnableClearType == enableClearType)
        {
            return;
        }

        element.CacheMode = new BitmapCache
        {
            RenderAtScale = scale,
            EnableClearType = enableClearType
        };
    }

    public static void ResetElementCache(FrameworkElement element)
    {
        if (element.CacheMode is not null)
            element.CacheMode = null;
    }

    public static void ResetShadowCache(
        FrameworkElement shadow,
        ScaleTransform scaleTransform,
        double restingWidth,
        double restingHeight)
    {
        if (shadow.CacheMode is not null)
            shadow.CacheMode = null;

        if (Math.Abs(scaleTransform.ScaleX - 1.0) > 0.0001)
            scaleTransform.ScaleX = 1.0;
        if (Math.Abs(scaleTransform.ScaleY - 1.0) > 0.0001)
            scaleTransform.ScaleY = 1.0;

        double w = Math.Max(0.0, restingWidth);
        double h = Math.Max(0.0, restingHeight);
        if (double.IsNaN(shadow.Width) || Math.Abs(shadow.Width - w) > 0.05)
            shadow.Width = w;
        if (double.IsNaN(shadow.Height) || Math.Abs(shadow.Height - h) > 0.05)
            shadow.Height = h;
    }
}

internal sealed class SatelliteGeometryCoalescer
{
    public bool IsDirty { get; private set; }

    public void MarkDirty() => IsDirty = true;

    public void FlushIfDirty(Action flushAction)
    {
        if (!IsDirty)
            return;
        IsDirty = false;
        flushAction();
    }
}
