using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using FloatingIsland.Core.Media;

namespace FloatingIsland.App.Controls;

/// <summary>
/// Lightweight single-line custom WPF renderer for live word-synced lyrics on the FullPill (36px) face.
/// Uses cached per-word <see cref="FormattedText"/> layouts, smooth horizontal auto-pan,
/// frozen static edge-fade masks (only when overflowing), 3-dot interlude indicators (>5s gaps),
/// Windows Reduced Motion fallback, and strict idle render gating.
/// </summary>
public sealed class PillLyricStrip : FrameworkElement
{
    private const double FontSizeDip = 12.0;
    private const double FastPaceFloorSylPerSec = 3.5;
    private const double FastPaceCeilingSylPerSec = 7.5;
    private const double PanEaseTimeConstantSec = 0.14;
    private const double LineTransitionDurationSec = 0.16;
    private const double LineSettleOffsetY = 3.0;
    private const double InterludeDotDiameter = 4.5;
    private const double InterludeDotSpacing = 6.0;
    private const double InterludeDotStartX = 2.0;
    private const double InterludeCycleMs = 1500.0;

    private static readonly Brush TextBrush = Brushes.White;
    private static readonly Brush DotBrush;

    static PillLyricStrip()
    {
        DotBrush = new SolidColorBrush(Colors.White);
        DotBrush.Freeze();
    }

    private static LinearGradientBrush CreateAbsoluteFadeMask(double viewportWidth, bool fadeLeft, bool fadeRight)
    {
        double fadePx = Math.Min(14.0, viewportWidth * 0.25);
        double leftStop = fadePx / viewportWidth;
        double rightStop = 1.0 - leftStop;

        var brush = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            StartPoint = new Point(0, 0),
            EndPoint = new Point(viewportWidth, 0)
        };
        if (fadeLeft)
        {
            brush.GradientStops.Add(new GradientStop(Colors.Transparent, 0.0));
            brush.GradientStops.Add(new GradientStop(Colors.White, leftStop));
        }
        else
        {
            brush.GradientStops.Add(new GradientStop(Colors.White, 0.0));
        }

        if (fadeRight)
        {
            brush.GradientStops.Add(new GradientStop(Colors.White, rightStop));
            brush.GradientStops.Add(new GradientStop(Colors.Transparent, 1.0));
        }
        else
        {
            brush.GradientStops.Add(new GradientStop(Colors.White, 1.0));
        }

        brush.Freeze();
        return brush;
    }

    public static readonly DependencyProperty LinesProperty =
        DependencyProperty.Register(
            nameof(Lines),
            typeof(IReadOnlyList<LyricLine>),
            typeof(PillLyricStrip),
            new PropertyMetadata(null, OnLayoutAffectingPropertyChanged));

    public static readonly DependencyProperty IsWordSyncedProperty =
        DependencyProperty.Register(
            nameof(IsWordSynced),
            typeof(bool),
            typeof(PillLyricStrip),
            new PropertyMetadata(false, OnLayoutAffectingPropertyChanged));

    public static readonly DependencyProperty IsVisuallyActiveProperty =
        DependencyProperty.Register(
            nameof(IsVisuallyActive),
            typeof(bool),
            typeof(PillLyricStrip),
            new PropertyMetadata(false, OnLifecyclePropertyChanged));

    public static readonly DependencyProperty IsPlayingProperty =
        DependencyProperty.Register(
            nameof(IsPlaying),
            typeof(bool),
            typeof(PillLyricStrip),
            new PropertyMetadata(false, OnLifecyclePropertyChanged));

    public static readonly DependencyProperty ReducedMotionProperty =
        DependencyProperty.Register(
            nameof(ReducedMotion),
            typeof(bool),
            typeof(PillLyricStrip),
            new PropertyMetadata(false, OnReducedMotionPropertyChanged));

    public static readonly DependencyProperty EnableEstimatedWordSweepProperty =
        DependencyProperty.Register(
            nameof(EnableEstimatedWordSweep),
            typeof(bool),
            typeof(PillLyricStrip),
            new PropertyMetadata(true, OnLayoutAffectingPropertyChanged));

    public static readonly DependencyProperty IsShowingLyricContentProperty =
        DependencyProperty.Register(
            nameof(IsShowingLyricContent),
            typeof(bool),
            typeof(PillLyricStrip),
            new PropertyMetadata(false));

    public IReadOnlyList<LyricLine>? Lines
    {
        get => (IReadOnlyList<LyricLine>?)GetValue(LinesProperty);
        set => SetValue(LinesProperty, value);
    }

    public bool IsWordSynced
    {
        get => (bool)GetValue(IsWordSyncedProperty);
        set => SetValue(IsWordSyncedProperty, value);
    }

    public bool IsVisuallyActive
    {
        get => (bool)GetValue(IsVisuallyActiveProperty);
        set => SetValue(IsVisuallyActiveProperty, value);
    }

    public bool IsPlaying
    {
        get => (bool)GetValue(IsPlayingProperty);
        set => SetValue(IsPlayingProperty, value);
    }

    public bool ReducedMotion
    {
        get => (bool)GetValue(ReducedMotionProperty);
        set => SetValue(ReducedMotionProperty, value);
    }

    public bool EnableEstimatedWordSweep
    {
        get => (bool)GetValue(EnableEstimatedWordSweepProperty);
        set => SetValue(EnableEstimatedWordSweepProperty, value);
    }

    public bool IsShowingLyricContent
    {
        get => (bool)GetValue(IsShowingLyricContentProperty);
        private set => SetValue(IsShowingLyricContentProperty, value);
    }

    public Func<TimeSpan>? PositionProvider { get; set; }

    private readonly Dictionary<int, CachedPillLine> _cachedLines = new();
    private readonly DispatcherTimer _reducedMotionTimer;
    private IReadOnlyList<int> _displayIndices = Array.Empty<int>();
    private Typeface? _typeface;
    private LinearGradientBrush? _maskLeftFade;
    private LinearGradientBrush? _maskRightFade;
    private LinearGradientBrush? _maskBothFade;
    private double _cachedMaskWidth = -1.0;
    private int _activeLineIndex = -1;
    private int _previousLineIndex = -1;
    private double _previousPanX;
    private double _previousPosMs;
    private double _panX;
    private double _lineTransitionElapsed = LineTransitionDurationSec;
    private TimeSpan _lastRenderTime = TimeSpan.Zero;
    private bool _isRenderingSubscribed;
    private bool _layoutDirty = true;
    private bool _needsSnap = true;
    private PillLyricState _lastState = new(PillLyricPhase.Intro, -1, 0.0);
    private double _lastPosMs;

    public PillLyricStrip()
    {
        ClipToBounds = true;
        Focusable = false;
        IsHitTestVisible = false;

        _reducedMotionTimer = new DispatcherTimer(DispatcherPriority.Normal);
        _reducedMotionTimer.Tick += OnReducedMotionTimerTick;

        Loaded += (_, _) =>
        {
            if (IsVisuallyActive && (_layoutDirty || (_cachedLines.Count == 0 && Lines is { Count: > 0 })))
                RebuildLayout();
            SyncStateImmediate(snap: true);
            UpdateRenderSubscription();
            InvalidateVisual();
        };

        Unloaded += (_, _) =>
        {
            UnsubscribeRendering();
            _reducedMotionTimer.Stop();
        };

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && IsVisuallyActive)
            {
                if (_layoutDirty || (_cachedLines.Count == 0 && Lines is { Count: > 0 }))
                    RebuildLayout();
                SyncStateImmediate(snap: true);
            }
            UpdateRenderSubscription();
            if (IsVisible)
                InvalidateVisual();
        };

        SizeChanged += (_, _) =>
        {
            EnsureFadeMasks(ActualWidth);
            if (IsVisuallyActive && _cachedLines.Count > 0)
            {
                SyncStateImmediate(snap: _needsSnap);
                InvalidateVisual();
            }
        };
    }

    public void ResetForNewTrack()
    {
        _cachedLines.Clear();
        _displayIndices = Array.Empty<int>();
        _activeLineIndex = -1;
        _previousLineIndex = -1;
        _panX = 0.0;
        _lineTransitionElapsed = LineTransitionDurationSec;
        _layoutDirty = true;
        _needsSnap = true;
        _lastState = new(PillLyricPhase.Intro, -1, 0.0);
        _lastPosMs = 0.0;
        SetShowingLyricContent(false);
        UpdateRenderSubscription();
        InvalidateVisual();
    }

    public void NotifyPositionJumped()
    {
        _needsSnap = true;
        if (IsVisuallyActive && _cachedLines.Count > 0)
        {
            SyncStateImmediate(snap: true);
            if (ReducedMotion)
                ScheduleReducedMotionTimer();
        }
        InvalidateVisual();
    }

    private void EnsureFadeMasks(double viewportWidth)
    {
        if (viewportWidth < 8.0 || Math.Abs(viewportWidth - _cachedMaskWidth) <= 0.5)
            return;

        _maskLeftFade = CreateAbsoluteFadeMask(viewportWidth, fadeLeft: true, fadeRight: false);
        _maskRightFade = CreateAbsoluteFadeMask(viewportWidth, fadeLeft: false, fadeRight: true);
        _maskBothFade = CreateAbsoluteFadeMask(viewportWidth, fadeLeft: true, fadeRight: true);
        _cachedMaskWidth = viewportWidth;
    }

    private static void OnLayoutAffectingPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var strip = (PillLyricStrip)d;
        strip._layoutDirty = true;
        if (strip.IsVisuallyActive && strip.IsLoaded)
        {
            strip.RebuildLayout();
            strip.SyncStateImmediate(snap: true);
            strip.UpdateRenderSubscription();
            strip.InvalidateVisual();
        }
        else
        {
            strip._cachedLines.Clear();
            strip._displayIndices = Array.Empty<int>();
            strip._activeLineIndex = -1;
            strip._previousLineIndex = -1;
            strip.SetShowingLyricContent(false);
            strip.UpdateRenderSubscription();
        }
    }

    private static void OnLifecyclePropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var strip = (PillLyricStrip)d;
        if (!strip.IsVisuallyActive)
        {
            strip._activeLineIndex = -1;
            strip._previousLineIndex = -1;
            strip._panX = 0.0;
            strip._lineTransitionElapsed = LineTransitionDurationSec;
            strip._needsSnap = true;
            strip._lastState = new(PillLyricPhase.Intro, -1, 0.0);
            strip.SetShowingLyricContent(false);
        }
        else
        {
            if (strip._layoutDirty || (strip._cachedLines.Count == 0 && strip.Lines is { Count: > 0 }))
                strip.RebuildLayout();
            strip.SyncStateImmediate(snap: true);
        }

        strip.UpdateRenderSubscription();
        strip.InvalidateVisual();
    }

    private static void OnReducedMotionPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var strip = (PillLyricStrip)d;
        strip._layoutDirty = true;
        if (strip.IsVisuallyActive && strip.IsLoaded)
        {
            strip.RebuildLayout();
            strip.SyncStateImmediate(snap: true);
            strip.UpdateRenderSubscription();
            strip.InvalidateVisual();
        }
        else
        {
            strip._cachedLines.Clear();
            strip._displayIndices = Array.Empty<int>();
            strip._activeLineIndex = -1;
            strip._previousLineIndex = -1;
            strip.SetShowingLyricContent(false);
            strip.UpdateRenderSubscription();
        }
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _layoutDirty = true;
        if (IsVisuallyActive && Lines is { Count: > 0 })
        {
            RebuildLayout();
            SyncStateImmediate(snap: true);
            InvalidateVisual();
        }
    }

    private void SetShowingLyricContent(bool value)
    {
        if (IsShowingLyricContent != value)
            SetCurrentValue(IsShowingLyricContentProperty, value);
    }

    private double GetDpiScale()
    {
        try
        {
            var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            return dpi > 0.0 ? dpi : 1.0;
        }
        catch
        {
            return 1.0;
        }
    }

    private Typeface EnsureTypeface()
    {
        if (_typeface is null)
        {
            var family = TryFindResource("AppFontFamily") as FontFamily
                ?? Application.Current?.TryFindResource("AppFontFamily") as FontFamily
                ?? new FontFamily("Segoe UI");
            _typeface = new Typeface(family, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        }
        return _typeface;
    }

    private FormattedText CreateFormattedText(string text, Typeface typeface, double dpi) =>
        new(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            typeface,
            FontSizeDip,
            TextBrush,
            dpi)
        {
            Trimming = TextTrimming.None
        };

    private void RebuildLayout()
    {
        _layoutDirty = false;
        _cachedLines.Clear();
        _displayIndices = Array.Empty<int>();
        _activeLineIndex = -1;
        _previousLineIndex = -1;
        _panX = 0.0;
        _needsSnap = true;

        var lines = Lines;
        if (lines is null || lines.Count == 0)
        {
            SetShowingLyricContent(false);
            return;
        }

        double dpi = GetDpiScale();
        var typeface = EnsureTypeface();
        var spaceFt = CreateFormattedText(" ", typeface, dpi);
        double spaceWidth = spaceFt.WidthIncludingTrailingWhitespace;

        _displayIndices = PillLyricMath.GetDisplayLineIndices(lines);
        IReadOnlyList<EstimatedLineTiming>? estimatedLines = null;
        if (!IsWordSynced && EnableEstimatedWordSweep && !ReducedMotion)
            estimatedLines = EstimatedWordTimingBuilder.Build(lines);

        for (int d = 0; d < _displayIndices.Count; d++)
        {
            int idx = _displayIndices[d];
            var line = lines[idx];
            TimeSpan? nextTs = d + 1 < _displayIndices.Count ? lines[_displayIndices[d + 1]].Timestamp : null;
            double lineStartMs = line.Timestamp.TotalMilliseconds;
            double lineEndMs = PillLyricMath.GetEffectiveLineEndMs(line, nextTs);

            var tokens = new List<PillWordToken>();
            double estimatedUnsung = PillLyricMath.DefaultEstimatedUnsungOpacity;
            double cursorX = 0.0;
            double maxHeight = 0.0;

            var estLine = (estimatedLines is not null && idx < estimatedLines.Count) ? estimatedLines[idx] : null;
            if (estLine is { ShouldSweep: true, Words.Count: > 0 })
            {
                double paceT = Math.Clamp(
                    (estLine.SyllablesPerSecond - FastPaceFloorSylPerSec) / (FastPaceCeilingSylPerSec - FastPaceFloorSylPerSec),
                    0.0, 1.0);
                estimatedUnsung = PillLyricMath.DefaultEstimatedUnsungOpacity
                    + (PillLyricMath.MaxEstimatedUnsungOpacity - PillLyricMath.DefaultEstimatedUnsungOpacity) * paceT;

                for (int wi = 0; wi < estLine.Words.Count; wi++)
                {
                    var w = estLine.Words[wi];
                    if (wi > 0 && w.PrecededBySpace)
                        cursorX += spaceWidth;
                    var ft = CreateFormattedText(w.Text, typeface, dpi);
                    double width = ft.WidthIncludingTrailingWhitespace;
                    double endMs = Math.Max(w.StartMs + 40.0, w.EndMs);
                    tokens.Add(new PillWordToken(ft, cursorX, width, w.StartMs, endMs, IsRealWordSync: false));
                    cursorX += width;
                    if (ft.Height > maxHeight)
                        maxHeight = ft.Height;
                }
            }
            else if (IsWordSynced && line.Words is { Count: > 0 })
            {
                var words = line.Words;
                string lineText = line.Text ?? string.Empty;
                int textCursor = 0;

                for (int wi = 0; wi < words.Count; wi++)
                {
                    var w = words[wi];
                    int wStart = Math.Clamp(w.CharStart, 0, lineText.Length);
                    int wEnd = Math.Clamp(w.CharStart + w.CharLength, wStart, lineText.Length);

                    bool needsLeadingSpace = false;
                    string prefix = string.Empty;
                    if (wStart > textCursor)
                    {
                        string gap = lineText[textCursor..wStart];
                        int trimStart = 0;
                        while (trimStart < gap.Length && char.IsWhiteSpace(gap[trimStart]))
                        {
                            needsLeadingSpace = true;
                            trimStart++;
                        }

                        if (trimStart < gap.Length)
                        {
                            string nonSpaceGap = gap[trimStart..];
                            bool gapEndsWithSpace = char.IsWhiteSpace(nonSpaceGap[^1]);
                            if (gapEndsWithSpace && wi > 0)
                            {
                                string trimmedGap = nonSpaceGap.TrimEnd();
                                if (trimmedGap.Length > 0)
                                {
                                    var gapFt = CreateFormattedText(trimmedGap, typeface, dpi);
                                    double gapW = gapFt.WidthIncludingTrailingWhitespace;
                                    if (needsLeadingSpace && cursorX > 0.0)
                                        cursorX += spaceWidth;
                                    double gapStartMs = w.Start.TotalMilliseconds;
                                    tokens.Add(new PillWordToken(gapFt, cursorX, gapW, gapStartMs, gapStartMs + 60.0, IsRealWordSync: true));
                                    cursorX += gapW;
                                    if (gapFt.Height > maxHeight)
                                        maxHeight = gapFt.Height;
                                    needsLeadingSpace = true;
                                }
                            }
                            else
                            {
                                prefix = nonSpaceGap;
                            }
                        }
                    }
                    else if (wi > 0)
                    {
                        needsLeadingSpace = HasWhitespaceBetween(lineText, words[wi - 1], w);
                    }

                    int nextLimit = wi + 1 < words.Count
                        ? Math.Clamp(words[wi + 1].CharStart, wEnd, lineText.Length)
                        : lineText.Length;
                    int suffixEnd = wEnd;
                    while (suffixEnd < nextLimit && !char.IsWhiteSpace(lineText[suffixEnd]))
                        suffixEnd++;
                    string suffix = suffixEnd > wEnd ? lineText[wEnd..suffixEnd] : string.Empty;
                    textCursor = suffixEnd;

                    if (wi == words.Count - 1 && textCursor < lineText.Length)
                    {
                        string trailing = lineText[textCursor..].Trim();
                        if (trailing.Length > 0)
                            suffix += trailing;
                        textCursor = lineText.Length;
                    }

                    if (wi > 0 && needsLeadingSpace && cursorX > 0.0)
                        cursorX += spaceWidth;

                    string displayText = prefix + w.Text + suffix;
                    var ft = CreateFormattedText(displayText, typeface, dpi);
                    double width = ft.WidthIncludingTrailingWhitespace;
                    double startMs = w.Start.TotalMilliseconds;
                    double endMs = Math.Max(startMs + 60.0, LrcParser.ComputeEffectiveWordEnd(line, wi, nextTs).TotalMilliseconds);

                    tokens.Add(new PillWordToken(ft, cursorX, width, startMs, endMs, IsRealWordSync: true));
                    cursorX += width;
                    if (ft.Height > maxHeight)
                        maxHeight = ft.Height;
                }
            }
            else
            {
                string text = line.Text ?? string.Empty;
                var ft = CreateFormattedText(text, typeface, dpi);
                double width = ft.WidthIncludingTrailingWhitespace;
                tokens.Add(new PillWordToken(ft, 0.0, width, lineStartMs, Math.Max(lineStartMs + 400.0, lineEndMs), IsRealWordSync: false));
                cursorX = width;
                maxHeight = ft.Height;
            }

            _cachedLines[idx] = new CachedPillLine(tokens, cursorX, maxHeight > 0.0 ? maxHeight : FontSizeDip * 1.33, estimatedUnsung);
        }
    }

    private double GetPositionMs()
    {
        if (PositionProvider is null)
            return 0.0;
        var pos = PositionProvider();
        return pos < TimeSpan.Zero ? 0.0 : pos.TotalMilliseconds;
    }

    private void UpdateRenderSubscription()
    {
        bool baseActive = IsLoaded && IsVisuallyActive && IsPlaying && IsVisible && _cachedLines.Count > 0;
        if (!baseActive)
        {
            UnsubscribeRendering();
            _reducedMotionTimer.Stop();
            return;
        }

        if (ReducedMotion)
        {
            UnsubscribeRendering();
            ScheduleReducedMotionTimer();
        }
        else
        {
            _reducedMotionTimer.Stop();
            if (!_isRenderingSubscribed)
            {
                _lastRenderTime = TimeSpan.Zero;
                CompositionTarget.Rendering += OnRendering;
                _isRenderingSubscribed = true;
            }
        }
    }

    private void UnsubscribeRendering()
    {
        if (_isRenderingSubscribed)
        {
            CompositionTarget.Rendering -= OnRendering;
            _isRenderingSubscribed = false;
        }
        _lastRenderTime = TimeSpan.Zero;
    }

    private static bool HasWhitespaceBetween(string lineText, LyricWord prev, LyricWord curr)
    {
        int prevEnd = Math.Clamp(prev.CharStart + prev.CharLength, 0, lineText.Length);
        int currStart = Math.Clamp(curr.CharStart, prevEnd, lineText.Length);
        for (int i = prevEnd; i < currStart; i++)
        {
            if (char.IsWhiteSpace(lineText[i]))
                return true;
        }
        return false;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (!IsVisuallyActive || !IsPlaying || !IsVisible || _cachedLines.Count == 0)
        {
            UpdateRenderSubscription();
            return;
        }

        double dt = 0.016;
        if (e is RenderingEventArgs rea)
        {
            if (_lastRenderTime != TimeSpan.Zero && rea.RenderingTime == _lastRenderTime)
                return;
            if (_lastRenderTime != TimeSpan.Zero)
            {
                double elapsed = (rea.RenderingTime - _lastRenderTime).TotalSeconds;
                dt = Math.Clamp(elapsed, 0.0, 0.1);
            }
            _lastRenderTime = rea.RenderingTime;
        }

        var prevPhase = _lastState.Phase;
        StepState(dt, snapOverride: false);
        if (prevPhase == PillLyricPhase.Intro && _lastState.Phase == PillLyricPhase.Intro)
            return;
        InvalidateVisual();
    }

    private void OnReducedMotionTimerTick(object? sender, EventArgs e)
    {
        _reducedMotionTimer.Stop();
        if (!IsVisuallyActive || !IsPlaying || !IsVisible || _cachedLines.Count == 0)
            return;

        SyncStateImmediate(snap: true);
        InvalidateVisual();
        if (ReducedMotion)
            ScheduleReducedMotionTimer();
    }

    private void ScheduleReducedMotionTimer()
    {
        _reducedMotionTimer.Stop();
        var lines = Lines;
        if (lines is null || _displayIndices.Count == 0)
            return;

        double posMs = GetPositionMs();
        double nextBoundaryMs = double.PositiveInfinity;

        for (int d = 0; d < _displayIndices.Count; d++)
        {
            int idx = _displayIndices[d];
            double startMs = lines[idx].Timestamp.TotalMilliseconds;
            if (startMs > posMs)
            {
                nextBoundaryMs = Math.Min(nextBoundaryMs, startMs);
                break;
            }

            if (d + 1 < _displayIndices.Count)
            {
                var nextLine = lines[_displayIndices[d + 1]];
                double lineEndMs = PillLyricMath.GetEffectiveLineEndMs(lines[idx], nextLine.Timestamp);
                double nextStartMs = nextLine.Timestamp.TotalMilliseconds;
                if (nextStartMs - lineEndMs > PillLyricMath.DefaultInterludeGapThresholdMs)
                {
                    double interludeStart = lineEndMs + PillLyricMath.InterludeEnterDelayMs;
                    if (interludeStart > posMs)
                    {
                        nextBoundaryMs = Math.Min(nextBoundaryMs, interludeStart);
                        break;
                    }
                }
            }
        }

        if (double.IsInfinity(nextBoundaryMs))
            return;

        double delayMs = Math.Clamp(nextBoundaryMs - posMs + 15.0, 60.0, 5000.0);
        _reducedMotionTimer.Interval = TimeSpan.FromMilliseconds(delayMs);
        _reducedMotionTimer.Start();
    }

    private void SyncStateImmediate(bool snap)
    {
        StepState(dt: LineTransitionDurationSec, snapOverride: snap);
    }

    private void StepState(double dt, bool snapOverride)
    {
        if (!IsVisuallyActive || _cachedLines.Count == 0)
        {
            _previousLineIndex = -1;
            _lastState = new(PillLyricPhase.Intro, -1, 0.0);
            SetShowingLyricContent(false);
            return;
        }

        double posMs = GetPositionMs();
        var prevPhase = _lastState.Phase;
        var prevPosMs = _lastPosMs;
        _lastPosMs = posMs;
        var state = PillLyricMath.EvaluateState(Lines, _displayIndices, posMs);
        _lastState = state;

        if (state.Phase == PillLyricPhase.Intro)
        {
            _activeLineIndex = -1;
            _previousLineIndex = -1;
            _panX = 0.0;
            _lineTransitionElapsed = LineTransitionDurationSec;
            SetShowingLyricContent(false);
            return;
        }

        SetShowingLyricContent(true);

        bool instantSwitch = ReducedMotion || _needsSnap || snapOverride || (!IsWordSynced && !EnableEstimatedWordSweep);
        bool lineChanged = state.ActiveLineIndex != _activeLineIndex;
        if (lineChanged)
        {
            if (!instantSwitch && prevPhase == PillLyricPhase.ActiveLine && _activeLineIndex >= 0 && state.Phase == PillLyricPhase.ActiveLine)
            {
                _previousLineIndex = _activeLineIndex;
                _previousPanX = _panX;
                _previousPosMs = prevPosMs;
            }
            else
            {
                _previousLineIndex = -1;
            }

            _activeLineIndex = state.ActiveLineIndex;
            _lineTransitionElapsed = instantSwitch ? LineTransitionDurationSec : 0.0;
        }
        else if (_lineTransitionElapsed < LineTransitionDurationSec)
        {
            _lineTransitionElapsed = (ReducedMotion || (!IsWordSynced && !EnableEstimatedWordSweep))
                ? LineTransitionDurationSec
                : Math.Min(LineTransitionDurationSec, _lineTransitionElapsed + dt);
            if (_lineTransitionElapsed >= LineTransitionDurationSec)
                _previousLineIndex = -1;
        }

        if (state.Phase == PillLyricPhase.ActiveLine &&
            _cachedLines.TryGetValue(state.ActiveLineIndex, out var cached) &&
            ActualWidth >= 8.0)
        {
            bool shouldPan = !ReducedMotion && cached.Tokens.Count > 1 && (IsWordSynced || EnableEstimatedWordSweep);
            double targetPanX = shouldPan
                ? PillLyricMath.ComputeTargetPanX(FindActiveWordCenterX(cached, posMs), cached.TotalWidth, ActualWidth)
                : 0.0;
            if (ReducedMotion || _needsSnap || snapOverride || lineChanged || !shouldPan)
                _panX = targetPanX;
            else
                _panX += (targetPanX - _panX) * (1.0 - Math.Exp(-dt / PanEaseTimeConstantSec));
            _needsSnap = false;
        }
        else if (state.Phase == PillLyricPhase.Interlude && ActualWidth >= 8.0)
        {
            _needsSnap = false;
        }
    }

    private static double FindActiveWordCenterX(CachedPillLine line, double posMs)
    {
        if (line.Tokens.Count == 0)
            return 0.0;

        for (int i = 0; i < line.Tokens.Count; i++)
        {
            var token = line.Tokens[i];
            if (posMs <= token.EndMs)
                return token.X + token.Width * 0.5;
        }

        var last = line.Tokens[line.Tokens.Count - 1];
        return last.X + last.Width * 0.5;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (!IsVisuallyActive || _cachedLines.Count == 0 || ActualWidth < 8.0 || ActualHeight < 8.0)
            return;

        var state = _lastState;
        if (state.Phase == PillLyricPhase.Intro)
            return;

        if (state.Phase == PillLyricPhase.Interlude)
        {
            double fadeMult = ReducedMotion ? 1.0 : state.InterludeFade;
            if (fadeMult <= 0.005)
                return;

            double centerY = ActualHeight * 0.5;
            double radius = InterludeDotDiameter * 0.5;
            double phase = ReducedMotion ? 0.0 : (_lastPosMs / InterludeCycleMs) * Math.PI * 2.0;

            for (int i = 0; i < 3; i++)
            {
                double opacity = (ReducedMotion
                    ? 0.65
                    : 0.35 + 0.60 * (0.5 + 0.5 * Math.Sin(phase - i * 0.9))) * fadeMult;
                double cx = InterludeDotStartX + radius + i * (InterludeDotDiameter + InterludeDotSpacing);
                dc.PushOpacity(opacity);
                dc.DrawEllipse(DotBrush, null, new Point(cx, centerY), radius, radius);
                dc.Pop();
            }
            return;
        }

        if (!_cachedLines.TryGetValue(state.ActiveLineIndex, out var line) || line.Tokens.Count == 0)
            return;

        EnsureFadeMasks(ActualWidth);

        if (!ReducedMotion && _lineTransitionElapsed < LineTransitionDurationSec)
        {
            double t = Math.Clamp(_lineTransitionElapsed / LineTransitionDurationSec, 0.0, 1.0);
            double eased = 1.0 - Math.Pow(1.0 - t, 3.0);

            if (_previousLineIndex >= 0 &&
                _cachedLines.TryGetValue(_previousLineIndex, out var prevLine) &&
                prevLine.Tokens.Count > 0)
            {
                DrawLine(dc, prevLine, _previousPanX, _previousPosMs, opacityMultiplier: 1.0 - eased, offsetY: -eased * LineSettleOffsetY);
            }

            DrawLine(dc, line, _panX, _lastPosMs, opacityMultiplier: eased, offsetY: (1.0 - eased) * LineSettleOffsetY);
        }
        else
        {
            DrawLine(dc, line, _panX, _lastPosMs, opacityMultiplier: 1.0, offsetY: 0.0);
        }
    }

    private void DrawLine(
        DrawingContext dc,
        CachedPillLine line,
        double panX,
        double posMs,
        double opacityMultiplier,
        double offsetY)
    {
        if (opacityMultiplier <= 0.005)
            return;

        int pushCount = 0;
        try
        {
            var (fadeLeft, fadeRight) = PillLyricMath.ResolveEdgeFade(panX, line.TotalWidth, ActualWidth);
            if ((fadeLeft || fadeRight) && _maskBothFade is not null && _maskLeftFade is not null && _maskRightFade is not null)
            {
                var mask = (fadeLeft, fadeRight) switch
                {
                    (true, true) => _maskBothFade,
                    (true, false) => _maskLeftFade,
                    _ => _maskRightFade
                };
                dc.PushOpacityMask(mask);
                pushCount++;
            }

            if (opacityMultiplier < 0.999)
            {
                dc.PushOpacity(opacityMultiplier);
                pushCount++;
            }

            double baseY = Math.Round((ActualHeight - line.MaxHeight) * 0.5);
            double drawY = baseY + offsetY;
            double minVisibleX = panX - 4.0;
            double maxVisibleX = panX + ActualWidth + 4.0;

            for (int i = 0; i < line.Tokens.Count; i++)
            {
                var token = line.Tokens[i];
                if (token.X + token.Width < minVisibleX || token.X > maxVisibleX)
                    continue;

                double wordOpacity = PillLyricMath.ComputeWordOpacity(
                    token.StartMs,
                    token.EndMs,
                    posMs,
                    token.IsRealWordSync,
                    EnableEstimatedWordSweep,
                    ReducedMotion,
                    line.EstimatedUnsungOpacity);

                dc.PushOpacity(wordOpacity);
                dc.DrawText(token.Ft, new Point(token.X - panX, drawY));
                dc.Pop();
            }
        }
        finally
        {
            while (pushCount > 0)
            {
                dc.Pop();
                pushCount--;
            }
        }
    }

    private sealed record PillWordToken(
        FormattedText Ft,
        double X,
        double Width,
        double StartMs,
        double EndMs,
        bool IsRealWordSync);

    private sealed record CachedPillLine(
        List<PillWordToken> Tokens,
        double TotalWidth,
        double MaxHeight,
        double EstimatedUnsungOpacity);
}
