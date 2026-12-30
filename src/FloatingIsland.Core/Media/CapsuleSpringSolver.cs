namespace FloatingIsland.Core.Media;

/// <summary>
/// Parameters for the closed-form 2nd-order damped harmonic oscillator matching
/// kmgcc/apple-like-waves and iOS 18.2 MRUWaveformViewController spring timing.
/// </summary>
public readonly record struct CapsuleSpringParams(double Duration, double DampingFraction)
{
    public static readonly CapsuleSpringParams Playing = new(Duration: 0.325, DampingFraction: 0.83);
    public static readonly CapsuleSpringParams Paused = new(Duration: 0.60, DampingFraction: 1.0);

    public double Omega => 8.95 / Math.Max(0.01, Duration);
}

/// <summary>
/// Closed-form analytical solver for d'' + 2*zeta*omega*d' + omega^2*d = 0.
/// </summary>
public static class CapsuleSpringSolver
{
    private const double CriticalEdge = 0.0001;

    public static (double Position, double Velocity) Step(
        double position,
        double velocity,
        double target,
        double omega,
        double zeta,
        double dt)
    {
        if (!double.IsFinite(position) ||
            !double.IsFinite(velocity) ||
            !double.IsFinite(target) ||
            !double.IsFinite(omega) ||
            !double.IsFinite(zeta) ||
            !double.IsFinite(dt) ||
            omega <= 0.0 ||
            dt <= 0.0)
        {
            return (
                double.IsFinite(position) ? position : (double.IsFinite(target) ? target : 0.0),
                double.IsFinite(velocity) ? velocity : 0.0);
        }

        double d0 = position - target;
        double v0 = velocity;

        if (zeta < 1.0 - CriticalEdge)
        {
            // Underdamped: organic bounce and subtle overshoot
            double omegaD = omega * Math.Sqrt(Math.Max(0.0, 1.0 - zeta * zeta));
            double e = Math.Exp(-zeta * omega * dt);
            double cosW = Math.Cos(omegaD * dt);
            double sinW = Math.Sin(omegaD * dt);
            double a = d0;
            double b = (v0 + zeta * omega * d0) / Math.Max(1e-12, omegaD);
            double d = e * (a * cosW + b * sinW);
            double v = e * (
                -zeta * omega * (a * cosW + b * sinW) +
                omegaD * (-a * sinW + b * cosW));
            return (target + d, v);
        }

        if (zeta <= 1.0 + CriticalEdge)
        {
            // Critically damped: fastest settle without overshoot
            double e = Math.Exp(-omega * dt);
            double a = d0;
            double b = v0 + omega * d0;
            double d = (a + b * dt) * e;
            double v = (b - omega * (a + b * dt)) * e;
            return (target + d, v);
        }

        // Overdamped: two distinct real roots
        double s = Math.Sqrt(Math.Max(0.0, zeta * zeta - 1.0));
        double r1 = -omega * (zeta - s);
        double r2 = -omega * (zeta + s);
        double denom = r2 - r1;
        double c2 = Math.Abs(denom) > 1e-12 ? (v0 - r1 * d0) / denom : 0.0;
        double c1 = d0 - c2;
        double e1 = Math.Exp(r1 * dt);
        double e2 = Math.Exp(r2 * dt);
        double od = c1 * e1 + c2 * e2;
        double ov = c1 * r1 * e1 + c2 * r2 * e2;
        return (target + od, ov);
    }
}

/// <summary>
/// Stateful multi-bar follower with 120 Hz sub-stepping for refresh-rate-independent dynamics.
/// </summary>
public sealed class CapsuleSpringFollower
{
    private const double MaxFrameDt = 1.0 / 30.0;
    private const double MaxSubStepDt = 1.0 / 120.0;

    private double[] _positions;
    private double[] _velocities;

    public int Count => _positions.Length;
    public CapsuleSpringParams Parameters { get; set; }
    public ReadOnlySpan<double> Positions => _positions;

    public CapsuleSpringFollower(int count = 6, CapsuleSpringParams? parameters = null)
    {
        int n = Math.Max(1, count);
        _positions = new double[n];
        _velocities = new double[n];
        Parameters = parameters ?? CapsuleSpringParams.Playing;
    }

    public void SetCount(int newCount)
    {
        int n = Math.Max(1, newCount);
        if (n == _positions.Length)
            return;

        var nextPositions = new double[n];
        var nextVelocities = new double[n];
        int copyLen = Math.Min(n, _positions.Length);
        Array.Copy(_positions, nextPositions, copyLen);
        Array.Copy(_velocities, nextVelocities, copyLen);
        _positions = nextPositions;
        _velocities = nextVelocities;
    }

    public void Reset(double value = 0.0)
    {
        double safeVal = double.IsFinite(value) ? value : 0.0;
        Array.Fill(_positions, safeVal);
        Array.Clear(_velocities);
    }

    public void SnapTo(ReadOnlySpan<float> values)
    {
        if (values.Length > 0 && values.Length != _positions.Length)
            SetCount(values.Length);

        for (int i = 0; i < _positions.Length; i++)
        {
            _positions[i] = i < values.Length && float.IsFinite(values[i])
                ? Math.Clamp(values[i], 0.0, 1.0)
                : 0.0;
        }
        Array.Clear(_velocities);
    }

    public void Step(ReadOnlySpan<float> targets, double rawDt)
    {
        if (!double.IsFinite(rawDt))
            return;

        double dt = Math.Clamp(rawDt, 0.0, MaxFrameDt);
        if (dt <= 0.0)
            return;

        double omega = Parameters.Omega;
        double zeta = Math.Max(0.0, Parameters.DampingFraction);
        int limit = Math.Min(_positions.Length, targets.Length);
        double remaining = dt;

        while (remaining > 0.0)
        {
            double stepDt = Math.Min(remaining, MaxSubStepDt);
            for (int i = 0; i < limit; i++)
            {
                double target = float.IsFinite(targets[i]) ? targets[i] : 0.0;
                var (pos, vel) = CapsuleSpringSolver.Step(
                    _positions[i],
                    _velocities[i],
                    target,
                    omega,
                    zeta,
                    stepDt);
                _positions[i] = pos;
                _velocities[i] = vel;
            }
            remaining -= stepDt;
        }
    }

    public bool IsSettled(
        ReadOnlySpan<float> targets,
        double positionEpsilon = 0.0008,
        double velocityEpsilon = 0.0016)
    {
        int limit = Math.Min(_positions.Length, targets.Length);
        for (int i = 0; i < limit; i++)
        {
            double target = float.IsFinite(targets[i]) ? targets[i] : 0.0;
            if (Math.Abs(target - _positions[i]) > positionEpsilon)
                return false;
            if (Math.Abs(_velocities[i]) > velocityEpsilon)
                return false;
        }
        return true;
    }

    public void CopyPositionsTo(Span<float> destination)
    {
        int limit = Math.Min(_positions.Length, destination.Length);
        for (int i = 0; i < limit; i++)
        {
            double p = _positions[i];
            destination[i] = double.IsFinite(p) ? (float)Math.Clamp(p, 0.0, 1.0) : 0f;
        }
    }
}
