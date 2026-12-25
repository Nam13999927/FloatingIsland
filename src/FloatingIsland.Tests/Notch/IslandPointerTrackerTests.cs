using FloatingIsland.Core.Notch;

namespace FloatingIsland.Tests.Notch;

public sealed class IslandPointerTrackerTests
{
    [Fact]
    public void Evaluate_TopEdgeYZeroDuringExpandMorph_NeverDropsPointerInside()
    {
        var tracker = new IslandPointerTracker();
        var t0 = DateTimeOffset.UtcNow;

        var pillRect = new LogicalRect(248, 0, 204, 32);
        var entered = tracker.Evaluate(
            new IslandPointerInput(350, 0, 700, NotchVisualState.FullPill, pillRect, pillRect, false, false),
            t0);
        Assert.True(entered);

        // Mid-morph toward Floating Pill Expanded (Top = 8, Width = 560, Height = 304)
        var midRect = new LogicalRect(200, 4, 300, 120);
        var targetRect = new LogicalRect(70, 8, 560, 304);
        for (int i = 1; i <= 10; i++)
        {
            var stillInside = tracker.Evaluate(
                new IslandPointerInput(350, 0, 700, NotchVisualState.Expanded, midRect, targetRect, false, false),
                t0.AddMilliseconds(i * 16));
            Assert.True(stillInside);
        }
    }

    [Fact]
    public void Evaluate_PillModeCeilingYZeroAbovePill_TriggersImmediately()
    {
        var tracker = new IslandPointerTracker();
        var t0 = DateTimeOffset.UtcNow;
        var pillRect = new LogicalRect(252, 8, 196, 32);

        var inside = tracker.Evaluate(
            new IslandPointerInput(350, 0, 700, NotchVisualState.FullPill, pillRect, pillRect, false, false),
            t0);

        Assert.True(inside);
    }

    [Fact]
    public void Evaluate_ExpandedHysteresis14Dip_StaysOpenInsideMarginAndExitsOutside()
    {
        var tracker = new IslandPointerTracker();
        var t0 = DateTimeOffset.UtcNow;
        var expandedRect = new LogicalRect(70, 0, 560, 304); // Right=630, Bottom=304

        Assert.True(tracker.Evaluate(
            new IslandPointerInput(642, 150, 700, NotchVisualState.Expanded, expandedRect, expandedRect, false, false),
            t0));
        Assert.True(tracker.Evaluate(
            new IslandPointerInput(350, 316, 700, NotchVisualState.Expanded, expandedRect, expandedRect, false, false),
            t0.AddMilliseconds(20)));
        Assert.False(tracker.Evaluate(
            new IslandPointerInput(646, 150, 700, NotchVisualState.Expanded, expandedRect, expandedRect, false, false),
            t0.AddMilliseconds(40)));
        Assert.False(tracker.Evaluate(
            new IslandPointerInput(350, 320, 700, NotchVisualState.Expanded, expandedRect, expandedRect, false, false),
            t0.AddMilliseconds(60)));
    }

    [Fact]
    public void Evaluate_AutoHidden_Requires120MsDwellAtTopCenterAndSuppressesDuringWindowDrag()
    {
        var tracker = new IslandPointerTracker(TimeSpan.FromMilliseconds(120));
        var t0 = DateTimeOffset.UtcNow;
        var hiddenRect = new LogicalRect(280, -10, 140, 0);

        Assert.False(tracker.Evaluate(
            new IslandPointerInput(350, 2, 700, NotchVisualState.AutoHidden, hiddenRect, hiddenRect, false, false),
            t0));
        Assert.False(tracker.Evaluate(
            new IslandPointerInput(350, 2, 700, NotchVisualState.AutoHidden, hiddenRect, hiddenRect, false, false),
            t0.AddMilliseconds(80)));
        Assert.True(tracker.Evaluate(
            new IslandPointerInput(350, 2, 700, NotchVisualState.AutoHidden, hiddenRect, hiddenRect, false, false),
            t0.AddMilliseconds(130)));

        // Reset during window drag
        Assert.False(tracker.Evaluate(
            new IslandPointerInput(350, 2, 700, NotchVisualState.AutoHidden, hiddenRect, hiddenRect, true, false),
            t0.AddMilliseconds(200)));
        // Needs a fresh dwell after drag ends
        Assert.False(tracker.Evaluate(
            new IslandPointerInput(350, 2, 700, NotchVisualState.AutoHidden, hiddenRect, hiddenRect, false, false),
            t0.AddMilliseconds(250)));
        Assert.True(tracker.Evaluate(
            new IslandPointerInput(350, 2, 700, NotchVisualState.AutoHidden, hiddenRect, hiddenRect, false, false),
            t0.AddMilliseconds(380)));
    }

    [Fact]
    public void Evaluate_AutoHidden_HoveringSatelliteStripRequires120MsDwellAndResetsOnExitOrDrag()
    {
        var tracker = new IslandPointerTracker(TimeSpan.FromMilliseconds(120));
        var t0 = DateTimeOffset.UtcNow;
        var mainStrip = new LogicalRect(302, 0, 96, 4);
        var satHit = new LogicalRect(402, 0, 32, 8);

        // Hover on satellite strip (outside 220px top-center main trigger is X > 460; let's place satHit beyond 460)
        var farSatHit = new LogicalRect(468, 0, 32, 8);

        Assert.False(tracker.Evaluate(
            new IslandPointerInput(480, 4, 700, NotchVisualState.AutoHidden, mainStrip, mainStrip, false, false, farSatHit),
            t0));
        Assert.False(tracker.Evaluate(
            new IslandPointerInput(480, 4, 700, NotchVisualState.AutoHidden, mainStrip, mainStrip, false, false, farSatHit),
            t0.AddMilliseconds(80)));
        Assert.True(tracker.Evaluate(
            new IslandPointerInput(480, 4, 700, NotchVisualState.AutoHidden, mainStrip, mainStrip, false, false, farSatHit),
            t0.AddMilliseconds(130)));

        // Leaving resets dwell
        Assert.False(tracker.Evaluate(
            new IslandPointerInput(550, 4, 700, NotchVisualState.AutoHidden, mainStrip, mainStrip, false, false, farSatHit),
            t0.AddMilliseconds(160)));
        Assert.False(tracker.Evaluate(
            new IslandPointerInput(480, 4, 700, NotchVisualState.AutoHidden, mainStrip, mainStrip, false, false, farSatHit),
            t0.AddMilliseconds(200)));

        // Window drag suppresses hover
        Assert.False(tracker.Evaluate(
            new IslandPointerInput(480, 4, 700, NotchVisualState.AutoHidden, mainStrip, mainStrip, true, false, farSatHit),
            t0.AddMilliseconds(350)));
    }

    [Fact]
    public void Evaluate_KeepOpenLocked_StaysTrueWhenCursorOutside()
    {
        var tracker = new IslandPointerTracker();
        var t0 = DateTimeOffset.UtcNow;
        var expandedRect = new LogicalRect(70, 0, 560, 304);

        Assert.True(tracker.Evaluate(
            new IslandPointerInput(0, 400, 700, NotchVisualState.Expanded, expandedRect, expandedRect, false, IsKeepOpenLocked: true),
            t0));
    }

    [Theory]
    [InlineData(NotchVisualState.FullPill)]
    [InlineData(NotchVisualState.UltraThinStrip)]
    [InlineData(NotchVisualState.AutoHidden)]
    public void Evaluate_KeepOpenLocked_ReturnsFalseInCollapsedStates(NotchVisualState state)
    {
        var tracker = new IslandPointerTracker();
        var t0 = DateTimeOffset.UtcNow;
        var rect = new LogicalRect(240, 0, 220, 36);

        Assert.False(tracker.Evaluate(
            new IslandPointerInput(350, 18, 700, state, rect, rect, false, IsKeepOpenLocked: true),
            t0));
    }

    [Theory]
    [InlineData(NotchVisualState.Expanded)]
    [InlineData(NotchVisualState.DropToSend)]
    [InlineData(NotchVisualState.IncomingApproval)]
    [InlineData(NotchVisualState.QrShare)]
    [InlineData(NotchVisualState.CaptureResult)]
    public void Evaluate_KeepOpenLocked_ReturnsTrueInOpenStates(NotchVisualState state)
    {
        var tracker = new IslandPointerTracker();
        var t0 = DateTimeOffset.UtcNow;
        var rect = new LogicalRect(70, 0, 560, 304);

        Assert.True(tracker.Evaluate(
            new IslandPointerInput(0, 400, 700, state, rect, rect, false, IsKeepOpenLocked: true),
            t0));
    }

    [Fact]
    public void Evaluate_NegativeMonitorLeftAndHighDpi_MapsCoordinatesAccurately()
    {
        var (dipX, dipY) = IslandPointerTracker.ScreenPixelsToCanvasDip(
            cursorPxX: -960,
            cursorPxY: 15,
            monitorLeftPx: -1920,
            monitorTopPx: 0,
            monitorWidthPx: 1920,
            dpiScale: 1.5,
            canvasWidthDip: 700);

        Assert.Equal(350.0, dipX, precision: 3);
        Assert.Equal(10.0, dipY, precision: 3);
    }

    [Fact]
    public void IsPointInteractive_OutsideShellAndDragStrip_ReturnsFalseForClickThrough()
    {
        var shellRect = new LogicalRect(248, 8, 204, 32);
        var dragStrip = new LogicalRect(240, 0, 220, 3);

        Assert.True(IslandPointerTracker.IsPointInteractive(350, 20, shellRect, dragStrip, false));
        Assert.True(IslandPointerTracker.IsPointInteractive(242, 1, shellRect, dragStrip, false));
        Assert.False(IslandPointerTracker.IsPointInteractive(242, 1, shellRect, dragStrip, true));
        Assert.False(IslandPointerTracker.IsPointInteractive(50, 100, shellRect, dragStrip, false));
    }

    [Fact]
    public void Evaluate_PillHoverMargin6Dip_TriggersInside6AndNotOutside()
    {
        var tracker = new IslandPointerTracker();
        var t0 = DateTimeOffset.UtcNow;
        var pillRect = new LogicalRect(284, 8, 132, 36); // Left=284, Right=416, Bottom=44

        Assert.True(tracker.Evaluate(new IslandPointerInput(278, 20, 700, NotchVisualState.FullPill, pillRect, pillRect, false, false), t0));
        Assert.True(tracker.Evaluate(new IslandPointerInput(422, 50, 700, NotchVisualState.FullPill, pillRect, pillRect, false, false), t0));
        Assert.False(tracker.Evaluate(new IslandPointerInput(277, 20, 700, NotchVisualState.FullPill, pillRect, pillRect, false, false), t0));
        Assert.False(tracker.Evaluate(new IslandPointerInput(350, 51, 700, NotchVisualState.FullPill, pillRect, pillRect, false, false), t0));
    }

    [Fact]
    public void Evaluate_IncomingApprovalHysteresis14Dip_MatchesKeepOpenMargin()
    {
        var tracker = new IslandPointerTracker();
        var t0 = DateTimeOffset.UtcNow;
        var incomingRect = new LogicalRect(160, 8, 380, 96); // Right=540, Bottom=104

        Assert.True(tracker.Evaluate(new IslandPointerInput(553, 50, 700, NotchVisualState.IncomingApproval, incomingRect, incomingRect, false, false), t0));
        Assert.False(tracker.Evaluate(new IslandPointerInput(555, 50, 700, NotchVisualState.IncomingApproval, incomingRect, incomingRect, false, false), t0));
    }

    [Fact]
    public void Evaluate_AfterSuppressHoverUntilExit_StaysFalseUntilCursorLeavesAndReenters()
    {
        var tracker = new IslandPointerTracker();
        var t0 = DateTimeOffset.UtcNow;
        var pillRect = new LogicalRect(284, 8, 132, 36);

        tracker.SuppressHoverUntilExit();
        Assert.False(tracker.Evaluate(new IslandPointerInput(350, 20, 700, NotchVisualState.FullPill, pillRect, pillRect, false, false), t0));
        Assert.False(tracker.Evaluate(new IslandPointerInput(100, 100, 700, NotchVisualState.FullPill, pillRect, pillRect, false, false), t0.AddMilliseconds(25)));
        Assert.True(tracker.Evaluate(new IslandPointerInput(350, 20, 700, NotchVisualState.FullPill, pillRect, pillRect, false, false), t0.AddMilliseconds(50)));
    }

    [Fact]
    public void Evaluate_AfterSuppressHoverUntilExit_SuppressesExpandedStateTooUntilCursorLeaves()
    {
        var tracker = new IslandPointerTracker();
        var t0 = DateTimeOffset.UtcNow;
        var expandedRect = new LogicalRect(40, 8, 620, 276);

        tracker.SuppressHoverUntilExit();
        Assert.False(tracker.Evaluate(new IslandPointerInput(350, 60, 700, NotchVisualState.Expanded, expandedRect, expandedRect, false, false), t0));
        Assert.False(tracker.Evaluate(new IslandPointerInput(10, 350, 700, NotchVisualState.Expanded, expandedRect, expandedRect, false, false), t0.AddMilliseconds(25)));
        Assert.True(tracker.Evaluate(new IslandPointerInput(350, 60, 700, NotchVisualState.Expanded, expandedRect, expandedRect, false, false), t0.AddMilliseconds(50)));
    }

    [Fact]
    public void Evaluate_FullPillWith100MsDwell_WaitsBeforeExpandingAndResetsOnExit()
    {
        var tracker = new IslandPointerTracker(pillHoverDwell: TimeSpan.FromMilliseconds(100));
        var t0 = DateTimeOffset.UtcNow;
        var pillRect = new LogicalRect(284, 0, 132, 36);

        Assert.False(tracker.Evaluate(new IslandPointerInput(350, 18, 700, NotchVisualState.FullPill, pillRect, pillRect, false, false), t0));
        Assert.False(tracker.Evaluate(new IslandPointerInput(350, 18, 700, NotchVisualState.FullPill, pillRect, pillRect, false, false), t0.AddMilliseconds(80)));
        Assert.True(tracker.Evaluate(new IslandPointerInput(350, 18, 700, NotchVisualState.FullPill, pillRect, pillRect, false, false), t0.AddMilliseconds(100)));

        // Exit resets dwell timer
        Assert.False(tracker.Evaluate(new IslandPointerInput(100, 100, 700, NotchVisualState.FullPill, pillRect, pillRect, false, false), t0.AddMilliseconds(120)));
        Assert.False(tracker.Evaluate(new IslandPointerInput(350, 18, 700, NotchVisualState.FullPill, pillRect, pillRect, false, false), t0.AddMilliseconds(140)));
        Assert.False(tracker.Evaluate(new IslandPointerInput(350, 18, 700, NotchVisualState.FullPill, pillRect, pillRect, false, false), t0.AddMilliseconds(220)));
        Assert.True(tracker.Evaluate(new IslandPointerInput(350, 18, 700, NotchVisualState.FullPill, pillRect, pillRect, false, false), t0.AddMilliseconds(240)));
    }

    [Fact]
    public void Evaluate_UltraThinStripWith100MsDwell_WaitsAndResetsDuringWindowDrag()
    {
        var tracker = new IslandPointerTracker(pillHoverDwell: TimeSpan.FromMilliseconds(100));
        var t0 = DateTimeOffset.UtcNow;
        var stripRect = new LogicalRect(284, 0, 132, 24);

        Assert.False(tracker.Evaluate(new IslandPointerInput(350, 12, 700, NotchVisualState.UltraThinStrip, stripRect, stripRect, false, false), t0));
        Assert.False(tracker.Evaluate(new IslandPointerInput(350, 12, 700, NotchVisualState.UltraThinStrip, stripRect, stripRect, false, false), t0.AddMilliseconds(60)));
        // Window drag cancels dwell
        Assert.False(tracker.Evaluate(new IslandPointerInput(350, 12, 700, NotchVisualState.UltraThinStrip, stripRect, stripRect, true, false), t0.AddMilliseconds(80)));
        // Needs fresh 100ms dwell after drag finishes
        Assert.False(tracker.Evaluate(new IslandPointerInput(350, 12, 700, NotchVisualState.UltraThinStrip, stripRect, stripRect, false, false), t0.AddMilliseconds(100)));
        Assert.False(tracker.Evaluate(new IslandPointerInput(350, 12, 700, NotchVisualState.UltraThinStrip, stripRect, stripRect, false, false), t0.AddMilliseconds(180)));
        Assert.True(tracker.Evaluate(new IslandPointerInput(350, 12, 700, NotchVisualState.UltraThinStrip, stripRect, stripRect, false, false), t0.AddMilliseconds(200)));
    }

    [Fact]
    public void Evaluate_FullPillWith100MsDwell_RespectsSuppressHoverUntilExit()
    {
        var tracker = new IslandPointerTracker(pillHoverDwell: TimeSpan.FromMilliseconds(100));
        var t0 = DateTimeOffset.UtcNow;
        var pillRect = new LogicalRect(284, 0, 132, 36);

        tracker.SuppressHoverUntilExit();
        Assert.False(tracker.Evaluate(new IslandPointerInput(350, 18, 700, NotchVisualState.FullPill, pillRect, pillRect, false, false), t0));
        Assert.False(tracker.Evaluate(new IslandPointerInput(350, 18, 700, NotchVisualState.FullPill, pillRect, pillRect, false, false), t0.AddMilliseconds(200)));

        // Exiting clears suppression; re-entering still requires a fresh 100ms dwell
        Assert.False(tracker.Evaluate(new IslandPointerInput(100, 120, 700, NotchVisualState.FullPill, pillRect, pillRect, false, false), t0.AddMilliseconds(220)));
        Assert.False(tracker.Evaluate(new IslandPointerInput(350, 18, 700, NotchVisualState.FullPill, pillRect, pillRect, false, false), t0.AddMilliseconds(240)));
        Assert.False(tracker.Evaluate(new IslandPointerInput(350, 18, 700, NotchVisualState.FullPill, pillRect, pillRect, false, false), t0.AddMilliseconds(320)));
        Assert.True(tracker.Evaluate(new IslandPointerInput(350, 18, 700, NotchVisualState.FullPill, pillRect, pillRect, false, false), t0.AddMilliseconds(340)));
    }

    [Fact]
    public void IsPointInteractive_IncludesSatelliteRectButExcludesGapAndHoverExpand()
    {
        var mainRect = new LogicalRect(210, 8, 280, 36);
        var stripRect = new LogicalRect(240, 0, 220, 3);
        var satRect = new LogicalRect(500, 8, 100, 36);

        Assert.True(IslandPointerTracker.IsPointInteractive(550, 24, mainRect, stripRect, false, satRect));
        Assert.False(IslandPointerTracker.IsPointInteractive(495, 24, mainRect, stripRect, false, satRect));

        var tracker = new IslandPointerTracker();
        Assert.False(tracker.Evaluate(
            new IslandPointerInput(550, 24, 700, NotchVisualState.FullPill, mainRect, mainRect, false, false),
            DateTimeOffset.UtcNow));
    }

    [Fact]
    public void CaptureResult_PointerInsideShell_ReturnsTrueToPauseAutoDismiss()
    {
        var tracker = new IslandPointerTracker();
        var t0 = DateTimeOffset.UtcNow;
        var cardRect = new LogicalRect(160, 8, 380, 104); // Right=540, Bottom=112

        Assert.True(tracker.Evaluate(
            new IslandPointerInput(350, 60, 700, NotchVisualState.CaptureResult, cardRect, cardRect, false, false),
            t0));
        Assert.True(tracker.Evaluate(
            new IslandPointerInput(553, 60, 700, NotchVisualState.CaptureResult, cardRect, cardRect, false, false),
            t0.AddMilliseconds(20)));
        Assert.False(tracker.Evaluate(
            new IslandPointerInput(555, 60, 700, NotchVisualState.CaptureResult, cardRect, cardRect, false, false),
            t0.AddMilliseconds(40)));
    }

    [Fact]
    public void Evaluate_NotchSatelliteOverlapBand_SuppressesMainHoverAndDwell()
    {
        var tracker = new IslandPointerTracker(pillHoverDwell: TimeSpan.FromMilliseconds(100));
        var t0 = DateTimeOffset.UtcNow;

        // Main body is [220, 480] with 6px ears on both sides -> total shell [214, 486]
        var mainShellRect = new LogicalRect(214, 0, 272, 36);
        // Satellite visual is [488, 584] (8px gap from bodyRight=480), hit rect is [484, 588]
        var satHitRect = new LogicalRect(484, 0, 104, 36);

        // Cursor at x=485 (inside both main triggerRect [208, 492] and satellite hit pad [484, 588])
        Assert.False(tracker.Evaluate(
            new IslandPointerInput(485, 18, 700, NotchVisualState.FullPill, mainShellRect, mainShellRect, false, false, satHitRect),
            t0));
        Assert.False(tracker.Evaluate(
            new IslandPointerInput(489, 18, 700, NotchVisualState.FullPill, mainShellRect, mainShellRect, false, false, satHitRect),
            t0.AddMilliseconds(150)));

        // Moving back onto main body outside satellite hit rect starts a fresh dwell
        Assert.False(tracker.Evaluate(
            new IslandPointerInput(350, 18, 700, NotchVisualState.FullPill, mainShellRect, mainShellRect, false, false, satHitRect),
            t0.AddMilliseconds(160)));
        Assert.True(tracker.Evaluate(
            new IslandPointerInput(350, 18, 700, NotchVisualState.FullPill, mainShellRect, mainShellRect, false, false, satHitRect),
            t0.AddMilliseconds(260)));
    }

    [Fact]
    public void IsPointInteractive_WhenDragStripNull_DoesNotBlockTopGapClickThrough()
    {
        var expandedPillRect = new LogicalRect(96, 8, 528, 280);

        Assert.False(IslandPointerTracker.IsPointInteractive(360, 2, expandedPillRect, topDragStripRect: null, false));
        Assert.True(IslandPointerTracker.IsPointInteractive(360, 40, expandedPillRect, topDragStripRect: null, false));
    }

    [Fact]
    public void Evaluate_FullPillMidMorph_UsesUnionOfCurrentAndTargetToPreventEdgeFlicker()
    {
        var tracker = new IslandPointerTracker();
        var t0 = DateTimeOffset.UtcNow;

        var currentRect = new LogicalRect(280, 0, 160, 32);
        var targetRect = new LogicalRect(220, 0, 280, 36);

        // Cursor stationary inside TargetShellRect (outside CurrentShellRect)
        Assert.True(tracker.Evaluate(
            new IslandPointerInput(230, 18, 720, NotchVisualState.FullPill, currentRect, targetRect, false, false),
            t0));
        // Cursor stationary inside CurrentShellRect (outside a shrinking target)
        Assert.True(tracker.Evaluate(
            new IslandPointerInput(225, 18, 720, NotchVisualState.FullPill, targetRect, currentRect, false, false),
            t0.AddMilliseconds(20)));
    }

    [Fact]
    public void Evaluate_AutoHiddenWithCustomScaledTopTriggerStrip_RespectsScaledWidthAndMinHeight()
    {
        var tracker = new IslandPointerTracker(TimeSpan.FromMilliseconds(120));
        var t0 = DateTimeOffset.UtcNow;
        var mainStrip = new LogicalRect(324, 0, 72, 3);
        var scaledTrigger = new LogicalRect(277.5, 0, 165, 3); // 0.75 * 220 centered at 360

        // Outside scaled 165px strip (even though inside default 220px strip)
        Assert.False(tracker.Evaluate(
            new IslandPointerInput(260, 1, 720, NotchVisualState.AutoHidden, mainStrip, mainStrip, false, false, null, scaledTrigger),
            t0));
        Assert.False(tracker.Evaluate(
            new IslandPointerInput(260, 1, 720, NotchVisualState.AutoHidden, mainStrip, mainStrip, false, false, null, scaledTrigger),
            t0.AddMilliseconds(200)));

        // Inside scaled strip with min height 3 DIP
        Assert.False(tracker.Evaluate(
            new IslandPointerInput(280, 3, 720, NotchVisualState.AutoHidden, mainStrip, mainStrip, false, false, null, scaledTrigger),
            t0.AddMilliseconds(220)));
        Assert.True(tracker.Evaluate(
            new IslandPointerInput(280, 3, 720, NotchVisualState.AutoHidden, mainStrip, mainStrip, false, false, null, scaledTrigger),
            t0.AddMilliseconds(350)));
    }
}
