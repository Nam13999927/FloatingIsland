namespace FloatingIsland.Core.Notch;

public enum IdleGcAction
{
    None,
    OptimizedNonCompacting,
    CompactingFull
}

/// <summary>
/// Guarded idle garbage collection policy: runs a full compacting Gen2/LOH pass
/// only after the island has stayed collapsed and quiet for <see cref="IdleQuietThreshold"/>
/// with heap above <see cref="HeapThresholdBytes"/> and at least <see cref="MinCompactingCooldown"/>
/// since the previous compacting pass; falls back to lightweight non-compacting GC during cooldown.
/// </summary>
public static class IdleCompactingGcPolicy
{
    public static readonly TimeSpan IdleQuietThreshold = TimeSpan.FromSeconds(45);
    public const long HeapThresholdBytes = 25L * 1024L * 1024L;
    public static readonly TimeSpan MinCompactingCooldown = TimeSpan.FromMinutes(5);

    public static IdleGcAction Evaluate(
        bool isShuttingDown,
        bool isBusy,
        bool isRecording,
        TimeSpan quietDuration,
        long totalMemoryBytes,
        TimeSpan now,
        TimeSpan? lastCompactingGcElapsed)
    {
        if (isShuttingDown || isBusy || isRecording)
            return IdleGcAction.None;

        if (quietDuration < IdleQuietThreshold)
            return IdleGcAction.None;

        if (totalMemoryBytes <= HeapThresholdBytes)
            return IdleGcAction.None;

        if (!lastCompactingGcElapsed.HasValue || (now - lastCompactingGcElapsed.Value) >= MinCompactingCooldown)
            return IdleGcAction.CompactingFull;

        return IdleGcAction.OptimizedNonCompacting;
    }
}
