namespace FloatingIsland.Core.Media;

public readonly record struct InstrumentalDotState(double Scale, double Opacity);

public readonly record struct InstrumentalDotsFrame(
    double LayerOpacity,
    InstrumentalDotState Dot0,
    InstrumentalDotState Dot1,
    InstrumentalDotState Dot2);

/// <summary>
/// Quantized breathing, staggered entry, sequential countdown fill, and 2-stage
/// collapse exit for 3-dot instrumental interludes (ported from am-lyrics InstrumentalMotion.ts).
/// </summary>
public static class InstrumentalMotionMath
{
    public const double EntryFadeMs = 800.0;
    public const double DotStaggerMs = 60.0;
    public const double CountdownStartMs = 1000.0;
    public const double BreathSettlePadMs = 200.0;
    public const double ExitStage1Ms = 1000.0;
    public const double ExitScaleStage2Ms = 300.0;
    public const double ExitOpacityStage2Ms = 500.0;
    public const double BreathMinScale = 0.9;
    public const double BreathMaxScale = 1.2;
    public const double ExitMinScale = 0.2;
    private const double NominalThresholdMs = 7000.0;
    private const double NominalExitLeadMs = ExitStage1Ms + ExitOpacityStage2Ms;

    public static InstrumentalDotsFrame EvaluateInstrumentalDots(
        double elapsedMs,
        double durationMs,
        bool reducedMotion)
    {
        if (!double.IsFinite(durationMs) || durationMs <= 0.0)
        {
            var zero = new InstrumentalDotState(reducedMotion ? 1.0 : ExitMinScale, 0.0);
            return new InstrumentalDotsFrame(0.0, zero, zero, zero);
        }

        double time = double.IsFinite(elapsedMs) ? Math.Clamp(elapsedMs, 0.0, durationMs) : 0.0;

        double exitLead;
        double exitStage1;
        double exitScaleStage2;
        double exitOpacityStage2;
        double entryFade;
        double countdownStart;

        if (durationMs >= NominalThresholdMs)
        {
            exitLead = NominalExitLeadMs;
            exitStage1 = ExitStage1Ms;
            exitScaleStage2 = ExitScaleStage2Ms;
            exitOpacityStage2 = ExitOpacityStage2Ms;
            entryFade = EntryFadeMs;
            countdownStart = CountdownStartMs;
        }
        else
        {
            exitLead = Math.Min(NominalExitLeadMs, durationMs * 0.30);
            double scaleRatio = exitLead / NominalExitLeadMs;
            exitStage1 = ExitStage1Ms * scaleRatio;
            exitScaleStage2 = ExitScaleStage2Ms * scaleRatio;
            exitOpacityStage2 = ExitOpacityStage2Ms * scaleRatio;
            double tempExitStart = Math.Max(1.0, durationMs - exitLead);
            entryFade = Math.Min(EntryFadeMs, tempExitStart * 0.45);
            countdownStart = Math.Min(tempExitStart, Math.Max(entryFade, CountdownStartMs * (durationMs / NominalThresholdMs)));
        }

        double exitStart = Math.Max(entryFade, durationMs - exitLead);
        double fadeOutStart = Math.Min(durationMs, exitStart + exitStage1);
        double fadeOutEnd = Math.Min(durationMs, fadeOutStart + exitOpacityStage2);
        double scaleStage2End = Math.Min(durationMs, fadeOutStart + exitScaleStage2);

        double layerOpacity;
        if (reducedMotion)
        {
            if (time < entryFade && entryFade > 0.0)
                layerOpacity = Math.Clamp(time / entryFade, 0.0, 1.0);
            else if (time <= fadeOutStart)
                layerOpacity = 1.0;
            else if (fadeOutEnd > fadeOutStart)
            {
                double u = Math.Clamp((time - fadeOutStart) / (fadeOutEnd - fadeOutStart), 0.0, 1.0);
                layerOpacity = 1.0 - CubicBezierY(u, 0.42, 0.0, 1.0, 1.0);
            }
            else
                layerOpacity = 0.0;
        }
        else
        {
            if (time <= fadeOutStart)
                layerOpacity = 1.0;
            else if (fadeOutEnd > fadeOutStart)
            {
                double u = Math.Clamp((time - fadeOutStart) / (fadeOutEnd - fadeOutStart), 0.0, 1.0);
                layerOpacity = 1.0 - CubicBezierY(u, 0.42, 0.0, 1.0, 1.0);
            }
            else
                layerOpacity = 0.0;
        }

        layerOpacity = Math.Clamp(layerOpacity, 0.0, 1.0);

        double scale = reducedMotion
            ? 1.0
            : EvaluateDotScale(time, exitStart, fadeOutStart, scaleStage2End);

        double usableFill = Math.Max(300.0, exitStart - countdownStart);
        double slotDuration = usableFill / 3.0;
        double effectiveStagger = durationMs >= NominalThresholdMs
            ? DotStaggerMs
            : DotStaggerMs * (durationMs / NominalThresholdMs);

        var dot0 = new InstrumentalDotState(scale, EvaluateDotOpacity(0, time, exitStart, entryFade, countdownStart, slotDuration, effectiveStagger));
        var dot1 = new InstrumentalDotState(scale, EvaluateDotOpacity(1, time, exitStart, entryFade, countdownStart, slotDuration, effectiveStagger));
        var dot2 = new InstrumentalDotState(scale, EvaluateDotOpacity(2, time, exitStart, entryFade, countdownStart, slotDuration, effectiveStagger));

        return new InstrumentalDotsFrame(layerOpacity, dot0, dot1, dot2);
    }

    private static double EvaluateDotScale(double time, double exitStart, double stage1End, double stage2End)
    {
        if (time <= exitStart)
            return EvaluateQuantizedBreathScale(time, exitStart);

        double breathAtExit = EvaluateQuantizedBreathScale(exitStart, exitStart);
        if (time <= stage1End)
        {
            double s1 = CubicBezierY((time - exitStart) / Math.Max(1.0, stage1End - exitStart), 0.25, 0.1, 0.25, 1.0);
            return Math.Clamp(breathAtExit + (BreathMaxScale - breathAtExit) * s1, ExitMinScale, BreathMaxScale);
        }

        if (time <= stage2End)
        {
            double s2 = CubicBezierY((time - stage1End) / Math.Max(1.0, stage2End - stage1End), 0.42, 0.0, 1.0, 1.0);
            return Math.Clamp(BreathMaxScale + (ExitMinScale - BreathMaxScale) * s2, ExitMinScale, BreathMaxScale);
        }

        return ExitMinScale;
    }

    private static double EvaluateQuantizedBreathScale(double time, double exitStart)
    {
        double usableDurSec = Math.Max(0.8, exitStart / 1000.0);
        int breathCount = Math.Max(1, (int)Math.Floor(usableDurSec * 0.25));
        double halfBreathMs = (usableDurSec / breathCount) * 0.5 * 1000.0;
        double cycleMs = halfBreathMs * 2.0;
        double clamped = Math.Clamp(time, 0.0, exitStart);
        int rawIndex = (int)Math.Floor(clamped / cycleMs);
        int cycleIndex = clamped >= cycleMs * breathCount && rawIndex > 0 ? rawIndex - 1 : rawIndex;
        double local = clamped - cycleIndex * cycleMs;
        bool goingUp = local < halfBreathMs;
        double segTime = goingUp ? local : local - halfBreathMs;
        double settlePad = Math.Min(BreathSettlePadMs, halfBreathMs * 0.25);
        double animDur = Math.Max(100.0, halfBreathMs - settlePad * 2.0);

        double t;
        if (segTime <= settlePad)
            t = 0.0;
        else if (segTime >= settlePad + animDur)
            t = 1.0;
        else
        {
            double p = (segTime - settlePad) / animDur;
            t = 0.5 * (1.0 - Math.Cos(Math.PI * p));
        }

        double raw = goingUp
            ? BreathMinScale + (BreathMaxScale - BreathMinScale) * t
            : BreathMaxScale + (BreathMinScale - BreathMaxScale) * t;
        return Math.Clamp(raw, BreathMinScale, BreathMaxScale);
    }

    private static double EvaluateDotOpacity(
        int index,
        double time,
        double exitStart,
        double entryFade,
        double countdownStart,
        double slotDuration,
        double staggerMs)
    {
        double dotDelay = Math.Min(exitStart * 0.5, index * staggerMs);
        double dotFadeInEnd = Math.Max(dotDelay, dotDelay + entryFade);
        double slotDelay = Math.Max(dotFadeInEnd, countdownStart + index * slotDuration);
        double fillEnd = Math.Max(slotDelay + 1.0, Math.Min(exitStart, slotDelay + Math.Max(50.0, slotDuration - 100.0)));

        if (time <= dotDelay)
            return 0.0;
        if (time < dotFadeInEnd)
            return Math.Clamp(0.25 * (time - dotDelay) / Math.Max(1.0, dotFadeInEnd - dotDelay), 0.0, 0.25);
        if (time <= slotDelay)
            return 0.25;
        if (time < fillEnd)
            return Math.Clamp(0.25 + 0.75 * (time - slotDelay) / Math.Max(1.0, fillEnd - slotDelay), 0.25, 1.0);
        return 1.0;
    }

    private static double CubicBezierY(double progress, double x1, double y1, double x2, double y2)
    {
        double tClamp = Math.Clamp(progress, 0.0, 1.0);
        double low = 0.0;
        double high = 1.0;
        double u = tClamp;
        for (int i = 0; i < 10; i++)
        {
            double inv = 1.0 - u;
            double x = 3.0 * inv * inv * u * x1 + 3.0 * inv * u * u * x2 + u * u * u - tClamp;
            if (Math.Abs(x) < 1e-4)
                break;
            if (x < 0.0)
                low = u;
            else
                high = u;
            u = (low + high) * 0.5;
        }

        double invFinal = 1.0 - u;
        return 3.0 * invFinal * invFinal * u * y1 + 3.0 * invFinal * u * u * y2 + u * u * u;
    }
}
