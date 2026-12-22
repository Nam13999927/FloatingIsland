# Dynamic Island Unified Design Language Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Apply the unified Apple/Dynamic Island visual language, 3-height pill system (`24 / 36 / 44`), dynamic content-measured pill widths, concentric expanded panel (`28 / 16 / 12`), calibrated `ζ ≈ 0.82` spring with 60% morph-first content reveal, and unified `IncomingApproval` state in `NotchWindow` while retaining 100% of existing FloatingIsland functionality.

**Architecture:** Keep the Fixed-Canvas `NotchWindow` (`700 × 460 DIP`) with `WM_NCHITTEST` click-through and `NotchChrome` supporting both `Notch` and `Pill` shapes. Extract pure layout/morph/drop-zone sizing math into `FloatingIsland.Core.Notch.PillLayoutMath` and WPF `FormattedText` width measurement into `FloatingIsland.App.Controls.PillWidthMeasurer`. Retire `IncomingPopupWindow` by moving incoming approval directly into `NotchVisualState.IncomingApproval` with `IslandPointerTracker.SuppressHoverUntilExit()` to prevent accidental `Expanded` popups after dismissal.

**Tech Stack:** C# / .NET 8, WPF (`PerMonitorV2`, `ClearType`), CommunityToolkit.Mvvm, xUnit.

**Spec:** [2026-12-22-dynamic-island-language-design.md](../specs/2026-12-22-dynamic-island-language-design.md)

## Global Constraints

- Fixed-Canvas HWND `700 × 460 DIP` — never change `Window.Width`/`Height` or call `SetWindowPos` during animation.
- Strictly 3 pill heights: `24`, `36`, `44` DIP; pill `CornerRadius = height / 2` (`12`, `18`, `22`).
- Expanded panel: width `620 DIP`, `CornerRadius = 28`, outer padding `16`, inner card `CornerRadius = 12` (`12 + 16 = 28` concentric).
- `DropToSend` & `IncomingApproval`: `CornerRadius = 24`.
- Horizontal pill padding `>= 16 DIP` each side (`32 DIP` total), dynamic width clamped `[min, max]`, overflow truncated with `CharacterEllipsis`.
- No `ScaleTransform` on `FullPillView`; no `DropShadowEffect` on text containers (`ShadowLayer` stays separate).
- Font `Inter`, weights `400 / 500 / 600` only (no Light at small sizes); `Typography.NumeralAlignment="Tabular"` for clock, percent, duration.
- Colors: shell bg `#0C0C0F`, hairline rim `#14FFFFFF` (8% white), primary text `#F2FFFFFF` (95%), secondary text `#99FFFFFF` (60%).
- Spring preset: `Stiffness = 280.0`, `Damping = 27.4` (`ζ ≈ 0.819`, settle `~420ms`, overshoot `~4–6px`); content fades in at `>= 60%` shell morph progress.
- Priority: `OuterPillModeResolver` keeps `TransientToast > Media > AgentWorking > ActiveTransfer > Clock`; default toast duration `2500ms`.
- `Hidden` (Game Mode / Exclusive Fullscreen) hides window completely and disables `TopDragCatchStrip`; `AutoHidden` (MakeRoom) keeps the `220 × 3` catch strip.
- Backward-compatible `settings.json` (retain `AppSettings.IslandScale` property in model) and backward-compatible `NotchEnvironmentSnapshot` (`bool HasIncomingApproval = false`).

## Review Focus

1. **Hover trap after `IncomingApproval` dismissal:** clicking `Từ chối` / `Mở file` / `Mở thư mục` / `×` while pointer is over the island must collapse smoothly to `restingState` instead of immediately popping open `Expanded (620px)` until cursor exits and re-enters → pinned by `IslandPointerTrackerTests.Evaluate_AfterSuppressHoverUntilExit_StaysFalseUntilCursorLeavesAndReenters` (Task 1) and wired in `NotchWindow.xaml.cs` (Task 4).
2. **Window drag/resize during active `IncomingApproval`:** dragging another desktop window must NOT cancel an active incoming file/text approval or transfer → pinned by `NotchStateMachineTests.Evaluate_IncomingApproval_SurvivesWindowMoveAndSuppressesHoverExpand` (Task 1).
3. **0-peer drop onto `LocalSend` tile:** dropping files when 0 LAN peers are online must stage paths into `FileTray` and show a visible `2.5s` `TransientToast` in `FullPill` (not hidden behind `Expanded`) → pinned by `PillLayoutMathTests.ComputeDropToSendSize_ZeroAndOnePeer_ReturnsCompact360x120` (Task 1) and wired in `DropToLocalSendTile_Drop` (Task 4).
4. **Extreme/empty dynamic pill text widths:** very long or empty media/toast/agent strings must stay clamped within `[min, max]` with `32 DIP` horizontal padding preserved → pinned by `PillLayoutMathTests.ComputePillWidth_ClampsBetweenMinAndMaxWith32DipPadding` (Task 1).
5. **Micro-morph content flicker (`< 12 DIP` width delta):** routine ticks (clock minute change, transfer `45% → 46%`) must bypass the 60% fade-out/fade-in gate (`progress == 1.0`) so text never blinks → pinned by `PillLayoutMathTests.ComputeMorphProgress_WhenDeltaBelow12Dip_ReturnsOneImmediately` (Task 1).

---

### Task 1: Core State Machine, Pointer Tracker, Layout Math, Settings & Spring Preset

**Files:**
- Modify: `src/FloatingIsland.Core/Notch/NotchModels.cs`
- Modify: `src/FloatingIsland.Core/Notch/NotchStateMachine.cs`
- Modify: `src/FloatingIsland.Core/Notch/IslandPointerTracker.cs`
- Modify: `src/FloatingIsland.Core/Config/AppSettings.cs`
- Modify: `src/FloatingIsland.Core/Animation/SpringScalar.cs`
- Create: `src/FloatingIsland.Core/Notch/PillLayoutMath.cs`
- Test: `src/FloatingIsland.Tests/Notch/NotchStateMachineTests.cs`
- Test: `src/FloatingIsland.Tests/Notch/IslandPointerTrackerTests.cs`
- Test: `src/FloatingIsland.Tests/Animation/SpringScalarTests.cs`
- Test: `src/FloatingIsland.Tests/Config/SettingsStoreTests.cs`
- Create Test: `src/FloatingIsland.Tests/Notch/PillLayoutMathTests.cs`

**Interfaces:**
- Consumes: Existing `NotchDisplayMode`, `LogicalRect`, `IslandPointerInput`.
- Produces:
  - `NotchVisualState.IncomingApproval`
  - `NotchEnvironmentSnapshot(..., bool HasIncomingApproval = false)`
  - `IslandPointerTracker.SuppressHoverUntilExit()`
  - `AppSettings.ShowClockDateOnPill` (`bool`, default `false`)
  - `SpringScalar.IslandStiffness = 280.0`, `SpringScalar.IslandDamping = 27.4`
  - `PillLayoutMath.ComputePillWidth(double leadingW, double textW, double trailingW, double gapsW, double minW, double maxW) -> double`
  - `PillLayoutMath.ComputeMorphProgress(double startW, double startH, double curW, double curH, double targetW, double targetH) -> double`
  - `PillLayoutMath.ComputeDropToSendSize(int peerCount) -> (double Width, double Height)`

- [ ] **Step 1: Write failing tests across all 5 test files**

In `src/FloatingIsland.Tests/Notch/NotchStateMachineTests.cs`, add:
```csharp
[Fact]
public void Evaluate_IncomingApproval_SurvivesWindowMoveAndSuppressesHoverExpand()
{
    var sm = new NotchStateMachine();
    var t0 = DateTimeOffset.UtcNow;

    var snapshot = CreateSnapshot(
        hasMaximizedWindow: true,
        isWindowMovingOrResizing: true,
        isPointerInsideNotch: true,
        isPinnedOpen: true) with { HasIncomingApproval = true };

    Assert.Equal(NotchVisualState.IncomingApproval, sm.Evaluate(snapshot, t0));
    Assert.Equal(NotchVisualState.Hidden, sm.Evaluate(snapshot with { IsGameModeManual = true }, t0));
    Assert.Equal(NotchVisualState.DropToSend, sm.Evaluate(snapshot with { IsWindowMovingOrResizing = false, IsDragOverDropZone = true }, t0));
}
```

In `src/FloatingIsland.Tests/Notch/IslandPointerTrackerTests.cs`, add:
```csharp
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
    // Still inside pill while suppressing
    Assert.False(tracker.Evaluate(new IslandPointerInput(350, 20, 700, NotchVisualState.FullPill, pillRect, pillRect, false, false), t0));
    // Exit outside 6 DIP margin clears suppression
    Assert.False(tracker.Evaluate(new IslandPointerInput(100, 100, 700, NotchVisualState.FullPill, pillRect, pillRect, false, false), t0.AddMilliseconds(25)));
    // Re-enter triggers normally
    Assert.True(tracker.Evaluate(new IslandPointerInput(350, 20, 700, NotchVisualState.FullPill, pillRect, pillRect, false, false), t0.AddMilliseconds(50)));
}
```

Create `src/FloatingIsland.Tests/Notch/PillLayoutMathTests.cs`:
```csharp
using FloatingIsland.Core.Notch;

namespace FloatingIsland.Tests.Notch;

public sealed class PillLayoutMathTests
{
    [Fact]
    public void ComputePillWidth_ClampsBetweenMinAndMaxWith32DipPadding()
    {
        Assert.Equal(200.0, PillLayoutMath.ComputePillWidth(20, 0, 0, 0, 200, 340));
        Assert.Equal(340.0, PillLayoutMath.ComputePillWidth(20, 500, 24, 16, 200, 340));
        Assert.Equal(252.0, PillLayoutMath.ComputePillWidth(24, 160, 24, 12, 200, 340)); // 24+160+24+12+32=252
    }

    [Fact]
    public void ComputeMorphProgress_WhenDeltaBelow12Dip_ReturnsOneImmediately()
    {
        Assert.Equal(1.0, PillLayoutMath.ComputeMorphProgress(200, 36, 204, 36, 210, 36));
    }

    [Fact]
    public void ComputeMorphProgress_TracksNormalizedProgressAcrossLargestAxis()
    {
        Assert.Equal(0.5, PillLayoutMath.ComputeMorphProgress(132, 36, 232, 36, 332, 36), precision: 3);
        Assert.Equal(0.6, PillLayoutMath.ComputeMorphProgress(132, 36, 252, 36, 332, 36), precision: 3);
        Assert.Equal(1.0, PillLayoutMath.ComputeMorphProgress(132, 36, 340, 36, 332, 36), precision: 3);
    }

    [Fact]
    public void ComputeDropToSendSize_ZeroAndOnePeer_ReturnsCompact360x120()
    {
        Assert.Equal((360.0, 120.0), PillLayoutMath.ComputeDropToSendSize(0));
        Assert.Equal((360.0, 120.0), PillLayoutMath.ComputeDropToSendSize(1));
    }

    [Fact]
    public void ComputeDropToSendSize_TwoOrMorePeers_ExpandsRowAndWrapsAfterFourTiles()
    {
        var (w2, h2) = PillLayoutMath.ComputeDropToSendSize(2); // 3 tiles total (tray + 2 peers)
        Assert.Equal(136.0, h2);
        Assert.InRange(w2, 420.0, 620.0);

        var (w4, h4) = PillLayoutMath.ComputeDropToSendSize(4); // 5 tiles total -> 2 rows
        Assert.Equal(620.0, w4);
        Assert.Equal(244.0, h4);
    }
}
```

In `src/FloatingIsland.Tests/Animation/SpringScalarTests.cs`, add:
```csharp
[Fact]
public void Step_IslandPreset_ConvergesAround420MsWithMildOvershoot()
{
    var spring = new SpringScalar(0.0, SpringScalar.IslandStiffness, SpringScalar.IslandDamping)
    {
        Target = 400.0
    };

    double maxVal = 0.0;
    int settledStep = -1;
    for (int i = 1; i <= 60; i++)
    {
        spring.Step(1.0 / 60.0);
        if (spring.Value > maxVal) maxVal = spring.Value;
        if (settledStep == -1 && Math.Abs(spring.Value - 400.0) < 2.0 && Math.Abs(spring.Velocity) < 20.0)
            settledStep = i;
    }

    Assert.InRange(maxVal - 400.0, 3.0, 8.0); // mild ~1.1% overshoot (4-6px on 400px jump)
    Assert.InRange(settledStep, 18, 34); // ~300–566ms
    Assert.InRange(spring.Value, 399.5, 400.5);
}
```

In `src/FloatingIsland.Tests/Config/SettingsStoreTests.cs`, assert `ShowClockDateOnPill` defaults `false` in `Load_WhenFileDoesNotExist_ReturnsSpecDefaults` and `Load_LegacyJsonWithoutUiOverhaulFields_PreservesDisplayModeAndAppliesNewDefaults`, and round-trips `ShowClockDateOnPill = true` in `SaveAndLoad_RoundTripsAllProperties`.

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "NotchStateMachineTests|IslandPointerTrackerTests|PillLayoutMathTests|SpringScalarTests|SettingsStoreTests" -v q`
Expected: FAIL (missing `IncomingApproval`, `HasIncomingApproval`, `SuppressHoverUntilExit`, `PillLayoutMath`, `IslandStiffness`/`IslandDamping`, `ShowClockDateOnPill`).

- [ ] **Step 3: Implement minimal changes in `FloatingIsland.Core`**

- `NotchModels.cs`: add `IncomingApproval` to `NotchVisualState`; add `bool HasIncomingApproval = false` at the end of `NotchEnvironmentSnapshot`.
- `NotchStateMachine.cs`: evaluate in exact order:
  1. `Hidden` (`IsGameModeManual || (IsExclusiveFullscreen && HideOnExclusiveFullscreen)`)
  2. `DropToSend` (`IsDragOverDropZone && !IsWindowMovingOrResizing`)
  3. `IncomingApproval` (`HasIncomingApproval`) — clears `_lastExpandedActivityAt` so closing never resumes stale `Expanded`
  4. `IsWindowMovingOrResizing` → `restingState`
  5. `Expanded` (`IsPinnedOpen || IsPointerInsideNotch ||` within `_collapseDelay`)
  6. `FullPill` (`HasInterruptiveToast || HasTransientToast`)
  7. `restingState`
- `IslandPointerTracker.cs`:
  - Add `private bool _suppressHoverUntilExit;` and `public void SuppressHoverUntilExit() { _suppressHoverUntilExit = true; _autoHiddenEnterUtc = null; }`.
  - Change `FullPill` / `UltraThinStrip` hover expansion margin from `4.0` to `6.0` DIP (`Top = 0`).
  - Include `NotchVisualState.IncomingApproval` in the `14.0` DIP keep-open branch alongside `Expanded` and `DropToSend`.
  - When `_suppressHoverUntilExit` is true and state is `FullPill`, `UltraThinStrip`, or `AutoHidden`, compute whether the pointer is inside the active trigger region (6 DIP margin for pills, `220×4` strip for `AutoHidden`): if still inside return `false`; once outside, clear `_suppressHoverUntilExit = false` and return `false`. (Also reset `_suppressHoverUntilExit = false` if `IsKeepOpenLocked` or `IsWindowMovingOrResizing`.)
- `AppSettings.cs`: add `public bool ShowClockDateOnPill { get; set; } = false;` (keep `IslandScale` unchanged for legacy JSON).
- `SpringScalar.cs`: add `public const double IslandStiffness = 280.0;` and `public const double IslandDamping = 27.4;`. Keep existing default constructor parameters (`320.0`, `28.0`) untouched; `NotchWindow` passes the new constants explicitly.
- Create `src/FloatingIsland.Core/Notch/PillLayoutMath.cs`:
  - `ComputePillWidth`: `Math.Clamp(leadingW + textW + trailingW + gapsW + 32.0, minW, maxW)`.
  - `ComputeMorphProgress`: if `Math.Max(Math.Abs(targetW - startW), Math.Abs(targetH - startH)) < 12.0` return `1.0`; else `Math.Clamp(Math.Max(Math.Abs(curW - startW) / Math.Max(1.0, Math.Abs(targetW - startW)), Math.Abs(curH - startH) / Math.Max(1.0, Math.Abs(targetH - startH))), 0.0, 1.0)`.
  - `ComputeDropToSendSize`: if `peerCount <= 1` return `(360.0, 120.0)`; else `int tiles = 1 + peerCount;` if `tiles <= 4` return `(Math.Min(620.0, 24.0 + tiles * 144.0 + (tiles - 1) * 10.0), 136.0)`; else return `(620.0, 244.0)`.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "NotchStateMachineTests|IslandPointerTrackerTests|PillLayoutMathTests|SpringScalarTests|SettingsStoreTests" -v q`
Expected: PASS (all green).

- [ ] **Step 5: Commit**

```powershell
git add src/FloatingIsland.Core/ src/FloatingIsland.Tests/
git commit -m "feat(core): add IncomingApproval state, 6dip hover margin, PillLayoutMath, and 0.82 spring preset"
```

---

### Task 2: Design Tokens, Typography, Button Styles & Fixed-Icon Nav Tabs

**Files:**
- Modify: `src/FloatingIsland.App/Theme/DesignTokens.xaml`
- Modify: `src/FloatingIsland.App/Theme/Styles.xaml`
- Modify: `src/FloatingIsland.App/Controls/ExpandingNavTabButton.cs`

**Interfaces:**
- Consumes: Existing `Inter` font resources in `Assets/Fonts/`.
- Produces:
  - Updated brushes: `ShellRimColor` (`#14FFFFFF`), `TextPrimaryColor` (`#F2FFFFFF`), `TextSecondaryColor` (`#99FFFFFF`), `NavHoverBgColor` / `NavHoverBgBrush` (`#202029`), `NavActiveBgColor` (`#383844`).
  - Button styles: `PrimaryLightActionPillStyle` (visual height `32`, `CornerRadius=16`, `#F4F4F7` fill, `#0C0C0F` text, transparent `38px` hit wrapper), `SecondaryDarkActionPillStyle` (visual height `32`, `CornerRadius=16`, `#26262E` fill, `#F2FFFFFF` text, transparent `38px` hit wrapper), `UtilityCircleButtonStyle` (`32×32`, `CornerRadius=16`).
  - `RoundedProgressBarStyle`: `Height="4"`, `CornerRadius="2"`.
  - `ExpandingNavTabButton`: fixed icon position on all states (no `HideIconWhenActive` usage; keeps property harmless or removes it cleanly), label reveals with `Width` + `Opacity` + `TranslateTransform.X: -6 → 0` (`180ms EaseOut`).

- [ ] **Step 1: Update `src/FloatingIsland.App/Theme/DesignTokens.xaml`**

Set:
- `ShellRimColor` → `#14FFFFFF`
- `TextPrimaryColor` → `#F2FFFFFF`
- `TextSecondaryColor` → `#99FFFFFF`
- `NavActiveBgColor` → `#383844`
- Add `<Color x:Key="NavHoverBgColor">#202029</Color>` and `<SolidColorBrush x:Key="NavHoverBgBrush" Color="{StaticResource NavHoverBgColor}" />`
- Update `CardCornerRadius` → `12`, `PillCornerRadius` → `18`.

- [ ] **Step 2: Update `src/FloatingIsland.App/Theme/Styles.xaml`**

- Update `TitleTextStyle` / `SubtitleTextStyle` / `CaptionTextStyle` / `ClockTextStyle` to use only weights `400 / 500 / 600` (`Regular` / `Medium` / `SemiBold`) and keep `Typography.NumeralAlignment="Tabular"` on `ClockTextStyle`.
- Update `CardBorderStyle` and `SidebarPanelStyle` to `CornerRadius="12"`.
- Update `PillActionButtonStyle` `MinHeight="32"`, `CornerRadius="16"`, and add `PrimaryLightActionPillStyle` (`#F4F4F7` bg, `#0C0C0F` fg, transparent `Border` wrapper `MinHeight="38"` around inner visual `Border Height="32" CornerRadius="16"`) and `SecondaryDarkActionPillStyle` (`#26262E` bg, `#F2FFFFFF` fg, same `32px` drawn / `38px` hit wrapper).
- Update `UtilityCircleButtonStyle` to `Width="32" Height="32"`, `CornerRadius="16"`.
- Update `RoundedProgressBarStyle` to `Height="4"`, track and indicator `CornerRadius="2"`.
- Update `ExpandingNavTabButton` template: add `<TranslateTransform x:Name="PART_LabelSlide" X="-6" />` on `PART_Label` inside `PART_LabelHost`, `FontSize="12"`, `FontWeight="Medium"`, `Foreground="{StaticResource TextPrimaryBrush}"`.

- [ ] **Step 3: Update `src/FloatingIsland.App/Controls/ExpandingNavTabButton.cs`**

- Remove `HideIconWhenActive` hiding behavior (keep the icon `Visibility.Visible` whenever `IconData is not null` so the icon never shifts or disappears).
- Use `NavHoverBgBrush` (`#202029`) on hover and `NavActiveBgBrush` (`#383844`) when `IsActive` (clearly brighter than hover).
- Animate `PART_Label`'s `TranslateTransform.X` from `-6` to `0` (`180ms CubicEase EaseOut`) alongside `Width` and `Opacity` (snap cleanly when `snap == true`).

- [ ] **Step 4: Build App project to verify XAML & styles compile cleanly**

Run: `dotnet build src/FloatingIsland.App/FloatingIsland.App.csproj -v q`
Expected: `Build succeeded.` with 0 errors.

- [ ] **Step 5: Commit**

```powershell
git add src/FloatingIsland.App/Theme/ src/FloatingIsland.App/Controls/ExpandingNavTabButton.cs
git commit -m "feat(ui): align design tokens, hairline 8%, 32/38px pill buttons, and fixed-icon nav tabs"
```

---

### Task 3: Unify `IncomingPopupViewModel` into `NotchViewModel` & Retire `IncomingPopupWindow`

**Files:**
- Modify: `src/FloatingIsland.App/ViewModels/IncomingPopupViewModel.cs`
- Modify: `src/FloatingIsland.App/ViewModels/NotchViewModel.cs`
- Modify: `src/FloatingIsland.App/App.xaml.cs`
- Delete: `src/FloatingIsland.App/Views/IncomingPopupWindow.xaml`
- Delete: `src/FloatingIsland.App/Views/IncomingPopupWindow.xaml.cs`

**Interfaces:**
- Consumes: `NotchVisualState.IncomingApproval`, `NotchEnvironmentSnapshot.HasIncomingApproval` (Task 1).
- Produces:
  - `IncomingPopupViewModel.IsPointerHovering` (`bool`, pauses/resumes `8s` completed-file auto-dismiss timer)
  - `IncomingPopupViewModel.TextCopiedToastRequested` (`event Action<string, string>?`) — fired immediately after `TrySetClipboardText` succeeds so `NotchViewModel` shows `Đã copy` for `2.5s` while closing `IncomingApproval`
  - `IncomingPopupViewModel.StateChanged` (`event Action?`)
  - `NotchViewModel.IncomingApproval` (`IncomingPopupViewModel`)
  - `NotchViewModel.ShowClockDateOnPill` (`bool`, bound to `_settings.ShowClockDateOnPill`, refreshed via `RefreshSettings()`)
  - `NotchViewModel.IncomingStateChanged` (`event Action?`)
  - Default `ShowTransientToast` duration = `2500ms`.

- [ ] **Step 1: Update `src/FloatingIsland.App/ViewModels/IncomingPopupViewModel.cs`**

- Add `private DispatcherTimer? _completedAutoCloseTimer;` (`Interval = TimeSpan.FromSeconds(8)`), `private bool _isPointerHovering;`, `public bool IsPointerHovering { get; set; }` (pauses timer on hover, restarts `8s` on leave when `IsCompleted`).
- Add `public event Action<string, string>? TextCopiedToastRequested;` and `public event Action? StateChanged;`.
- Raise `StateChanged?.Invoke()` whenever `IsVisible`, `IsAwaitingDecision`, `IsTransferring`, `IsCompleted`, or `IsTextCopied` transitions.
- When `IsTextOnly && status == Completed`: copy text to clipboard, invoke `TextCopiedToastRequested?.Invoke("Đã copy", SenderAlias)`, and immediately call `Dismiss()` (no separate `1.5s` waiting card — collapses straight into the `2.5s` `TransientToast` inside `FullPill`, then back to `Media`/`Clock`).
- When `!IsTextOnly && status == Completed`: set `FirstSavedFilePath`, `IsCompleted = true`, start the `8s` `_completedAutoCloseTimer` (unless `IsPointerHovering`).
- Stop `_completedAutoCloseTimer` in `PromptAsync` and `Dismiss`.

- [ ] **Step 2: Update `src/FloatingIsland.App/ViewModels/NotchViewModel.cs`**

- Add `public IncomingPopupViewModel IncomingApproval { get; }` (passed via constructor with default `new IncomingPopupViewModel()` if null).
- Add `[ObservableProperty] private bool _showClockDateOnPill;` synced from `_settings.ShowClockDateOnPill` in constructor and a `public void SyncVisualSettings()` method.
- Add `public event Action? IncomingStateChanged;` and forward `IncomingApproval.StateChanged` (calling `EvaluateState()` + `IncomingStateChanged?.Invoke()`).
- Wire `IncomingApproval.TextCopiedToastRequested += (title, sub) => ShowTransientToast(title, sub, "Check", TimeSpan.FromMilliseconds(2500));`.
- Update default toast duration in `ShowTransientToast` from `1800ms` to `2500ms`.
- Pass `HasIncomingApproval: IncomingApproval.IsVisible` into `NotchEnvironmentSnapshot` in `EvaluateState()`.

- [ ] **Step 3: Update `src/FloatingIsland.App/App.xaml.cs` and delete `IncomingPopupWindow.xaml/.cs`**

- Remove `_incomingPopupWindow` field and `LayoutPositionUpdated` subscription.
- Pass `popupVm` into `new NotchViewModel(_settings, nowVm, localSendVm, clipboardVm, _notesTabVm, popupVm)`.
- Update `AgentSessionCompleted` toast duration from `TimeSpan.FromSeconds(2)` to `TimeSpan.FromMilliseconds(2500)`.
- Update `_localSendServer.IncomingTransferRequested` handler to call `popupVm.PromptAsync(req)` and `_notchWindow.OnIncomingTransferStarted()` (no popup window positioning).
- Delete `src/FloatingIsland.App/Views/IncomingPopupWindow.xaml` and `src/FloatingIsland.App/Views/IncomingPopupWindow.xaml.cs`.

- [ ] **Step 4: Build solution and run tests**

Run: `dotnet build FloatingIsland.sln -v q; if ($LASTEXITCODE -eq 0) { dotnet test FloatingIsland.sln --no-build -v q }`
Expected: `Build succeeded.` and all tests PASS (note: check `NotchWindow.xaml.cs` compiles — if it still references `LayoutPositionUpdated` it's harmless because it's an event).

- [ ] **Step 5: Commit**

```powershell
git add -A src/FloatingIsland.App/ViewModels/IncomingPopupViewModel.cs src/FloatingIsland.App/ViewModels/NotchViewModel.cs src/FloatingIsland.App/App.xaml.cs src/FloatingIsland.App/Views/IncomingPopupWindow.xaml src/FloatingIsland.App/Views/IncomingPopupWindow.xaml.cs
git commit -m "feat(app): unify IncomingPopupViewModel into NotchViewModel and remove IncomingPopupWindow"
```

---

### Task 4: `PillWidthMeasurer`, `SpringAnimator.FrameStepped` & 60% Morph-First Engine in `NotchWindow.xaml.cs`

**Files:**
- Create: `src/FloatingIsland.App/Controls/PillWidthMeasurer.cs`
- Modify: `src/FloatingIsland.App/Animation/SpringAnimator.cs`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml.cs`

**Interfaces:**
- Consumes: `PillLayoutMath`, `SpringScalar.IslandStiffness`, `SpringScalar.IslandDamping`, `IslandPointerTracker.SuppressHoverUntilExit()`, `NotchViewModel.IncomingApproval`, `NotchViewModel.ShowClockDateOnPill`, `NotchViewModel.IncomingStateChanged` (Tasks 1 & 3).
- Produces:
  - `PillWidthMeasurer.MeasureTextWidth(string? text, double fontSize, FontWeight fontWeight, double pixelsPerDip) -> double`
  - `SpringAnimator.FrameStepped` (`event Action?`)
  - `NotchWindow.OnIncomingTransferStarted()`
  - Complete XAML element bindings expected by Task 5 (`UltraThinView`, `FullPillView`, `PillMediaHost`, `PillToastHost`, `PillAgentHost`, `PillTransferHost`, `PillClockHost`, `ExpandedView`, `DropToSendView`, `IncomingApprovalView`, `DropPeerItems`).

- [ ] **Step 1: Create `src/FloatingIsland.App/Controls/PillWidthMeasurer.cs`**

- Resolve `Typeface` using the embedded `Inter` `FontFamily` (`pack://application:,,,/Assets/Fonts/#Inter`) with fallback to `Segoe UI Variable Display`.
- `MeasureTextWidth(string? text, double fontSize, FontWeight fontWeight, double pixelsPerDip)`: returns `0.0` for null/empty text; otherwise creates `FormattedText(..., NumberSubstitution, pixelsPerDip)` using `CultureInfo.CurrentUICulture` and returns `Math.Ceiling(ft.WidthIncludingTrailingWhitespace)`.

- [ ] **Step 2: Add `FrameStepped` event to `src/FloatingIsland.App/Animation/SpringAnimator.cs`**

Invoke `FrameStepped?.Invoke()` inside `OnRendering` after stepping all active channels (and before unsubscribing when settled, so the final settled frame always unlocks `Opacity = 1.0`).

- [ ] **Step 3: Update `src/FloatingIsland.App/Views/NotchWindow.xaml.cs`**

- Subscribe to `_viewModel.IncomingStateChanged`, `_viewModel.IncomingApproval.RequestClosePopup` (calls `_pointerTracker.SuppressHoverUntilExit()` and re-evaluates state), and `_animator.FrameStepped`.
- Register shell channels (`Width`, `Height`, `TopOffset`, `Corner`, `Ear`, `ShadowOpacity`) with `SpringScalar.IslandStiffness` (`280.0`) and `SpringScalar.IslandDamping` (`27.4`).
- Remove `FullPillScaleTransform` and all `* scale` (`_settings.IslandScale`) multipliers in `ApplyVisualState` so pills stay strictly at `24 / 36 / 44 DIP` and text never scales.
- Exact state dimensions:
  - `AutoHidden`: `w = 140, h = 0, topOffset = isPill ? -12 : -10, corner = 6, ear = 0, shellOp = 0, shadowOp = 0`.
  - `UltraThinStrip`: `h = 24, corner = 12, ear = isPill ? 0 : 6, topOffset = isPill ? 6 : 0`; idle `w = PillLayoutMath.ComputePillWidth(0, clockW, 0, 0, 96, 132)`; playing `w = 120`.
  - `FullPill`: `topOffset = isPill ? 8 : 0`:
    - `Clock`: `h = 36, corner = 18, ear = isPill ? 0 : 8`; without date `min=132, max=168`; with `ShowClockDateOnPill` `dateW + 10 + clockW` clamped `[196, 240]`.
    - `Media`: `h = 36, corner = 18, ear = isPill ? 0 : 8`; `24 + titleW + (hasArtist ? 6 + artistW : 0) + 24 + gaps(16)` clamped `[264, 320]`.
    - `TransientToast`: `h = 36, corner = 18, ear = isPill ? 0 : 8`; `20 + titleW + (hasSub ? 7 + subW : 0) + gap(8)` clamped `[200, 340]`.
    - `AgentWorking`: `h = 36, corner = 18, ear = isPill ? 0 : 8`; `14 + aiW + badgeW + 24 + gaps(15)` clamped `[168, 220]`.
    - `ActiveTransfer`: `h = 44, corner = 22, ear = isPill ? 0 : 9`; `13 + labelW + pctW + gaps(14)` clamped `[220, 300]`.
  - `DropToSend`: `PillLayoutMath.ComputeDropToSendSize(_viewModel.LocalSendTab.Peers.Count)`, `corner = 24, ear = isPill ? 0 : 12, topOffset = isPill ? 8 : 0`.
  - `IncomingApproval`: `w = 380`, `h = (_viewModel.IncomingApproval.IsAwaitingDecision && _viewModel.IncomingApproval.IsTextOnly) ? 156.0 : 96.0`, `corner = 24, ear = isPill ? 0 : 12, topOffset = isPill ? 8 : 0`.
  - `Expanded`: `w = 620`, `corner = 28, ear = isPill ? 0 : 12, topOffset = isPill ? 8 : 0`; height per tab: `Now` media `276` / idle `248`, `Clipboard` `316`, `FileTray` `304`, `Notes` `316`, `LocalSend` `328`, `Screenshot`/`Record` `232`.
- **60% Morph-First Content Reveal Gate:**
  - Track `_morphStartW`, `_morphStartH`, `_contentRevealed` (and `_pendingRevealHost`).
  - Whenever `VisualState` or `OuterPillMode` changes with `max(|targetW - _curW|, |targetH - _curH|) >= 12`, set `_contentRevealed = false`, hide target host at `Opacity = 0`, wait until `PillLayoutMath.ComputeMorphProgress(_morphStartW, _morphStartH, _curW, _curH, _targetW, _targetH) >= 0.60` inside `OnAnimatorFrameStepped()`, then animate target host `Opacity` `0 → 1` (`140ms CubicEase EaseOut`) and `TranslateTransform.Y` for `ExpandedView` (`-4 → 0`).
  - Also trigger live pill re-measurement on `MediaTitle`, `MediaArtist`, `ToastTitle`, `ToastSubtitle`, `AgentSummaryText`, `ClockTime`, `ClockDate`, `ActiveProgressPercent`, and `Peers.CollectionChanged` (when in `DropToSend`).
- **Dismissal & 0-Peer Drop:**
  - In `Window_PreviewKeyDown` (`Key.Escape`): if `_viewModel.VisualState == NotchVisualState.IncomingApproval`, call `_viewModel.IncomingApproval.DismissCommand.Execute(null)` and `_pointerTracker.SuppressHoverUntilExit()`.
  - In `OnPointerTick`: update `_viewModel.IncomingApproval.IsPointerHovering = isInside && _viewModel.VisualState == NotchVisualState.IncomingApproval`.
  - Add `DropToLocalSendTile_Drop`: when 0 peers are online, call `_viewModel.LocalSendTab.AddPathsToTray(files)`, clear `IsDragOverDropZone`, and show `_viewModel.ShowTransientToast("Chưa có thiết bị LAN", "Đã giữ tệp ở Khay file", "Check", TimeSpan.FromMilliseconds(2500))`; when exactly 1 peer is online, send directly to `Peers[0]` and open `LocalSend` tab.
  - Note: Keep Task 4 changes uncommitted until Task 5 updates `NotchWindow.xaml` so every commit builds cleanly.
- In `RefreshSettings()`: call `_viewModel.SyncVisualSettings()`.

- [ ] **Step 4: Proceed directly to Task 5**

Task 4 and Task 5 update `NotchWindow.xaml.cs` and `NotchWindow.xaml` together; build, test, and commit happen at the end of Task 5 so every commit compiles cleanly.

---

### Task 5: `NotchWindow.xaml` — Unified Dynamic Island Shell Views

**Files:**
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml`

**Interfaces:**
- Consumes: All styles from Task 2 and code-behind hosts/handlers from Task 4.
- Produces: Complete compiled `NotchWindow` with all 7 visual states (`Hidden`, `AutoHidden`, `UltraThinStrip`, `FullPill`, `Expanded`, `DropToSend`, `IncomingApproval`).

- [ ] **Step 1: Update `ShadowLayer` & `Chrome` defaults**

- `ShadowLayer`: `DropShadowEffect Color="#000000" BlurRadius="18" ShadowDepth="5" Direction="270" Opacity="0.38"`.
- Initial size `132 × 36`, `CornerRadius="18"`. Remove `FullPillScaleTransform` from `FullPillView`.

- [ ] **Step 2: Update `UltraThinView` (`h = 24`)**

- Idle: centered `ClockTime` (`FontSize="11"`, `FontWeight="Medium"`, `Typography.NumeralAlignment="Tabular"`), **no status dot**.
- Playing: centered 4-bar `SpectrumBars` (`Width="24" Height="12"`, adaptive album colors), **no status dot**.

- [ ] **Step 3: Update `FullPillView` (5 distinct named mode hosts for 60% morph-first fade)**

- `Margin="16,0"` (`32 DIP` total horizontal padding).
- `PillMediaHost`: `24 × 24` album art (`CornerRadius="6"`), `8px` gap, title `13 Semibold` `#F2FFFFFF` `CharacterEllipsis` + optional artist `12 Regular` `#99FFFFFF` `CharacterEllipsis` (`6px` left margin), `8px` gap, `SpectrumBars` `24 × 14`.
- `PillToastHost`: `20 × 20` circle (`CornerRadius="10"`) icon left, `8px` gap, title `13 Semibold` `#F2FFFFFF`, optional subtitle `12 Regular` `#99FFFFFF` (`7px` left margin, `CharacterEllipsis`).
- `PillAgentHost`: `IconSparkles` `14 × 14` (`WorkingFgBrush`), `6px` gap, `AI` `13 Semibold`, `8px` gap, small pill badge (`CornerRadius="9"`, `Padding="7,2"`, `AgentSummaryText` `11 Medium`).
- `PillTransferHost`: 2-row `StackPanel` (`VerticalAlignment="Center"`):
  - Top row: `IconSend` `13 × 13` (`AccentPrimaryBrush`) + `"Đang gửi"` `12 Medium` + right-aligned `ActiveProgressPercent` (`StringFormat={0:0}%`, `12 Semibold`, `Tabular`).
  - Bottom row (`Margin="0,5,0,0"`): `ProgressBar` using `RoundedProgressBarStyle` (`Height="4"`, `Foreground="{StaticResource AccentPrimaryBrush}"`).
- `PillClockHost`: centered `StackPanel Orientation="Horizontal"`, **no green dot**, **no icon**, static `:`:
  - `ClockDate` (`12 Regular`, `#99FFFFFF`, `Margin="0,0,10,0"`, visible only when `ShowClockDateOnPill == true`).
  - `ClockTime` (`15 Medium`, `#F2FFFFFF`, `Typography.NumeralAlignment="Tabular"`).

- [ ] **Step 4: Update `DropToSendView` (adaptive 0–1 peer `360 × 120` vs 2+ peers `136px` row)**

- Outer padding `12` (`Margin="12"`), tiles `CornerRadius="12"` (`12 + 12 = 24` concentric with `DropToSend` shell!).
- Show **2 fixed dashed tiles** (`163 × 96` each, `24px` icon, `12px Medium` label) when `Peers.Count <= 1`: `Khay file` (`DropToTray_Drop`) and `LocalSend` / single peer name (`DropToLocalSendTile_Drop`).
- Show **multi-peer wrap panel** (`Khay file` + 1 tile per peer, `144 × 112` / `136` single row or `244` two rows) when `Peers.Count >= 2`, reusing `DropTile_DragEnter` / `DropTile_DragLeave` highlight.

- [ ] **Step 5: Add `IncomingApprovalView` (`380 × 96` / `380 × 156`, `Margin="14"`)**

- Bound to `IncomingApproval`:
  - Top row: `32 × 32` icon badge (`CornerRadius="9"`) + `SummaryTitle` (`14 Semibold`, `CharacterEllipsis`) + `SummarySubtitle` (`12 Regular`, `#99FFFFFF`, `CharacterEllipsis`) + subtle `×` close button (`24 × 24` icon in `32 × 32` hit box, `Command="{Binding DismissCommand}"`).
  - Optional text preview box (`CornerRadius="10"`, `Padding="10,8"`, max 3 lines `12 Regular`, visible when `IsAwaitingDecision && IsTextOnly`).
  - Decision row (`IsAwaitingDecision`): right-aligned, `8px` gap between `Từ chối` (`SecondaryDarkActionPillStyle`) and `Nhận` / `Copy` (`PrimaryLightActionPillStyle`).
  - Transferring row (`IsTransferring`): `ProgressBar` (`RoundedProgressBarStyle`, `Height="4"`) + tabular percentage.
  - Completed row (`IsCompleted`): right-aligned `Mở thư mục` (`SecondaryDarkActionPillStyle`) and `Mở file` (`PrimaryLightActionPillStyle`), `8px` gap.

- [ ] **Step 6: Update `ExpandedView` (`padding = 16`, `HideIconWhenActive` removed)**

- `Margin="16,16,16,16"` (top bar row `Height="36"`, `Row 1` content below with `10px` spacing).
- Remove `HideIconWhenActive="True"` from `BtnNow`.
- All 4 right utility buttons use `32 × 32` `UtilityCircleButtonStyle` (`8px` gap / comfortable spacing).

- [ ] **Step 7: Build solution and run tests**

Run: `dotnet build FloatingIsland.sln -v q; if ($LASTEXITCODE -eq 0) { dotnet test FloatingIsland.sln --no-build -v q }`
Expected: `Build succeeded.` and all tests PASS.

- [ ] **Step 8: Commit**

```powershell
git add src/FloatingIsland.App/Controls/PillWidthMeasurer.cs src/FloatingIsland.App/Animation/SpringAnimator.cs src/FloatingIsland.App/Views/NotchWindow.xaml src/FloatingIsland.App/Views/NotchWindow.xaml.cs
git commit -m "feat(notch): implement 24/36/44 pills, dynamic width measurement, 60% morph reveal, and IncomingApproval UI"
```

---

### Task 6: Concentric Expanded Tab Views (`16px` padding + `12px` inner card radius)

**Files:**
- Modify: `src/FloatingIsland.App/Views/Tabs/NowTabView.xaml`
- Modify: `src/FloatingIsland.App/Views/Tabs/ClipboardTabView.xaml`
- Modify: `src/FloatingIsland.App/Views/Tabs/FileTrayTabView.xaml`
- Modify: `src/FloatingIsland.App/Views/Tabs/NotesTabView.xaml`
- Modify: `src/FloatingIsland.App/Views/Tabs/LocalSendTabView.xaml`
- Modify: `src/FloatingIsland.App/Views/Tabs/ComingSoonTabView.xaml`

**Interfaces:**
- Consumes: `ExpandedView` outer padding `16` and `CardCornerRadius = 12` (Tasks 2 & 5).
- Produces: Visually harmonious tab interiors with zero double-margins and consistent weights `400 / 500 / 600`.

- [ ] **Step 1: Align outer margins, corner radii, font weights & button hit heights across all 6 tab views**

- Change outer `Margin` on each tab's root `Grid`/`Border` to `0,12,0,0` (so `ExpandedView`'s `16px` padding owns all 4 outer sides uniformly).
- Set outer cards/sidebars to `CornerRadius="12"` (matching `12 + 16 = 28` concentricity with `Expanded`).
- Replace `FontWeight="Bold"` on small text (`NowTabView` title etc.) with `FontWeight="SemiBold"` (strictly `400 / 500 / 600`).
- Ensure primary action buttons in `LocalSendTabView` and `FileTrayTabView` use `MinHeight="32"` / `CornerRadius="16"` (`PillActionButtonStyle`).
- Ensure `NowTabView` transport controls maintain at least `8px` spacing between buttons with generous `38px` hit targets around play/pause & prev/next.

- [ ] **Step 2: Build solution to verify all XAML views compile cleanly**

Run: `dotnet build FloatingIsland.sln -v q`
Expected: `Build succeeded.` with 0 errors.

- [ ] **Step 3: Commit**

```powershell
git add src/FloatingIsland.App/Views/Tabs/
git commit -m "style(tabs): align concentric 12px card radii, 16px outer frame padding, and Inter 400/500/600 weights"
```

---

### Task 7: Settings UI & Live Preview Sync

**Files:**
- Modify: `src/FloatingIsland.App/ViewModels/SettingsViewModel.cs`
- Modify: `src/FloatingIsland.App/Views/SettingsWindow.xaml`

**Interfaces:**
- Consumes: `AppSettings.ShowClockDateOnPill` (Task 1), `DesignTokens.xaml` (Task 2).
- Produces: Settings toggle for clock date on pill, updated `36px` Live Preview matching actual island proportions, `IslandScale` slider removed (JSON property preserved).

- [ ] **Step 1: Update `src/FloatingIsland.App/ViewModels/SettingsViewModel.cs`**

- Add `[ObservableProperty] private bool _showClockDateOnPill;`, load/save in `LoadFromSettings()` / `ApplyVisualLive()`, trigger `ApplyVisualLive()` in `OnShowClockDateOnPillChanged`.
- Remove unused `IslandScale` UI bindings/slider updates (do NOT touch `AppSettings.IslandScale`).

- [ ] **Step 2: Update `src/FloatingIsland.App/Views/SettingsWindow.xaml`**

- Update **Live Preview Card**: remove `ScaleTransform` bound to `IslandScale`; render exact `36px` pill (`CornerRadius="18"`, `BorderBrush="#14FFFFFF"`, `Margin="16,0"`, `24 × 24` album art `CornerRadius="6"`, `13 Semibold` / `12 Regular` text, `24 × 14` `SpectrumBars`).
- Remove the `Kích thước vỏ thu gọn` (`IslandScale`) slider row and its separator.
- Update copy-toast caption from `~1.8s` to `~2.5s`.
- Add toggle row **"Hiển thị ngày cạnh giờ"** (`ShowClockDateOnPill`) right under `Hiển thị giây trên đồng hồ`.

- [ ] **Step 3: Build solution and run full test suite**

Run: `dotnet build FloatingIsland.sln -v q; if ($LASTEXITCODE -eq 0) { dotnet test FloatingIsland.sln --no-build -v q }`
Expected: `Build succeeded.` and all tests PASS.

- [ ] **Step 4: Commit**

```powershell
git add src/FloatingIsland.App/ViewModels/SettingsViewModel.cs src/FloatingIsland.App/Views/SettingsWindow.xaml
git commit -m "feat(settings): add ShowClockDateOnPill toggle, sync 36px preview, remove IslandScale slider"
```

---

### Task 8: Final Verification, Release Build & Vietnamese Diacritic Gate

**Files:**
- Modify (only if visual check fails): `src/FloatingIsland.App/Assets/Fonts/` + `src/FloatingIsland.App/Theme/DesignTokens.xaml`

- [ ] **Step 1: Clean Release build & full test run**

Run: `dotnet build FloatingIsland.sln -c Release -v q; if ($LASTEXITCODE -eq 0) { dotnet test FloatingIsland.sln -v q }`
Expected: `Build succeeded.` with 0 errors and all tests PASS.

- [ ] **Step 2: Visual & behavioral checklist**

Launch `src\FloatingIsland.App\bin\Release\net8.0-windows10.0.19041.0\FloatingIsland.exe` and verify:
- UltraThin idle (`96×24`, no dot) & playing (`120×24`, spectrum only, no dot).
- Clock (`132×36`, no green dot, static `:`) & Clock + Date (`196×36`, date 60% left + `10px` gap + time 95% right).
- Media (`264–320×36`), Toast (`200–340×36`, auto-returns to Media after `2.5s`), AI Working (`168–220×36`), Sending (`220–300×44`, 2 rows + 4px progress bar).
- DropToSend: 0–1 peer (`360×120`, 2 dashed tiles); 0-peer drop on `LocalSend` stages to `FileTray` + `2.5s` toast; 2+ peers expands cleanly.
- IncomingApproval: file (`380×96`), text (`380×156`), transferring (`380×96` + 4px bar), completed (`380×96` + `×` + `8s` auto-dismiss); dismissing while hovering does NOT pop open `Expanded` until cursor exits & re-enters.
- Expanded (`620×H`, concentric `28/16/12`), all tab icons stay fixed (`BtnNow` keeps icon visible).
- Game Mode (`Hidden`): zero visuals & top `220×3` strip disabled.
- **Vietnamese stacked diacritics check:** inspect `Ệ`, `Ứ`, `Ẫ`, `Ộ`, `ế`, `ừ`, `ẩ`, `ộ` at `11px`, `12px`, `13px` across `100% / 125% / 150%` DPI. If clipping or muddy rendering occurs on `Inter`, add `Be Vietnam Pro` (400/500/600) to `Assets/Fonts/` and switch `AppFontFamily`.

- [ ] **Step 3: Commit (only if font fallback was applied)**

```powershell
git add src/FloatingIsland.App/Assets/Fonts/ src/FloatingIsland.App/Theme/DesignTokens.xaml
git commit -m "style(font): switch to Be Vietnam Pro for cleaner stacked Vietnamese diacritics"
```
