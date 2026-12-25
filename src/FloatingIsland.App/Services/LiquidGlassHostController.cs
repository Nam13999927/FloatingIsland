using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using FloatingIsland.Core.Theme;
using FloatingIsland.Platform.LiquidGlass;
using Microsoft.Win32;

namespace FloatingIsland.App.Services;

/// <summary>
/// Manages the D3D11/D3D9Ex LiquidGlassRenderer lifecycle and binds it to a WPF
/// Image via D3DImage with event-query synchronization and adaptive 60/30/0 fps scheduling.
/// Zero GPU/VRAM allocated while stopped or disposed.
/// </summary>
public sealed class LiquidGlassHostController : IDisposable
{
    private readonly Image _targetImage;
    private readonly Func<LiquidGlassFrameInput?> _frameInputProvider;
    private readonly Func<(bool IsAnimating, bool IsHoveredOrExpanded)> _activityProvider;
    private readonly LiquidGlassFrameScheduler _scheduler = new();

    private LiquidGlassRenderer? _renderer;
    private D3DImage? _d3dImage;
    private IntPtr _boundSurfacePtr;
    private bool _renderingHooked;
    private bool _paused;
    private bool _disposed;
    private DateTimeOffset _lastTickUtc = DateTimeOffset.UtcNow;
    private bool _forceNextFrame;
    private RectPx _pendingPresentRect = RectPx.Empty;
    private IntPtr _pendingPresentSurface;
    private bool _hasPendingPresent;

    public bool IsLiveActive => _renderer?.IsActive == true && _d3dImage is not null && !_paused;
    public string? FallbackReason { get; private set; }

    public event Action<string?>? StateChanged;
    public event Action? PowerResumed;

    public LiquidGlassHostController(
        Image targetImage,
        Func<LiquidGlassFrameInput?> frameInputProvider,
        Func<(bool IsAnimating, bool IsHoveredOrExpanded)> activityProvider)
    {
        _targetImage = targetImage;
        _frameInputProvider = frameInputProvider;
        _activityProvider = activityProvider;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    public bool Start(string? monitorDeviceName, RectPx monitorBoundsPx, int canvasWidthPx, int canvasHeightPx)
    {
        if (_disposed)
            return false;

        int cw = Math.Max(16, canvasWidthPx);
        int ch = Math.Max(16, canvasHeightPx);
        _paused = false;

        StopInternal(clearReason: true);

        var renderer = new LiquidGlassRenderer();
        renderer.Degraded += OnRendererDegraded;

        if (!renderer.Initialize(monitorDeviceName, monitorBoundsPx, cw, ch))
        {
            FallbackReason = renderer.FallbackReason ?? "Không thể bật chế độ Liquid Glass GPU.";
            renderer.Degraded -= OnRendererDegraded;
            renderer.Dispose();
            StateChanged?.Invoke(FallbackReason);
            return false;
        }

        _renderer = renderer;
        _d3dImage = new D3DImage();
        _d3dImage.IsFrontBufferAvailableChanged += OnFrontBufferAvailableChanged;
        BindD3DSurface();

        _targetImage.Source = _d3dImage;
        _targetImage.Visibility = Visibility.Visible;
        _scheduler.Reset();
        _lastTickUtc = DateTimeOffset.UtcNow;
        _forceNextFrame = true;
        _hasPendingPresent = false;
        _pendingPresentRect = RectPx.Empty;
        _pendingPresentSurface = IntPtr.Zero;
        HookRendering();

        FallbackReason = null;
        StateChanged?.Invoke(null);
        return true;
    }

    public void Stop()
    {
        StopInternal(clearReason: true);
        StateChanged?.Invoke(FallbackReason);
    }

    public void Pause()
    {
        _paused = true;
        UnhookRendering();
    }

    public void Resume()
    {
        if (_disposed || _renderer is null || !_renderer.IsActive)
            return;

        _paused = false;
        _forceNextFrame = true;
        _scheduler.Reset();
        HookRendering();
    }

    public void Invalidate()
    {
        _forceNextFrame = true;
    }

    private void OnFrontBufferAvailableChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_disposed || _d3dImage is null || !_d3dImage.IsFrontBufferAvailable)
            return;

        _targetImage.Dispatcher.BeginInvoke(() =>
        {
            if (_disposed || _renderer is null || !_renderer.IsActive || _d3dImage is null)
                return;
            _boundSurfacePtr = IntPtr.Zero;
            BindD3DSurface();
            _forceNextFrame = true;
        });
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (_disposed || e.Mode != PowerModes.Resume)
            return;

        _targetImage.Dispatcher.BeginInvoke(() =>
        {
            if (!_disposed)
                PowerResumed?.Invoke();
        });
    }

    private void OnRendererDegraded(string reason)
    {
        _targetImage.Dispatcher.BeginInvoke(() =>
        {
            if (_disposed)
                return;
            FallbackReason = reason;
            StopInternal(clearReason: false);
            StateChanged?.Invoke(FallbackReason);
        });
    }

    private void HookRendering()
    {
        if (_renderingHooked)
            return;
        CompositionTarget.Rendering += OnCompositionTargetRendering;
        _renderingHooked = true;
    }

    private void UnhookRendering()
    {
        if (!_renderingHooked)
            return;
        CompositionTarget.Rendering -= OnCompositionTargetRendering;
        _renderingHooked = false;
    }

    private void OnCompositionTargetRendering(object? sender, EventArgs e)
    {
        if (_disposed || _paused || _renderer is null || !_renderer.IsActive || _d3dImage is null)
            return;

        if (!_d3dImage.IsFrontBufferAvailable)
            return;

        // Present previously submitted GPU frame once event query signals completion.
        // Double-buffering lets D3D11 write the next frame into the opposite slot while WPF reads this one.
        if (_hasPendingPresent)
        {
            if (!_renderer.IsLastFrameComplete())
                return;
            PresentDirtyRect(_pendingPresentSurface, _pendingPresentRect);
            _hasPendingPresent = false;
            _pendingPresentRect = RectPx.Empty;
            _pendingPresentSurface = IntPtr.Zero;
        }

        var now = DateTimeOffset.UtcNow;
        var (isAnimating, isHoveredOrExpanded) = _activityProvider();
        bool activeRender = _forceNextFrame || isAnimating || isHoveredOrExpanded;

        if (!_scheduler.ShouldRenderFrame(
                now,
                isAnimating: activeRender,
                isHoveredOrExpanded: isHoveredOrExpanded,
                hasIntersectingDirtyRect: true,
                isLuminanceSettled: _renderer.IsLuminanceSettled))
        {
            return;
        }

        var input = _frameInputProvider();
        if (input is not { } frameInput)
            return;

        double dtSeconds = Math.Clamp((now - _lastTickUtc).TotalSeconds, 0.001, 0.25);
        _lastTickUtc = now;

        // Always update scheduler timestamp so idle polling stays capped at <= 30 Hz
        _scheduler.MarkRendered(now);

        bool rendered = _renderer.RenderFrame(in frameInput, dtSeconds, forceRedraw: activeRender, out var dirtyRect);
        if (!rendered)
            return;

        _forceNextFrame = false;

        IntPtr renderedSurface = _renderer.ActiveD3D9Surface;
        if (_renderer.IsLastFrameComplete())
        {
            PresentDirtyRect(renderedSurface, dirtyRect);
        }
        else
        {
            _pendingPresentSurface = renderedSurface;
            _pendingPresentRect = dirtyRect;
            _hasPendingPresent = true;
        }
    }

    private void PresentDirtyRect(IntPtr surfacePtr, RectPx dirtyRect)
    {
        if (_d3dImage is null || !_d3dImage.IsFrontBufferAvailable || surfacePtr == IntPtr.Zero)
            return;

        try
        {
            _d3dImage.Lock();
            if (surfacePtr != _boundSurfacePtr)
            {
                _d3dImage.SetBackBuffer(D3DResourceType.IDirect3DSurface9, surfacePtr, enableSoftwareFallback: false);
                _boundSurfacePtr = surfacePtr;
            }
            int x = Math.Clamp(dirtyRect.Left, 0, Math.Max(0, _d3dImage.PixelWidth));
            int y = Math.Clamp(dirtyRect.Top, 0, Math.Max(0, _d3dImage.PixelHeight));
            int w = Math.Clamp(dirtyRect.Width, 0, Math.Max(0, _d3dImage.PixelWidth - x));
            int h = Math.Clamp(dirtyRect.Height, 0, Math.Max(0, _d3dImage.PixelHeight - y));
            if (w > 0 && h > 0)
                _d3dImage.AddDirtyRect(new Int32Rect(x, y, w, h));
            else if (_d3dImage.PixelWidth > 0 && _d3dImage.PixelHeight > 0)
                _d3dImage.AddDirtyRect(new Int32Rect(0, 0, _d3dImage.PixelWidth, _d3dImage.PixelHeight));
        }
        finally
        {
            _d3dImage.Unlock();
        }
    }

    private void BindD3DSurface()
    {
        if (_d3dImage is null || _renderer is null)
            return;

        var surfacePtr = _renderer.ActiveD3D9Surface;
        if (surfacePtr == IntPtr.Zero)
            return;

        try
        {
            _d3dImage.Lock();
            _d3dImage.SetBackBuffer(D3DResourceType.IDirect3DSurface9, surfacePtr, enableSoftwareFallback: false);
            _boundSurfacePtr = surfacePtr;
        }
        finally
        {
            _d3dImage.Unlock();
        }
    }

    private void StopInternal(bool clearReason)
    {
        UnhookRendering();
        _hasPendingPresent = false;
        _pendingPresentRect = RectPx.Empty;
        _pendingPresentSurface = IntPtr.Zero;
        _targetImage.Visibility = Visibility.Collapsed;
        _targetImage.Source = null;

        if (_d3dImage is not null)
        {
            _d3dImage.IsFrontBufferAvailableChanged -= OnFrontBufferAvailableChanged;
            try
            {
                _d3dImage.Lock();
                _d3dImage.SetBackBuffer(D3DResourceType.IDirect3DSurface9, IntPtr.Zero);
            }
            catch { }
            finally
            {
                try { _d3dImage.Unlock(); } catch { }
            }
            _d3dImage = null;
        }
        _boundSurfacePtr = IntPtr.Zero;

        if (_renderer is not null)
        {
            _renderer.Degraded -= OnRendererDegraded;
            _renderer.Dispose();
            _renderer = null;
        }

        if (clearReason)
            FallbackReason = null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        StopInternal(clearReason: true);
    }
}
