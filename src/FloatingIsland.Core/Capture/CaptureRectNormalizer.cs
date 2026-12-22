namespace FloatingIsland.Core.Capture;

public static class CaptureRectNormalizer
{
    public static PixelRect ClampToBounds(PixelRect selection, PixelRect bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return new PixelRect(bounds.X, bounds.Y, 0, 0);

        int x1 = Math.Clamp(selection.X, bounds.X, bounds.Right);
        int y1 = Math.Clamp(selection.Y, bounds.Y, bounds.Bottom);
        int x2 = Math.Clamp(selection.Right, bounds.X, bounds.Right);
        int y2 = Math.Clamp(selection.Bottom, bounds.Y, bounds.Bottom);

        return new PixelRect(x1, y1, Math.Max(0, x2 - x1), Math.Max(0, y2 - y1));
    }

    public static PixelRect NormalizeForH264(PixelRect selection, PixelRect monitorBounds)
    {
        if (monitorBounds.Width < 2 || monitorBounds.Height < 2)
            return new PixelRect(monitorBounds.X, monitorBounds.Y, Math.Max(0, monitorBounds.Width), Math.Max(0, monitorBounds.Height));

        var clamped = ClampToBounds(selection, monitorBounds);
        int x = clamped.X;
        int y = clamped.Y;
        int w = clamped.Width & ~1;
        int h = clamped.Height & ~1;

        if (w < 2)
        {
            w = 2;
            if (x + w > monitorBounds.Right)
                x = monitorBounds.Right - w;
            if (x < monitorBounds.X)
                x = monitorBounds.X;
        }

        if (h < 2)
        {
            h = 2;
            if (y + h > monitorBounds.Bottom)
                y = monitorBounds.Bottom - h;
            if (y < monitorBounds.Y)
                y = monitorBounds.Y;
        }

        return new PixelRect(x, y, w, h);
    }
}
