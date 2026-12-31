using System.Collections.Specialized;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FloatingIsland.Core.Clipboard;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Notch;
using FloatingIsland.Platform.Windowing;

namespace FloatingIsland.App.Services;

public sealed record ClipboardToastPayload(string Title, string Subtitle);

public sealed class WpfClipboardMonitor : IDisposable
{
    private readonly ClipboardHistoryStore _store;
    private readonly Dispatcher _dispatcher;
    private readonly AppSettings? _settings;
    private readonly DispatcherTimer _debounceTimer;
    private HwndSource? _hwndSource;
    private IntPtr _hwnd;
    private string _pendingSourceApp = string.Empty;
    private bool _disposed;

    public event Action<ClipboardToastPayload>? ItemCaptured;

    public WpfClipboardMonitor(ClipboardHistoryStore store, Dispatcher dispatcher, AppSettings? settings = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _settings = settings;
        _debounceTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(60)
        };
        _debounceTimer.Tick += OnDebounceTick;
    }

    public void Attach(IntPtr hwnd)
    {
        if (_disposed || hwnd == IntPtr.Zero || _hwnd == hwnd)
            return;

        Detach();
        _hwnd = hwnd;
        _hwndSource = HwndSource.FromHwnd(hwnd);
        _hwndSource?.AddHook(WndProc);
        ClipboardWin32Helper.AddListener(hwnd);
    }

    public void Detach()
    {
        _debounceTimer.Stop();
        if (_hwnd != IntPtr.Zero)
        {
            ClipboardWin32Helper.RemoveListener(_hwnd);
            _hwnd = IntPtr.Zero;
        }
        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == ClipboardWin32Helper.WmClipboardUpdate)
        {
            _pendingSourceApp = ClipboardWin32Helper.GetForegroundProcessName();
            _debounceTimer.Stop();
            _debounceTimer.Start();
        }
        return IntPtr.Zero;
    }

    private void OnDebounceTick(object? sender, EventArgs e)
    {
        _debounceTimer.Stop();
        if (_disposed || _store.IsPaused)
            return;

        var sourceApp = string.IsNullOrWhiteSpace(_pendingSourceApp)
            ? ClipboardWin32Helper.GetForegroundProcessName()
            : _pendingSourceApp;

        CaptureClipboardWithRetry(sourceApp);
    }

    private void CaptureClipboardWithRetry(string sourceApp)
    {
        if (ClipboardWin32Helper.IsCurrentClipboardExcluded())
            return;

        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                if (Clipboard.ContainsFileDropList())
                {
                    var list = Clipboard.GetFileDropList();
                    var paths = new List<string>(list.Count);
                    foreach (var p in list)
                    {
                        if (!string.IsNullOrWhiteSpace(p))
                            paths.Add(p);
                    }
                    if (paths.Count > 0)
                    {
                        var added = _store.AddFiles(paths, sourceApp);
                        if (added is not null)
                        {
                            var toast = PrivacyMaskFormatter.FormatClipboardFilesToast(
                                paths.Count,
                                Path.GetFileName(paths[0]),
                                _settings?.MaskSensitivePreviewsByDefault ?? true);
                            ItemCaptured?.Invoke(new ClipboardToastPayload(toast.Title, toast.Subtitle));
                        }
                    }
                    return;
                }

                if (Clipboard.ContainsImage())
                {
                    var image = Clipboard.GetImage();
                    if (image is not null)
                    {
                        if (!image.IsFrozen && image.CanFreeze)
                            image.Freeze();
                        if (!image.IsFrozen)
                        {
                            var copy = new WriteableBitmap(image);
                            copy.Freeze();
                            image = copy;
                        }

                        int pxW = image.PixelWidth;
                        int pxH = image.PixelHeight;
                        bool mask = _settings?.MaskSensitivePreviewsByDefault ?? true;
                        _ = Task.Run(() =>
                        {
                            try
                            {
                                var (png, thumb) = EncodePngAndThumbnail(image, maxThumbWidth: 160);
                                if (png is { Length: > 0 })
                                {
                                    var added = _store.AddImage(png, thumb, sourceApp);
                                    if (added is not null)
                                    {
                                        var toast = PrivacyMaskFormatter.FormatClipboardImageToast(pxW, pxH, mask);
                                        _dispatcher.BeginInvoke(() =>
                                            ItemCaptured?.Invoke(new ClipboardToastPayload(toast.Title, toast.Subtitle)));
                                    }
                                }
                            }
                            catch
                            {
                                // Best-effort async image capture
                            }
                        });
                    }
                    return;
                }

                if (Clipboard.ContainsText())
                {
                    var text = Clipboard.GetText();
                    if (!string.IsNullOrEmpty(text))
                    {
                        var added = _store.AddText(text, sourceApp);
                        if (added is not null)
                        {
                            var toast = PrivacyMaskFormatter.FormatClipboardTextToast(
                                text.Length,
                                _settings?.MaskSensitivePreviewsByDefault ?? true);
                            ItemCaptured?.Invoke(new ClipboardToastPayload(toast.Title, toast.Subtitle));
                        }
                    }
                    return;
                }

                return;
            }
            catch (COMException)
            {
                if (attempt < 2)
                    Thread.Sleep(25);
            }
            catch
            {
                return;
            }
        }
    }

    public static bool TrySetClipboardText(string text, ClipboardHistoryStore? store = null)
    {
        if (text is null)
            return false;

        store?.SuppressNextHash(ClipboardContentHasher.HashText(text));
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                Clipboard.SetText(text);
                return true;
            }
            catch (COMException)
            {
                if (attempt < 2)
                    Thread.Sleep(25);
            }
            catch
            {
                return false;
            }
        }
        return false;
    }

    public static bool TrySetClipboardImage(byte[] pngBytes, ClipboardHistoryStore? store = null)
    {
        if (pngBytes is null || pngBytes.Length == 0)
            return false;

        var bmp = DecodeFrozenBitmap(pngBytes, decodeWidth: 0);
        if (bmp is null)
            return false;

        store?.SuppressNextImage(TimeSpan.FromSeconds(2));
        store?.SuppressNextHash(ClipboardContentHasher.HashImage(pngBytes));
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                Clipboard.SetImage(bmp);
                return true;
            }
            catch (COMException)
            {
                if (attempt < 2)
                    Thread.Sleep(25);
            }
            catch
            {
                return false;
            }
        }
        return false;
    }

    public static bool TrySetClipboardFiles(IEnumerable<string> paths, ClipboardHistoryStore? store = null)
    {
        var list = paths.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        if (list.Count == 0)
            return false;

        var collection = new StringCollection();
        foreach (var p in list)
            collection.Add(p);

        store?.SuppressNextHash(ClipboardContentHasher.HashFiles(list));
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                Clipboard.SetFileDropList(collection);
                return true;
            }
            catch (COMException)
            {
                if (attempt < 2)
                    Thread.Sleep(25);
            }
            catch
            {
                return false;
            }
        }
        return false;
    }

    public static BitmapImage? DecodeFrozenBitmap(byte[]? bytes, int decodeWidth = 160)
    {
        if (bytes is null || bytes.Length == 0)
            return null;

        try
        {
            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            if (decodeWidth > 0)
                bmp.DecodePixelWidth = decodeWidth;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private static (byte[]? FullPng, byte[]? ThumbPng) EncodePngAndThumbnail(BitmapSource source, int maxThumbWidth)
    {
        try
        {
            byte[] fullPng;
            using (var ms = new MemoryStream())
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(source));
                encoder.Save(ms);
                fullPng = ms.ToArray();
            }

            byte[]? thumbPng = null;
            if (source.PixelWidth > maxThumbWidth && source.PixelWidth > 0)
            {
                double scale = (double)maxThumbWidth / source.PixelWidth;
                var resized = new TransformedBitmap(source, new ScaleTransform(scale, scale));
                using var tms = new MemoryStream();
                var tEncoder = new PngBitmapEncoder();
                tEncoder.Frames.Add(BitmapFrame.Create(resized));
                tEncoder.Save(tms);
                thumbPng = tms.ToArray();
            }
            else
            {
                thumbPng = fullPng;
            }

            return (fullPng, thumbPng);
        }
        catch
        {
            return (null, null);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Detach();
    }
}
