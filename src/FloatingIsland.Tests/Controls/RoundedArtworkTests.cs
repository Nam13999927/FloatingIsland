using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FloatingIsland.App.Controls;

namespace FloatingIsland.Tests.Controls;

public sealed class RoundedArtworkTests
{
    [Fact]
    public void ComputeGeometry_ClampsRadiusAndComputesConcentricRim()
    {
        var now = RoundedArtwork.ComputeGeometry(48, 48, 8, 1);
        Assert.Equal(new Rect(0, 0, 48, 48), now.OuterRect);
        Assert.Equal(8.0, now.ClampedRadius, precision: 6);
        Assert.True(now.HasRim);
        Assert.Equal(new Rect(0.5, 0.5, 47, 47), now.RimRect);
        Assert.Equal(7.5, now.RimRadius, precision: 6);

        var pill = RoundedArtwork.ComputeGeometry(24, 24, 5, 1);
        Assert.Equal(5.0, pill.ClampedRadius, precision: 6);
        Assert.Equal(4.5, pill.RimRadius, precision: 6);

        var satThin = RoundedArtwork.ComputeGeometry(16, 16, 3.5, 1);
        Assert.Equal(3.5, satThin.ClampedRadius, precision: 6);
        Assert.Equal(3.0, satThin.RimRadius, precision: 6);

        var clamped = RoundedArtwork.ComputeGeometry(20, 20, 50, 1);
        Assert.Equal(10.0, clamped.ClampedRadius, precision: 6);
        Assert.Equal(9.5, clamped.RimRadius, precision: 6);

        var invalidNaN = RoundedArtwork.ComputeGeometry(double.NaN, 20, 4, 1);
        Assert.Equal(default, invalidNaN);

        var invalidZero = RoundedArtwork.ComputeGeometry(0, 20, 4, 1);
        Assert.Equal(default, invalidZero);

        var invalidNeg = RoundedArtwork.ComputeGeometry(20, -5, 4, 1);
        Assert.Equal(default, invalidNeg);
    }

    [Fact]
    public void RenderedPixels_WithImageSource_ClipCornersTransparent_AndPaintCenterAndRim()
    {
        RunOnStaThread(() =>
        {
            var artwork = new RoundedArtwork
            {
                Width = 48,
                Height = 48,
                CornerRadius = 8,
                RimThickness = 1,
                RimBrush = Brushes.White,
                Background = Brushes.Black,
                Source = CreateSolidBitmap(64, 64, 255, 0, 0)
            };

            var pixels = Render(artwork, 48, 48);

            Assert.Equal(0, GetPixel(pixels, 48, 0, 0).A);
            Assert.Equal(0, GetPixel(pixels, 48, 47, 0).A);
            Assert.Equal(0, GetPixel(pixels, 48, 0, 47).A);
            Assert.Equal(0, GetPixel(pixels, 48, 47, 47).A);

            var center = GetPixel(pixels, 48, 24, 24);
            Assert.True(center.R > 240 && center.G < 10 && center.B < 10 && center.A == 255,
                $"Expected opaque red center, got RGBA({center.R},{center.G},{center.B},{center.A})");

            var topEdge = GetPixel(pixels, 48, 24, 0);
            Assert.True(topEdge.R > 200 && topEdge.G > 150 && topEdge.B > 150 && topEdge.A > 200,
                $"Expected white rim at top edge, got RGBA({topEdge.R},{topEdge.G},{topEdge.B},{topEdge.A})");
        });
    }

    [Fact]
    public void RenderedPixels_WithNullSource_DrawsBackgroundAndFallbackIcon_WithRoundedCorners()
    {
        RunOnStaThread(() =>
        {
            var artwork = new RoundedArtwork
            {
                Width = 48,
                Height = 48,
                CornerRadius = 8,
                RimThickness = 1,
                RimBrush = new SolidColorBrush(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF)),
                Background = new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x2B)),
                Source = null,
                FallbackIconGeometry = Geometry.Parse("M9 18V5l12-2v13"),
                FallbackIconBrush = Brushes.White,
                FallbackIconSize = 16
            };

            var pixels = Render(artwork, 48, 48);

            Assert.Equal(0, GetPixel(pixels, 48, 0, 0).A);

            bool foundBrightIconPixel = false;
            for (int y = 16; y <= 32 && !foundBrightIconPixel; y++)
            {
                for (int x = 16; x <= 32; x++)
                {
                    var p = GetPixel(pixels, 48, x, y);
                    if (p.R > 0x40 || p.G > 0x40 || p.B > 0x40)
                    {
                        foundBrightIconPixel = true;
                        break;
                    }
                }
            }

            Assert.True(foundBrightIconPixel, "Expected fallback icon pixels brighter than background near center.");
        });
    }

    [Fact]
    public void SatelliteDynamicResize_UpdatesCornerRadiusAndSizeWithoutError()
    {
        RunOnStaThread(() =>
        {
            var artwork = new RoundedArtwork
            {
                Width = 20,
                Height = 20,
                CornerRadius = 4,
                RimThickness = 1,
                RimBrush = Brushes.White,
                Background = Brushes.Black,
                Source = CreateSolidBitmap(64, 64, 255, 0, 0)
            };

            _ = Render(artwork, 20, 20);

            artwork.Width = 16;
            artwork.Height = 16;
            artwork.CornerRadius = 3.5;

            var pixels = Render(artwork, 16, 16);
            Assert.Equal(0, GetPixel(pixels, 16, 0, 0).A);

            var center = GetPixel(pixels, 16, 8, 8);
            Assert.True(center.R > 240 && center.G < 10 && center.B < 10 && center.A == 255,
                $"Expected opaque red center after resize, got RGBA({center.R},{center.G},{center.B},{center.A})");
        });
    }

    [Fact]
    public void NonSquareAspectRatioSource_UniformToFill_FillsSquareWithRoundedCorners()
    {
        RunOnStaThread(() =>
        {
            var artwork = new RoundedArtwork
            {
                Width = 48,
                Height = 48,
                CornerRadius = 8,
                RimThickness = 1,
                RimBrush = Brushes.White,
                Background = Brushes.Black,
                Source = CreateSolidBitmap(160, 90, 0, 255, 0)
            };

            var pixels = Render(artwork, 48, 48);

            Assert.Equal(0, GetPixel(pixels, 48, 0, 0).A);

            var topSample = GetPixel(pixels, 48, 24, 6);
            Assert.True(topSample.G > 240 && topSample.R < 10 && topSample.B < 10 && topSample.A == 255,
                $"Expected green UniformToFill at (24,6), got RGBA({topSample.R},{topSample.G},{topSample.B},{topSample.A})");

            var leftSample = GetPixel(pixels, 48, 6, 24);
            Assert.True(leftSample.G > 240 && leftSample.R < 10 && leftSample.B < 10 && leftSample.A == 255,
                $"Expected green UniformToFill at (6,24), got RGBA({leftSample.R},{leftSample.G},{leftSample.B},{leftSample.A})");
        });
    }

    private static WriteableBitmap CreateSolidBitmap(int width, int height, byte r, byte g, byte b)
    {
        var bmp = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
        int stride = width * 4;
        var data = new byte[stride * height];
        for (int i = 0; i < data.Length; i += 4)
        {
            data[i] = b;
            data[i + 1] = g;
            data[i + 2] = r;
            data[i + 3] = 255;
        }
        bmp.WritePixels(new Int32Rect(0, 0, width, height), data, stride, 0);
        return bmp;
    }

    private static byte[] Render(FrameworkElement element, int width, int height)
    {
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();

        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(element);
        var pixels = new byte[width * height * 4];
        rtb.CopyPixels(pixels, width * 4, 0);
        return pixels;
    }

    private static (byte R, byte G, byte B, byte A) GetPixel(byte[] pixels, int width, int x, int y)
    {
        int idx = (y * width + x) * 4;
        return (pixels[idx + 2], pixels[idx + 1], pixels[idx], pixels[idx + 3]);
    }

    private static void RunOnStaThread(Action action)
    {
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (captured is not null)
            ExceptionDispatchInfo.Capture(captured).Throw();
    }
}
