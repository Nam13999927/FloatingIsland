namespace FloatingIsland.Core.Notch;

public sealed class LiveActivityArbitrator
{
    public static readonly TimeSpan DefaultIncumbentHold = TimeSpan.FromMilliseconds(1500);

    private readonly TimeSpan _incumbentHold;
    private SatelliteActivityKind _incumbent = SatelliteActivityKind.None;
    private DateTimeOffset _incumbentSinceUtc = DateTimeOffset.MinValue;
    private bool _wasFocusActive;

    public LiveActivityArbitrator(TimeSpan? incumbentHold = null)
    {
        _incumbentHold = incumbentHold ?? DefaultIncumbentHold;
    }

    public void Reset()
    {
        _incumbent = SatelliteActivityKind.None;
        _incumbentSinceUtc = DateTimeOffset.MinValue;
        _wasFocusActive = false;
    }

    public static DualIslandPlan Resolve(LiveActivitySignals signals, NotchVisualState visualState) =>
        new LiveActivityArbitrator(TimeSpan.Zero).Resolve(signals, visualState, DateTimeOffset.UtcNow);

    public DualIslandPlan Resolve(LiveActivitySignals signals, NotchVisualState visualState, DateTimeOffset now)
    {
        var mainMode = OuterPillModeResolver.Resolve(
            isMediaPlaying: signals.IsMediaPlaying,
            hasActiveToast: signals.HasActiveToast,
            hasWorkingAgent: signals.HasWorkingAgent,
            hasActiveTransfer: signals.HasActiveTransfer,
            hasSystemFlyout: signals.HasSystemFlyout,
            isRecording: signals.IsRecording,
            hasWaitingApprovalAgent: signals.HasWaitingApprovalAgent,
            isInMeeting: signals.IsInMeeting,
            hasCameraOrMic: signals.HasCameraOrMic);

        if (signals.PreferInlineIndicators)
        {
            if (visualState is not (NotchVisualState.FullPill or NotchVisualState.UltraThinStrip))
            {
                _incumbent = SatelliteActivityKind.None;
                _incumbentSinceUtc = DateTimeOffset.MinValue;
                _wasFocusActive = signals.IsFocusActive;

                var headerKind = visualState == NotchVisualState.Expanded
                    ? ResolveHeaderActivity(signals)
                    : SatelliteActivityKind.None;

                return new DualIslandPlan(
                    mainMode,
                    SatelliteActivityKind.None,
                    ShowStandaloneMicDot: false,
                    HeaderActivityKind: headerKind,
                    InlineActivityKind: SatelliteActivityKind.None);
            }

            var inlineCandidates = CollectInlineCandidates(signals);
            RemoveMainDisplayedActivity(inlineCandidates, signals, mainMode, visualState);

            var desiredInline = inlineCandidates.Count > 0 ? inlineCandidates[0] : SatelliteActivityKind.None;
            bool isInlineFocusNew = signals.IsFocusActive && !_wasFocusActive;
            _wasFocusActive = signals.IsFocusActive;

            bool isInlineUrgent =
                desiredInline is SatelliteActivityKind.Recording or SatelliteActivityKind.AgentWaitingApproval ||
                (desiredInline == SatelliteActivityKind.FocusTimer && isInlineFocusNew);

            if (desiredInline == SatelliteActivityKind.None)
            {
                _incumbent = SatelliteActivityKind.None;
                _incumbentSinceUtc = DateTimeOffset.MinValue;
            }
            else if (_incumbent == SatelliteActivityKind.None || !inlineCandidates.Contains(_incumbent))
            {
                _incumbent = desiredInline;
                _incumbentSinceUtc = now;
            }
            else if (desiredInline != _incumbent && (isInlineUrgent || (now - _incumbentSinceUtc) >= _incumbentHold))
            {
                _incumbent = desiredInline;
                _incumbentSinceUtc = now;
            }

            bool inlineMainShowsPrivacy = visualState == NotchVisualState.FullPill &&
                                          mainMode is OuterPillMode.Meeting or OuterPillMode.CameraMic;
            bool showInlinePrivacyDot = signals.HasCameraOrMic && !inlineMainShowsPrivacy;

            return new DualIslandPlan(
                mainMode,
                SatelliteActivityKind.None,
                showInlinePrivacyDot,
                HeaderActivityKind: SatelliteActivityKind.None,
                InlineActivityKind: _incumbent);
        }

        if (visualState is not (NotchVisualState.FullPill or NotchVisualState.UltraThinStrip or NotchVisualState.AutoHidden))
        {
            _incumbent = SatelliteActivityKind.None;
            _incumbentSinceUtc = DateTimeOffset.MinValue;
            _wasFocusActive = signals.IsFocusActive;

            var headerKind = visualState == NotchVisualState.Expanded
                ? ResolveHeaderActivity(signals)
                : SatelliteActivityKind.None;

            return new DualIslandPlan(mainMode, SatelliteActivityKind.None, ShowStandaloneMicDot: false, HeaderActivityKind: headerKind);
        }

        var candidates = CollectSatelliteCandidates(signals);
        RemoveMainDisplayedActivity(candidates, signals, mainMode, visualState);

        var desired = candidates.Count > 0 ? candidates[0] : SatelliteActivityKind.None;
        bool isFocusNewlyActivated = signals.IsFocusActive && !_wasFocusActive;
        _wasFocusActive = signals.IsFocusActive;

        bool isUrgentPreemption =
            desired is SatelliteActivityKind.Recording or SatelliteActivityKind.AgentWaitingApproval ||
            (desired == SatelliteActivityKind.FocusTimer && isFocusNewlyActivated);

        if (desired == SatelliteActivityKind.None)
        {
            _incumbent = SatelliteActivityKind.None;
            _incumbentSinceUtc = DateTimeOffset.MinValue;
        }
        else if (_incumbent == SatelliteActivityKind.None || !candidates.Contains(_incumbent))
        {
            _incumbent = desired;
            _incumbentSinceUtc = now;
        }
        else if (desired != _incumbent && (isUrgentPreemption || (now - _incumbentSinceUtc) >= _incumbentHold))
        {
            _incumbent = desired;
            _incumbentSinceUtc = now;
        }

        var satellite = _incumbent;

        bool supportsStandaloneDot = visualState is NotchVisualState.FullPill or NotchVisualState.UltraThinStrip;
        bool mainShowsPrivacy = visualState == NotchVisualState.FullPill &&
                                mainMode is OuterPillMode.Meeting or OuterPillMode.CameraMic;
        bool satShowsPrivacy = supportsStandaloneDot && satellite == SatelliteActivityKind.Meeting;
        bool showStandaloneMicDot = supportsStandaloneDot && signals.HasCameraOrMic && !mainShowsPrivacy && !satShowsPrivacy;

        return new DualIslandPlan(mainMode, satellite, showStandaloneMicDot, SatelliteActivityKind.None);
    }

    private static SatelliteActivityKind ResolveHeaderActivity(LiveActivitySignals s)
    {
        if (s.IsRecording) return SatelliteActivityKind.Recording;
        if (s.HasWaitingApprovalAgent) return SatelliteActivityKind.AgentWaitingApproval;
        if (s.IsInMeeting) return SatelliteActivityKind.Meeting;
        if (s.IsFocusActive) return SatelliteActivityKind.FocusTimer;
        if (s.HasActiveTransfer) return SatelliteActivityKind.ActiveTransfer;
        if (s.HasWorkingAgent) return SatelliteActivityKind.AgentWorking;
        return SatelliteActivityKind.None;
    }

    private static List<SatelliteActivityKind> CollectInlineCandidates(LiveActivitySignals s)
    {
        var list = new List<SatelliteActivityKind>(5);
        if (s.IsRecording) list.Add(SatelliteActivityKind.Recording);
        if (s.HasWaitingApprovalAgent) list.Add(SatelliteActivityKind.AgentWaitingApproval);
        if (s.IsFocusActive) list.Add(SatelliteActivityKind.FocusTimer);
        if (s.HasActiveTransfer) list.Add(SatelliteActivityKind.ActiveTransfer);
        if (s.HasWorkingAgent && !s.HasWaitingApprovalAgent) list.Add(SatelliteActivityKind.AgentWorking);
        return list;
    }

    private static List<SatelliteActivityKind> CollectSatelliteCandidates(LiveActivitySignals s)
    {
        var list = new List<SatelliteActivityKind>(7);
        if (s.IsRecording) list.Add(SatelliteActivityKind.Recording);
        if (s.HasWaitingApprovalAgent) list.Add(SatelliteActivityKind.AgentWaitingApproval);
        if (s.IsInMeeting) list.Add(SatelliteActivityKind.Meeting);
        if (s.IsFocusActive) list.Add(SatelliteActivityKind.FocusTimer);
        if (s.HasActiveTransfer) list.Add(SatelliteActivityKind.ActiveTransfer);
        if (s.HasWorkingAgent && !s.HasWaitingApprovalAgent) list.Add(SatelliteActivityKind.AgentWorking);
        if (s.IsMediaPlaying) list.Add(SatelliteActivityKind.Media);
        return list;
    }

    private static void RemoveMainDisplayedActivity(
        List<SatelliteActivityKind> candidates,
        LiveActivitySignals signals,
        OuterPillMode mainMode,
        NotchVisualState visualState)
    {
        if (visualState == NotchVisualState.FullPill)
        {
            switch (mainMode)
            {
                case OuterPillMode.Recording:
                    candidates.Remove(SatelliteActivityKind.Recording);
                    break;
                case OuterPillMode.AgentWorking:
                    candidates.Remove(signals.HasWaitingApprovalAgent
                        ? SatelliteActivityKind.AgentWaitingApproval
                        : SatelliteActivityKind.AgentWorking);
                    break;
                case OuterPillMode.Media:
                    candidates.Remove(SatelliteActivityKind.Media);
                    break;
                case OuterPillMode.Meeting:
                    candidates.Remove(SatelliteActivityKind.Meeting);
                    break;
                case OuterPillMode.ActiveTransfer:
                    candidates.Remove(SatelliteActivityKind.ActiveTransfer);
                    break;
            }
        }
        else if (visualState == NotchVisualState.UltraThinStrip && signals.ShowSpectrumOnUltraThin)
        {
            candidates.Remove(SatelliteActivityKind.Media);
        }
    }
}
