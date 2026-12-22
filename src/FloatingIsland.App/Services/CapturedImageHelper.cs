using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FloatingIsland.Core.Clipboard;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Storage;
using FloatingIsland.Platform.Capture;

namespace FloatingIsland.App.Services;

public static class CapturedImageHelper
{
    public static BitmapSource ToFrozenBitmapSource(CapturedBitmapData data)
    {
        var bmp = BitmapSource.Create(
            data.Width,
            data.Height,
            96,
            96,
            PixelFormats.Bgra32,
            null,
            data.BgraPixels,
            data.Stride);
        bmp.Freeze();
        return bmp;
    }

    public static void CopyToClipboard(BitmapSource image, ClipboardHistoryStore? suppressStore = null)
    {
        if (suppressStore is not null)
        {
            var pngBytes = EncodePngBytes(image);
            suppressStore.SuppressNextHash(ClipboardContentHasher.HashImage(pngBytes));
        }

        try
        {
            Clipboard.SetImage(image);
        }
        catch
        {
            // Clipboard may be temporarily locked by another process
        }
    }

    public static byte[] EncodePngBytes(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    public static string SavePng(BitmapSource image, string directory, string fileNamePrefix = "Screenshot")
    {
        Directory.CreateDirectory(directory);
        var fileName = $"{fileNamePrefix}_{DateTime.Now:yyyyMMdd_HHmmss}.png";
        var targetPath = UniqueFilePathResolver.ResolveSafeFilePath(directory, fileName);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var fs = File.Create(targetPath);
        encoder.Save(fs);
        return targetPath;
    }

    public static string SaveTempPngForLocalSend(BitmapSource image, string prefix = "Screenshot")
    {
        var dir = GetTempCaptureDir();
        return SavePng(image, dir, prefix);
    }

    public static void CleanupTempCaptureFiles()
    {
        try
        {
            var dir = GetTempCaptureDir();
            if (!Directory.Exists(dir))
                return;

            foreach (var file in Directory.EnumerateFiles(dir, "*.png"))
            {
                var name = Path.GetFileName(file);
                if (name.StartsWith("Screenshot_", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("Annotated_", StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(file); } catch { }
                }
            }
        }
        catch
        {
            // Non-fatal temp cleanup
        }
    }

    private static string GetTempCaptureDir() =>
        Path.Combine(SettingsStore.GetDefaultAppDataDir(), "Temp");
}
