using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using FloatingIsland.Core.Capture;
using FloatingIsland.Platform.Capture;
using FloatingIsland.Platform.Windowing;

namespace FloatingIsland.App.Views;

public enum RegionSelectionMode
{
    ScreenshotRegion,
    ScreenshotWindow,
    RecordRegion
}

public sealed record RegionSelectionResult(
    PixelRect BoundsPx,
    WindowCaptureCandidate? Window = null,
    string? MonitorDeviceName = null);

public partial class RegionSelectWindow : Window
{
    private readonly RegionSelectionMode _mode;
    private readonly IScreenshotService _screenshotService;
    private readonly bool _hideFromCapture;
    private PixelRect _virtualBoundsPx;
    private IReadOnlyList<WindowCaptureCandidate> _windows = Array.Empty<WindowCaptureCandidate>();
    private WindowCaptureCandidate? _hoveredWindow;
    private MonitorBounds? _dragStartMonitor;
    private bool _isDragging;
    private int _dragStartXpx;
    private int _dragStartYpx;
    private PixelRect _activeSelectionPx;
    private bool _clampedToSingleMonitor;
    private IntPtr _hwnd;

    public RegionSelectionResult? Result { get; private set; }

    public RegionSelectWindow(RegionSelectionMode mode, IScreenshotService screenshotService, bool hideFromCapture)
    {
        _mode = mode;
        _screenshotService = screenshotService;
        _hideFromCapture = hideFromCapture;
        InitializeComponent();

        if (_mode == RegionSelectionMode.ScreenshotWindow)
            Cursor = Cursors.Hand;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        WindowActivationHelper.SetToolWindowOnly(_hwnd);
        WindowAffinityHelper.Apply(_hwnd, _hideFromCapture);

        _virtualBoundsPx = _screenshotService.GetVirtualScreenBounds();
        WindowActivationHelper.SetWindowBoundsPixels(
            _hwnd,
            _virtualBoundsPx.X,
            _virtualBoundsPx.Y,
            _virtualBoundsPx.Width,
            _virtualBoundsPx.Height);

        if (_mode == RegionSelectionMode.ScreenshotWindow)
            _windows = _screenshotService.GetVisibleWindows(_hwnd);

        UpdateVisuals(null);
        Activate();
        Focus();
    }

    private (double ScaleX, double ScaleY) GetDpiScale()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        return (dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0, dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0);
    }

    private bool TryGetCursorPx(out int x, out int y) =>
        WindowActivationHelper.TryGetCursorScreenPosition(out x, out y);

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Result = null;
            DialogResult = false;
            Close();
            e.Handled = true;
        }
    }

    private void Window_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        Result = null;
        DialogResult = false;
        Close();
        e.Handled = true;
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_mode == RegionSelectionMode.ScreenshotWindow)
        {
            if (_hoveredWindow is not null)
            {
                Result = new RegionSelectionResult(_hoveredWindow.Bounds, _hoveredWindow);
                DialogResult = true;
                Close();
            }
            return;
        }

        if (!TryGetCursorPx(out int cx, out int cy))
            return;

        _isDragging = true;
        _dragStartXpx = cx;
        _dragStartYpx = cy;
        _clampedToSingleMonitor = false;

        if (_mode == RegionSelectionMode.RecordRegion)
            _dragStartMonitor = FindMonitorContaining(cx, cy);

        CaptureMouse();
    }

    private void Window_MouseMove(object sender, MouseEventArgs e)
    {
        if (!TryGetCursorPx(out int cx, out int cy))
            return;

        if (_mode == RegionSelectionMode.ScreenshotWindow)
        {
            var match = _windows.FirstOrDefault(w =>
                cx >= w.Bounds.X && cx < w.Bounds.Right &&
                cy >= w.Bounds.Y && cy < w.Bounds.Bottom);

            if (!ReferenceEquals(match, _hoveredWindow))
            {
                _hoveredWindow = match;
                UpdateVisuals(match?.Bounds);
            }
            return;
        }

        if (!_isDragging)
            return;

        int curX = cx;
        int curY = cy;
        _clampedToSingleMonitor = false;

        if (_mode == RegionSelectionMode.RecordRegion && _dragStartMonitor is not null)
        {
            var mb = _dragStartMonitor.Bounds;
            int clampedX = Math.Clamp(curX, mb.Left, mb.Right);
            int clampedY = Math.Clamp(curY, mb.Top, mb.Bottom);
            _clampedToSingleMonitor = clampedX != curX || clampedY != curY;
            curX = clampedX;
            curY = clampedY;
        }

        int left = Math.Min(_dragStartXpx, curX);
        int top = Math.Min(_dragStartYpx, curY);
        int width = Math.Abs(curX - _dragStartXpx);
        int height = Math.Abs(curY - _dragStartYpx);
        var rawRect = new PixelRect(left, top, width, height);

        if (_mode == RegionSelectionMode.RecordRegion && _dragStartMonitor is not null)
        {
            var mb = _dragStartMonitor.Bounds;
            rawRect = CaptureRectNormalizer.NormalizeForH264(
                rawRect,
                new PixelRect(mb.Left, mb.Top, mb.Width, mb.Height));
        }

        _activeSelectionPx = rawRect;
        UpdateVisuals(rawRect);
    }

    private void Window_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging || _mode == RegionSelectionMode.ScreenshotWindow)
            return;

        _isDragging = false;
        ReleaseMouseCapture();

        if (_activeSelectionPx.Width >= 8 && _activeSelectionPx.Height >= 8)
        {
            var finalRect = _activeSelectionPx;
            if (_mode == RegionSelectionMode.RecordRegion && _dragStartMonitor is not null)
            {
                var mb = _dragStartMonitor.Bounds;
                finalRect = CaptureRectNormalizer.NormalizeForH264(
                    finalRect,
                    new PixelRect(mb.Left, mb.Top, mb.Width, mb.Height));
            }
            Result = new RegionSelectionResult(finalRect, MonitorDeviceName: _dragStartMonitor?.DeviceName);
            DialogResult = true;
            Close();
        }
        else
        {
            UpdateVisuals(null);
        }
    }

    private static readonly SolidColorBrush DefaultSelectionBorderBrush = CreateDefaultSelectionBorderBrush();

    private static SolidColorBrush CreateDefaultSelectionBorderBrush()
    {
        var b = new SolidColorBrush(Color.FromArgb(242, 255, 255, 255));
        b.Freeze();
        return b;
    }

    private void UpdateVisuals(PixelRect? selectionPx)
    {
        var (scaleX, scaleY) = GetDpiScale();
        double fullW = _virtualBoundsPx.Width / scaleX;
        double fullH = _virtualBoundsPx.Height / scaleY;
        var fullGeo = new RectangleGeometry(new Rect(0, 0, Math.Max(1, fullW), Math.Max(1, fullH)));

        if (selectionPx is null || selectionPx.Value.Width < 2 || selectionPx.Value.Height < 2)
        {
            DimMaskPath.Data = fullGeo;
            SelectionBorder.Visibility = Visibility.Collapsed;
            SizeBadge.Visibility = Visibility.Collapsed;
            return;
        }

        var sel = selectionPx.Value;
        double leftDip = (sel.X - _virtualBoundsPx.X) / scaleX;
        double topDip = (sel.Y - _virtualBoundsPx.Y) / scaleY;
        double wDip = sel.Width / scaleX;
        double hDip = sel.Height / scaleY;

        var cutout = new RectangleGeometry(new Rect(leftDip, topDip, wDip, hDip));
        DimMaskPath.Data = new CombinedGeometry(GeometryCombineMode.Exclude, fullGeo, cutout);

        Canvas.SetLeft(SelectionBorder, leftDip);
        Canvas.SetTop(SelectionBorder, topDip);
        SelectionBorder.Width = wDip;
        SelectionBorder.Height = hDip;
        SelectionBorder.BorderBrush = _mode == RegionSelectionMode.RecordRegion
            ? (Brush)FindResource("AccentRedBrush")
            : DefaultSelectionBorderBrush;
        SelectionBorder.Visibility = Visibility.Visible;

        SizeText.Text = _mode == RegionSelectionMode.ScreenshotWindow && _hoveredWindow is not null && !string.IsNullOrWhiteSpace(_hoveredWindow.Title)
            ? $"{Truncate(_hoveredWindow.Title, 28)} · {sel.Width}×{sel.Height}"
            : $"{sel.Width} × {sel.Height} px";

        if (_mode == RegionSelectionMode.RecordRegion && _clampedToSingleMonitor)
        {
            HintText.Text = "Keep within one monitor";
            HintText.Visibility = Visibility.Visible;
        }
        else
        {
            HintText.Visibility = Visibility.Collapsed;
        }

        SizeBadge.Visibility = Visibility.Visible;
        double badgeTop = topDip >= 32 ? topDip - 30 : topDip + 8;
        Canvas.SetLeft(SizeBadge, Math.Max(8, leftDip));
        Canvas.SetTop(SizeBadge, badgeTop);
    }

    private static MonitorBounds FindMonitorContaining(int xPx, int yPx)
    {
        var all = MonitorInfoHelper.GetAllMonitors();
        return all.FirstOrDefault(m =>
                   xPx >= m.Bounds.Left && xPx < m.Bounds.Right &&
                   yPx >= m.Bounds.Top && yPx < m.Bounds.Bottom)
               ?? MonitorInfoHelper.GetMonitorOrPrimary(null);
    }

    private static string Truncate(string s, int maxLen) =>
        s.Length <= maxLen ? s : s[..(maxLen - 1)] + "…";
}
