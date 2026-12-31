namespace FloatingIsland.Core.Media;

public readonly record struct ClockAnchor(
    bool IsPlaying,
    long PositionTicks,
    long EndTicks,
    long AnchorMonotonicMs,
    double PlaybackRate,
    long SlewTargetTicks,
    long SlewDurationMs,
    ulong ScrubSeq);

public readonly record struct SmtcSample(
    bool SameTrack,
    bool IsPlaying,
    long RawPositionTicks,
    long EndTicks,
    long TimelineLastUpdatedUtcTicks,
    long NowUtcTicks,
    long NowMonotonicMs,
    double PlaybackRate = 1.0,
    bool UseCoarseStabilizer = false,
    long BufferingStuckThresholdMs = MediaTimelineClock.BufferingStuckThresholdMs);

/// <summary>
/// Monotonic playback clock &amp; SMTC timeline reconciler.
/// Absorbs small SMTC jitter smoothly without backward snaps, ignores stale
/// unchanged snapshots (Spotify/Chrome), detects real buffering freezes, and
/// protects local UI seeks via a monotonic scrub sequence counter.
/// </summary>
public sealed class MediaTimelineClock
{
    public const long TicksPerMs = 10_000L;
    public const long DeadbandTicks = 80L * TicksPerMs;
    public const long ActiveSlewDeadbandTicks = 120L * TicksPerMs;
    public const long ForwardSnapThresholdTicks = 850L * TicksPerMs;
    public const long SlewMaxTicks = 1_200L * TicksPerMs;
    public const long ConfirmToleranceTicks = 500L * TicksPerMs;
    public const long MinSlewDurationMs = 350L;
    public const long BufferingStuckThresholdMs = 450L;
    public const long StaticBackwardConfirmMs = 400L;
    public const long LocalSeekGraceMs = 700L;
    public const int CoarseStabilizerWindowSize = 8;
    public const long CoarseStabilizerResetJumpTicks = 1_500L * TicksPerMs;
    public const double SmallSlewRateDelta = 0.08;
    public const double ModerateMaxSlewRateDelta = 0.16;
    public const double SlewRateRampSpanMs = 600.0;
    public const double MinPlaybackRate = 0.25;
    public const double MaxPlaybackRate = 4.0;

    private ClockAnchor _anchor = new(false, 0, 0, 0, 1.0, 0, 0, 0);
    private long _lastAcceptedStamp;
    private long _lastAcceptedRawPos = -1;
    private bool _isBufferingFrozen;

    private readonly long[] _coarseOriginRing = new long[CoarseStabilizerWindowSize];
    private int _coarseOriginCount;
    private int _coarseOriginWriteIndex;
    private long _coarseBaseMonoMs;
    private long _coarseLastStamp;
    private long _coarseLastRawPos = -1;
    private double _coarseLastRate = 1.0;

    private bool _hasPendingBackwardSeek;
    private long _pendingSeekBaseline = -1;
    private long _pendingSeekTickMs;
    private long _pendingSeekStamp;
    private long _pendingSeekRawPos = -1;
    private bool _localSeekActive;
    private long _localSeekMonoMs;
    private long _localSeekUtcTicks;

    public ClockAnchor Anchor => _anchor;
    public bool IsBufferingFrozen => _isBufferingFrozen;
    public bool HasPendingBackwardSeek => _hasPendingBackwardSeek;

    public void Reset()
    {
        _anchor = new(false, 0, 0, 0, 1.0, 0, 0, 0);
        _lastAcceptedStamp = 0;
        _lastAcceptedRawPos = -1;
        _isBufferingFrozen = false;
        ClearCoarseStabilizer();
        ClearLocalSeekGuard();
        ClearPendingBackwardSeek();
    }

    private void ClearCoarseStabilizer()
    {
        _coarseOriginCount = 0;
        _coarseOriginWriteIndex = 0;
        _coarseBaseMonoMs = 0;
        _coarseLastStamp = 0;
        _coarseLastRawPos = -1;
        _coarseLastRate = 1.0;
    }

    public void ClearLocalSeekGuard()
    {
        _localSeekActive = false;
        _localSeekMonoMs = 0;
        _localSeekUtcTicks = 0;
    }

    public TimeSpan EvaluatePosition(long nowMonoMs) =>
        TimeSpan.FromTicks(EvaluatePositionTicks(nowMonoMs));

    public long EvaluatePositionTicks(long nowMonoMs)
    {
        if (!_anchor.IsPlaying || _isBufferingFrozen || _anchor.AnchorMonotonicMs <= 0)
            return ClampTicks(_anchor.PositionTicks, _anchor.EndTicks);

        long elapsedMs = nowMonoMs > _anchor.AnchorMonotonicMs ? nowMonoMs - _anchor.AnchorMonotonicMs : 0;
        double rate = SanitizePlaybackRate(_anchor.PlaybackRate);
        long nominalDelta = (long)Math.Round(elapsedMs * (double)TicksPerMs * rate);

        long slewApplied = 0;
        if (_anchor.SlewTargetTicks != 0)
        {
            if (_anchor.SlewDurationMs > 0)
            {
                double u = elapsedMs / (double)_anchor.SlewDurationMs;
                slewApplied = (long)Math.Round(_anchor.SlewTargetTicks * SmoothStep01(u));
            }
            else
            {
                slewApplied = _anchor.SlewTargetTicks;
            }
        }

        return ClampTicks(_anchor.PositionTicks + nominalDelta + slewApplied, _anchor.EndTicks);
    }

    public ClockAnchor Reconcile(SmtcSample sample)
    {
        double rate = SanitizePlaybackRate(sample.PlaybackRate);
        long smtcPos = ExtrapolateSmtcPosition(sample, rate);

        bool sameTrackPlaying =
            sample.SameTrack && sample.IsPlaying && _anchor.IsPlaying &&
            sample.EndTicks == _anchor.EndTicks && _anchor.AnchorMonotonicMs > 0;

        if (!sameTrackPlaying)
        {
            bool wasBufferingFrozen = _isBufferingFrozen;
            if (!sample.SameTrack)
            {
                _lastAcceptedStamp = 0;
                _lastAcceptedRawPos = -1;
                _isBufferingFrozen = false;
                ClearLocalSeekGuard();
                ClearPendingBackwardSeek();
            }
            else
            {
                ClearPendingBackwardSeek();
                _isBufferingFrozen = false;
            }

            if (sample.SameTrack && !sample.IsPlaying && _anchor.IsPlaying &&
                sample.EndTicks == _anchor.EndTicks &&
                sample.TimelineLastUpdatedUtcTicks == _lastAcceptedStamp &&
                sample.RawPositionTicks == _lastAcceptedRawPos)
            {
                long frozenPos = wasBufferingFrozen
                    ? ClampTicks(_anchor.PositionTicks, sample.EndTicks)
                    : EvaluatePositionTicks(sample.NowMonotonicMs);
                _anchor = new ClockAnchor(
                    IsPlaying: false,
                    PositionTicks: frozenPos,
                    EndTicks: sample.EndTicks,
                    AnchorMonotonicMs: sample.NowMonotonicMs,
                    PlaybackRate: rate,
                    SlewTargetTicks: 0,
                    SlewDurationMs: 0,
                    ScrubSeq: _anchor.ScrubSeq);
                return _anchor;
            }

            if (sample.SameTrack && !sample.IsPlaying && !_anchor.IsPlaying &&
                sample.EndTicks == _anchor.EndTicks &&
                sample.TimelineLastUpdatedUtcTicks == _lastAcceptedStamp &&
                sample.RawPositionTicks == _lastAcceptedRawPos)
            {
                _anchor = _anchor with { PlaybackRate = rate, SlewTargetTicks = 0, SlewDurationMs = 0 };
                return _anchor;
            }

            // Symmetric Pause -> Play guard: players often emit IsPlaying=true with the stale
            // pre-pause SMTC snapshot before publishing an updated timeline timestamp.
            if (sample.SameTrack && sample.IsPlaying && !_anchor.IsPlaying &&
                _anchor.AnchorMonotonicMs > 0 &&
                sample.EndTicks == _anchor.EndTicks &&
                sample.TimelineLastUpdatedUtcTicks == _lastAcceptedStamp &&
                sample.RawPositionTicks == _lastAcceptedRawPos)
            {
                ClearCoarseStabilizer();
                _anchor = new ClockAnchor(
                    IsPlaying: true,
                    PositionTicks: _anchor.PositionTicks,
                    EndTicks: sample.EndTicks,
                    AnchorMonotonicMs: sample.NowMonotonicMs,
                    PlaybackRate: rate,
                    SlewTargetTicks: 0,
                    SlewDurationMs: 0,
                    ScrubSeq: _anchor.ScrubSeq);
                return _anchor;
            }

            if (sample.SameTrack && _localSeekActive)
            {
                bool preSeekStamp = sample.TimelineLastUpdatedUtcTicks > 0 &&
                                    _localSeekUtcTicks > 0 &&
                                    sample.TimelineLastUpdatedUtcTicks < _localSeekUtcTicks;
                long currentPos = EvaluatePositionTicks(sample.NowMonotonicMs);
                long sinceSeekMs = sample.NowMonotonicMs >= _localSeekMonoMs
                    ? sample.NowMonotonicMs - _localSeekMonoMs
                    : 0;

                if (preSeekStamp)
                    return _anchor;
                if (Math.Abs(smtcPos - currentPos) > ConfirmToleranceTicks && sinceSeekMs < LocalSeekGraceMs)
                    return _anchor;
                ClearLocalSeekGuard();
            }

            _lastAcceptedStamp = sample.TimelineLastUpdatedUtcTicks;
            _lastAcceptedRawPos = sample.RawPositionTicks;
            ClearCoarseStabilizer();
            if (sample.IsPlaying && sample.UseCoarseStabilizer)
                smtcPos = StabilizeCoarsePosition(sample, smtcPos, rate);

            _anchor = new ClockAnchor(
                IsPlaying: sample.IsPlaying,
                PositionTicks: smtcPos,
                EndTicks: sample.EndTicks,
                AnchorMonotonicMs: sample.NowMonotonicMs,
                PlaybackRate: rate,
                SlewTargetTicks: 0,
                SlewDurationMs: 0,
                ScrubSeq: _anchor.ScrubSeq);
            return _anchor;
        }

        if (_localSeekActive)
        {
            if (sample.TimelineLastUpdatedUtcTicks > 0 &&
                _localSeekUtcTicks > 0 &&
                sample.TimelineLastUpdatedUtcTicks < _localSeekUtcTicks)
            {
                return _anchor;
            }

            long currentPos = EvaluatePositionTicks(sample.NowMonotonicMs);
            long sinceSeekMs = sample.NowMonotonicMs >= _localSeekMonoMs
                ? sample.NowMonotonicMs - _localSeekMonoMs
                : 0;

            if (Math.Abs(smtcPos - currentPos) <= ConfirmToleranceTicks)
            {
                ClearLocalSeekGuard();
            }
            else if (sinceSeekMs < LocalSeekGraceMs)
            {
                return _anchor;
            }
            else
            {
                ClearLocalSeekGuard();
            }
        }

        bool rateChanged = Math.Abs(rate - SanitizePlaybackRate(_anchor.PlaybackRate)) > 0.001;

        // Unchanged SMTC snapshot: keep monotonic extrapolation running (do NOT freeze on Spotify/Chrome).
        if (!_hasPendingBackwardSeek &&
            sample.TimelineLastUpdatedUtcTicks == _lastAcceptedStamp &&
            sample.RawPositionTicks == _lastAcceptedRawPos)
        {
            if (!rateChanged)
                return _anchor;

            ClearCoarseStabilizer();
            long currentRendered = EvaluatePositionTicks(sample.NowMonotonicMs);
            long currentCommitted = EvaluateCommittedTargetTicks(sample.NowMonotonicMs);
            long remSlew = currentCommitted - currentRendered;
            _anchor = _anchor with
            {
                PositionTicks = currentRendered,
                AnchorMonotonicMs = sample.NowMonotonicMs,
                PlaybackRate = rate,
                SlewTargetTicks = remSlew,
                SlewDurationMs = ComputeSlewDurationMs(remSlew, rate)
            };
            return _anchor;
        }

        // Real buffering detection: SMTC published a fresh timestamp while RawPosition stayed stuck.
        // Do NOT advance _lastAcceptedStamp while stuck below threshold, otherwise periodic stamps
        // reset the stuck timer forever and delay buffering detection (and pollute coarse averaging).
        long stuckThresholdMs = sample.BufferingStuckThresholdMs > 0
            ? sample.BufferingStuckThresholdMs
            : BufferingStuckThresholdMs;
        if (sample.TimelineLastUpdatedUtcTicks > _lastAcceptedStamp &&
            _lastAcceptedStamp > 0 &&
            sample.RawPositionTicks == _lastAcceptedRawPos)
        {
            if ((sample.TimelineLastUpdatedUtcTicks - _lastAcceptedStamp) >= stuckThresholdMs * TicksPerMs)
            {
                _lastAcceptedStamp = sample.TimelineLastUpdatedUtcTicks;
                _isBufferingFrozen = true;
                ClearCoarseStabilizer();
                ClearPendingBackwardSeek();
                _anchor = _anchor with
                {
                    PositionTicks = ClampTicks(sample.RawPositionTicks, sample.EndTicks),
                    AnchorMonotonicMs = sample.NowMonotonicMs,
                    PlaybackRate = rate,
                    SlewTargetTicks = 0,
                    SlewDurationMs = 0
                };
                return _anchor;
            }

            if (rateChanged)
            {
                ClearCoarseStabilizer();
                long currentRendered = EvaluatePositionTicks(sample.NowMonotonicMs);
                long currentCommitted = EvaluateCommittedTargetTicks(sample.NowMonotonicMs);
                long remSlew = currentCommitted - currentRendered;
                _anchor = _anchor with
                {
                    PositionTicks = currentRendered,
                    AnchorMonotonicMs = sample.NowMonotonicMs,
                    PlaybackRate = rate,
                    SlewTargetTicks = remSlew,
                    SlewDurationMs = ComputeSlewDurationMs(remSlew, rate)
                };
            }
            return _anchor;
        }

        // Resume cleanly once buffering position moves again.
        if (_isBufferingFrozen && sample.RawPositionTicks != _lastAcceptedRawPos)
        {
            _isBufferingFrozen = false;
            _lastAcceptedStamp = sample.TimelineLastUpdatedUtcTicks;
            _lastAcceptedRawPos = sample.RawPositionTicks;
            ClearCoarseStabilizer();
            if (sample.UseCoarseStabilizer)
                smtcPos = StabilizeCoarsePosition(sample, smtcPos, rate);
            _anchor = new ClockAnchor(
                IsPlaying: true,
                PositionTicks: smtcPos,
                EndTicks: sample.EndTicks,
                AnchorMonotonicMs: sample.NowMonotonicMs,
                PlaybackRate: rate,
                SlewTargetTicks: 0,
                SlewDurationMs: 0,
                ScrubSeq: _anchor.ScrubSeq);
            return _anchor;
        }

        if (_isBufferingFrozen)
            return _anchor;

        if (!sample.UseCoarseStabilizer)
            ClearCoarseStabilizer();

        long renderedNow = EvaluatePositionTicks(sample.NowMonotonicMs);
        long committedTargetNow = EvaluateCommittedTargetTicks(sample.NowMonotonicMs);
        long rawDeltaFromTarget = smtcPos - committedTargetNow;

        // Large backward jump: require 2-step confirmation to defeat Spotify stale LastUpdatedTime bugs.
        // Run BEFORE touching the coarse stabilizer ring so a single unconfirmed glitch never wipes it.
        if (sample.EndTicks > 0 && rawDeltaFromTarget < -SlewMaxTicks)
        {
            bool confirmed = false;
            if (_hasPendingBackwardSeek)
            {
                long dtMs = sample.NowMonotonicMs > _pendingSeekTickMs
                    ? sample.NowMonotonicMs - _pendingSeekTickMs
                    : 0;
                long expectedIfRealSeek = _pendingSeekBaseline +
                    (long)Math.Round(dtMs * (double)TicksPerMs * rate);
                long diff = Math.Abs(smtcPos - expectedIfRealSeek);
                bool distinctUpdate =
                    sample.TimelineLastUpdatedUtcTicks != _pendingSeekStamp ||
                    sample.RawPositionTicks != _pendingSeekRawPos;
                bool rawPosMovedFromAccepted = _pendingSeekRawPos != _lastAcceptedRawPos;
                bool samePendingStaticAnchor =
                    !distinctUpdate && rawPosMovedFromAccepted && dtMs >= StaticBackwardConfirmMs;

                if ((distinctUpdate && diff < ConfirmToleranceTicks) || samePendingStaticAnchor)
                    confirmed = true;
            }

            if (confirmed)
            {
                ClearPendingBackwardSeek();
                ClearCoarseStabilizer();
                if (sample.UseCoarseStabilizer)
                    smtcPos = StabilizeCoarsePosition(sample, smtcPos, rate);
                _lastAcceptedStamp = sample.TimelineLastUpdatedUtcTicks;
                _lastAcceptedRawPos = sample.RawPositionTicks;
                _anchor = new ClockAnchor(
                    IsPlaying: true,
                    PositionTicks: smtcPos,
                    EndTicks: sample.EndTicks,
                    AnchorMonotonicMs: sample.NowMonotonicMs,
                    PlaybackRate: rate,
                    SlewTargetTicks: 0,
                    SlewDurationMs: 0,
                    ScrubSeq: _anchor.ScrubSeq);
                return _anchor;
            }

            if (!_hasPendingBackwardSeek ||
                sample.TimelineLastUpdatedUtcTicks != _pendingSeekStamp ||
                sample.RawPositionTicks != _pendingSeekRawPos)
            {
                _hasPendingBackwardSeek = true;
                _pendingSeekBaseline = smtcPos;
                _pendingSeekTickMs = sample.NowMonotonicMs;
                _pendingSeekStamp = sample.TimelineLastUpdatedUtcTicks;
                _pendingSeekRawPos = sample.RawPositionTicks;
            }
            return _anchor;
        }

        if (sample.UseCoarseStabilizer)
        {
            if (rateChanged)
                ClearCoarseStabilizer();
            smtcPos = StabilizeCoarsePosition(sample, smtcPos, rate);
        }

        long deltaFromTarget = smtcPos - committedTargetNow;

        ClearPendingBackwardSeek();
        _lastAcceptedStamp = sample.TimelineLastUpdatedUtcTicks;
        _lastAcceptedRawPos = sample.RawPositionTicks;

        // Large forward seek: snap immediately.
        if (deltaFromTarget > ForwardSnapThresholdTicks)
        {
            _anchor = new ClockAnchor(
                IsPlaying: true,
                PositionTicks: smtcPos,
                EndTicks: sample.EndTicks,
                AnchorMonotonicMs: sample.NowMonotonicMs,
                PlaybackRate: rate,
                SlewTargetTicks: 0,
                SlewDurationMs: 0,
                ScrubSeq: _anchor.ScrubSeq);
            return _anchor;
        }

        // Small jitter within deadband: ignore unless playback rate changed.
        // Use a slightly wider hysteresis band while a slew is already in flight so
        // normal SMTC polling jitter does not repeatedly reset SmoothStep01 back to u=0.
        bool slewInFlight = _anchor.SlewTargetTicks != 0 &&
                            _anchor.SlewDurationMs > 0 &&
                            sample.NowMonotonicMs < _anchor.AnchorMonotonicMs + _anchor.SlewDurationMs;
        long effectiveDeadband = slewInFlight ? ActiveSlewDeadbandTicks : DeadbandTicks;
        if (Math.Abs(deltaFromTarget) <= effectiveDeadband)
        {
            if (!rateChanged)
                return _anchor;

            long remSlew = committedTargetNow - renderedNow;
            _anchor = _anchor with
            {
                PositionTicks = renderedNow,
                AnchorMonotonicMs = sample.NowMonotonicMs,
                PlaybackRate = rate,
                SlewTargetTicks = remSlew,
                SlewDurationMs = ComputeSlewDurationMs(remSlew, rate)
            };
            return _anchor;
        }

        // Moderate drift (80ms..1200ms): smooth monotonic SmoothStep slew (zero backward visual jump).
        long newSlewTicks = smtcPos - renderedNow;
        _anchor = new ClockAnchor(
            IsPlaying: true,
            PositionTicks: renderedNow,
            EndTicks: sample.EndTicks,
            AnchorMonotonicMs: sample.NowMonotonicMs,
            PlaybackRate: rate,
            SlewTargetTicks: newSlewTicks,
            SlewDurationMs: ComputeSlewDurationMs(newSlewTicks, rate),
            ScrubSeq: _anchor.ScrubSeq);
        return _anchor;
    }

    public ClockAnchor ApplyLocalSeek(TimeSpan target, long nowMonoMs, long nowUtcTicks = 0)
    {
        long targetTicks = ClampTicks(target.Ticks, _anchor.EndTicks);
        _isBufferingFrozen = false;
        ClearCoarseStabilizer();
        ClearPendingBackwardSeek();
        _localSeekActive = true;
        _localSeekMonoMs = nowMonoMs;
        _localSeekUtcTicks = nowUtcTicks;
        ulong nextSeq = _anchor.ScrubSeq + 1;
        _anchor = _anchor with
        {
            PositionTicks = targetTicks,
            AnchorMonotonicMs = nowMonoMs,
            SlewTargetTicks = 0,
            SlewDurationMs = 0,
            ScrubSeq = nextSeq
        };
        return _anchor;
    }

    private long StabilizeCoarsePosition(SmtcSample sample, long rawExtrapolatedPos, double rate)
    {
        if (_coarseOriginCount > 0 && Math.Abs(rate - _coarseLastRate) > 0.001)
            ClearCoarseStabilizer();

        if (_coarseOriginCount == 0)
            _coarseBaseMonoMs = sample.NowMonotonicMs;

        long relMonoMs = sample.NowMonotonicMs - _coarseBaseMonoMs;
        long monoOffsetTicks = (long)Math.Round(relMonoMs * (double)TicksPerMs * rate);
        long originTicks = rawExtrapolatedPos - monoOffsetTicks;

        bool isDistinct = _coarseOriginCount == 0 ||
                          sample.TimelineLastUpdatedUtcTicks != _coarseLastStamp ||
                          sample.RawPositionTicks != _coarseLastRawPos;

        if (isDistinct)
        {
            if (_coarseOriginCount > 0)
            {
                long currentAvgOrigin = ComputeAverageCoarseOrigin();
                long predictedPos = ClampTicks(currentAvgOrigin + monoOffsetTicks, sample.EndTicks);
                if (Math.Abs(rawExtrapolatedPos - predictedPos) >= CoarseStabilizerResetJumpTicks)
                {
                    ClearCoarseStabilizer();
                    _coarseBaseMonoMs = sample.NowMonotonicMs;
                    relMonoMs = 0;
                    monoOffsetTicks = 0;
                    originTicks = rawExtrapolatedPos;
                }
            }

            _coarseOriginRing[_coarseOriginWriteIndex] = originTicks;
            _coarseOriginWriteIndex = (_coarseOriginWriteIndex + 1) % CoarseStabilizerWindowSize;
            if (_coarseOriginCount < CoarseStabilizerWindowSize)
                _coarseOriginCount++;

            _coarseLastStamp = sample.TimelineLastUpdatedUtcTicks;
            _coarseLastRawPos = sample.RawPositionTicks;
            _coarseLastRate = rate;
        }

        return ClampTicks(ComputeAverageCoarseOrigin() + monoOffsetTicks, sample.EndTicks);
    }

    private long ComputeAverageCoarseOrigin()
    {
        if (_coarseOriginCount <= 0)
            return 0;

        long baseVal = _coarseOriginRing[0];
        long sumDelta = 0;
        for (int i = 1; i < _coarseOriginCount; i++)
            sumDelta += _coarseOriginRing[i] - baseVal;

        return baseVal + (long)Math.Round((double)sumDelta / _coarseOriginCount);
    }

    private long EvaluateCommittedTargetTicks(long nowMonoMs)
    {
        if (!_anchor.IsPlaying || _isBufferingFrozen || _anchor.AnchorMonotonicMs <= 0)
            return ClampTicks(_anchor.PositionTicks, _anchor.EndTicks);

        long elapsedMs = nowMonoMs > _anchor.AnchorMonotonicMs ? nowMonoMs - _anchor.AnchorMonotonicMs : 0;
        double rate = SanitizePlaybackRate(_anchor.PlaybackRate);
        long nominalDelta = (long)Math.Round(elapsedMs * (double)TicksPerMs * rate);
        return ClampTicks(_anchor.PositionTicks + nominalDelta + _anchor.SlewTargetTicks, _anchor.EndTicks);
    }

    private static long ExtrapolateSmtcPosition(SmtcSample s, double rate)
    {
        long np = s.RawPositionTicks;
        if (s.IsPlaying && s.TimelineLastUpdatedUtcTicks > 0 && s.RawPositionTicks >= 0 &&
            (s.EndTicks <= 0 || s.EndTicks > s.RawPositionTicks))
        {
            long age = s.NowUtcTicks - s.TimelineLastUpdatedUtcTicks;
            if (age > 0)
            {
                long scaledAge = (long)Math.Round(age * rate);
                if (scaledAge > 0)
                    np = s.RawPositionTicks + scaledAge;
            }
        }
        return ClampTicks(np, s.EndTicks);
    }

    private static long ComputeSlewDurationMs(long slewTicks, double rate)
    {
        double absSlewMs = Math.Abs((double)slewTicks) / TicksPerMs;
        if (absSlewMs <= 0.0)
            return 0;

        double safeRate = SanitizePlaybackRate(rate);
        double u = Math.Clamp((absSlewMs - 80.0) / SlewRateRampSpanMs, 0.0, 1.0);
        double rateDelta = SmallSlewRateDelta + (ModerateMaxSlewRateDelta - SmallSlewRateDelta) * u;
        double needed = (1.5 * absSlewMs) / (safeRate * rateDelta);
        return Math.Max(MinSlewDurationMs, (long)Math.Ceiling(needed));
    }

    private void ClearPendingBackwardSeek()
    {
        _hasPendingBackwardSeek = false;
        _pendingSeekBaseline = -1;
        _pendingSeekTickMs = 0;
        _pendingSeekStamp = 0;
        _pendingSeekRawPos = -1;
    }

    public static double SanitizePlaybackRate(double rate) =>
        (!double.IsFinite(rate) || rate < MinPlaybackRate || rate > MaxPlaybackRate) ? 1.0 : rate;

    private static long ClampTicks(long ticks, long endTicks)
    {
        if (ticks < 0)
            return 0;
        if (endTicks > 0 && ticks > endTicks)
            return endTicks;
        return ticks;
    }

    private static double SmoothStep01(double u)
    {
        if (u <= 0.0)
            return 0.0;
        if (u >= 1.0)
            return 1.0;
        return u * u * (3.0 - 2.0 * u);
    }
}
