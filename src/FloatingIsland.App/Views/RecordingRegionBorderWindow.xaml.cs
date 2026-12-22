using System.Windows;
using System.Windows.Interop;
using FloatingIsland.Core.Capture;
using FloatingIsland.Platform.Capture;
using FloatingIsland.Platform.Windowing;

namespace FloatingIsland.App.Views;

public partial class RecordingRegionBorderWindow : Window
{
    private const int BorderOffsetPx = 2;
    private PixelRect _regionPx;
    private bool _hideFromCapture;
    private IntPtr _hwnd;

    public RecordingRegionBorderWindow(PixelRect regionPx, bool hideFromCapture)
    {
        _regionPx = regionPx;
        _hideFromCapture = hideFromCapture;
        InitializeComponent();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        WindowActivationHelper.SetClickThroughToolWindow(_hwnd);
        WindowAffinityHelper.Apply(_hwnd, _hideFromCapture);
        ApplyPixelBounds();
    }

    public void UpdateRegion(PixelRect regionPx)
    {
        _regionPx = regionPx;
        if (_hwnd != IntPtr.Zero)
            ApplyPixelBounds();
    }

    public void UpdateHideFromCapture(bool hideFromCapture)
    {
        _hideFromCapture = hideFromCapture;
        if (_hwnd != IntPtr.Zero)
            WindowAffinityHelper.Apply(_hwnd, _hideFromCapture);
    }

    private void ApplyPixelBounds()
    {
        int x = _regionPx.X - BorderOffsetPx;
        int y = _regionPx.Y - BorderOffsetPx;
        int w = _regionPx.Width + BorderOffsetPx * 2;
        int h = _regionPx.Height + BorderOffsetPx * 2;
        WindowActivationHelper.SetWindowBoundsPixels(_hwnd, x, y, w, h);
    }
}
