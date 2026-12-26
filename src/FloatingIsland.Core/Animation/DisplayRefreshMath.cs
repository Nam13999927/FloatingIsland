namespace FloatingIsland.Core.Animation;

public static class DisplayRefreshMath
{
    public const int MinHz = 30;
    public const int MaxHz = 360;
    public const int DefaultHz = 60;
    public const double ActiveIntervalJitterFactor = 0.82;
    public const double CappedIntervalJitterFactor = 0.95;

    public static int NormalizeDisplayHz(int rawHz)
    {
        if (rawHz <= 1)
            return DefaultHz;

        int snapped = rawHz switch
        {
            59 => 60,
            74 => 75,
            99 => 100,
            119 => 120,
            143 => 144,
            164 => 165,
            169 => 170,
            179 => 180,
            239 => 240,
            299 => 300,
            359 => 360,
            _ => rawHz
        };

        return Math.Clamp(snapped, MinHz, MaxHz);
    }

    public static TimeSpan ComputeActiveFrameInterval(int refreshRateHz) =>
        ComputeActiveFrameInterval(refreshRateHz, isSubNativeCap: false);

    public static TimeSpan ComputeActiveFrameInterval(int refreshRateHz, bool isSubNativeCap)
    {
        int hz = NormalizeDisplayHz(refreshRateHz);
        double factor = isSubNativeCap ? CappedIntervalJitterFactor : ActiveIntervalJitterFactor;
        long ticks = Math.Max(1L, (long)(TimeSpan.TicksPerSecond * factor / hz));
        return TimeSpan.FromTicks(ticks);
    }
}
