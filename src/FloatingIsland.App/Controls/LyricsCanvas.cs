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
/// Uses cached per-word <see cref="FormattedText"/> layouts (zero TextBlock-per-word overhead),
/// fixed Inter 13.5px SemiBold typography (no layout jitter), per-row edge fading (no OpacityMask),
/// critically-damped <see cref="SpringScalar"/> scrolling, held-word micro-lift (>=250ms only),
/// 3-dot interlude indicators (>4.5s gaps), manual scroll handoff, and strict idle render gating.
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
    private const double InterludeFadeOutMs = 250.0;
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
    private const double MinMicroLiftDurationMs = 250.0;
    private const double FullMicroLiftDurationMs = 450.0;
    private const double MaxMicroLiftDip = 1.0;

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

    private readonly List<CachedBlock> _blocks = new();
    private readonly List<InterludeSlot> _interludes = new();
    private readonly DispatcherTimer _reducedMotionTimer;
    private readonly SpringScalar _scrollSpring = new(0.0, ScrollSpringStiffness, ScrollSpringDamping);
    private double[] _blockOpacities = Array.Empty<double>();
    private double _cachedWidth = -1;
    private double _cachedDpi = -1;
    private double _contentHeight;
    private double _maxScrollY;
    private double _targetScrollY;
    private bool _isManualScrolling;
    private bool _hasActiveOpacityTransitions;
    private int _activeIndex = -1;
    private int _hoveredIndex = -1;
    private bool _isRenderingSubscribed;
    private TimeSpan _lastRenderTime = TimeSpan.Zero;
    private bool _needsSnapToActive = true;
    private Typeface? _primaryTypeface;
    private Typeface? _secondaryTypeface;

    public LyricsCanvas()
    {
        ClipToBounds = true;
        Focusable = false;
        _reducedMotionTimer = new DispatcherTimer(DispatcherPriority.Normal);
        _reducedMotionTimer.Tick += OnReducedMotionTimerTick;

        SizeChanged += (_, _) =>
        {
            if (Math.Abs(ActualWidth - _cachedWidth) > 0.5)
                RebuildLayout();
            else
                UpdateScrollBounds(snap: _needsSnapToActive);
            if (IsVisuallyActive && _blocks.Count > 0)
                UpdateActiveState(GetPosition(), dt: 1.0, snap: _needsSnapToActive || ReducedMotion);
            UpdateRenderSubscription();
            InvalidateVisual();
        };
        Loaded += (_, _) =>
        {
            EnsureTypefaces();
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
        };
    }

    public void ResetForNewTrack()
    {
        DetachRendering();
        _reducedMotionTimer.Stop();
        _blocks.Clear();
        _interludes.Clear();
        _blockOpacities = Array.Empty<double>();
        _cachedWidth = -1;
        _contentHeight = 0;
        _maxScrollY = 0;
        _targetScrollY = 0;
        _scrollSpring.SnapTo(0);
        _activeIndex = -1;
        _hoveredIndex = -1;
        _needsSnapToActive = true;
        SetManualScrolling(false);
        Cursor = Cursors.Arrow;
        InvalidateVisual();
    }

    public void ResumeAutoScroll()
    {
        if (!_isManualScrolling)
            return;
        SetManualScrolling(false);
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
        self._hoveredIndex = -1;
        self._needsSnapToActive = true;
        self.SetManualScrolling(false);
        self.RebuildLayout();
        self.UpdateRenderSubscription();
        self.InvalidateVisual();
    }

    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var self = (LyricsCanvas)d;
        self.RebuildLayout();
        self.UpdateRenderSubscription();
        self.InvalidateVisual();
    }

    private static void OnLifecyclePropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var self = (LyricsCanvas)d;
        if (self.IsVisuallyActive)
        {
            if (self._blocks.Count == 0 && self.Lines is { Count: > 0 })
                self.RebuildLayout();
            self.UpdateActiveState(self.GetPosition(), dt: 1.0, snap: self._needsSnapToActive || self.ReducedMotion);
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
            RebuildLayout();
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
            LineClicked?.Invoke(line.Timestamp);
            e.Handled = true;
        }
    }

    private int HitTestLine(Point pt)
    {
        double y = pt.Y + _scrollSpring.Value;
        for (int i = 0; i < _blocks.Count; i++)
        {
            var b = _blocks[i];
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
            _contentHeight = 0;
            _maxScrollY = 0;
            _cachedWidth = width;
            return;
        }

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
            double leadSpace = (wi > 0 && w.PrecededBySpace && x > 0.0) ? spaceWidth : 0.0;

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
                tokens.Add(new WordToken(ft, PaddingLeft, y, availableWidth, wrappedH, w.StartMs, w.EndMs, HasTiming: true, IsEstimated: true));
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
            tokens.Add(new WordToken(ft, drawX, drawY, wordW, ft.Height, w.StartMs, endMs, HasTiming: true, IsEstimated: true));
            x += leadSpace + wordW;
            if (drawY + rowHeight > rowMaxBottom)
                rowMaxBottom = drawY + rowHeight;
        }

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
                            tokens.Add(new WordToken(gapFt, PaddingLeft + x + gapLead, y, gapW, gapFt.Height, w.Start.TotalMilliseconds, w.Start.TotalMilliseconds + 60.0, HasTiming: true, IsEstimated: false));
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
                tokens.Add(new WordToken(ft, PaddingLeft, y, availableWidth, wrappedH, startMs, endMs, HasTiming: true, IsEstimated: false));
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

            tokens.Add(new WordToken(ft, drawX, drawY, wordW, ft.Height, startMs, endMs, HasTiming: true, IsEstimated: false));
            x += leadSpace + wordW;
            if (drawY + rowHeight > rowMaxBottom)
                rowMaxBottom = drawY + rowHeight;
        }

        totalHeight = rowMaxBottom;
        return tokens;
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
                tokens.Add(new WordToken(ft, PaddingLeft, y, availableWidth, wrappedH, 0, 0, HasTiming: false, IsEstimated: false));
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

            tokens.Add(new WordToken(ft, PaddingLeft + x + leadSpace, y, wordW, ft.Height, 0, 0, HasTiming: false, IsEstimated: false));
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
                _scrollSpring.SnapTo(_targetScrollY);
            return;
        }

        double vh = ActualHeight;
        if (vh <= 0 || _blocks.Count == 0)
        {
            _targetScrollY = 0;
            _scrollSpring.SnapTo(0);
            return;
        }

        double focalY = vh * FocalAnchorRatio;
        double centerY = _blocks[0].CenterY;
        if (_activeIndex >= 0 && _activeIndex < _blocks.Count)
            centerY = _blocks[_activeIndex].CenterY;
        else if (_interludes.Count > 0 && _interludes[0].BeforeLineIndex == 0 && GetPosition().TotalMilliseconds < _interludes[0].EndMs)
            centerY = _interludes[0].CenterY;

        _targetScrollY = Math.Clamp(centerY - focalY, 0.0, _maxScrollY);
        _scrollSpring.Target = _targetScrollY;
        if (snap || ReducedMotion)
            _scrollSpring.SnapTo(_targetScrollY);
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

    private void UpdateActiveState(TimeSpan position, double dt, bool snap)
    {
        var lines = Lines;
        if (lines is null || lines.Count == 0 || _blocks.Count == 0)
            return;

        int idx = LrcParser.FindActiveIndex(lines, position);
        bool indexChanged = idx != _activeIndex;
        if (indexChanged)
        {
            _activeIndex = idx;
            UpdateTargetScroll(snap || _needsSnapToActive || ReducedMotion);
            _needsSnapToActive = false;
        }
        else if (_needsSnapToActive)
        {
            UpdateTargetScroll(snap: true);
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
            IsVisuallyActive &&
            !ReducedMotion &&
            _blocks.Count > 0 &&
            (IsPlaying || !_scrollSpring.IsSettled || _hasActiveOpacityTransitions);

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
            if (IsLoaded && IsVisuallyActive && ReducedMotion && IsPlaying && _blocks.Count > 0)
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
            if (_lastRenderTime != TimeSpan.Zero)
                dt = Math.Clamp((rea.RenderingTime - _lastRenderTime).TotalSeconds, 0.001, 0.05);
            _lastRenderTime = rea.RenderingTime;
        }

        UpdateActiveState(GetPosition(), dt, snap: false);
        InvalidateVisual();

        if (!IsPlaying && _scrollSpring.IsSettled && !_hasActiveOpacityTransitions)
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
        TimeSpan? nextBoundary = null;
        int idx = LrcParser.FindActiveIndex(lines, pos);
        if (idx + 1 < lines.Count)
            nextBoundary = lines[idx + 1].Timestamp;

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
        double posMs = GetPosition().TotalMilliseconds;
        double dpi = _cachedDpi > 0 ? _cachedDpi : 1.0;
        double cullTop = scrollY - 24.0;
        double cullBottom = scrollY + vh + 24.0;

        // Draw 3-dot interlude indicators when visible and active
        for (int i = 0; i < _interludes.Count; i++)
        {
            var slot = _interludes[i];
            if (slot.Top + slot.Height < cullTop || slot.Top > cullBottom)
                continue;
            if (posMs < slot.StartMs || posMs >= slot.EndMs)
                continue;

            double edgeAlpha = ComputeEdgeFade(slot.CenterY - scrollY, vh);
            if (edgeAlpha <= 0.01)
                continue;

            double span = slot.EndMs - slot.StartMs;
            double progress = Math.Clamp((posMs - slot.StartMs) / span, 0.0, 1.0);
            double remainingMs = slot.EndMs - posMs;
            double slotFade = remainingMs < InterludeFadeOutMs
                ? Math.Clamp(remainingMs / InterludeFadeOutMs, 0.0, 1.0)
                : 1.0;

            double drawY = slot.CenterY - scrollY;
            for (int d = 0; d < 3; d++)
            {
                double segStart = d / 3.0;
                double segProgress = Math.Clamp((progress - segStart) * 3.0, 0.0, 1.0);
                double dotAlpha = (0.25 + 0.70 * segProgress) * edgeAlpha * slotFade;
                double cx = PaddingLeft + InterludeDotDiameter * 0.5 + d * (InterludeDotDiameter + InterludeDotSpacing);
                double r = InterludeDotDiameter * 0.5;
                if (!ReducedMotion && segProgress > 0 && segProgress < 1)
                    r *= 1.0 + 0.14 * Math.Sin(segProgress * Math.PI);

                dc.PushOpacity(dotAlpha);
                dc.DrawEllipse(DotBrush, null, new Point(cx, drawY), r, r);
                dc.Pop();
            }
        }

        // Draw visible lyric blocks (viewport-culled, no OpacityMask)
        for (int i = 0; i < _blocks.Count; i++)
        {
            var block = _blocks[i];
            if (block.Top + block.Height < cullTop || block.Top > cullBottom)
                continue;

            double blockAlpha = i < _blockOpacities.Length ? _blockOpacities[i] : ComputeTargetBlockOpacity(i);
            if (block.IsBackingVocal)
                blockAlpha *= OpacitySecondaryCap;

            if (i == _hoveredIndex && CanSeek)
            {
                var hoverRect = new Rect(0, block.Top - scrollY - 2, Math.Max(0, vw - 2), block.Height + 4);
                dc.DrawRoundedRectangle(HoverFillBrush, null, hoverRect, 6, 6);
            }

            bool isActiveWordSweep = i == _activeIndex && !ReducedMotion && block.PrimaryTokens.Count > 0 && block.PrimaryTokens[0].HasTiming;

            for (int t = 0; t < block.PrimaryTokens.Count; t++)
            {
                var tok = block.PrimaryTokens[t];
                double localY = block.Top + tok.Y - scrollY;
                double rowMidY = localY + tok.Height * 0.5;
                double edgeAlpha = ComputeEdgeFade(rowMidY, vh);
                if (edgeAlpha <= 0.008)
                    continue;

                double tokenAlpha = blockAlpha * edgeAlpha;
                double liftY = 0.0;

                if (isActiveWordSweep && tok.HasTiming)
                {
                    double wordDur = tok.EndMs - tok.StartMs;
                    double wordProg;
                    if (posMs <= tok.StartMs)
                        wordProg = 0.0;
                    else if (posMs >= tok.EndMs)
                        wordProg = 1.0;
                    else
                        wordProg = (posMs - tok.StartMs) / Math.Max(1.0, wordDur);

                    double litFactor = SmoothStep01(wordProg);
                    double unsungFloor = tok.IsEstimated ? block.EstimatedUnsungOpacity : OpacityActiveUnsung;
                    double wordOpacity = unsungFloor + (OpacityActive - unsungFloor) * litFactor;
                    tokenAlpha = wordOpacity * (block.IsBackingVocal ? OpacitySecondaryCap : 1.0) * edgeAlpha;

                    // Held-word micro-lift: ONLY for REAL word-synced words >= 250ms (never estimated).
                    if (!tok.IsEstimated && wordDur >= MinMicroLiftDurationMs && wordProg > 0.0 && wordProg < 1.0)
                    {
                        double strength = Math.Clamp((wordDur - MinMicroLiftDurationMs) / (FullMicroLiftDurationMs - MinMicroLiftDurationMs), 0.0, 1.0);
                        double rawLift = MaxMicroLiftDip * strength * Math.Sin(wordProg * Math.PI);
                        liftY = -Math.Round(rawLift * dpi) / dpi; // snap to physical pixel to keep glyph crisp
                    }
                }

                if (tokenAlpha <= 0.008)
                    continue;

                dc.PushOpacity(tokenAlpha);
                dc.DrawText(tok.FormattedText, new Point(tok.X, localY + liftY));
                dc.Pop();
            }

            if (block.SecondaryTokens is { Count: > 0 })
            {
                double secBaseAlpha = Math.Min(blockAlpha, i == _activeIndex ? OpacitySecondaryCap : blockAlpha * 0.85);
                for (int t = 0; t < block.SecondaryTokens.Count; t++)
                {
                    var tok = block.SecondaryTokens[t];
                    double localY = block.Top + tok.Y - scrollY;
                    double edgeAlpha = ComputeEdgeFade(localY + tok.Height * 0.5, vh);
                    double tokenAlpha = secBaseAlpha * edgeAlpha;
                    if (tokenAlpha <= 0.008)
                        continue;

                    dc.PushOpacity(tokenAlpha);
                    dc.DrawText(tok.FormattedText, new Point(tok.X, localY));
                    dc.Pop();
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

    private sealed record WordToken(
        FormattedText FormattedText,
        double X,
        double Y,
        double Width,
        double Height,
        double StartMs,
        double EndMs,
        bool HasTiming,
        bool IsEstimated);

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
