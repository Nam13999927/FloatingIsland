using FloatingIsland.Core.Media;

namespace FloatingIsland.Tests.Media;

public sealed class MediaTimelineClockTests
{
    private static long Ms(long ms) => ms * MediaTimelineClock.TicksPerMs;

    private static SmtcSample Sample(
        bool sameTrack,
        bool playing,
        long rawPosMs,
        long endMs,
        long stampMs,
        long nowUtcMs,
        long nowMonoMs,
        double rate = 1.0) =>
        new(sameTrack, playing, Ms(rawPosMs), Ms(endMs), Ms(stampMs), Ms(nowUtcMs), nowMonoMs, rate);

    [Fact]
    public void Reconcile_SubDeadbandJitter_Ignored()
    {
        var clock = new MediaTimelineClock();
        var a = clock.Reconcile(Sample(false, true, 10000, 180000, 1000, 1000, 1000));
        Assert.Equal(Ms(10000), a.PositionTicks);

        // +60ms jitter inside <= 80ms deadband
        var b = clock.Reconcile(Sample(true, true, 11560, 180000, 2500, 2500, 2500));
        Assert.Equal(a.PositionTicks, b.PositionTicks);
        Assert.Equal(0, b.SlewTargetTicks);

        // -80ms boundary still ignored
        var c = clock.Reconcile(Sample(true, true, 12920, 180000, 4000, 4000, 4000));
        Assert.Equal(a.PositionTicks, c.PositionTicks);
        Assert.Equal(0, c.SlewTargetTicks);

        // +95ms exceeds tightened 80ms deadband -> initiates slew
        var d = clock.Reconcile(Sample(true, true, 14595, 180000, 5500, 5500, 5500));
        Assert.NotEqual(0, d.SlewTargetTicks);
        Assert.True(d.SlewDurationMs >= MediaTimelineClock.MinSlewDurationMs);
    }

    [Fact]
    public void Reconcile_ForwardDriftOver850Ms_SnapsImmediately()
    {
        var clock = new MediaTimelineClock();
        clock.Reconcile(Sample(false, true, 10000, 180000, 1000, 1000, 1000));

        // +900ms forward drift > 850ms ForwardSnapThresholdTicks -> snaps immediately
        var snapped = clock.Reconcile(Sample(true, true, 12400, 180000, 2500, 2500, 2500));
        Assert.Equal(0, snapped.SlewTargetTicks);
        Assert.Equal(Ms(12400), clock.EvaluatePositionTicks(2500));
    }

    [Fact]
    public void Reconcile_InFlightSlewWithSmallJitter_DoesNotResetSmoothStepAnchor()
    {
        var clock = new MediaTimelineClock();
        clock.Reconcile(Sample(false, true, 10000, 180000, 1000, 1000, 1000));

        // Start a +300ms slew at t=2000 (committed target at t=2000 is 11300ms)
        var slewAnchor = clock.Reconcile(Sample(true, true, 11300, 180000, 2000, 2000, 2000));
        Assert.True(slewAnchor.SlewTargetTicks > 0);
        Assert.True(slewAnchor.SlewDurationMs > 500);

        // At t=2500, committed target is 11800ms; feed +90ms jitter (11890ms <= 120ms hysteresis band)
        var afterJitter = clock.Reconcile(Sample(true, true, 11890, 180000, 2500, 2500, 2500));
        Assert.Equal(2000, afterJitter.AnchorMonotonicMs);
        Assert.Equal(slewAnchor.SlewTargetTicks, afterJitter.SlewTargetTicks);
    }

    [Fact]
    public void Reconcile_DriftOver1200Ms_SnapsImmediately()
    {
        var clock = new MediaTimelineClock();
        clock.Reconcile(Sample(false, true, 10000, 180000, 1000, 1000, 1000));

        // +1500ms forward drift > tightened 1200ms SlewMaxTicks -> snaps immediately
        var snapped = clock.Reconcile(Sample(true, true, 13000, 180000, 2500, 2500, 2500));
        Assert.Equal(0, snapped.SlewTargetTicks);
        Assert.Equal(Ms(13000), clock.EvaluatePositionTicks(2500));
    }

    [Fact]
    public void Reconcile_SlowPlaybackRateWithLargeNegativeSlew_RemainsStrictlyMonotonic()
    {
        var clock = new MediaTimelineClock();
        long nowMs = 10000;
        clock.Reconcile(Sample(false, true, 30000, 240000, nowMs, nowMs, nowMs, rate: 0.5));
        long lastRendered = clock.EvaluatePositionTicks(nowMs);

        nowMs += 2000;
        long expectedPosMs = clock.EvaluatePositionTicks(nowMs) / MediaTimelineClock.TicksPerMs;
        var anchor = clock.Reconcile(Sample(true, true, expectedPosMs - 1150, 240000, nowMs, nowMs, nowMs, rate: 0.5));
        Assert.True(anchor.SlewTargetTicks < 0);
        Assert.True(anchor.SlewDurationMs >= MediaTimelineClock.MinSlewDurationMs);

        long slewEnd = nowMs + anchor.SlewDurationMs;
        for (long t = nowMs; t <= slewEnd + 50; t += 10)
        {
            long cur = clock.EvaluatePositionTicks(t);
            Assert.True(cur >= lastRendered, $"Clock moved backward at rate=0.5, t={t}: {cur} < {lastRendered}");
            lastRendered = cur;
        }
    }

    [Fact]
    public void Reconcile_ModerateDrift_SlewsStrictlyMonotonically()
    {
        var clock = new MediaTimelineClock();
        long nowMs = 10000;
        clock.Reconcile(Sample(false, true, 30000, 210000, nowMs, nowMs, nowMs));
        long lastRendered = clock.EvaluatePositionTicks(nowMs);

        foreach (long offset in new long[] { +450, -480, +300 })
        {
            nowMs += 1500;
            long expectedPosMs = clock.EvaluatePositionTicks(nowMs) / MediaTimelineClock.TicksPerMs;
            long samplePosMs = expectedPosMs + offset;
            var anchor = clock.Reconcile(Sample(true, true, samplePosMs, 210000, nowMs, nowMs, nowMs));
            Assert.True(anchor.SlewDurationMs >= MediaTimelineClock.MinSlewDurationMs);

            long slewEnd = nowMs + anchor.SlewDurationMs;
            for (long t = nowMs; t <= slewEnd + 50; t += 10)
            {
                long cur = clock.EvaluatePositionTicks(t);
                Assert.True(cur >= lastRendered, $"Clock moved backward at t={t}: {cur} < {lastRendered}");
                lastRendered = cur;
            }
            nowMs = slewEnd + 50;
        }
    }

    [Fact]
    public void Reconcile_UnchangedSpotifySnapshot_NeverFreezes()
    {
        var clock = new MediaTimelineClock();
        clock.Reconcile(Sample(false, true, 20000, 180000, 5000, 5000, 5000));

        // 500ms poll returns identical stamp and rawPos (normal Spotify/Chrome behavior)
        clock.Reconcile(Sample(true, true, 20000, 180000, 5000, 8000, 8000));
        Assert.False(clock.IsBufferingFrozen);
        Assert.Equal(Ms(23000), clock.EvaluatePositionTicks(8000));
    }

    [Fact]
    public void Reconcile_FreshStampWithStuckPosition_FreezesForBufferingThenResumes()
    {
        var clock = new MediaTimelineClock();
        clock.Reconcile(Sample(false, true, 20000, 180000, 5000, 5000, 5000));

        // SMTC publishes a fresh LastUpdatedTime +1000ms later while rawPos is stuck at 20000ms
        clock.Reconcile(Sample(true, true, 20000, 180000, 6000, 6000, 6000));
        Assert.True(clock.IsBufferingFrozen);
        Assert.Equal(Ms(20000), clock.EvaluatePositionTicks(8000));

        // Once position advances again, resumes smoothly
        clock.Reconcile(Sample(true, true, 20600, 180000, 8500, 8500, 8500));
        Assert.False(clock.IsBufferingFrozen);
        Assert.Equal(Ms(20600), clock.EvaluatePositionTicks(8500));
    }

    [Fact]
    public void Reconcile_GenuineBackwardSeek_ConfirmsInTwoSteps()
    {
        var clock = new MediaTimelineClock();
        clock.Reconcile(Sample(false, true, 60000, 240000, 1000, 1000, 1000));

        // Step 1: held pending
        clock.Reconcile(Sample(true, true, 20000, 240000, 2500, 2500, 2500));
        Assert.True(clock.HasPendingBackwardSeek);
        Assert.Equal(Ms(61500), clock.EvaluatePositionTicks(2500));

        // Step 2: distinct advancing update confirms real seek
        clock.Reconcile(Sample(true, true, 21500, 240000, 4000, 4000, 4000));
        Assert.False(clock.HasPendingBackwardSeek);
        Assert.Equal(Ms(21500), clock.EvaluatePositionTicks(4000));
    }

    [Fact]
    public void Reconcile_ForwardSeekAndPlaybackRateChange_Continuous()
    {
        var clock = new MediaTimelineClock();
        clock.Reconcile(Sample(false, true, 10000, 300000, 1000, 1000, 1000, rate: 1.25));
        Assert.Equal(Ms(15000), clock.EvaluatePositionTicks(5000));

        long beforeSwitch = clock.EvaluatePositionTicks(5000);
        clock.Reconcile(Sample(true, true, 15000, 300000, 5000, 5000, 5000, rate: 0.75));
        Assert.Equal(beforeSwitch, clock.EvaluatePositionTicks(5000));
        Assert.Equal(Ms(18000), clock.EvaluatePositionTicks(9000));

        // Forward jump > 2s snaps immediately
        clock.Reconcile(Sample(true, true, 60000, 300000, 9500, 9500, 9500, rate: 1.0));
        Assert.Equal(Ms(60000), clock.EvaluatePositionTicks(9500));
    }

    [Fact]
    public void ApplyLocalSeek_ResistsStalePreSeekSmtcPoll()
    {
        var clock = new MediaTimelineClock();
        clock.Reconcile(Sample(false, true, 10000, 180000, 1000, 1000, 1000));

        clock.ApplyLocalSeek(TimeSpan.FromSeconds(90), nowMonoMs: 2000);
        Assert.Equal(Ms(90000), clock.EvaluatePositionTicks(2000));

        // Pre-seek unchanged snapshot arrives 500ms later -> must NOT revert
        clock.Reconcile(Sample(true, true, 10000, 180000, 1000, 2500, 2500));
        Assert.Equal(Ms(90500), clock.EvaluatePositionTicks(2500));

        // Fresh snapshot confirms scrubbed position
        clock.Reconcile(Sample(true, true, 91000, 180000, 3000, 3000, 3000));
        Assert.False(clock.HasPendingBackwardSeek);
        Assert.Equal(Ms(91000), clock.EvaluatePositionTicks(3000));
    }

    [Fact]
    public void Reconcile_WhenTimelineLastUpdatedIsZero_NeverTriggersBufferingFreeze()
    {
        var clock = new MediaTimelineClock();
        clock.Reconcile(Sample(false, true, 12000, 180000, 0, 1000, 1000));
        clock.Reconcile(Sample(true, true, 12000, 180000, 0, 2000, 2000));
        clock.Reconcile(Sample(true, true, 12000, 180000, 0, 3500, 3500));

        Assert.False(clock.IsBufferingFrozen);
        Assert.Equal(Ms(14500), clock.EvaluatePositionTicks(3500));
    }

    [Fact]
    public void ApplyLocalSeek_BackwardWithFreshPreSeekSmtcSample_DoesNotBounceBack()
    {
        var clock = new MediaTimelineClock();
        clock.Reconcile(Sample(false, true, 90000, 180000, 1000, 1000, 1000));

        clock.ApplyLocalSeek(TimeSpan.FromSeconds(10), nowMonoMs: 2000, nowUtcTicks: Ms(2000));
        Assert.Equal(Ms(10000), clock.EvaluatePositionTicks(2000));

        // Fresh in-flight pre-seek sample arrives within grace window (stamp=1900 < 2000 AND pos=90900)
        clock.Reconcile(Sample(true, true, 90900, 180000, 1900, 2200, 2200));
        Assert.Equal(Ms(10200), clock.EvaluatePositionTicks(2200));

        // Even a stamp slightly after seek with wildly pre-seek pos inside grace window is rejected
        clock.Reconcile(Sample(true, true, 91200, 180000, 2300, 2300, 2300));
        Assert.Equal(Ms(10300), clock.EvaluatePositionTicks(2300));

        // SMTC confirms target position -> resumes tracking
        clock.Reconcile(Sample(true, true, 10500, 180000, 2500, 2500, 2500));
        Assert.Equal(Ms(10500), clock.EvaluatePositionTicks(2500));
    }

    [Fact]
    public void ClearLocalSeekGuard_AllowsImmediateResyncAfterFailedSeek()
    {
        var clock = new MediaTimelineClock();
        clock.Reconcile(Sample(false, true, 40000, 180000, 1000, 1000, 1000));

        clock.ApplyLocalSeek(TimeSpan.FromSeconds(15), nowMonoMs: 2000, nowUtcTicks: Ms(2000));
        clock.ClearLocalSeekGuard();

        clock.Reconcile(Sample(true, true, 41200, 180000, 2200, 2200, 2200));
        Assert.Equal(Ms(41200), clock.EvaluatePositionTicks(2200));
    }

    [Fact]
    public void Reconcile_PlayToPauseWithUnchangedSnapshot_PreservesExtrapolatedPosition()
    {
        var clock = new MediaTimelineClock();
        clock.Reconcile(Sample(false, true, 20000, 180000, 1000, 1000, 1000));

        // User pauses 4s later; Spotify hasn't refreshed timeline snapshot yet
        clock.Reconcile(Sample(true, false, 20000, 180000, 1000, 5000, 5000));
        Assert.False(clock.Anchor.IsPlaying);
        Assert.Equal(Ms(24000), clock.EvaluatePositionTicks(7000));

        // Once paused snapshot updates with true position, snaps accurately
        clock.Reconcile(Sample(true, false, 23900, 180000, 5200, 5200, 5200));
        Assert.Equal(Ms(23900), clock.EvaluatePositionTicks(7000));
    }

    [Fact]
    public void Reconcile_StaticBackwardJump_ConfirmsAfterStaticConfirmWindow()
    {
        var clock = new MediaTimelineClock();
        clock.Reconcile(Sample(false, true, 80000, 240000, 1000, 1000, 1000));

        // First backward jump report held pending
        clock.Reconcile(Sample(true, true, 15000, 240000, 2000, 2000, 2000));
        Assert.True(clock.HasPendingBackwardSeek);

        // Same static stamp/rawPos >= 400ms later confirms seek
        clock.Reconcile(Sample(true, true, 15000, 240000, 2000, 2500, 2500));
        Assert.False(clock.HasPendingBackwardSeek);
        Assert.Equal(Ms(15500), clock.EvaluatePositionTicks(2500));
    }

    private static SmtcSample CoarseSample(
        bool sameTrack,
        bool playing,
        long rawPosMs,
        long endMs,
        long stampMs,
        long nowUtcMs,
        long nowMonoMs,
        double rate = 1.0,
        long bufferingThresholdMs = 1500) =>
        new(sameTrack, playing, Ms(rawPosMs), Ms(endMs), Ms(stampMs), Ms(nowUtcMs), nowMonoMs, rate,
            UseCoarseStabilizer: true, BufferingStuckThresholdMs: bufferingThresholdMs);

    [Fact]
    public void Reconcile_CoarseStabilizer_SmoothsIntegerSecondQuantizationJitter()
    {
        var clock = new MediaTimelineClock();
        // True playback position starts at 10_000ms when t = 1_000ms (true origin = 9_000ms).
        // Apple Music reports quantized values oscillating ±400ms around truth.
        long[] jitterMs = [0, 400, -400, 400, -400, 400, -400, 400, -400];
        long prevRendered = -1;

        for (int i = 0; i < jitterMs.Length; i++)
        {
            long t = 1_000 + i * 1_000L;
            long reported = (t + 9_000L) + jitterMs[i];
            var anchor = clock.Reconcile(CoarseSample(i > 0, true, reported, 240_000, t, t, t));

            long endCheck = i == 0 ? t : t + Math.Max(anchor.SlewDurationMs, 0);
            for (long probe = t; probe <= Math.Min(endCheck, t + 950); probe += 50)
            {
                long cur = clock.EvaluatePositionTicks(probe);
                Assert.True(cur >= prevRendered, $"Clock moved backward at t={probe}: {cur} < {prevRendered}");
                prevRendered = cur;
            }
        }

        // After 8 jittered samples (±400ms), average origin converges within < 100ms of true position.
        long finalT = 1_000 + (jitterMs.Length - 1) * 1_000L;
        long settleT = finalT + 2_500;
        long truePosAtSettle = settleT + 9_000L;
        long stabilizedPosMs = clock.EvaluatePositionTicks(settleT) / MediaTimelineClock.TicksPerMs;
        Assert.InRange(Math.Abs(stabilizedPosMs - truePosAtSettle), 0, 100);
    }

    [Fact]
    public void Reconcile_CoarseStabilizer_ResetsOnSeekGreaterThan1500Ms()
    {
        var clock = new MediaTimelineClock();
        clock.Reconcile(CoarseSample(false, true, 10_000, 240_000, 1_000, 1_000, 1_000));
        clock.Reconcile(CoarseSample(true, true, 11_000, 240_000, 2_000, 2_000, 2_000));
        clock.Reconcile(CoarseSample(true, true, 12_000, 240_000, 3_000, 3_000, 3_000));

        // Forward seek +25s snaps immediately without averaging pre-seek samples
        clock.Reconcile(CoarseSample(true, true, 38_000, 240_000, 4_000, 4_000, 4_000));
        Assert.Equal(Ms(38_000), clock.EvaluatePositionTicks(4_000));

        // Backward seek -25s confirms cleanly in 2 steps and is not smeared by pre-seek origin
        clock.Reconcile(CoarseSample(true, true, 14_000, 240_000, 5_000, 5_000, 5_000));
        Assert.True(clock.HasPendingBackwardSeek);

        clock.Reconcile(CoarseSample(true, true, 15_000, 240_000, 6_000, 6_000, 6_000));
        Assert.False(clock.HasPendingBackwardSeek);
        Assert.Equal(Ms(15_000), clock.EvaluatePositionTicks(6_000));
    }

    [Fact]
    public void Reconcile_CoarseStabilizer_RelaxedBufferingThreshold_DoesNotFreezeAt800MsButFreezesAt1600Ms()
    {
        var clock = new MediaTimelineClock();
        clock.Reconcile(CoarseSample(false, true, 20_000, 180_000, 5_000, 5_000, 5_000, bufferingThresholdMs: 1500));

        // Fresh stamp +800ms newer with unchanged rawPos must NOT freeze under 1500ms threshold
        clock.Reconcile(CoarseSample(true, true, 20_000, 180_000, 5_800, 5_800, 5_800, bufferingThresholdMs: 1500));
        Assert.False(clock.IsBufferingFrozen);

        // Fresh stamp +1600ms newer with unchanged rawPos DOES freeze
        clock.Reconcile(CoarseSample(true, true, 20_000, 180_000, 6_600, 6_600, 6_600, bufferingThresholdMs: 1500));
        Assert.True(clock.IsBufferingFrozen);
        Assert.Equal(Ms(20_000), clock.EvaluatePositionTicks(7_500));

        // Advances again -> unfreezes cleanly and resets ring to resumed position
        clock.Reconcile(CoarseSample(true, true, 20_900, 180_000, 8_000, 8_000, 8_000, bufferingThresholdMs: 1500));
        Assert.False(clock.IsBufferingFrozen);
        Assert.Equal(Ms(20_900), clock.EvaluatePositionTicks(8_000));
    }

    [Fact]
    public void Reconcile_CoarseStabilizer_DuplicateSnapshotsDoNotPolluteAverage()
    {
        var clock = new MediaTimelineClock();
        // Seed with +400ms high sample
        clock.Reconcile(CoarseSample(false, true, 10_400, 240_000, 1_000, 1_000, 1_000));

        // Repeat the exact same (rawPos, stamp) 7 times at later wall clocks — must NOT fill the 8-sample ring
        for (int i = 1; i <= 7; i++)
        {
            long t = 1_000 + i * 200L;
            clock.Reconcile(CoarseSample(true, true, 10_400, 240_000, 1_000, t, t));
        }

        // Now send a single distinct sample with -400ms offset at t=3_000 (true pos = 12_000, reported = 11_600).
        // If duplicates polluted the ring (7 vs 1), average would stay near +300ms error.
        // Because duplicates were ignored (1 vs 1), average origin cancels to exact truth (error ~0ms)!
        var anchor = clock.Reconcile(CoarseSample(true, true, 11_600, 240_000, 3_000, 3_000, 3_000));
        long settleT = 3_000 + Math.Max(anchor.SlewDurationMs, 0) + 100;
        long truePosAtSettle = 10_000 + (settleT - 1_000);
        long actualPosMs = clock.EvaluatePositionTicks(settleT) / MediaTimelineClock.TicksPerMs;
        Assert.InRange(Math.Abs(actualPosMs - truePosAtSettle), 0, 20);
    }

    [Fact]
    public void Reconcile_PauseThenLongPauseThenResumeWithStaleSnapshot_ResumesFromFrozenPosition()
    {
        var clock = new MediaTimelineClock();
        // Playing at 10s (stamp=1s), advance 4s while playing -> pause freezes at 14s
        clock.Reconcile(Sample(false, true, 10_000, 240_000, 1_000, 1_000, 1_000));
        clock.Reconcile(Sample(true, false, 10_000, 240_000, 1_000, 5_000, 5_000));
        Assert.Equal(Ms(14_000), clock.EvaluatePositionTicks(5_000));

        // Stay paused for 60s, then player emits IsPlaying=true with stale pre-pause snapshot
        clock.Reconcile(Sample(true, true, 10_000, 240_000, 1_000, 65_000, 65_000));

        Assert.Equal(Ms(14_000), clock.EvaluatePositionTicks(65_000));
        Assert.Equal(Ms(15_000), clock.EvaluatePositionTicks(66_000));
        Assert.False(clock.HasPendingBackwardSeek);
    }

    [Fact]
    public void Reconcile_CoarseStabilizer_SingleUnconfirmedBackwardGlitch_PreservesStabilizerRing()
    {
        var clock = new MediaTimelineClock();
        // Seed ring with 4 alternating samples oscillating ±400ms around true origin (9_000ms)
        long[] jitterMs = [400, -400, 400, -400];
        for (int i = 0; i < jitterMs.Length; i++)
        {
            long t = 1_000 + i * 1_000L;
            clock.Reconcile(CoarseSample(i > 0, true, (t + 9_000L) + jitterMs[i], 240_000, t, t, t));
        }

        // Send a single unconfirmed backward glitch (-10s)
        clock.Reconcile(CoarseSample(true, true, 4_000, 240_000, 5_000, 5_000, 5_000));
        Assert.True(clock.HasPendingBackwardSeek);

        // Next sample returns to normal track timeline (+400ms high).
        // If glitch had cleared the ring, average would sit at +400ms error.
        // Because ring was preserved, stabilized position stays close to truth (<120ms error).
        var anchor = clock.Reconcile(CoarseSample(true, true, 15_400, 240_000, 6_000, 6_000, 6_000));
        Assert.False(clock.HasPendingBackwardSeek);
        long settleT = 6_000 + Math.Max(anchor.SlewDurationMs, 0) + 100;
        long truePosAtSettle = settleT + 9_000L;
        long actualPosMs = clock.EvaluatePositionTicks(settleT) / MediaTimelineClock.TicksPerMs;
        Assert.InRange(Math.Abs(actualPosMs - truePosAtSettle), 0, 120);
    }
}
