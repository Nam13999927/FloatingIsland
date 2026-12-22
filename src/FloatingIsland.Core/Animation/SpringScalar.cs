namespace FloatingIsland.Core.Animation;

public sealed class SpringScalar
{
    public const double IslandStiffness = 280.0;
    public const double IslandDamping = 26.0;

    private const double MaxStepDt = 0.05;
    private const double MaxSubStepDt = 0.008;
    private const double SettleEpsilon = 0.05;

    public double Value { get; private set; }
    public double Velocity { get; private set; }
    public double Target { get; set; }
    public double Stiffness { get; set; }
    public double Damping { get; set; }

    public bool IsSettled =>
        Math.Abs(Target - Value) < SettleEpsilon &&
        Math.Abs(Velocity) < SettleEpsilon;

    public SpringScalar(double initialValue, double stiffness = 320.0, double damping = 28.0)
    {
        Value = initialValue;
        Target = initialValue;
        Stiffness = stiffness;
        Damping = damping;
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
