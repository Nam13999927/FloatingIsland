using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Threading;
using FloatingIsland.Core.Theme;
using FloatingIsland.Platform.LiquidGlass;
using Microsoft.Win32;

namespace FloatingIsland.App.Services;

/// <summary>
/// Manages the DirectComposition LiquidGlassRenderer lifecycle and companion backdrop HWND.
/// Animations render synchronously inside SpringAnimator.FrameStepped for native 60/120/144+ Hz
/// smoothness with zero D3D9Ex/D3DImage readback overhead, while idle desktop polling stays <= 30 Hz.
/// </summary>
public sealed class LiquidGlassHostController : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly Func<LiquidGlassFrameInput?> _frameInputProvider;
    private readonly Func<(bool IsAnimating, bool IsHoveredOrExpanded)> _activityProvider;
    private readonly LiquidGlassFrameScheduler _scheduler = new();

    private LiquidGlassRenderer? _renderer;
    private bool _renderingHooked;
    private bool _paused;
    private bool _disposed;
    private DateTimeOffset _lastTickUtc = DateTimeOffset.UtcNow;
    private long _lastRenderStopwatchTicks;
    private bool _forceNextFrame;

    public bool IsLiveActive => _renderer?.IsActive == true && !_paused;
    public string? FallbackReason { get; private set; }

    public event Action<string?>? StateChanged;
    public event Action? PowerResumed;

    public LiquidGlassHostController(
        Dispatcher dispatcher,
        Func<LiquidGlassFrameInput?> frameInputProvider,
        Func<(bool IsAnimating, bool IsHoveredOrExpanded)> activityProvider)
    {
        _dispatcher = dispatcher;
        _frameInputProvider = frameInputProvider;
        _activityProvider = activityProvider;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    public bool Start(
        IntPtr notchHwnd,
        string? monitorDeviceName,
        RectPx monitorBoundsPx,
        int xPx,
        int yPx,
        int widthPx,
        int heightPx,
        bool visible)
    {
        if (_disposed)
            return false;

        int cw = Math.Max(16, widthPx);
        int ch = Math.Max(16, heightPx);
        _paused = !visible;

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
        _scheduler.Reset();
        _lastTickUtc = DateTimeOffset.UtcNow;
        _lastRenderStopwatchTicks = 0;
        _forceNextFrame = true;

        _renderer.SyncWindow(notchHwnd, xPx, yPx, cw, ch, visible);
        if (visible)
        {
            RenderAnimationFrameNow();
            HookRendering();
        }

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
        _renderer?.HideWindow();
        UnhookRendering();
    }

    public void Resume(IntPtr notchHwnd, int xPx, int yPx, int widthPx, int heightPx)
    {
        if (_disposed || _renderer is null || !_renderer.IsActive)
            return;

        _paused = false;
        _forceNextFrame = true;
        _scheduler.Reset();
        _renderer.SyncWindow(notchHwnd, xPx, yPx, widthPx, heightPx, visible: true);
        RenderAnimationFrameNow();
        HookRendering();
    }

    public void SyncWindow(IntPtr notchHwnd, int xPx, int yPx, int widthPx, int heightPx, bool visible)
    {
        if (_disposed || _renderer is null || !_renderer.IsActive)
            return;

        _renderer.SyncWindow(notchHwnd, xPx, yPx, widthPx, heightPx, visible && !_paused);
    }

    public void ReanchorBehind(IntPtr notchHwnd)
    {
        if (_disposed || _paused || _renderer is null || !_renderer.IsActive)
            return;

        _renderer.ReanchorBehind(notchHwnd);
    }

    public void Invalidate()
    {
        _forceNextFrame = true;
    }

    /// <summary>
    /// Called directly inside SpringAnimator.FrameStepped so the DirectComposition
    /// glass shell tracks spring animations at full native refresh rate (60/120/144/165 Hz)
    /// without waiting for the next CompositionTarget.Rendering tick.
    /// </summary>
    public void RenderAnimationFrameNow()
    {
        if (_disposed || _paused || _renderer is null || !_renderer.IsActive)
            return;

        var input = _frameInputProvider();
        if (input is not { } frameInput)
            return;

        var now = DateTimeOffset.UtcNow;
        double dtSeconds = Math.Clamp((now - _lastTickUtc).TotalSeconds, 0.001, 0.25);
        _lastTickUtc = now;
        _lastRenderStopwatchTicks = Stopwatch.GetTimestamp();
        _scheduler.MarkRendered(now);

        if (_renderer.RenderFrame(in frameInput, dtSeconds, forceRedraw: true))
            _forceNextFrame = false;
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (_disposed || e.Mode != PowerModes.Resume)
            return;

        _dispatcher.BeginInvoke(() =>
        {
            if (!_disposed)
                PowerResumed?.Invoke();
        });
    }

    private void OnRendererDegraded(string reason)
    {
        _dispatcher.BeginInvoke(() =>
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
        if (_disposed || _paused || _renderer is null || !_renderer.IsActive)
            return;

        // Deduplicate if SpringAnimator.FrameStepped already rendered this frame (< 2ms ago)
        long swNow = Stopwatch.GetTimestamp();
        if (_lastRenderStopwatchTicks != 0)
        {
            double sinceLastMs = (double)(swNow - _lastRenderStopwatchTicks) * 1000.0 / Stopwatch.Frequency;
            if (sinceLastMs < 2.0)
                return;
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
        _lastRenderStopwatchTicks = swNow;
        _scheduler.MarkRendered(now);

        if (_renderer.RenderFrame(in frameInput, dtSeconds, forceRedraw: activeRender))
            _forceNextFrame = false;
    }

    private void StopInternal(bool clearReason)
    {
        UnhookRendering();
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
