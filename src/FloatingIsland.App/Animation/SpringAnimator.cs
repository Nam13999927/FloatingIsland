using System.Diagnostics;
using System.Windows.Media;
using FloatingIsland.Core.Animation;

namespace FloatingIsland.App.Animation;

public sealed class SpringAnimator : IDisposable
{
    private readonly Dictionary<string, (SpringScalar Spring, Action<double> Setter, bool IsOpacity)> _channels = new();
    private bool _isSubscribed;
    private long _lastTimestamp;
    private double _speedMultiplier = 1.0;

    public event Action? FrameStepped;

    public bool ReducedMotion { get; set; }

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
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        long now = Stopwatch.GetTimestamp();
        double dt = (double)(now - _lastTimestamp) / Stopwatch.Frequency;
        _lastTimestamp = now;
        dt *= _speedMultiplier;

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

    public void Dispose() => StopSubscription();
}
