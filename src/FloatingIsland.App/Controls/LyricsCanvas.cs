using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FloatingIsland.Core.Animation;
using FloatingIsland.Core.Media;

namespace FloatingIsland.App.Controls;

/// <summary>
/// Custom WPF renderer for Apple Music–caliber synced lyrics.
/// Uses cached lightweight per-word <see cref="GlyphRun"/> arrays (zero TextBlock-per-word overhead
/// and zero per-word OpacityMask offscreen render targets),
/// fixed Inter 13.5px SemiBold typography (no layout jitter), per-row edge fading,
/// direct horizontal soft-edge gradient wipes on active words, continuous word lift,
/// staggered viewport-corridor cascade springs, <see cref="InstrumentalMotionMath"/> 3-dot
/// interludes (>4.5s gaps), lazy layout with 15s inactive cache release, manual scroll handoff,
/// and strict idle render gating.
/// </summary>
public sealed class LyricsCanvas : FrameworkElement
{
    private const double PrimaryFontSize = 13.5;
    private const double SecondaryFontSize = 11.5;
    private const double LineHeight = 19.0;
    private const double SecondaryLineHeight = 15.5;
    private const double ParagraphGap = 10.0;
    private const double SecondaryTopGap = 2.0;
    private const double PaddingLeft = 2.0;
    private const double PaddingRight = 6.0;
    private const double EdgeFadeHeight = 20.0;
    private const double FocalAnchorRatio = 0.38;
    private const double InterludeGapThresholdMs = 4500.0;
    private const double InterludeRowHeight = 18.0;
    private const double InterludeDotDiameter = 6.0;
    private const double InterludeDotSpacing = 6.0;
    private const double OpacityActive = 1.00;
    private const double OpacityActiveUnsung = 0.38;
    private const double OpacityEstimatedUnsungMin = 0.58;
    private const double OpacityEstimatedUnsungMax = 0.78;
    private const double FastPaceFloorSylPerSec = 3.5;
    private const double FastPaceCeilingSylPerSec = 7.5;
    private const double OpacityNext = 0.55;
    private const double OpacityPrev = 0.38;
    private const double OpacityDistant = 0.34;
    private const double OpacityManualNonActive = 0.70;
    private const double OpacityHover = 0.88;
    private const double OpacitySecondaryCap = 0.68;
    private const double OpacityTimeConstantSec = 0.080; // ~220ms settle
    private const double ScrollSpringStiffness = 280.0;
    private const double ScrollSpringDamping = SpringScalar.IslandCriticalDamping; // 33.5 -> 0% overshoot
    private const double MaxWordLiftDip = 1.5;
    private const double LiftExitDecayTauSec = 0.080;
    private const double ManualCascadeDecayTauSec = 0.040;
    private const double JitterClampBackwardMs = 35.0;
    private const double StaggerForwardSec = 0.05;
    private const double StaggerBackwardOrSeekSec = 0.025;
    private const double MaxCascadeStaggerSec = 0.45;
    private const double ReducedMotionInterludeDotOpacity = 0.55;
    internal static readonly TimeSpan InactiveCacheReleaseDelay = TimeSpan.FromSeconds(15);

    private static readonly Brush HoverFillBrush;
    private static readonly Brush DotBrush;
    private static readonly Brush TextBrush;

    static LyricsCanvas()
    {
        HoverFillBrush = new SolidColorBrush(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF));
        HoverFillBrush.Freeze();
        DotBrush = new SolidColorBrush(Colors.White);
        DotBrush.Freeze();
        TextBrush = Brushes.White;
    }

    public static readonly DependencyProperty LinesProperty =
        DependencyProperty.Register(
            nameof(Lines),
            typeof(IReadOnlyList<LyricLine>),
            typeof(LyricsCanvas),
            new PropertyMetadata(null, OnLinesPropertyChanged));

    public static readonly DependencyProperty IsWordSyncedProperty =
        DependencyProperty.Register(
            nameof(IsWordSynced),
            typeof(bool),
            typeof(LyricsCanvas),
            new PropertyMetadata(false, OnVisualPropertyChanged));

    public static readonly DependencyProperty IsVisuallyActiveProperty =
        DependencyProperty.Register(
            nameof(IsVisuallyActive),
            typeof(bool),
            typeof(LyricsCanvas),
            new PropertyMetadata(false, OnLifecyclePropertyChanged));

    public static readonly DependencyProperty IsPlayingProperty =
        DependencyProperty.Register(
            nameof(IsPlaying),
            typeof(bool),
            typeof(LyricsCanvas),
            new PropertyMetadata(false, OnLifecyclePropertyChanged));

    public static readonly DependencyProperty CanSeekProperty =
        DependencyProperty.Register(
            nameof(CanSeek),
            typeof(bool),
            typeof(LyricsCanvas),
            new PropertyMetadata(false, OnCanSeekChanged));

    public static readonly DependencyProperty ReducedMotionProperty =
        DependencyProperty.Register(
            nameof(ReducedMotion),
            typeof(bool),
            typeof(LyricsCanvas),
            new PropertyMetadata(false, OnLifecyclePropertyChanged));

    public static readonly DependencyProperty EnableEstimatedWordSweepProperty =
        DependencyProperty.Register(
            nameof(EnableEstimatedWordSweep),
            typeof(bool),
            typeof(LyricsCanvas),
            new PropertyMetadata(true, OnVisualPropertyChanged));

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

    public bool CanSeek
    {
        get => (bool)GetValue(CanSeekProperty);
        set => SetValue(CanSeekProperty, value);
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

    public Func<TimeSpan>? PositionProvider { get; set; }

    public event Action<TimeSpan>? LineClicked;
    public event Action<bool>? ManualScrollStateChanged;
    public event Action? CacheReleased;

    private readonly List<CachedBlock> _blocks = new();
    private readonly List<InterludeSlot> _interludes = new();
    private readonly DispatcherTimer _reducedMotionTimer;
    private readonly DispatcherTimer _cacheReleaseTimer;
    private readonly SpringScalar _scrollSpring = new(0.0, ScrollSpringStiffness, ScrollSpringDamping);
    private double[] _blockOpacities = Array.Empty<double>();
    private LineScrollSpring[] _lineSprings = Array.Empty<LineScrollSpring>();
    private double[] _liftExitScales = Array.Empty<double>();
    private double _cachedWidth = -1;
    private double _cachedDpi = -1;
    private bool _layoutDirty = true;
    private double _contentHeight;
    private double _maxScrollY;
    private double _targetScrollY;
    private bool _isManualScrolling;
    private bool _hasActiveOpacityTransitions;
    private bool _hasActiveCascadeSprings;
    private bool _hasActiveLiftDecays;
    private int _activeIndex = -1;
    private int _scrollTargetIndex = -1;
    private int _hoveredIndex = -1;
    private bool _isRenderingSubscribed;
    private TimeSpan _lastRenderTime = TimeSpan.Zero;
    private bool _needsSnapToActive = true;
    private double _lastSmoothPosMs;
    private bool _hasSmoothPos;
    private bool _lastTransitionFromSeek;
    private Typeface? _primaryTypeface;
    private Typeface? _secondaryTypeface;

    internal int CachedBlockCount => _blocks.Count;
    internal bool IsLayoutDirty => _layoutDirty;
    internal bool IsCacheReleaseTimerRunning => _cacheReleaseTimer.IsEnabled;

    internal void TriggerInactiveCacheReleaseForTests() => OnCacheReleaseTimerTick(this, EventArgs.Empty);
    internal void RenderForTests(DrawingContext dc) => OnRender(dc);

    public LyricsCanvas()
    {
        ClipToBounds = true;
        Focusable = false;
        _reducedMotionTimer = new DispatcherTimer(DispatcherPriority.Normal);
        _reducedMotionTimer.Tick += OnReducedMotionTimerTick;
        _cacheReleaseTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = InactiveCacheReleaseDelay
        };
        _cacheReleaseTimer.Tick += OnCacheReleaseTimerTick;

        SizeChanged += (_, _) =>
        {
            if (IsVisuallyActive)
            {
                if (_layoutDirty || Math.Abs(ActualWidth - _cachedWidth) > 0.5)
                    RebuildLayout();
                else
                    UpdateScrollBounds(snap: _needsSnapToActive);
                if (_blocks.Count > 0)
                    UpdateActiveState(GetPosition(), dt: 1.0, snap: _needsSnapToActive || ReducedMotion);
            }
            else if (Math.Abs(ActualWidth - _cachedWidth) > 0.5)
            {
                _layoutDirty = true;
            }
            UpdateRenderSubscription();
            InvalidateVisual();
        };
        Loaded += (_, _) =>
        {
            EnsureTypefaces();
            if (IsVisuallyActive && (_layoutDirty || (_blocks.Count == 0 && Lines is { Count: > 0 })))
                RebuildLayout();
            if (IsVisuallyActive && _blocks.Count > 0)
                UpdateActiveState(GetPosition(), dt: 1.0, snap: _needsSnapToActive || ReducedMotion);
            UpdateRenderSubscription();
            InvalidateVisual();
        };
        Unloaded += (_, _) =>
        {
            DetachRendering();
            _reducedMotionTimer.Stop();
            if (!IsVisuallyActive && _blocks.Count > 0 && !_cacheReleaseTimer.IsEnabled)
                _cacheReleaseTimer.Start();
            else if (IsVisuallyActive)
                _cacheReleaseTimer.Stop();
        };
        IsVisibleChanged += (_, _) => UpdateRenderSubscription();
    }

    private void ClearCachedLayout(bool markDirty)
    {
        _blocks.Clear();
        _interludes.Clear();
        _blockOpacities = Array.Empty<double>();
        _lineSprings = Array.Empty<LineScrollSpring>();
        _liftExitScales = Array.Empty<double>();
        _cachedWidth = -1;
        _contentHeight = 0;
        _maxScrollY = 0;
        _targetScrollY = 0;
        _scrollSpring.SnapTo(0);
        _activeIndex = -1;
        _scrollTargetIndex = -1;
        _hoveredIndex = -1;
        _hasActiveOpacityTransitions = false;
        _hasActiveCascadeSprings = false;
        _hasActiveLiftDecays = false;
        _needsSnapToActive = true;
        _layoutDirty = markDirty;
    }

    private void OnCacheReleaseTimerTick(object? sender, EventArgs e)
    {
        _cacheReleaseTimer.Stop();
        if (IsVisuallyActive)
            return;

        if (_blocks.Count == 0 && _layoutDirty)
            return;

        ClearCachedLayout(markDirty: true);
        CacheReleased?.Invoke();
    }

    public void ResetForNewTrack()
    {
        DetachRendering();
        _reducedMotionTimer.Stop();
        _cacheReleaseTimer.Stop();
        ClearCachedLayout(markDirty: Lines is { Count: > 0 });
        _lastSmoothPosMs = 0.0;
        _hasSmoothPos = false;
        _lastTransitionFromSeek = false;
        SetManualScrolling(false);
        Cursor = Cursors.Arrow;
        InvalidateVisual();
    }

    public void ResumeAutoScroll()
    {
        if (!_isManualScrolling)
            return;
        SetManualScrolling(false);
        _lastTransitionFromSeek = true;
        UpdateTargetScroll(snap: ReducedMotion);
        if (ReducedMotion)
            InitializeOpacitiesToTarget();
        else
            _hasActiveOpacityTransitions = true;
        UpdateRenderSubscription();
        InvalidateVisual();
    }

    public void NotifyPositionJumped()
    {
        _needsSnapToActive = true;
        _hasSmoothPos = false;
        _lastTransitionFromSeek = true;
        _hasActiveOpacityTransitions = true;
        if (IsVisuallyActive)
        {
            UpdateActiveState(GetPosition(), dt: 1.0, snap: true);
            UpdateRenderSubscription();
            InvalidateVisual();
        }
    }

    private static void OnLinesPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var self = (LyricsCanvas)d;
        self._activeIndex = -1;
        self._scrollTargetIndex = -1;
        self._hoveredIndex = -1;
        self._needsSnapToActive = true;
        self._hasSmoothPos = false;
        self.SetManualScrolling(false);
        if (self.IsVisuallyActive)
            self.RebuildLayout();
        else
            self.ClearCachedLayout(markDirty: true);
        self.UpdateRenderSubscription();
        self.InvalidateVisual();
    }

    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var self = (LyricsCanvas)d;
        if (self.IsVisuallyActive)
            self.RebuildLayout();
        else
            self.ClearCachedLayout(markDirty: true);
        self.UpdateRenderSubscription();
        self.InvalidateVisual();
    }

    private static void OnLifecyclePropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var self = (LyricsCanvas)d;
        if (self.IsVisuallyActive)
        {
            self._cacheReleaseTimer.Stop();
            if (self._layoutDirty || (self._blocks.Count == 0 && self.Lines is { Count: > 0 }))
                self.RebuildLayout();
            bool snap = self._needsSnapToActive || self.ReducedMotion;
            self.UpdateActiveState(self.GetPosition(), dt: snap ? 1.0 : 0.0, snap: snap);
        }
        else if (e.Property == IsVisuallyActiveProperty && self._blocks.Count > 0)
        {
            self._cacheReleaseTimer.Stop();
            self._cacheReleaseTimer.Start();
        }
        self.UpdateRenderSubscription();
        self.InvalidateVisual();
    }

    private static void OnCanSeekChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var self = (LyricsCanvas)d;
        if (!self.CanSeek && self._hoveredIndex >= 0)
        {
            self._hoveredIndex = -1;
            self.Cursor = Cursors.Arrow;
            self.InvalidateVisual();
        }
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (Math.Abs(newDpi.PixelsPerDip - _cachedDpi) > 0.01)
        {
            if (IsVisuallyActive)
                RebuildLayout();
            else
                ClearCachedLayout(markDirty: true);
            InvalidateVisual();
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_blocks.Count == 0 || _maxScrollY <= 0)
            return;

        if (!_isManualScrolling)
        {
            SetManualScrolling(true);
            if (ReducedMotion)
                InitializeOpacitiesToTarget();
            else
                _hasActiveOpacityTransitions = true;
        }

        double delta = -e.Delta * 0.45;
        _targetScrollY = Math.Clamp(_targetScrollY + delta, 0, _maxScrollY);
        _scrollSpring.Target = _targetScrollY;
        if (ReducedMotion)
            _scrollSpring.SnapTo(_targetScrollY);
        e.Handled = true;
        UpdateRenderSubscription();
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!CanSeek || _blocks.Count == 0)
        {
            if (_hoveredIndex != -1)
            {
                _hoveredIndex = -1;
                Cursor = Cursors.Arrow;
                RefreshOpacityAfterInteraction();
            }
            return;
        }

        int hit = HitTestLine(e.GetPosition(this));
        if (hit != _hoveredIndex)
        {
            _hoveredIndex = hit;
            Cursor = hit >= 0 ? Cursors.Hand : Cursors.Arrow;
            RefreshOpacityAfterInteraction();
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoveredIndex != -1)
        {
            _hoveredIndex = -1;
            Cursor = Cursors.Arrow;
            RefreshOpacityAfterInteraction();
        }
    }

    private void RefreshOpacityAfterInteraction()
    {
        if (ReducedMotion)
            InitializeOpacitiesToTarget();
        else
            _hasActiveOpacityTransitions = true;
        UpdateRenderSubscription();
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!CanSeek || _blocks.Count == 0)
            return;

        int hit = HitTestLine(e.GetPosition(this));
        if (hit >= 0 && hit < _blocks.Count)
        {
            var line = _blocks[hit].Line;
            if (_isManualScrolling)
                SetManualScrolling(false);
            _lastTransitionFromSeek = true;
            LineClicked?.Invoke(line.Timestamp);
            e.Handled = true;
        }
    }

    private int HitTestLine(Point pt)
    {
        double baseScrollY = _scrollSpring.Value;
        for (int i = 0; i < _blocks.Count; i++)
        {
            var b = _blocks[i];
            double cascadeY = i < _lineSprings.Length ? _lineSprings[i].Position : 0.0;
            double y = pt.Y + baseScrollY - cascadeY;
            if (y >= b.Top - 3 && y <= b.Top + b.Height + 3)
                return i;
        }
        return -1;
    }

    private void SetManualScrolling(bool value)
    {
        if (_isManualScrolling == value)
            return;
        _isManualScrolling = value;
        ManualScrollStateChanged?.Invoke(value);
    }

    private void EnsureTypefaces()
    {
        if (_primaryTypeface is not null && _secondaryTypeface is not null)
            return;

        var family = TryFindResource("AppFontFamily") as FontFamily
                     ?? Application.Current?.TryFindResource("AppFontFamily") as FontFamily
                     ?? new FontFamily("Segoe UI");

        _primaryTypeface = new Typeface(family, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        _secondaryTypeface = new Typeface(family, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
    }

    private void RebuildLayout()
    {
        _blocks.Clear();
        _interludes.Clear();

        var lines = Lines;
        double width = ActualWidth;
        if (lines is null || lines.Count == 0 || width <= 20)
        {
            _blockOpacities = Array.Empty<double>();
            _lineSprings = Array.Empty<LineScrollSpring>();
            _liftExitScales = Array.Empty<double>();
            _contentHeight = 0;
            _maxScrollY = 0;
            _cachedWidth = width;
            _layoutDirty = lines is { Count: > 0 };
            return;
        }

        _layoutDirty = false;

        EnsureTypefaces();
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (dpi <= 0)
            dpi = 1.0;

        _cachedWidth = width;
        _cachedDpi = dpi;

        double availableWidth = Math.Max(40.0, width - PaddingLeft - PaddingRight);
        double cursorY = 8.0;

        // Leading interlude if song starts after >4.5s
        if (lines[0].Timestamp.TotalMilliseconds > InterludeGapThresholdMs)
        {
            _interludes.Add(new InterludeSlot(
                StartMs: 0.0,
                EndMs: lines[0].Timestamp.TotalMilliseconds,
                Top: cursorY,
                Height: InterludeRowHeight,
                CenterY: cursorY + InterludeRowHeight * 0.5,
                BeforeLineIndex: 0));
            cursorY += InterludeRowHeight + ParagraphGap;
        }

        IReadOnlyList<EstimatedLineTiming>? estimatedLines = null;
        if (!IsWordSynced && EnableEstimatedWordSweep && !ReducedMotion)
            estimatedLines = EstimatedWordTimingBuilder.Build(lines);

        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            TimeSpan? nextTs = i + 1 < lines.Count ? lines[i + 1].Timestamp : null;
            bool isBacking = line.IsBackingVocal;
            var typeface = isBacking ? _secondaryTypeface! : _primaryTypeface!;
            double fontSize = isBacking ? SecondaryFontSize : PrimaryFontSize;
            double rowHeight = isBacking ? SecondaryLineHeight : LineHeight;

            var estLine = (estimatedLines is not null && i < estimatedLines.Count) ? estimatedLines[i] : null;
            double estimatedUnsungOpacity = OpacityEstimatedUnsungMin;
            List<WordToken> tokens;
            double primaryHeight;
            if (estLine is { ShouldSweep: true, Words.Count: > 0 })
            {
                double paceT = Math.Clamp(
                    (estLine.SyllablesPerSecond - FastPaceFloorSylPerSec) / (FastPaceCeilingSylPerSec - FastPaceFloorSylPerSec),
                    0.0, 1.0);
                estimatedUnsungOpacity = OpacityEstimatedUnsungMin + (OpacityEstimatedUnsungMax - OpacityEstimatedUnsungMin) * paceT;
                tokens = BuildEstimatedWordTokens(estLine.Words, typeface, fontSize, rowHeight, availableWidth, dpi, out primaryHeight);
            }
            else
            {
                tokens = BuildWordTokens(line, nextTs, typeface, fontSize, rowHeight, availableWidth, dpi, out primaryHeight);
            }
            double blockTop = cursorY;
            double blockHeight = primaryHeight;

            List<WordToken>? secondaryTokens = null;
            if (!string.IsNullOrWhiteSpace(line.SecondaryText))
            {
                double secStartY = blockTop + primaryHeight + SecondaryTopGap;
                secondaryTokens = BuildStaticWrappedTokens(
                    line.SecondaryText!,
                    _secondaryTypeface!,
                    SecondaryFontSize,
                    SecondaryLineHeight,
                    availableWidth,
                    dpi,
                    secStartY - blockTop,
                    out double secHeight);
                blockHeight = primaryHeight + SecondaryTopGap + secHeight;
            }

            _blocks.Add(new CachedBlock(
                Index: i,
                Line: line,
                Top: blockTop,
                Height: blockHeight,
                CenterY: blockTop + blockHeight * 0.5,
                IsBackingVocal: isBacking,
                EstimatedUnsungOpacity: estimatedUnsungOpacity,
                PrimaryTokens: tokens,
                SecondaryTokens: secondaryTokens));

            cursorY += blockHeight + ParagraphGap;

            // Check interlude gap before next line
            if (i + 1 < lines.Count)
            {
                double prevEndMs = GetEffectiveLineEndMs(line, nextTs);
                double nextStartMs = lines[i + 1].Timestamp.TotalMilliseconds;
                if (nextStartMs - prevEndMs > InterludeGapThresholdMs)
                {
                    _interludes.Add(new InterludeSlot(
                        StartMs: prevEndMs,
                        EndMs: nextStartMs,
                        Top: cursorY,
                        Height: InterludeRowHeight,
                        CenterY: cursorY + InterludeRowHeight * 0.5,
                        BeforeLineIndex: i + 1));
                    cursorY += InterludeRowHeight + ParagraphGap;
                }
            }
        }

        _contentHeight = cursorY + 8.0;

        if (_blockOpacities.Length != _blocks.Count)
            _blockOpacities = new double[_blocks.Count];
        if (_lineSprings.Length != _blocks.Count)
            _lineSprings = new LineScrollSpring[_blocks.Count];
        else
            Array.Clear(_lineSprings);
        if (_liftExitScales.Length != _blocks.Count)
            _liftExitScales = new double[_blocks.Count];
        else
            Array.Clear(_liftExitScales);
        _hasActiveCascadeSprings = false;
        _hasActiveLiftDecays = false;

        UpdateScrollBounds(snap: _needsSnapToActive);
        InitializeOpacitiesToTarget();
    }

    private static List<WordToken> BuildEstimatedWordTokens(
        IReadOnlyList<EstimatedWordSpan> estWords,
        Typeface typeface,
        double fontSize,
        double rowHeight,
        double availableWidth,
        double dpi,
        out double totalHeight)
    {
        var tokens = new List<WordToken>(estWords.Count);
        var precededBySpace = new List<bool>(estWords.Count);
        var spaceFt = CreateFormattedText(" ", typeface, fontSize, dpi);
        double spaceWidth = spaceFt.WidthIncludingTrailingWhitespace;
        double x = 0.0;
        double y = 0.0;
        double rowMaxBottom = rowHeight;

        for (int wi = 0; wi < estWords.Count; wi++)
        {
            var w = estWords[wi];
            var ft = CreateFormattedText(w.Text, typeface, fontSize, dpi);
            double wordW = ft.WidthIncludingTrailingWhitespace;
            bool hasSpace = wi > 0 && w.PrecededBySpace;
            double leadSpace = (hasSpace && x > 0.0) ? spaceWidth : 0.0;
            double feather = LyricMotionMath.ComputeWordWipeFeatherDip(fontSize, w.Text.Length, LyricMotionMath.IsCjkText(w.Text));

            if (wordW > availableWidth)
            {
                if (x > 0.0)
                {
                    x = 0.0;
                    y = rowMaxBottom;
                }
                ft.MaxTextWidth = availableWidth;
                ft.LineHeight = rowHeight;
                double wrappedH = Math.Max(rowHeight, ft.Height);
                var wrappedVisual = LyricGlyphRunHelper.Extract(ft);
                tokens.Add(new WordToken(wrappedVisual, PaddingLeft, y, availableWidth, wrappedH, w.StartMs, w.EndMs, HasTiming: true, IsEstimated: true, feather, ConnectedLeft: false, ConnectedRight: false));
                precededBySpace.Add(true);
                y += wrappedH;
                rowMaxBottom = Math.Max(rowMaxBottom, y);
                x = 0.0;
                continue;
            }

            if (x > 0.0 && x + leadSpace + wordW > availableWidth)
            {
                x = 0.0;
                y = rowMaxBottom;
                leadSpace = 0.0;
            }

            double drawX = PaddingLeft + x + leadSpace;
            double drawY = y;
            double endMs = Math.Max(w.StartMs + 40.0, w.EndMs);
            double wordH = ft.Height;
            var wordVisual = LyricGlyphRunHelper.Extract(ft);
            tokens.Add(new WordToken(wordVisual, drawX, drawY, wordW, wordH, w.StartMs, endMs, HasTiming: true, IsEstimated: true, feather, ConnectedLeft: false, ConnectedRight: false));
            precededBySpace.Add(hasSpace);
            x += leadSpace + wordW;
            if (drawY + rowHeight > rowMaxBottom)
                rowMaxBottom = drawY + rowHeight;
        }

        ApplyTokenConnectivity(tokens, precededBySpace);
        totalHeight = rowMaxBottom;
        return tokens;
    }

    private List<WordToken> BuildWordTokens(
        LyricLine line,
        TimeSpan? nextLineTimestamp,
        Typeface typeface,
        double fontSize,
        double rowHeight,
        double availableWidth,
        double dpi,
        out double totalHeight)
    {
        var tokens = new List<WordToken>();
        bool hasRealWords = IsWordSynced && line.Words is { Count: > 0 };

        if (!hasRealWords)
        {
            var raw = BuildStaticWrappedTokens(line.Text, typeface, fontSize, rowHeight, availableWidth, dpi, yOffset: 0.0, out totalHeight);
            return raw;
        }

        var words = line.Words!;
        var lineText = line.Text ?? string.Empty;
        var precededBySpace = new List<bool>(words.Count);
        var spaceFt = CreateFormattedText(" ", typeface, fontSize, dpi);
        double spaceWidth = spaceFt.WidthIncludingTrailingWhitespace;
        double x = 0.0;
        double y = 0.0;
        double rowMaxBottom = rowHeight;
        int textCursor = 0;

        for (int wi = 0; wi < words.Count; wi++)
        {
            var w = words[wi];
            int wStart = Math.Clamp(w.CharStart, 0, lineText.Length);
            int wEnd = Math.Clamp(w.CharStart + w.CharLength, wStart, lineText.Length);

            // Preserve any non-whitespace prefix (e.g. quotes, parens, dashes) before this word span.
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
                        var trimmedGap = nonSpaceGap.TrimEnd();
                        if (trimmedGap.Length > 0)
                        {
                            var gapFt = CreateFormattedText(trimmedGap, typeface, fontSize, dpi);
                            double gapW = gapFt.WidthIncludingTrailingWhitespace;
                            double gapLead = (needsLeadingSpace && x > 0.0) ? spaceWidth : 0.0;
                            if (x > 0.0 && x + gapLead + gapW > availableWidth)
                            {
                                x = 0.0;
                                y = rowMaxBottom;
                                gapLead = 0.0;
                            }
                            double gapFeather = LyricMotionMath.ComputeWordWipeFeatherDip(fontSize, trimmedGap.Length, LyricMotionMath.IsCjkText(trimmedGap));
                            double gapH = gapFt.Height;
                            var gapVisual = LyricGlyphRunHelper.Extract(gapFt);
                            tokens.Add(new WordToken(gapVisual, PaddingLeft + x + gapLead, y, gapW, gapH, w.Start.TotalMilliseconds, w.Start.TotalMilliseconds + 60.0, HasTiming: true, IsEstimated: false, gapFeather, ConnectedLeft: false, ConnectedRight: false));
                            precededBySpace.Add(needsLeadingSpace);
                            x += gapLead + gapW;
                            if (y + rowHeight > rowMaxBottom)
                                rowMaxBottom = y + rowHeight;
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

            // Attach immediately following punctuation/non-whitespace suffix (up to next whitespace or next word).
            int nextLimit = wi + 1 < words.Count ? Math.Clamp(words[wi + 1].CharStart, wEnd, lineText.Length) : lineText.Length;
            int suffixEnd = wEnd;
            while (suffixEnd < nextLimit && !char.IsWhiteSpace(lineText[suffixEnd]))
                suffixEnd++;
            string suffix = suffixEnd > wEnd ? lineText[wEnd..suffixEnd] : string.Empty;
            textCursor = suffixEnd;

            // Attach any remaining non-whitespace tail after the final word to avoid dropping punctuation.
            if (wi == words.Count - 1 && textCursor < lineText.Length)
            {
                string trailing = lineText[textCursor..].Trim();
                if (trailing.Length > 0)
                    suffix += trailing;
                textCursor = lineText.Length;
            }

            string displayText = prefix + w.Text + suffix;
            var ft = CreateFormattedText(displayText, typeface, fontSize, dpi);
            double wordW = ft.WidthIncludingTrailingWhitespace;
            double leadSpace = (wi > 0 && needsLeadingSpace && x > 0.0) ? spaceWidth : 0.0;
            double feather = LyricMotionMath.ComputeWordWipeFeatherDip(fontSize, displayText.Length, LyricMotionMath.IsCjkText(displayText));

            double startMs = w.Start.TotalMilliseconds;
            double endMs = LrcParser.ComputeEffectiveWordEnd(line, wi, nextLineTimestamp).TotalMilliseconds;
            if (endMs <= startMs)
                endMs = startMs + 60.0;

            if (wordW > availableWidth)
            {
                if (x > 0.0)
                {
                    x = 0.0;
                    y = rowMaxBottom;
                }
                ft.MaxTextWidth = availableWidth;
                ft.LineHeight = rowHeight;
                double wrappedH = Math.Max(rowHeight, ft.Height);
                var wrappedVisual = LyricGlyphRunHelper.Extract(ft);
                tokens.Add(new WordToken(wrappedVisual, PaddingLeft, y, availableWidth, wrappedH, startMs, endMs, HasTiming: true, IsEstimated: false, feather, ConnectedLeft: false, ConnectedRight: false));
                precededBySpace.Add(true);
                y += wrappedH;
                rowMaxBottom = Math.Max(rowMaxBottom, y);
                x = 0.0;
                continue;
            }

            if (x > 0.0 && x + leadSpace + wordW > availableWidth)
            {
                x = 0.0;
                y = rowMaxBottom;
                leadSpace = 0.0;
            }

            double drawX = PaddingLeft + x + leadSpace;
            double drawY = y;

            double wordH = ft.Height;
            var wordVisual = LyricGlyphRunHelper.Extract(ft);
            tokens.Add(new WordToken(wordVisual, drawX, drawY, wordW, wordH, startMs, endMs, HasTiming: true, IsEstimated: false, feather, ConnectedLeft: false, ConnectedRight: false));
            precededBySpace.Add(needsLeadingSpace);
            x += leadSpace + wordW;
            if (drawY + rowHeight > rowMaxBottom)
                rowMaxBottom = drawY + rowHeight;
        }

        ApplyTokenConnectivity(tokens, precededBySpace);
        totalHeight = rowMaxBottom;
        return tokens;
    }

    private static void ApplyTokenConnectivity(List<WordToken> tokens, List<bool> precededBySpace)
    {
        for (int i = 1; i < tokens.Count; i++)
        {
            bool sameVisualRow = Math.Abs(tokens[i].Y - tokens[i - 1].Y) <= 0.5;
            if (sameVisualRow && !precededBySpace[i] && tokens[i].StartMs - tokens[i - 1].EndMs <= LyricMotionMath.ContinuousWipeMaxGapMs)
            {
                tokens[i - 1] = tokens[i - 1] with { ConnectedRight = true };
                tokens[i] = tokens[i] with { ConnectedLeft = true };
            }
        }
    }

    private static List<WordToken> BuildStaticWrappedTokens(
        string text,
        Typeface typeface,
        double fontSize,
        double rowHeight,
        double availableWidth,
        double dpi,
        double yOffset,
        out double totalHeight)
    {
        var tokens = new List<WordToken>();
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            totalHeight = rowHeight;
            return tokens;
        }

        var spaceFt = CreateFormattedText(" ", typeface, fontSize, dpi);
        double spaceWidth = spaceFt.WidthIncludingTrailingWhitespace;

        double x = 0.0;
        double y = yOffset;
        double rowMaxBottom = yOffset + rowHeight;

        for (int i = 0; i < parts.Length; i++)
        {
            var ft = CreateFormattedText(parts[i], typeface, fontSize, dpi);
            double wordW = ft.WidthIncludingTrailingWhitespace;
            double leadSpace = (i > 0 && x > 0.0) ? spaceWidth : 0.0;

            if (wordW > availableWidth)
            {
                if (x > 0.0)
                {
                    x = 0.0;
                    y = rowMaxBottom;
                }
                ft.MaxTextWidth = availableWidth;
                ft.LineHeight = rowHeight;
                double wrappedH = Math.Max(rowHeight, ft.Height);
                var wrappedVisual = LyricGlyphRunHelper.Extract(ft);
                tokens.Add(new WordToken(wrappedVisual, PaddingLeft, y, availableWidth, wrappedH, 0, 0, HasTiming: false, IsEstimated: false, 0, false, false));
                y += wrappedH;
                rowMaxBottom = Math.Max(rowMaxBottom, y);
                x = 0.0;
                continue;
            }

            if (x > 0.0 && x + leadSpace + wordW > availableWidth)
            {
                x = 0.0;
                y = rowMaxBottom;
                leadSpace = 0.0;
            }

            double wordH = ft.Height;
            var wordVisual = LyricGlyphRunHelper.Extract(ft);
            tokens.Add(new WordToken(wordVisual, PaddingLeft + x + leadSpace, y, wordW, wordH, 0, 0, HasTiming: false, IsEstimated: false, 0, false, false));
            x += leadSpace + wordW;
            if (y + rowHeight > rowMaxBottom)
                rowMaxBottom = y + rowHeight;
        }

        totalHeight = rowMaxBottom - yOffset;
        return tokens;
    }

    private static FormattedText CreateFormattedText(string text, Typeface typeface, double fontSize, double dpi) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, fontSize, TextBrush, dpi)
        {
            TextAlignment = TextAlignment.Left
        };

    private static bool HasWhitespaceBetween(string lineText, LyricWord prev, LyricWord cur)
    {
        int prevEnd = prev.CharStart + prev.CharLength;
        if (prevEnd < 0 || cur.CharStart <= prevEnd || cur.CharStart > lineText.Length)
            return prevEnd == cur.CharStart ? false : true;

        for (int i = prevEnd; i < cur.CharStart && i < lineText.Length; i++)
        {
            if (char.IsWhiteSpace(lineText[i]))
                return true;
        }
        return false;
    }

    private static double GetEffectiveLineEndMs(LyricLine line, TimeSpan? nextLineTimestamp)
    {
        if (line.EndTimestamp is { } endTs && endTs > line.Timestamp)
            return endTs.TotalMilliseconds;
        if (line.Words is { Count: > 0 })
            return LrcParser.ComputeEffectiveWordEnd(line, line.Words.Count - 1, nextLineTimestamp).TotalMilliseconds;
        double est = line.Timestamp.TotalMilliseconds + 4000.0;
        if (nextLineTimestamp is { } nextTs)
            est = Math.Min(est, nextTs.TotalMilliseconds);
        return est;
    }

    private void UpdateScrollBounds(bool snap)
    {
        double vh = ActualHeight;
        _maxScrollY = Math.Max(0.0, _contentHeight - vh);
        UpdateTargetScroll(snap);
    }

    private void UpdateTargetScroll(bool snap)
    {
        if (_isManualScrolling)
        {
            _targetScrollY = Math.Clamp(_targetScrollY, 0, _maxScrollY);
            _scrollSpring.Target = _targetScrollY;
            if (snap)
            {
                _scrollSpring.SnapTo(_targetScrollY);
                Array.Clear(_lineSprings);
                _hasActiveCascadeSprings = false;
            }
            return;
        }

        double vh = ActualHeight;
        if (vh <= 0 || _blocks.Count == 0)
        {
            _targetScrollY = 0;
            _scrollSpring.SnapTo(0);
            Array.Clear(_lineSprings);
            _hasActiveCascadeSprings = false;
            return;
        }

        int refIdx = _scrollTargetIndex >= 0 && _scrollTargetIndex < _blocks.Count
            ? _scrollTargetIndex
            : (_activeIndex >= 0 && _activeIndex < _blocks.Count ? _activeIndex : -1);

        double focalY = vh * FocalAnchorRatio;
        double centerY = _blocks[0].CenterY;
        if (refIdx >= 0)
            centerY = _blocks[refIdx].CenterY;
        else if (_interludes.Count > 0 && _interludes[0].BeforeLineIndex == 0 && GetPosition().TotalMilliseconds < _interludes[0].EndMs)
            centerY = _interludes[0].CenterY;

        double newTargetScrollY = Math.Clamp(centerY - focalY, 0.0, _maxScrollY);
        if (snap || ReducedMotion)
        {
            _targetScrollY = newTargetScrollY;
            _scrollSpring.SnapTo(newTargetScrollY);
            Array.Clear(_lineSprings);
            _hasActiveCascadeSprings = false;
            return;
        }

        double oldVisualScrollY = _scrollSpring.Value;
        double scrollShift = newTargetScrollY - oldVisualScrollY;
        _targetScrollY = newTargetScrollY;
        _scrollSpring.SnapTo(newTargetScrollY);

        if (Math.Abs(scrollShift) < 0.1)
            return;

        double corridorTop = Math.Min(oldVisualScrollY, newTargetScrollY) - vh;
        double corridorBottom = Math.Max(oldVisualScrollY, newTargetScrollY) + 2.0 * vh;

        bool retargeting = false;
        for (int i = 0; i < _lineSprings.Length; i++)
        {
            var b = _blocks[i];
            if (b.Top + b.Height < corridorTop || b.Top > corridorBottom)
                continue;
            if (_lineSprings[i].Active && (Math.Abs(_lineSprings[i].Position) > 1.5 || Math.Abs(_lineSprings[i].Velocity) > 25.0))
            {
                retargeting = true;
                break;
            }
        }

        int targetRef = refIdx >= 0 ? refIdx : 0;
        var targetBlock = _blocks[targetRef];
        bool targetOffscreen = targetBlock.Top + targetBlock.Height < oldVisualScrollY || targetBlock.Top > oldVisualScrollY + vh;
        if (!retargeting && targetOffscreen && Math.Abs(scrollShift) > vh)
        {
            Array.Clear(_lineSprings);
            _hasActiveCascadeSprings = false;
            return;
        }

        double gapSec = 0.4;
        if (targetRef > 0)
        {
            var prevBlock = _blocks[targetRef - 1];
            double prevEndMs = GetEffectiveLineEndMs(prevBlock.Line, targetBlock.Line.Timestamp);
            gapSec = Math.Max(0.0, (targetBlock.Line.Timestamp.TotalMilliseconds - prevEndMs) / 1000.0);
        }

        var (freq, damp) = IsWordSynced
            ? LyricMotionMath.GetSbsLineSpringParams(gapSec)
            : (10.0, 9.0);
        bool movingForward = scrollShift > 0.0;
        double staggerStep = (!movingForward || _lastTransitionFromSeek) ? StaggerBackwardOrSeekSec : StaggerForwardSec;
        _lastTransitionFromSeek = false;

        bool anyCascade = false;
        for (int i = 0; i < _lineSprings.Length; i++)
        {
            ref var s = ref _lineSprings[i];
            var b = _blocks[i];
            if (b.Top + b.Height < corridorTop || b.Top > corridorBottom)
            {
                s.Position = 0.0;
                s.Velocity = 0.0;
                s.DelaySec = 0.0;
                s.ElapsedSec = 0.0;
                s.Active = false;
                continue;
            }

            double currentPos = s.Active ? s.Position : 0.0;
            double currentVel = s.Active ? s.Velocity : 0.0;
            double remainingDelay = (retargeting && s.Active) ? Math.Max(0.0, s.DelaySec - s.ElapsedSec) : 0.0;
            if (!retargeting)
            {
                int steps = movingForward ? i - targetRef : targetRef - i;
                remainingDelay = Math.Min(MaxCascadeStaggerSec, Math.Max(0, steps) * staggerStep);
            }

            s.Position = currentPos + scrollShift;
            s.Velocity = currentVel;
            s.Frequency = freq;
            s.Damping = damp;
            s.DelaySec = remainingDelay;
            s.ElapsedSec = 0.0;
            s.Active = Math.Abs(s.Position) > 0.1 || Math.Abs(s.Velocity) > 0.5;
            if (s.Active)
                anyCascade = true;
        }
        _hasActiveCascadeSprings = anyCascade;
    }

    private int FindScrollTargetIndex(IReadOnlyList<LyricLine> lines, int activeIdx, double posMs)
    {
        if (activeIdx < 0)
        {
            if (lines.Count > 0)
            {
                double firstGapSec = Math.Max(0.0, lines[0].Timestamp.TotalMilliseconds / 1000.0);
                int firstLookAhead = LyricMotionMath.GetLineChangeLookAheadMs(firstGapSec, IsWordSynced);
                if (lines[0].Timestamp.TotalMilliseconds - posMs <= firstLookAhead)
                    return 0;
            }
            return -1;
        }

        int nextIdx = activeIdx + 1;
        if (nextIdx >= lines.Count)
            return activeIdx;

        // Gate 2 hold: do not pre-scroll away from active line while > min(280ms, 45% of line duration) remains.
        double curEndMs = GetEffectiveLineEndMs(lines[activeIdx], lines[nextIdx].Timestamp);
        double curDurMs = Math.Max(0.0, curEndMs - lines[activeIdx].Timestamp.TotalMilliseconds);
        double holdMs = Math.Min(LyricMotionMath.LineHoldMaxEndOffsetMs, curDurMs * 0.45);
        if (curEndMs > posMs + holdMs)
            return activeIdx;

        double gapSec = Math.Max(0.0, (lines[nextIdx].Timestamp.TotalMilliseconds - curEndMs) / 1000.0);
        int lookAheadMs = LyricMotionMath.GetLineChangeLookAheadMs(gapSec, IsWordSynced);
        if (lines[nextIdx].Timestamp.TotalMilliseconds - posMs <= lookAheadMs)
            return nextIdx;

        return activeIdx;
    }

    private void InitializeOpacitiesToTarget()
    {
        for (int i = 0; i < _blocks.Count; i++)
            _blockOpacities[i] = ComputeTargetBlockOpacity(i);
        _hasActiveOpacityTransitions = false;
    }

    private double ComputeTargetBlockOpacity(int index)
    {
        if (index == _activeIndex)
            return OpacityActive;
        if (index == _hoveredIndex && CanSeek)
            return OpacityHover;
        if (_isManualScrolling)
            return OpacityManualNonActive;
        if (_activeIndex < 0)
            return index == 0 ? OpacityNext : OpacityDistant;

        int delta = index - _activeIndex;
        if (delta == 1)
            return OpacityNext;
        if (delta == -1)
            return OpacityPrev;
        return OpacityDistant;
    }

    private TimeSpan GetPosition() => PositionProvider?.Invoke() ?? TimeSpan.Zero;

    private double GetSmoothPositionMs(TimeSpan rawPosition, bool snap)
    {
        double rawMs = Math.Max(0.0, rawPosition.TotalMilliseconds);
        if (IsPlaying && !snap && !_needsSnapToActive && _hasSmoothPos)
        {
            if (rawMs < _lastSmoothPosMs && (_lastSmoothPosMs - rawMs) <= JitterClampBackwardMs)
                return _lastSmoothPosMs;
        }
        _lastSmoothPosMs = rawMs;
        _hasSmoothPos = IsPlaying;
        return rawMs;
    }

    private void UpdateActiveState(TimeSpan position, double dt, bool snap)
    {
        var lines = Lines;
        if (lines is null || lines.Count == 0 || _blocks.Count == 0)
            return;

        double smoothPosMs = GetSmoothPositionMs(position, snap);
        var smoothPos = TimeSpan.FromMilliseconds(smoothPosMs);

        int idx = LrcParser.FindActiveIndex(lines, smoothPos);
        int scrollIdx = FindScrollTargetIndex(lines, idx, smoothPosMs);
        bool indexChanged = idx != _activeIndex;
        bool scrollTargetChanged = scrollIdx != _scrollTargetIndex;

        if (indexChanged)
            _activeIndex = idx;

        if (scrollTargetChanged || _needsSnapToActive)
        {
            _scrollTargetIndex = scrollIdx;
            UpdateTargetScroll(snap || _needsSnapToActive || ReducedMotion);
            _needsSnapToActive = false;
        }

        // Smooth opacity transitions (~220ms settle)
        bool anyTransitioning = false;
        double alpha = (snap || ReducedMotion)
            ? 1.0
            : (1.0 - Math.Exp(-dt / OpacityTimeConstantSec));

        for (int i = 0; i < _blocks.Count; i++)
        {
            double target = ComputeTargetBlockOpacity(i);
            double cur = _blockOpacities[i];
            double diff = target - cur;
            if (Math.Abs(diff) < 0.004 || snap || ReducedMotion)
            {
                _blockOpacities[i] = target;
            }
            else
            {
                _blockOpacities[i] = cur + diff * alpha;
                anyTransitioning = true;
            }
        }
        _hasActiveOpacityTransitions = anyTransitioning;

        // Per-line lift exit decay (~220ms smooth glide back to 0 when leaving active line)
        bool anyLiftDecaying = false;
        for (int i = 0; i < _liftExitScales.Length; i++)
        {
            bool hasRealWordTiming = i < _blocks.Count &&
                                     _blocks[i].PrimaryTokens.Count > 0 &&
                                     _blocks[i].PrimaryTokens[0].HasTiming &&
                                     !_blocks[i].PrimaryTokens[0].IsEstimated;
            if (i == _activeIndex && !ReducedMotion && hasRealWordTiming)
            {
                _liftExitScales[i] = 1.0;
            }
            else if (snap || ReducedMotion)
            {
                _liftExitScales[i] = 0.0;
            }
            else if (_liftExitScales[i] > 0.0)
            {
                double next = _liftExitScales[i] * Math.Exp(-dt / LiftExitDecayTauSec);
                if (next < 0.005)
                    _liftExitScales[i] = 0.0;
                else
                {
                    _liftExitScales[i] = next;
                    anyLiftDecaying = true;
                }
            }
        }
        _hasActiveLiftDecays = anyLiftDecaying;

        // Step per-line cascade springs (or quick decay during manual wheel scroll)
        bool anyCascadeActive = false;
        if (!ReducedMotion && !_isManualScrolling)
        {
            for (int i = 0; i < _lineSprings.Length; i++)
            {
                ref var s = ref _lineSprings[i];
                if (!s.Active)
                    continue;
                s.ElapsedSec += dt;
                if (s.ElapsedSec > s.DelaySec)
                {
                    double stepDt = Math.Min(dt, s.ElapsedSec - s.DelaySec);
                    var (nextPos, nextVel) = LyricMotionMath.SampleSpring(s.Position, s.Velocity, stepDt, s.Frequency, s.Damping);
                    s.Position = nextPos;
                    s.Velocity = nextVel;
                    if (Math.Abs(s.Position) < 0.15 && Math.Abs(s.Velocity) < 1.0)
                    {
                        s.Position = 0.0;
                        s.Velocity = 0.0;
                        s.Active = false;
                        continue;
                    }
                }
                anyCascadeActive = true;
            }
        }
        else if (!ReducedMotion && _isManualScrolling)
        {
            double decay = Math.Exp(-dt / ManualCascadeDecayTauSec);
            for (int i = 0; i < _lineSprings.Length; i++)
            {
                ref var s = ref _lineSprings[i];
                if (!s.Active)
                    continue;
                s.Position *= decay;
                s.Velocity = 0.0;
                if (Math.Abs(s.Position) < 0.2)
                {
                    s.Position = 0.0;
                    s.Active = false;
                }
                else
                {
                    anyCascadeActive = true;
                }
            }
        }
        _hasActiveCascadeSprings = anyCascadeActive;

        if (!ReducedMotion && !_scrollSpring.IsSettled)
        {
            _scrollSpring.Target = _targetScrollY;
            _scrollSpring.Step(dt);
        }
        else if (ReducedMotion)
            _scrollSpring.SnapTo(_targetScrollY);
    }

    private void UpdateRenderSubscription()
    {
        bool shouldAnimate =
            IsLoaded &&
            IsVisible &&
            IsVisuallyActive &&
            !ReducedMotion &&
            _blocks.Count > 0 &&
            (IsPlaying || !_scrollSpring.IsSettled || _hasActiveOpacityTransitions || _hasActiveCascadeSprings || _hasActiveLiftDecays);

        if (shouldAnimate)
        {
            _reducedMotionTimer.Stop();
            if (!_isRenderingSubscribed)
            {
                _isRenderingSubscribed = true;
                _lastRenderTime = TimeSpan.Zero;
                CompositionTarget.Rendering += OnRenderFrame;
            }
        }
        else
        {
            DetachRendering();
            if (IsLoaded && IsVisible && IsVisuallyActive && ReducedMotion && IsPlaying && _blocks.Count > 0)
                ScheduleReducedMotionNextTick();
            else
                _reducedMotionTimer.Stop();
        }
    }

    private void DetachRendering()
    {
        if (!_isRenderingSubscribed)
            return;
        _isRenderingSubscribed = false;
        _lastRenderTime = TimeSpan.Zero;
        CompositionTarget.Rendering -= OnRenderFrame;
    }

    private void OnRenderFrame(object? sender, EventArgs e)
    {
        if (!IsVisuallyActive || ReducedMotion)
        {
            DetachRendering();
            return;
        }

        double dt = 1.0 / 60.0;
        if (e is RenderingEventArgs rea)
        {
            if (rea.RenderingTime == _lastRenderTime)
                return;
            if (_lastRenderTime != TimeSpan.Zero)
                dt = Math.Clamp((rea.RenderingTime - _lastRenderTime).TotalSeconds, 0.001, 0.05);
            _lastRenderTime = rea.RenderingTime;
        }

        UpdateActiveState(GetPosition(), dt, snap: false);
        InvalidateVisual();

        if (!IsPlaying && _scrollSpring.IsSettled && !_hasActiveOpacityTransitions && !_hasActiveCascadeSprings && !_hasActiveLiftDecays)
            DetachRendering();
    }

    private void ScheduleReducedMotionNextTick()
    {
        var lines = Lines;
        if (lines is null || lines.Count == 0)
        {
            _reducedMotionTimer.Stop();
            return;
        }

        var pos = GetPosition();
        double posMs = pos.TotalMilliseconds;
        TimeSpan? nextBoundary = null;
        int idx = LrcParser.FindActiveIndex(lines, pos);
        if (idx + 1 < lines.Count)
            nextBoundary = lines[idx + 1].Timestamp;

        for (int i = 0; i < _interludes.Count; i++)
        {
            var slot = _interludes[i];
            if (slot.StartMs > posMs)
            {
                var slotStart = TimeSpan.FromMilliseconds(slot.StartMs);
                if (nextBoundary is null || slotStart < nextBoundary.Value)
                    nextBoundary = slotStart;
                break;
            }
        }

        if (nextBoundary is null)
        {
            _reducedMotionTimer.Stop();
            return;
        }

        var delay = nextBoundary.Value - pos + TimeSpan.FromMilliseconds(25);
        if (delay < TimeSpan.FromMilliseconds(50))
            delay = TimeSpan.FromMilliseconds(50);
        if (delay > TimeSpan.FromSeconds(5))
            delay = TimeSpan.FromSeconds(5);

        _reducedMotionTimer.Interval = delay;
        if (!_reducedMotionTimer.IsEnabled)
            _reducedMotionTimer.Start();
    }

    private void OnReducedMotionTimerTick(object? sender, EventArgs e)
    {
        _reducedMotionTimer.Stop();
        if (!IsVisuallyActive || !ReducedMotion)
            return;
        UpdateActiveState(GetPosition(), dt: 1.0, snap: true);
        InvalidateVisual();
        if (IsPlaying)
            ScheduleReducedMotionNextTick();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double vw = ActualWidth;
        double vh = ActualHeight;
        if (vw <= 0 || vh <= 0)
            return;

        // Transparent hit-test surface for mouse wheel & click-to-seek
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, vw, vh));

        if (_blocks.Count == 0)
            return;

        double scrollY = _scrollSpring.Value;
        double posMs = _hasSmoothPos ? _lastSmoothPosMs : Math.Max(0.0, GetPosition().TotalMilliseconds);
        double cullTop = scrollY - 24.0;
        double cullBottom = scrollY + vh + 24.0;

        // Draw 3-dot interlude indicators using InstrumentalMotionMath
        for (int i = 0; i < _interludes.Count; i++)
        {
            var slot = _interludes[i];
            double cascadeY = 0.0;
            if (_lineSprings.Length > 0)
            {
                int anchorIdx = Math.Clamp(slot.BeforeLineIndex, 0, _lineSprings.Length - 1);
                cascadeY = _lineSprings[anchorIdx].Position;
            }

            double slotRenderTop = slot.Top + cascadeY;
            if (slotRenderTop + slot.Height < cullTop || slotRenderTop > cullBottom)
                continue;
            if (posMs < slot.StartMs || posMs >= slot.EndMs)
                continue;

            double drawY = slot.CenterY + cascadeY - scrollY;
            double edgeAlpha = ComputeEdgeFade(drawY, vh);
            if (edgeAlpha <= 0.01)
                continue;

            double baseRadius = InterludeDotDiameter * 0.5;
            if (ReducedMotion)
            {
                double staticAlpha = ReducedMotionInterludeDotOpacity * edgeAlpha;
                if (staticAlpha <= 0.005)
                    continue;
                for (int d = 0; d < 3; d++)
                {
                    double cx = PaddingLeft + baseRadius + d * (InterludeDotDiameter + InterludeDotSpacing);
                    dc.PushOpacity(staticAlpha);
                    dc.DrawEllipse(DotBrush, null, new Point(cx, drawY), baseRadius, baseRadius);
                    dc.Pop();
                }
                continue;
            }

            double span = Math.Max(1.0, slot.EndMs - slot.StartMs);
            var frame = InstrumentalMotionMath.EvaluateInstrumentalDots(posMs - slot.StartMs, span, ReducedMotion);
            if (frame.LayerOpacity <= 0.005)
                continue;

            ReadOnlySpan<InstrumentalDotState> dots = [frame.Dot0, frame.Dot1, frame.Dot2];
            for (int d = 0; d < 3; d++)
            {
                double dotAlpha = frame.LayerOpacity * dots[d].Opacity * edgeAlpha;
                if (dotAlpha <= 0.005)
                    continue;
                double cx = PaddingLeft + baseRadius + d * (InterludeDotDiameter + InterludeDotSpacing);
                double r = baseRadius * dots[d].Scale;

                dc.PushOpacity(dotAlpha);
                dc.DrawEllipse(DotBrush, null, new Point(cx, drawY), r, r);
                dc.Pop();
            }
        }

        // Draw visible lyric blocks (viewport-culled, no OpacityMask for idle rows)
        for (int i = 0; i < _blocks.Count; i++)
        {
            var block = _blocks[i];
            double cascadeOffsetY = i < _lineSprings.Length ? _lineSprings[i].Position : 0.0;
            double blockRenderTop = block.Top + cascadeOffsetY;
            if (blockRenderTop + block.Height < cullTop || blockRenderTop > cullBottom)
                continue;

            double blockAlpha = i < _blockOpacities.Length ? _blockOpacities[i] : ComputeTargetBlockOpacity(i);
            if (block.IsBackingVocal)
                blockAlpha *= OpacitySecondaryCap;

            if (i == _hoveredIndex && CanSeek)
            {
                var hoverRect = new Rect(0, blockRenderTop - scrollY - 2, Math.Max(0, vw - 2), block.Height + 4);
                dc.DrawRoundedRectangle(HoverFillBrush, null, hoverRect, 6, 6);
            }

            bool isActiveWordSweep = i == _activeIndex && !ReducedMotion && block.PrimaryTokens.Count > 0 && block.PrimaryTokens[0].HasTiming;
            double liftExitScale = i < _liftExitScales.Length ? _liftExitScales[i] : 0.0;
            double backingScale = block.IsBackingVocal ? OpacitySecondaryCap : 1.0;

            for (int t = 0; t < block.PrimaryTokens.Count; t++)
            {
                var tok = block.PrimaryTokens[t];
                double localY = blockRenderTop + tok.Y - scrollY;
                double rowMidY = localY + tok.Height * 0.5;
                double edgeAlpha = ComputeEdgeFade(rowMidY, vh);
                if (edgeAlpha <= 0.008)
                    continue;

                double liftY = 0.0;
                if (!tok.IsEstimated && tok.HasTiming && !ReducedMotion && liftExitScale > 0.005)
                {
                    double elapsedSec = (posMs - tok.StartMs) / 1000.0;
                    if (elapsedSec > 0.0)
                        liftY = -MaxWordLiftDip * LyricMotionMath.EvaluateNormalWordLiftProgress(elapsedSec) * liftExitScale;
                }

                if (isActiveWordSweep && tok.HasTiming)
                {
                    double unsungFloor = tok.IsEstimated ? block.EstimatedUnsungOpacity : OpacityActiveUnsung;
                    double outerAlpha = backingScale * edgeAlpha;
                    var wipe = LyricWordWipeMath.EvaluateWordWipe(
                        posMs,
                        tok.StartMs,
                        tok.EndMs,
                        tok.Width,
                        tok.FeatherDip,
                        tok.ConnectedLeft,
                        tok.ConnectedRight);

                    if (wipe.Phase == WordWipePhase.Sung)
                    {
                        if (outerAlpha <= 0.008)
                            continue;
                        LyricGlyphRunHelper.DrawToken(dc, tok.Visual, tok.X, localY + liftY, outerAlpha);
                    }
                    else if (wipe.Phase == WordWipePhase.Unsung)
                    {
                        double tokenAlpha = unsungFloor * outerAlpha;
                        if (tokenAlpha <= 0.008)
                            continue;
                        LyricGlyphRunHelper.DrawToken(dc, tok.Visual, tok.X, localY + liftY, tokenAlpha);
                    }
                    else
                    {
                        double p = Math.Clamp((posMs - tok.StartMs) / Math.Max(1.0, tok.EndMs - tok.StartMs), 0.0, 1.0);
                        double fallbackAlpha = (unsungFloor + (OpacityActive - unsungFloor) * SmoothStep01(p)) * outerAlpha;
                        if (outerAlpha <= 0.008 && fallbackAlpha <= 0.008)
                            continue;
                        LyricGlyphRunHelper.DrawWipingToken(
                            dc,
                            tok.Visual,
                            tok.X,
                            localY + liftY,
                            wipe.LitEdgeDip,
                            wipe.DimEdgeDip,
                            outerAlpha,
                            unsungFloor * outerAlpha,
                            fallbackAlpha);
                    }
                }
                else
                {
                    double tokenAlpha = blockAlpha * edgeAlpha;
                    if (tokenAlpha <= 0.008)
                        continue;
                    LyricGlyphRunHelper.DrawToken(dc, tok.Visual, tok.X, localY + liftY, tokenAlpha);
                }
            }

            if (block.SecondaryTokens is { Count: > 0 })
            {
                double secBaseAlpha = Math.Min(blockAlpha, i == _activeIndex ? OpacitySecondaryCap : blockAlpha * 0.85);
                for (int t = 0; t < block.SecondaryTokens.Count; t++)
                {
                    var tok = block.SecondaryTokens[t];
                    double localY = blockRenderTop + tok.Y - scrollY;
                    double edgeAlpha = ComputeEdgeFade(localY + tok.Height * 0.5, vh);
                    double tokenAlpha = secBaseAlpha * edgeAlpha;
                    if (tokenAlpha <= 0.008)
                        continue;

                    LyricGlyphRunHelper.DrawToken(dc, tok.Visual, tok.X, localY, tokenAlpha);
                }
            }
        }
    }

    private static double ComputeEdgeFade(double rowMidY, double viewportHeight)
    {
        if (viewportHeight <= 0)
            return 1.0;

        double topFade = rowMidY < EdgeFadeHeight ? SmoothStep01(rowMidY / EdgeFadeHeight) : 1.0;
        double bottomDist = viewportHeight - rowMidY;
        double bottomFade = bottomDist < EdgeFadeHeight ? SmoothStep01(bottomDist / EdgeFadeHeight) : 1.0;
        return Math.Min(topFade, bottomFade);
    }

    private static double SmoothStep01(double t)
    {
        if (t <= 0.0)
            return 0.0;
        if (t >= 1.0)
            return 1.0;
        return t * t * (3.0 - 2.0 * t);
    }

    private struct LineScrollSpring
    {
        public double Position;
        public double Velocity;
        public double Frequency;
        public double Damping;
        public double DelaySec;
        public double ElapsedSec;
        public bool Active;
    }

    private sealed record WordToken(
        LyricTokenVisual Visual,
        double X,
        double Y,
        double Width,
        double Height,
        double StartMs,
        double EndMs,
        bool HasTiming,
        bool IsEstimated,
        double FeatherDip,
        bool ConnectedLeft,
        bool ConnectedRight);

    private sealed record CachedBlock(
        int Index,
        LyricLine Line,
        double Top,
        double Height,
        double CenterY,
        bool IsBackingVocal,
        double EstimatedUnsungOpacity,
        List<WordToken> PrimaryTokens,
        List<WordToken>? SecondaryTokens);

    private sealed record InterludeSlot(
        double StartMs,
        double EndMs,
        double Top,
        double Height,
        double CenterY,
        int BeforeLineIndex);
}
