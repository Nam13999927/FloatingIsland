using System.Diagnostics;
using System.IO;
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
    private double _speedMultiplier = 1.0;

    public SpringAnimator()
    {
        if (_perfLogEnabled)
            _frameDeltasMs = new List<double>(128);
    }

    public event Action? FrameStepped;

    public bool ReducedMotion { get; set; }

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
        CompositionTarget.Rendering += OnRendering;
        _isSubscribed = true;
    }

    private void StopSubscription()
    {
        if (!_isSubscribed)
            return;

        CompositionTarget.Rendering -= OnRendering;
        _isSubscribed = false;
        FlushPerfBurstIfEnabled();
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        long now = Stopwatch.GetTimestamp();
        double rawDt = (double)(now - _lastTimestamp) / Stopwatch.Frequency;
        _lastTimestamp = now;
        _frameDeltasMs?.Add(rawDt * 1000.0);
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
        }
    }

    private void FlushPerfBurstIfEnabled()
    {
        if (!_perfLogEnabled || _frameDeltasMs is null || _frameDeltasMs.Count < 4)
            return;

        try
        {
            var sorted = _frameDeltasMs.ToArray();
            Array.Sort(sorted);
            double sum = 0.0;
            for (int i = 0; i < sorted.Length; i++)
                sum += sorted[i];
            double avg = sum / sorted.Length;
            int p95Index = Math.Clamp((int)Math.Ceiling(sorted.Length * 0.95) - 1, 0, sorted.Length - 1);
            double p95 = sorted[p95Index];
            double max = sorted[^1];

            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FloatingIsland");
            Directory.CreateDirectory(dir);
            var logPath = Path.Combine(dir, "morph-perf.log");
            var line = $"{DateTimeOffset.Now:O} frames={sorted.Length} avg={avg:0.00}ms p95={p95:0.00}ms max={max:0.00}ms{Environment.NewLine}";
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
