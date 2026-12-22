using FloatingIsland.Core.Config;
using FloatingIsland.Core.Notch;

namespace FloatingIsland.Tests.Notch;

public sealed class NotchStateMachineTests
{
    private static NotchEnvironmentSnapshot CreateSnapshot(
        NotchDisplayMode displayMode = NotchDisplayMode.AutoSlim,
        bool hideOnExclusiveFullscreen = true,
        bool isExclusiveFullscreen = false,
        bool hasMaximizedWindow = false,
        bool isWindowMovingOrResizing = false,
        bool isPointerInsideNotch = false,
        bool isPinnedOpen = false,
        bool isDragOverDropZone = false) =>
        new(
            DisplayMode: displayMode,
            HideOnExclusiveFullscreen: hideOnExclusiveFullscreen,
            IsExclusiveFullscreen: isExclusiveFullscreen,
            HasMaximizedWindow: hasMaximizedWindow,
            IsWindowMovingOrResizing: isWindowMovingOrResizing,
            IsPointerInsideNotch: isPointerInsideNotch,
            IsPinnedOpen: isPinnedOpen,
            IsDragOverDropZone: isDragOverDropZone,
            IsMediaPlaying: false,
            HasActiveTransfer: false);

    [Fact]
    public void Evaluate_ExclusiveFullscreen_HidesWhenConfigured()
    {
        var sm = new NotchStateMachine();
        var t0 = DateTimeOffset.UtcNow;

        Assert.Equal(
            NotchVisualState.Hidden,
            sm.Evaluate(CreateSnapshot(isExclusiveFullscreen: true, hideOnExclusiveFullscreen: true), t0));

        Assert.Equal(
            NotchVisualState.FullPill,
            sm.Evaluate(CreateSnapshot(isExclusiveFullscreen: true, hideOnExclusiveFullscreen: false), t0));
    }

    [Fact]
    public void Evaluate_AutoSlimVsAlwaysFullPill_HandlesMaximizedWindow()
    {
        var sm = new NotchStateMachine();
        var t0 = DateTimeOffset.UtcNow;

        Assert.Equal(
            NotchVisualState.FullPill,
            sm.Evaluate(CreateSnapshot(NotchDisplayMode.AutoSlim, hasMaximizedWindow: false), t0));

        Assert.Equal(
            NotchVisualState.UltraThinStrip,
            sm.Evaluate(CreateSnapshot(NotchDisplayMode.AutoSlim, hasMaximizedWindow: true), t0));

        Assert.Equal(
            NotchVisualState.FullPill,
            sm.Evaluate(CreateSnapshot(NotchDisplayMode.AlwaysFullPill, hasMaximizedWindow: true), t0));
    }

    [Fact]
    public void Evaluate_HoverExpandsAndDebouncesCollapseFor350Ms()
    {
        var sm = new NotchStateMachine(TimeSpan.FromMilliseconds(350));
        var t0 = DateTimeOffset.UtcNow;

        Assert.Equal(
            NotchVisualState.UltraThinStrip,
            sm.Evaluate(CreateSnapshot(hasMaximizedWindow: true), t0));

        Assert.Equal(
            NotchVisualState.Expanded,
            sm.Evaluate(CreateSnapshot(hasMaximizedWindow: true, isPointerInsideNotch: true), t0.AddMilliseconds(50)));

        // Still expanded within 350ms after pointer leaves
        Assert.Equal(
            NotchVisualState.Expanded,
            sm.Evaluate(CreateSnapshot(hasMaximizedWindow: true, isPointerInsideNotch: false), t0.AddMilliseconds(250)));

        // Collapses back to UltraThinStrip after 350ms
        Assert.Equal(
            NotchVisualState.UltraThinStrip,
            sm.Evaluate(CreateSnapshot(hasMaximizedWindow: true, isPointerInsideNotch: false), t0.AddMilliseconds(450)));
    }

    [Fact]
    public void Evaluate_WindowMovingOrResizing_SuppressesDropToSendAndHoverExpand()
    {
        var sm = new NotchStateMachine();
        var t0 = DateTimeOffset.UtcNow;

        var state = sm.Evaluate(
            CreateSnapshot(
                hasMaximizedWindow: true,
                isWindowMovingOrResizing: true,
                isPointerInsideNotch: true,
                isDragOverDropZone: true),
            t0);

        Assert.Equal(NotchVisualState.UltraThinStrip, state);
    }

    [Fact]
    public void Evaluate_DragOverDropZone_EntersDropToSendWhenNotMovingWindow()
    {
        var sm = new NotchStateMachine();
        var t0 = DateTimeOffset.UtcNow;

        var state = sm.Evaluate(
            CreateSnapshot(hasMaximizedWindow: true, isWindowMovingOrResizing: false, isDragOverDropZone: true),
            t0);

        Assert.Equal(NotchVisualState.DropToSend, state);
    }

    [Fact]
    public void Evaluate_MakeRoom_AutoHidesOnMaximizedAndPeeksOnTransientToast()
    {
        var sm = new NotchStateMachine();
        var t0 = DateTimeOffset.UtcNow;

        Assert.Equal(
            NotchVisualState.FullPill,
            sm.Evaluate(CreateSnapshot(NotchDisplayMode.MakeRoom, hasMaximizedWindow: false), t0));

        Assert.Equal(
            NotchVisualState.AutoHidden,
            sm.Evaluate(CreateSnapshot(NotchDisplayMode.MakeRoom, hasMaximizedWindow: true), t0));

        Assert.Equal(
            NotchVisualState.FullPill,
            sm.Evaluate(CreateSnapshot(NotchDisplayMode.MakeRoom, hasMaximizedWindow: true) with { HasTransientToast = true }, t0));

        Assert.Equal(
            NotchVisualState.AutoHidden,
            sm.Evaluate(CreateSnapshot(NotchDisplayMode.MakeRoom, hasMaximizedWindow: true) with { HasTransientToast = false }, t0));

        Assert.Equal(
            NotchVisualState.AutoHidden,
            sm.Evaluate(CreateSnapshot(NotchDisplayMode.MakeRoom, hasMaximizedWindow: true, isWindowMovingOrResizing: true) with { HasTransientToast = true }, t0));

        // While media is playing under MakeRoom, a Copy toast (P2 < P1) must not pop down the Media pill
        Assert.Equal(
            NotchVisualState.AutoHidden,
            sm.Evaluate(CreateSnapshot(NotchDisplayMode.MakeRoom, hasMaximizedWindow: true) with { IsMediaPlaying = true, HasTransientToast = true }, t0));

        // An interruptive 2s Agent-Done toast peeks FullPill even while media is playing under MakeRoom
        Assert.Equal(
            NotchVisualState.FullPill,
            sm.Evaluate(CreateSnapshot(NotchDisplayMode.MakeRoom, hasMaximizedWindow: true) with { IsMediaPlaying = true, HasTransientToast = true, HasInterruptiveToast = true }, t0));
    }
}
