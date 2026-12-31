using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Threading;
using FloatingIsland.Core.Animation;
using FloatingIsland.Core.Theme;
using FloatingIsland.Platform.LiquidGlass;
using Microsoft.Win32;

namespace FloatingIsland.App.Services;

/// <summary>
/// Manages the DirectComposition LiquidGlassRenderer lifecycle and companion backdrop HWND.
/// Animations render synchronously inside SpringAnimator.FrameStepped for native 60/120/144+ Hz
/// smoothness with zero D3D9Ex/D3DImage readback overhead. When idle (settled springs, hover,
/// and luminance), unhooks CompositionTarget.Rendering and falls back to a lightweight 33ms
/// DispatcherTimer so WPF does not spin at 120–165 Hz on a static desktop.
/// </summary>
public sealed class LiquidGlassHostController : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly Func<LiquidGlassFrameInput?> _frameInputProvider;
    private readonly Func<(bool IsAnimating, bool IsHoveredOrExpanded)> _activityProvider;
    private readonly LiquidGlassFrameScheduler _scheduler = new();
    private readonly DispatcherTimer _idleTimer;
    private readonly long _monotonicOriginTicks = Stopwatch.GetTimestamp();
    private readonly int? _maxHzOverride = ReadMaxHzOverride();

    private static readonly TimeSpan ActiveIdleInterval = TimeSpan.FromMilliseconds(33);
    private static readonly TimeSpan QuietIdleInterval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan QuietThreshold = TimeSpan.FromMilliseconds(500);
    internal static readonly TimeSpan TrimQuietThreshold = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan TrimCooldown = TimeSpan.FromSeconds(30);

    private LiquidGlassRenderer? _renderer;
    private bool _renderingHooked;
    private bool _paused;
    private bool _disposed;
    private TimeSpan _lastTickElapsed;
    private TimeSpan _lastCompositionRenderingTime = TimeSpan.MinValue;
    private long _lastRenderStopwatchTicks;
    private bool _forceNextFrame;
    private TimeSpan? _staticSinceElapsed;
    private TrimCycleState _trimState;

    public bool IsLiveActive => _renderer?.IsActive == true && !_paused;
    public int EffectiveRefreshRateHz => _scheduler.RefreshRateHz;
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
        _scheduler.SetRefreshRate(DisplayRefreshMath.DefaultHz, _maxHzOverride);
        _idleTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _idleTimer.Tick += OnIdleTimerTick;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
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
        // Subscribe ONLY after Initialize succeeds so failed init never queues a stale Degraded callback
        if (!renderer.Initialize(monitorDeviceName, monitorBoundsPx, cw, ch))
        {
            FallbackReason = renderer.FallbackReason ?? "Không thể bật chế độ Liquid Glass GPU.";
            renderer.Dispose();
            StateChanged?.Invoke(FallbackReason);
            return false;
        }

        renderer.Degraded += OnRendererDegraded;
        _renderer = renderer;
        _scheduler.Reset();
        _lastTickElapsed = GetMonotonicElapsed();
        _lastRenderStopwatchTicks = 0;
        _forceNextFrame = true;
        _staticSinceElapsed = null;

        _renderer.SyncWindow(notchHwnd, xPx, yPx, cw, ch, visible);
        if (!_renderer.IsActive)
        {
            FallbackReason = _renderer.FallbackReason ?? "Không thể hiển thị cửa sổ Liquid Glass an toàn.";
            StopInternal(clearReason: false);
            StateChanged?.Invoke(FallbackReason);
            return false;
        }

        _trimState.OnStart(visible, _lastTickElapsed, () => _renderer.TrimGraphicsMemory());

        if (visible)
        {
            RenderAnimationFrameNow();
            EnterActiveMode();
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
        _staticSinceElapsed = null;
        _renderer?.HideWindow();
        if (!_disposed && _renderer?.IsActive == true)
        {
            var now = GetMonotonicElapsed();
            if (_renderer.SuspendCaptureForPause())
                _trimState.MarkTrimmed(now);
            else if (!_renderer.IsCaptureSuspended)
                _trimState.OnPause(isActive: true, now, () => _renderer.TrimGraphicsMemory());
        }
        UnhookRendering();
        _idleTimer.Stop();
    }

    public void Resume(IntPtr notchHwnd, int xPx, int yPx, int widthPx, int heightPx)
    {
        if (_disposed || _renderer is null || !_renderer.IsActive)
            return;

        _paused = false;
        _forceNextFrame = true;
        _trimState.OnResume();
        _scheduler.Reset();
        _renderer.SyncWindow(notchHwnd, xPx, yPx, widthPx, heightPx, visible: true);
        if (!_renderer.IsActive)
            return;

        _renderer.RequestBackdropRefresh();
        RenderAnimationFrameNow();
        EnterActiveMode();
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

    public void SetRefreshRate(int refreshRateHz)
    {
        _scheduler.SetRefreshRate(refreshRateHz, _maxHzOverride);
    }

    public void Invalidate()
    {
        _forceNextFrame = true;
        if (!_disposed && !_paused && _renderer?.IsActive == true)
            EnterActiveMode();
    }

    public void RequestBackdropRefresh()
    {
        if (_disposed || _paused || _renderer is null || !_renderer.IsActive)
            return;

        _renderer.RequestBackdropRefresh();
        _staticSinceElapsed = null;
        SetIdleTimerInterval(ActiveIdleInterval);
    }

    /// <summary>
    /// Called directly inside SpringAnimator.FrameStepped so the DirectComposition
    /// glass shell tracks spring animations at full native refresh rate (60/120/144/165 Hz)
    /// without waiting for the next CompositionTarget.Rendering tick.
    /// </summary>
    internal static bool ShouldRenderSyncAnimationFrame(LiquidGlassFrameScheduler scheduler, TimeSpan elapsedNow)
    {
        return scheduler.ShouldRenderFrame(
            elapsedNow,
            isAnimating: true,
            isHoveredOrExpanded: true,
            hasIntersectingDirtyRect: true,
            isLuminanceSettled: true);
    }

    public void RenderAnimationFrameNow()
    {
        if (_disposed || _paused || _renderer is null || !_renderer.IsActive)
            return;

        var now = GetMonotonicElapsed();
        if (!ShouldRenderSyncAnimationFrame(_scheduler, now))
        {
            _forceNextFrame = true;
            EnterActiveMode();
            return;
        }

        var input = _frameInputProvider();
        if (input is not { } frameInput)
            return;

        double dtSeconds = Math.Clamp((now - _lastTickElapsed).TotalSeconds, 0.001, 0.25);
        _lastTickElapsed = now;

        if (_renderer.RenderFrame(in frameInput, dtSeconds, forceRedraw: true))
        {
            _lastRenderStopwatchTicks = Stopwatch.GetTimestamp();
            _scheduler.MarkRendered(now);
            _forceNextFrame = false;
            _trimState.OnFrameRendered();
        }

        EnterActiveMode();
    }

    internal static bool ShouldPauseForPowerMode(PowerModes mode) =>
        mode == PowerModes.Suspend;

    internal static bool ShouldPauseForSessionSwitch(SessionSwitchReason reason) =>
        reason == SessionSwitchReason.SessionLock;

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (_disposed)
            return;

        if (ShouldPauseForPowerMode(e.Mode))
        {
            _dispatcher.BeginInvoke(() =>
            {
                if (!_disposed)
                    Pause();
            });
            return;
        }

        if (e.Mode != PowerModes.Resume)
            return;

        _dispatcher.BeginInvoke(() =>
        {
            if (!_disposed)
                PowerResumed?.Invoke();
        });
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (_disposed)
            return;

        if (ShouldPauseForSessionSwitch(e.Reason))
        {
            _dispatcher.BeginInvoke(() =>
            {
                if (!_disposed)
                    Pause();
            });
            return;
        }

        if (e.Reason != SessionSwitchReason.SessionUnlock)
            return;

        _dispatcher.BeginInvoke(() =>
        {
            if (!_disposed)
                PowerResumed?.Invoke();
        });
    }

    private void OnRendererDegraded(LiquidGlassRenderer sender, string reason)
    {
        _dispatcher.BeginInvoke(() =>
        {
            if (_disposed || !ReferenceEquals(_renderer, sender))
                return;
            FallbackReason = reason;
            StopInternal(clearReason: false);
            StateChanged?.Invoke(FallbackReason);
        });
    }

    internal static TimeSpan ComputeIdleTimerInterval(bool isQuietOver500Ms) =>
        isQuietOver500Ms ? QuietIdleInterval : ActiveIdleInterval;

    internal static bool ShouldTrimGraphicsMemory(
        TimeSpan now,
        TimeSpan? staticSinceElapsed,
        bool isLuminanceSettled,
        bool trimmedSinceLastRender,
        TimeSpan? lastTrimElapsed)
    {
        if (!isLuminanceSettled || trimmedSinceLastRender || !staticSinceElapsed.HasValue)
            return false;

        if ((now - staticSinceElapsed.Value) < TrimQuietThreshold)
            return false;

        if (lastTrimElapsed.HasValue && (now - lastTrimElapsed.Value) < TrimCooldown)
            return false;

        return true;
    }

    internal struct TrimCycleState
    {
        public bool TrimmedSinceLastRender { get; private set; }
        public TimeSpan? LastTrimElapsed { get; private set; }

        public void Reset()
        {
            TrimmedSinceLastRender = false;
            LastTrimElapsed = null;
        }

        public void OnStart(bool visible, TimeSpan now, Func<bool> trimAction)
        {
            Reset();
            if (!visible)
            {
                if (trimAction())
                    LastTrimElapsed = now;
                TrimmedSinceLastRender = true;
            }
        }

        public void OnFrameRendered()
        {
            TrimmedSinceLastRender = false;
        }

        public void MarkTrimmed(TimeSpan now)
        {
            LastTrimElapsed = now;
            TrimmedSinceLastRender = true;
        }

        public bool OnPause(bool isActive, TimeSpan now, Func<bool> trimAction)
        {
            if (!isActive || TrimmedSinceLastRender)
                return false;

            bool trimmed = trimAction();
            if (trimmed)
                LastTrimElapsed = now;
            TrimmedSinceLastRender = true;
            return trimmed;
        }

        public void OnResume()
        {
            // Intentionally keep TrimmedSinceLastRender until a frame actually renders.
        }

        public bool OnIdleTick(
            TimeSpan now,
            TimeSpan? staticSinceElapsed,
            bool isLuminanceSettled,
            Func<bool> trimAction)
        {
            if (!ShouldTrimGraphicsMemory(now, staticSinceElapsed, isLuminanceSettled, TrimmedSinceLastRender, LastTrimElapsed))
                return false;

            bool trimmed = trimAction();
            if (trimmed)
                LastTrimElapsed = now;
            TrimmedSinceLastRender = true;
            return trimmed;
        }
    }

    internal static TimeSpan EvaluateAdaptiveIdleInterval(
        LiquidGlassFrameOutcome outcome,
        bool isLuminanceSettled,
        TimeSpan now,
        ref TimeSpan? staticSinceElapsed)
    {
        if (outcome == LiquidGlassFrameOutcome.StaticUnchanged && isLuminanceSettled)
        {
            staticSinceElapsed ??= now;
            bool quietLongEnough = (now - staticSinceElapsed.Value) >= QuietThreshold;
            return ComputeIdleTimerInterval(quietLongEnough);
        }

        // Reset on Rendered AND on UnavailableOrFailed so capture failures never look like a quiet static desktop
        staticSinceElapsed = null;
        return ActiveIdleInterval;
    }

    private void SetIdleTimerInterval(TimeSpan next)
    {
        if (_idleTimer.Interval != next)
            _idleTimer.Interval = next;
    }

    private void EnterActiveMode()
    {
        _staticSinceElapsed = null;
        SetIdleTimerInterval(ActiveIdleInterval);
        _idleTimer.Stop();
        HookRendering();
    }

    private void EnterIdleMode()
    {
        UnhookRendering();
        if (!_disposed && !_paused && _renderer?.IsActive == true)
            _idleTimer.Start();
    }

    private void HookRendering()
    {
        if (_renderingHooked)
            return;
        _lastCompositionRenderingTime = TimeSpan.MinValue;
        CompositionTarget.Rendering += OnCompositionTargetRendering;
        _renderingHooked = true;
    }

    private void UnhookRendering()
    {
        if (!_renderingHooked)
            return;
        CompositionTarget.Rendering -= OnCompositionTargetRendering;
        _lastCompositionRenderingTime = TimeSpan.MinValue;
        _renderingHooked = false;
    }

    private void OnIdleTimerTick(object? sender, EventArgs e)
    {
        if (_disposed || _paused || _renderer is null || !_renderer.IsActive)
        {
            _idleTimer.Stop();
            return;
        }

        var (isAnimating, isHoveredOrExpanded) = _activityProvider();
        if (_forceNextFrame || isAnimating || isHoveredOrExpanded || !_renderer.IsLuminanceSettled)
        {
            EnterActiveMode();
            return;
        }

        var now = GetMonotonicElapsed();
        if (!_scheduler.ShouldRenderFrame(
                now,
                isAnimating: false,
                isHoveredOrExpanded: false,
                hasIntersectingDirtyRect: true,
                isLuminanceSettled: true))
        {
            return;
        }

        var input = _frameInputProvider();
        if (input is not { } frameInput)
            return;

        double dtSeconds = Math.Clamp((now - _lastTickElapsed).TotalSeconds, 0.001, 0.25);
        _lastTickElapsed = now;

        if (_renderer.RenderFrame(in frameInput, dtSeconds, forceRedraw: false))
        {
            _lastRenderStopwatchTicks = Stopwatch.GetTimestamp();
            _scheduler.MarkRendered(now);
            _trimState.OnFrameRendered();
        }

        var nextInterval = EvaluateAdaptiveIdleInterval(
            _renderer.LastFrameOutcome,
            _renderer.IsLuminanceSettled,
            now,
            ref _staticSinceElapsed);
        SetIdleTimerInterval(nextInterval);

        _trimState.OnIdleTick(now, _staticSinceElapsed, _renderer.IsLuminanceSettled, () => _renderer.TrimGraphicsMemory());
    }

    private void OnCompositionTargetRendering(object? sender, EventArgs e)
    {
        if (_disposed || _paused || _renderer is null || !_renderer.IsActive)
            return;

        if (e is RenderingEventArgs rea)
        {
            if (rea.RenderingTime == _lastCompositionRenderingTime)
                return;
            _lastCompositionRenderingTime = rea.RenderingTime;
        }

        // Deduplicate if SpringAnimator.FrameStepped already rendered this frame (< 2ms ago)
        long swNow = Stopwatch.GetTimestamp();
        if (_lastRenderStopwatchTicks != 0)
        {
            double sinceLastMs = (double)(swNow - _lastRenderStopwatchTicks) * 1000.0 / Stopwatch.Frequency;
            if (sinceLastMs < 2.0)
                return;
        }

        var (isAnimating, isHoveredOrExpanded) = _activityProvider();
        bool activeRender = _forceNextFrame || isAnimating || isHoveredOrExpanded;

        // Drop back to low-frequency 33ms idle polling once springs, hover, and luminance settle
        if (!activeRender && _renderer.IsLuminanceSettled)
        {
            EnterIdleMode();
            return;
        }

        var now = GetMonotonicElapsed();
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

        double dtSeconds = Math.Clamp((now - _lastTickElapsed).TotalSeconds, 0.001, 0.25);
        _lastTickElapsed = now;

        if (_renderer.RenderFrame(in frameInput, dtSeconds, forceRedraw: activeRender))
        {
            _lastRenderStopwatchTicks = swNow;
            _scheduler.MarkRendered(now);
            _forceNextFrame = false;
            _trimState.OnFrameRendered();
        }
    }

    private TimeSpan GetMonotonicElapsed()
    {
        long delta = Stopwatch.GetTimestamp() - _monotonicOriginTicks;
        if (delta <= 0)
            return TimeSpan.Zero;
        return TimeSpan.FromTicks((long)(delta * (double)TimeSpan.TicksPerSecond / Stopwatch.Frequency));
    }

    private static int? ReadMaxHzOverride()
    {
        string? raw = Environment.GetEnvironmentVariable("FLOATINGISLAND_GLASS_MAX_HZ");
        if (int.TryParse(raw, out int hz) && hz >= DisplayRefreshMath.MinHz && hz <= DisplayRefreshMath.MaxHz)
            return hz;
        return null;
    }

    private void StopInternal(bool clearReason)
    {
        UnhookRendering();
        _idleTimer.Stop();
        _staticSinceElapsed = null;
        _trimState.Reset();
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
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        _idleTimer.Tick -= OnIdleTimerTick;
        StopInternal(clearReason: true);
    }
}
