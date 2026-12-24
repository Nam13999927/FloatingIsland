namespace FloatingIsland.Core.Animation;

public sealed class SpringScalar
{
    public const double IslandStiffness = 280.0;
    public const double IslandWidthDamping = 26.5;
    public const double IslandCriticalDamping = 33.5;
    public const double IslandDamping = IslandWidthDamping;

    private const double MaxStepDt = 0.05;
    private const double MaxSubStepDt = 0.008;
    public const double DefaultSettleEpsilon = 0.05;

    private readonly double _settleEpsilon;

    public double Value { get; private set; }
    public double Velocity { get; private set; }
    public double Target { get; set; }
    public double Stiffness { get; set; }
    public double Damping { get; set; }

    public bool IsSettled =>
        Math.Abs(Target - Value) < _settleEpsilon &&
        Math.Abs(Velocity) < _settleEpsilon;

    public SpringScalar(
        double initialValue,
        double stiffness = 320.0,
        double damping = 28.0,
        double settleEpsilon = DefaultSettleEpsilon)
    {
        Value = initialValue;
        Target = initialValue;
        Stiffness = stiffness;
        Damping = damping;
        _settleEpsilon = settleEpsilon > 0.0 ? settleEpsilon : DefaultSettleEpsilon;
    }

    public void SnapTo(double value)
    {
        Value = value;
        Target = value;
        Velocity = 0.0;
    }

    public void Step(double deltaSeconds)
    {
        if (double.IsNaN(deltaSeconds) || deltaSeconds <= 0.0)
            return;

        double remaining = Math.Min(deltaSeconds, MaxStepDt);
        while (remaining > 0.0)
        {
            double dt = Math.Min(remaining, MaxSubStepDt);
            double force = Stiffness * (Target - Value) - Damping * Velocity;
            Velocity += force * dt;
            Value += Velocity * dt;
            remaining -= dt;
        }

        if (IsSettled)
        {
            Value = Target;
            Velocity = 0.0;
        }
    }
}
