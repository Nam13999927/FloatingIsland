using System.Windows;
using System.Windows.Media;
using FloatingIsland.Core.LocalSend;

namespace FloatingIsland.App.Services;

public static class QrCodeDrawingHelper
{
    public static ImageSource BuildDrawingImage(QrMatrixData matrix, int quietZoneModules = 2)
    {
        int size = matrix.Size;
        int total = size + quietZoneModules * 2;
        var group = new DrawingGroup();

        // White quiet zone background
        group.Children.Add(new GeometryDrawing(
            Brushes.White,
            pen: null,
            new RectangleGeometry(new Rect(0, 0, total, total))));

        // Single crisp StreamGeometry for all dark QR modules
        var geom = new StreamGeometry();
        using (var ctx = geom.Open())
        {
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    if (!matrix.GetModule(x, y))
                        continue;

                    double px = x + quietZoneModules;
                    double py = y + quietZoneModules;
                    ctx.BeginFigure(new Point(px, py), isFilled: true, isClosed: true);
                    ctx.LineTo(new Point(px + 1, py), isStroked: false, isSmoothJoin: false);
                    ctx.LineTo(new Point(px + 1, py + 1), isStroked: false, isSmoothJoin: false);
                    ctx.LineTo(new Point(px, py + 1), isStroked: false, isSmoothJoin: false);
                }
            }
        }
        geom.Freeze();

        group.Children.Add(new GeometryDrawing(Brushes.Black, pen: null, geom));
        group.Freeze();

        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }
}
