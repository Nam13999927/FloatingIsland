using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using FloatingIsland.Core.Animation;

namespace FloatingIsland.App.Animation;

public sealed class SpringAnimator : IDisposable
{
    private readonly Dictionary<string, (SpringScalar Spring, Action<double> Setter, bool IsOpacity)> _channels = new();
    private readonly bool _perfLogEnabled = string.Equals(Environment.GetEnvironmentVariable("FLOATINGISLAND_PERF_LOG"), "1", StringComparison.Ordinal);
    private readonly List<double>? _frameDeltasMs;
    private bool _isSubscribed;
    private long _lastTimestamp;
    private TimeSpan _lastRenderingTime = TimeSpan.MinValue;
    private bool _hasRecordedFrame;
    private int _batchDepth;
    private bool _pendingBatchStep;
    private double _speedMultiplier = 1.0;

    public readonly struct BatchScope : IDisposable
    {
        private readonly SpringAnimator _owner;
        internal BatchScope(SpringAnimator owner) => _owner = owner;
        public void Dispose() => _owner.EndBatch();
    }

    public BatchScope BeginBatch()
    {
        _batchDepth++;
        return new BatchScope(this);
    }

    public void EndBatch()
    {
        if (_batchDepth <= 0)
            return;

        _batchDepth--;
        if (_batchDepth == 0 && _pendingBatchStep)
        {
            _pendingBatchStep = false;
            FrameStepped?.Invoke();
            if (!_isSubscribed)
                Settled?.Invoke();
        }
    }

    public SpringAnimator()
    {
        if (_perfLogEnabled)
            _frameDeltasMs = new List<double>(128);
    }

    public event Action? FrameStepped;
    public event Action? Settled;

    public bool ReducedMotion { get; set; }

    public int TargetRefreshRateHz { get; set; } = 60;

    public bool IsRunning => _isSubscribed;

    public double SpeedMultiplier
    {
        get => _speedMultiplier;
        set => _speedMultiplier = Math.Clamp(value, 0.5, 2.0);
    }

    public void Register(
        string key,
        double initialValue,
        Action<double> setter,
        double stiffness = 320.0,
        double damping = 28.0,
        double settleEpsilon = SpringScalar.DefaultSettleEpsilon,
        bool isOpacityChannel = false)
    {
        var spring = new SpringScalar(initialValue, stiffness, damping, settleEpsilon);
        _channels[key] = (spring, setter, isOpacityChannel);
        setter(initialValue);
    }

    public void AnimateTo(string key, double target)
    {
        if (!_channels.TryGetValue(key, out var entry))
            return;

        if (ReducedMotion && !entry.IsOpacity)
        {
            entry.Spring.SnapTo(target);
            entry.Setter(target);
            if (_batchDepth > 0)
                _pendingBatchStep = true;
            else
                FrameStepped?.Invoke();
            return;
        }

        entry.Spring.Target = target;
        EnsureSubscribed();
    }

    public void SnapTo(string key, double value)
    {
        if (!_channels.TryGetValue(key, out var entry))
            return;

        entry.Spring.SnapTo(value);
        entry.Setter(value);
    }

    public double GetValue(string key) =>
        _channels.TryGetValue(key, out var entry) ? entry.Spring.Value : 0.0;

    private void EnsureSubscribed()
    {
        if (_isSubscribed)
            return;

        _frameDeltasMs?.Clear();
        _lastTimestamp = Stopwatch.GetTimestamp();
        _lastRenderingTime = TimeSpan.MinValue;
        _hasRecordedFrame = false;
        CompositionTarget.Rendering += OnRendering;
        _isSubscribed = true;
    }

    private void StopSubscription()
    {
        if (!_isSubscribed)
            return;

        CompositionTarget.Rendering -= OnRendering;
        _isSubscribed = false;
        _lastRenderingTime = TimeSpan.MinValue;
        _hasRecordedFrame = false;
        FlushPerfBurstIfEnabled();
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        TimeSpan? renderingTime = e is RenderingEventArgs rea ? rea.RenderingTime : null;
        StepFrameInternal(renderingTime, Stopwatch.GetTimestamp());
    }

    internal bool StepFrameInternal(TimeSpan? renderingTime, long nowTimestamp)
    {
        if (renderingTime.HasValue)
        {
            if (renderingTime.Value == _lastRenderingTime)
                return false;
            _lastRenderingTime = renderingTime.Value;
        }

        double rawDt = Math.Max(0.0, (double)(nowTimestamp - _lastTimestamp) / Stopwatch.Frequency);
        _lastTimestamp = nowTimestamp;
        // Skip the partial startup interval between EnsureSubscribed() and the first VBlank tick.
        if (_hasRecordedFrame)
            _frameDeltasMs?.Add(rawDt * 1000.0);
        else
            _hasRecordedFrame = true;

        double dt = rawDt * _speedMultiplier;

        bool anyActive = false;
        foreach (var (_, (spring, setter, _)) in _channels)
        {
            if (!spring.IsSettled)
            {
                spring.Step(dt);
                setter(spring.Value);
                if (!spring.IsSettled)
                    anyActive = true;
            }
        }

        FrameStepped?.Invoke();

        if (!anyActive)
        {
            StopSubscription();
            Settled?.Invoke();
        }

        return true;
    }

    private void FlushPerfBurstIfEnabled()
    {
        if (!_perfLogEnabled || _frameDeltasMs is null || _frameDeltasMs.Count < 4)
            return;

        try
        {
            var summary = MorphPerfStats.Compute(CollectionsMarshal.AsSpan(_frameDeltasMs), TargetRefreshRateHz);
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FloatingIsland");
            Directory.CreateDirectory(dir);
            var logPath = Path.Combine(dir, "morph-perf.log");
            var line = MorphPerfStats.FormatLogLine(DateTimeOffset.Now, summary) + Environment.NewLine;
            File.AppendAllText(logPath, line);
        }
        catch
        {
            // Never throw from optional diagnostics
        }
        finally
        {
            _frameDeltasMs.Clear();
        }
    }

    public void Dispose() => StopSubscription();
}
