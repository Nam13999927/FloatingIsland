namespace FloatingIsland.Core.Animation;

public static class DisplayRefreshMath
{
    public const int MinHz = 30;
    public const int MaxHz = 360;
    public const int DefaultHz = 60;
    public const double ActiveIntervalJitterFactor = 0.82;

    public static int NormalizeDisplayHz(int rawHz)
    {
        if (rawHz <= 1)
            return DefaultHz;

        int snapped = rawHz switch
        {
            59 => 60,
            119 => 120,
            143 => 144,
            164 => 165,
            239 => 240,
            _ => rawHz
        };

        return Math.Clamp(snapped, MinHz, MaxHz);
    }

    public static TimeSpan ComputeActiveFrameInterval(int refreshRateHz)
    {
        int hz = NormalizeDisplayHz(refreshRateHz);
        long ticks = Math.Max(1L, (long)(TimeSpan.TicksPerSecond * ActiveIntervalJitterFactor / hz));
        return TimeSpan.FromTicks(ticks);
    }
}
