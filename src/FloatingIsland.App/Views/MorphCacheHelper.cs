using System.Windows;
using System.Windows.Media;
using FloatingIsland.Core.Config;

namespace FloatingIsland.App.Views;

internal static class MorphCacheHelper
{
    public const double SatelliteCanvasWidth = 320.0;
    public const double SatelliteCanvasHeight = 64.0;

    public static double ComputeEarInset(IslandShape shape, double width, double height, double earRadius) =>
        shape == IslandShape.Notch && width > 4.0 && height > 2.0
            ? Math.Clamp(earRadius, 0.0, Math.Min(width * 0.15, height * 0.48))
            : 0.0;

    public static double ComputeSatelliteCanvasTranslateX(double satX, double satWidth, double canvasWidth = SatelliteCanvasWidth) =>
        satX + (satWidth - canvasWidth) / 2.0;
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
