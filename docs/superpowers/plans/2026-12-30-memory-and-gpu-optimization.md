# Memory & GPU Optimization (Phương án A) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Cut Task Manager `Working Set - Private` and Intel iGPU shared memory for `LiquidGlass` active/music (`~75–95 MB`) and paused/hidden (`~55–70 MB`) while preserving `Obsidian` (`~35–55 MB`), 100% pixel fidelity of `am-lyrics`, and 120–165 Hz spring smoothness.

**Architecture:** Four independent optimization pillars across `FloatingIsland.Core`, `FloatingIsland.Platform`, and `FloatingIsland.App`: (1) replace per-word `PushOpacityMask` in `LyricsCanvas` and `PillLyricStrip` with cached `GlyphRun[]` + direct `LinearGradientBrush` foreground + 256-entry alpha LUT and lazy/15s auto-released layout cache; (2) add a 2-tier `Expanded`/`Tight` GPU cache policy with 5s shrink hysteresis plus `SuspendCaptureForPause()` (wired to `Pause()`, `PowerModes.Suspend`, `SessionSwitchReason.SessionLock`) while keeping the 3-buffer DirectComposition swapchain alive; (3) apply a dedicated `16 MB` RAM-only cap in `ClipboardHistoryStore`; and (4) replace the one-shot 30s idle GC with a guarded 45s/5-min-cooldown compacting GC policy.

**Tech Stack:** C# / .NET 8, WPF (`DrawingContext`, `GlyphRun`, `DrawingGroup`, `DispatcherTimer`), Direct3D 11 / DXGI / DirectComposition via Vortice, xUnit.

**Spec:** [docs/superpowers/specs/2026-12-30-memory-and-gpu-optimization-design.md](file:///G:/FloatingIsland/docs/superpowers/specs/2026-12-30-memory-and-gpu-optimization-design.md)

## Global Constraints

- Keep DirectComposition swapchain intact (`SwapChainBufferCount = 3`); never resize swapchain during idle (Phương án B was rejected).
- Preserve 100% visual fidelity of `am-lyrics` soft-edge horizontal gradient wipe, Vietnamese diacritics, ClearType sharpness, 6-bar Apple Music waveform, and 120–165 Hz LiquidGlass spring morphing.
- Zero new Settings toggles and zero changes to `settings.json` schema.
- Never call `EmptyWorkingSet`.
- Never reallocate GPU textures per frame during spring morphs (strictly 2 discrete cache tiers + hysteresis).
- Never run blocking compacting GC during animation, recording, hover, drag, flyout, or expanded state.
- Never write clipboard images to disk when `ClipboardPersistToDisk == false`.
- Keep `Hold-to-Hide` (holding `Z`) opacity-only — never call `SuspendCaptureForPause()` on `Z`.
- Never kill a running `FloatingIsland.exe` process without asking the user first.
- Final release delivery must run `powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version 2.4.1` (per `AGENTS.md`).

## Review Focus

1. **Static desktop when the 5s `Expanded → Tight` shrink fires:** `DxgiDuplicationBackdropSource.AcquireFrame` returns `WAIT_TIMEOUT` with the old full-canvas `_cachedFrameTex` and `HasIntersectingDirtyRect = false`. Without explicit `CompactCacheRegion` + allowing the shrink frame to execute even when the desktop is static, `_cachedFrameTex` and `_blurHalfA/B/Quarter` would stay full-canvas until the next desktop repaint. *(Pinned by Task 4 tests.)*
2. **Multi-token `TranslateTransform` aliasing in WPF `DrawingContext`:** Reusing a single mutated `TranslateTransform` across multiple `dc.PushTransform` calls in one `OnRender` pass corrupts every earlier token's drawn coordinates. Every drawn token must push a fresh/frozen `TranslateTransform(drawX, drawY)`. *(Pinned by Task 1 test.)*
3. **Color emoji / non-plain `GlyphRun` fallback in `LyricGlyphRunHelper`:** Tokens with non-plain leaf drawings (color emoji, geometry, or transformed/clipped nested `DrawingGroup`) must fall back cleanly to retaining `FormattedText` without throwing, dropping glyphs, or invoking `PushOpacityMask`. *(Pinned by Task 1 test.)*
4. **Re-activating `LyricsCanvas` before the 15s release timer fires (or calling `ResetForNewTrack` / `Unloaded` while pending):** Pending release timer must cancel immediately so stale ticks never wipe freshly loaded or active lyrics. *(Pinned by Task 2 tests.)*
5. **Repeated `Pause()` / `PowerModes.Suspend` / `SessionSwitchReason.SessionLock` followed by `Resume()`:** `SuspendCaptureForPause()` must be idempotent (no duplicate `TrimGraphicsMemory()`), must keep `IsActive == true`, and normal post-pause capture recreation must not increment `_recovery` failure counters. *(Pinned by Task 4 tests.)*

---

### Task 1: `LyricWipeBrushHelper` Direct Foreground Brush & `LyricGlyphRunHelper`

**Files:**
- Create: `src/FloatingIsland.App/Controls/LyricGlyphRunHelper.cs`
- Modify: `src/FloatingIsland.App/Controls/LyricWipeBrushHelper.cs:1-36`
- Test: `src/FloatingIsland.Tests/Media/LyricGlyphRunAndWipeBrushTests.cs`

**Interfaces:**
- Consumes: none.
- Produces:
  - `LyricWipeBrushHelper.CreateFrozenWipeBrush(double litEdgeDip, double dimEdgeDip, double sungOpacity, double unsungOpacity) -> LinearGradientBrush?` (keep `CreateFrozenWipeMask` temporarily until Task 2 migrates callers)
  - `internal readonly record struct LyricTokenVisual(GlyphRun[]? GlyphRuns, FormattedText? FallbackText)`
  - `LyricGlyphRunHelper.GetFrozenWhiteAlphaBrush(double opacity) -> SolidColorBrush` (256-entry pre-frozen LUT, clamped `[0, 1]`)
  - `LyricGlyphRunHelper.Extract(FormattedText formattedText) -> LyricTokenVisual`
  - `LyricGlyphRunHelper.DrawToken(DrawingContext dc, in LyricTokenVisual visual, double drawX, double drawY, double opacity) -> void`
  - `LyricGlyphRunHelper.DrawWipingToken(DrawingContext dc, in LyricTokenVisual visual, double drawX, double drawY, double litEdgeDip, double dimEdgeDip, double sungOpacity, double unsungOpacity, double fallbackOpacity) -> void`

- [ ] **Step 1: Write failing STA tests in `src/FloatingIsland.Tests/Media/LyricGlyphRunAndWipeBrushTests.cs`**

Use `[StaFact]` (or run on an STA thread helper matching existing WPF tests in `FloatingIsland.Tests`):
- `CreateFrozenWipeBrush_ValidInputs_ReturnsFrozenLocalGradientWithPremultipliedStops`: assert `IsFrozen == true`, `MappingMode == BrushMappingMode.Absolute`, `StartPoint == new Point(litEdgeDip, 0)`, `EndPoint == new Point(dimEdgeDip, 0)`, stop 0 is `Color.FromArgb(expectedSung, 255, 255, 255)` at offset `0.0`, stop 1 is `Color.FromArgb(expectedUnsung, 255, 255, 255)` at offset `1.0`.
- `CreateFrozenWipeBrush_InvalidOrNarrowEdge_ReturnsNull`: assert `null` for `NaN`, `Infinity`, and `dimEdgeDip - litEdgeDip < 0.5`.
- `GetFrozenWhiteAlphaBrush_Covers256EntriesAndReusesFrozenInstances`: iterate `0..255`, assert `brush.IsFrozen`, `brush.Color == Color.FromArgb((byte)i, 255, 255, 255)`, `ReferenceEquals` across repeated lookups, and clamping for `-0.5` (`A == 0`) / `1.5` (`A == 255`).
- `Extract_VietnameseDiacritics_ReturnsGlyphRunsAndDropsFormattedText`: create `FormattedText("Người ơi đừng khóc", ..., Brushes.White, 1.0)`, assert `visual.GlyphRuns is { Length: > 0 }` and `visual.FallbackText is null`.
- `Extract_NonDefaultForegroundBrush_FallsBackToFormattedText`: create `FormattedText` with `Brushes.Red`, assert `visual.GlyphRuns is null` and `ReferenceEquals(visual.FallbackText, ft)`.
- `Extract_NonPlainDrawingGroup_FallsBackToFormattedText`: test internal `TryExtractPlainGlyphRuns(DrawingGroup group, out GlyphRun[]? runs)` with a `DrawingGroup` containing a `GeometryDrawing` or non-identity `Transform`, assert returns `false` and `runs is null`.
- `DrawTokenAndDrawWipingToken_MultipleTokens_UseDistinctTransformsAndZeroOpacityMasks`: draw two tokens at `(10, 4)` and `(45, 18)` (one via `DrawToken`, one via `DrawWipingToken`) into a `DrawingVisual`, walk `visual.Drawing` recursively, assert zero nodes have `OpacityMask != null`, assert two distinct `TranslateTransform` offsets `(10, 4)` and `(45, 18)` exist (no aliasing), and wiping node uses a `LinearGradientBrush` foreground.

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --filter "FullyQualifiedName~LyricGlyphRunAndWipeBrushTests" --nologo --verbosity minimal`
Expected: FAIL (missing `LyricGlyphRunHelper` and `CreateFrozenWipeBrush`).

- [ ] **Step 3: Implement `CreateFrozenWipeBrush` in `src/FloatingIsland.App/Controls/LyricWipeBrushHelper.cs`**

Add `public static LinearGradientBrush? CreateFrozenWipeBrush(double litEdgeDip, double dimEdgeDip, double sungOpacity, double unsungOpacity)` checking `double.IsFinite` on all 4 inputs and `dimEdgeDip - litEdgeDip >= 0.5`. Build a frozen `LinearGradientBrush` with `MappingMode = BrushMappingMode.Absolute`, `StartPoint = new Point(litEdgeDip, 0.0)`, `EndPoint = new Point(dimEdgeDip, 0.0)`, stop 0 `Color.FromArgb(sungAlpha, 255, 255, 255)`, stop 1 `Color.FromArgb(unsungAlpha, 255, 255, 255)` (both clamped `[0, 1]` -> `[0, 255]`).

- [ ] **Step 4: Implement `src/FloatingIsland.App/Controls/LyricGlyphRunHelper.cs`**

- Pre-build `private static readonly SolidColorBrush[] WhiteAlphaBrushes = BuildWhiteAlphaLut();` (256 frozen white brushes).
- `GetFrozenWhiteAlphaBrush(double opacity)` clamps `[0, 1]` and indexes `(byte)Math.Clamp((int)Math.Round(opacity * 255.0), 0, 255)`.
- `Extract(FormattedText formattedText)`: draw at `(0, 0)` into a `DrawingGroup`, call `TryExtractPlainGlyphRuns(group, out var runs)`. Recursively walk nested `DrawingGroup` only when `Transform is null || Transform.Value.IsIdentity`, `ClipGeometry is null`, `OpacityMask is null`, `BitmapEffect is null`, `Math.Abs(Opacity - 1.0) < 0.0001`. Accept each `GlyphRunDrawing` only when `GlyphRun is not null` and `ForegroundBrush is SolidColorBrush scb && scb.Color == Colors.White`. If accepted and `runs.Length > 0`, return `new LyricTokenVisual(runs, null)`; otherwise return `new LyricTokenVisual(null, formattedText)`.
- `DrawToken` / `DrawWipingToken`: for `GlyphRuns`, push a **fresh frozen** `TranslateTransform(drawX, drawY)` (never reuse a mutable transform), draw each `GlyphRun` with either the LUT brush or `LyricWipeBrushHelper.CreateFrozenWipeBrush(...)`, and pop. For `FallbackText` or null wipe brush, fall back to `DrawToken` with `fallbackOpacity` (zero `PushOpacityMask`).

- [ ] **Step 5: Run tests to verify they pass**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --filter "FullyQualifiedName~LyricGlyphRunAndWipeBrushTests" --nologo --verbosity minimal`
Expected: PASS.

- [ ] **Step 6: Commit**

```bash
git add src/FloatingIsland.App/Controls/LyricGlyphRunHelper.cs src/FloatingIsland.App/Controls/LyricWipeBrushHelper.cs src/FloatingIsland.Tests/Media/LyricGlyphRunAndWipeBrushTests.cs
git commit -m "perf(lyrics): add GlyphRun extractor, alpha LUT, and direct foreground wipe brush"
```

---

### Task 2: Migrate `LyricsCanvas` & `PillLyricStrip` + Lazy Layout & 15s Cache Release

**Files:**
- Modify: `src/FloatingIsland.App/Controls/LyricsCanvas.cs`
- Modify: `src/FloatingIsland.App/Controls/PillLyricStrip.cs`
- Modify: `src/FloatingIsland.App/Controls/LyricWipeBrushHelper.cs` (remove unused `CreateFrozenWipeMask`)
- Test: `src/FloatingIsland.Tests/Media/LyricsCanvasLifecycleTests.cs`

**Interfaces:**
- Consumes: `LyricTokenVisual`, `LyricGlyphRunHelper.*`, `LyricWipeBrushHelper.CreateFrozenWipeBrush` (from Task 1).
- Produces:
  - `LyricsCanvas.CacheReleased` (`public event Action? CacheReleased;`)
  - `LyricsCanvas.InactiveCacheReleaseDelay` (`internal static readonly TimeSpan InactiveCacheReleaseDelay = TimeSpan.FromSeconds(15);`)
  - `LyricsCanvas.CachedBlockCount` (`internal int`)
  - `LyricsCanvas.IsLayoutDirty` (`internal bool`)
  - `LyricsCanvas.IsCacheReleaseTimerRunning` (`internal bool`)
  - `LyricsCanvas.TriggerInactiveCacheReleaseForTests()` (`internal void`)
  - `LyricsCanvas.RenderForTests(DrawingContext dc)` (`internal void`)
  - `PillLyricStrip.RenderForTests(DrawingContext dc)` (`internal void`)

- [ ] **Step 1: Write failing tests in `src/FloatingIsland.Tests/Media/LyricsCanvasLifecycleTests.cs`**

- `LyricsCanvas_SetLinesWhileInactive_DefersLayoutUntilActive`: set `IsVisuallyActive = false`, set `Lines` to 3 timed lines, measure/arrange `(260, 200)`. Assert `CachedBlockCount == 0` and `IsLayoutDirty == true`. Set `IsVisuallyActive = true`, assert `CachedBlockCount == 3` and `IsLayoutDirty == false`.
- `LyricsCanvas_ReactivateBeforeReleaseTimer_CancelsTimerAndPreservesCache`: with blocks built, set `IsVisuallyActive = false`, assert `IsCacheReleaseTimerRunning == true`. Set `IsVisuallyActive = true` before expiry, assert `IsCacheReleaseTimerRunning == false` and `CachedBlockCount == 3`. Call `TriggerInactiveCacheReleaseForTests()`, assert cache is NOT wiped while active.
- `LyricsCanvas_InactiveCacheRelease_ClearsBlocksAndRaisesCacheReleased`: build blocks, set `IsVisuallyActive = false`, call `TriggerInactiveCacheReleaseForTests()`. Assert `CachedBlockCount == 0`, `IsLayoutDirty == true`, `cacheReleasedCount == 1`. Set `IsVisuallyActive = true`, assert `CachedBlockCount == 3` and `IsLayoutDirty == false`.
- `LyricsCanvas_ResetForNewTrack_StopsPendingReleaseTimer`: build blocks, set `IsVisuallyActive = false` (starts timer), call `ResetForNewTrack()`. Assert `IsCacheReleaseTimerRunning == false` and `CachedBlockCount == 0`.
- `LyricsCanvas_ActiveWipeRender_EmitsZeroOpacityMaskNodes`: set word-synced line, activate at mid-word timestamp, call `RenderForTests(dc)` on a `DrawingVisual`, walk drawing tree, assert zero nodes have `OpacityMask != null`.
- `PillLyricStrip_NonOverflowingActiveWipeRender_EmitsZeroOpacityMaskNodes`: set short word-synced line fitting inside `(220, 24)`, activate at mid-word timestamp, call `RenderForTests(dc)` on a `DrawingVisual`, assert zero nodes have `OpacityMask != null`.

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --filter "FullyQualifiedName~LyricsCanvasLifecycleTests" --nologo --verbosity minimal`
Expected: FAIL (missing lifecycle properties/methods).

- [ ] **Step 3: Migrate `LyricsCanvas.cs` and add lazy layout + 15s release timer**

- Replace `FormattedText FormattedText` in `WordToken` with `LyricTokenVisual Visual` created via `LyricGlyphRunHelper.Extract(ft)` immediately after computing `wordW` and `ft.Height` (in `BuildEstimatedWordTokens`, `BuildWordTokens`, and `BuildStaticWrappedTokens`).
- In `OnRender`, draw `Sung` / `Unsung` / non-active / secondary tokens with `LyricGlyphRunHelper.DrawToken(dc, in tok.Visual, tok.X, localY + liftY, alpha)` and wiping tokens with `LyricGlyphRunHelper.DrawWipingToken(dc, in tok.Visual, tok.X, localY + liftY, wipe.LitEdgeDip, wipe.DimEdgeDip, outerAlpha, unsungFloor * outerAlpha, fallbackAlpha)`. Remove `PushOpacityMask` and per-word `PushOpacity`.
- Add `_layoutDirty` and `_cacheReleaseTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = InactiveCacheReleaseDelay }`:
  - `OnLinesPropertyChanged` / `OnVisualPropertyChanged`: if `!IsVisuallyActive`, call `ClearCachedLayout(markDirty: true)` instead of `RebuildLayout()`.
  - `OnLifecyclePropertyChanged`: when `IsVisuallyActive` becomes `true`, stop `_cacheReleaseTimer`; if `_layoutDirty || (_blocks.Count == 0 && Lines is { Count: > 0 })`, call `RebuildLayout()`. When `IsVisuallyActive` becomes `false`, if `_blocks.Count > 0`, start `_cacheReleaseTimer`.
  - `_cacheReleaseTimer.Tick` and `TriggerInactiveCacheReleaseForTests()`: stop timer; if `IsVisuallyActive`, return; call `ClearCachedLayout(markDirty: true)` and invoke `CacheReleased?.Invoke()`.
  - Stop `_cacheReleaseTimer` in `Unloaded` and `ResetForNewTrack()`.
- Update `LyricsCanvas` doc comment to reflect `GlyphRun` rendering.

- [ ] **Step 4: Migrate `PillLyricStrip.cs` and remove `CreateFrozenWipeMask`**

- Replace `FormattedText Ft` in `PillWordToken` with `LyricTokenVisual Visual` via `LyricGlyphRunHelper.Extract(ft)` right after measuring width and height in `RebuildLayout`.
- In `DrawLine`, keep the single outer edge-fade `PushOpacityMask` when `(fadeLeft || fadeRight)` is true; remove the nested per-word `PushOpacityMask` and inner `PushOpacity`. Fold `opacityMultiplier` directly into `sungOpacity` / `unsungOpacity` / `fallbackOpacity` passed to `LyricGlyphRunHelper.DrawToken` and `DrawWipingToken`.
- Remove unused `CreateFrozenWipeMask` from `src/FloatingIsland.App/Controls/LyricWipeBrushHelper.cs` and confirm no remaining references via grep.

- [ ] **Step 5: Run tests to verify they pass**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --filter "FullyQualifiedName~LyricsCanvasLifecycleTests|FullyQualifiedName~LyricGlyphRunAndWipeBrushTests|FullyQualifiedName~LyricWordWipeMathTests|FullyQualifiedName~PillLyricMathTests" --nologo --verbosity minimal`
Expected: PASS.

- [ ] **Step 6: Commit**

```bash
git add src/FloatingIsland.App/Controls/LyricsCanvas.cs src/FloatingIsland.App/Controls/PillLyricStrip.cs src/FloatingIsland.App/Controls/LyricWipeBrushHelper.cs src/FloatingIsland.Tests/Media/LyricsCanvasLifecycleTests.cs
git commit -m "perf(lyrics): remove per-word PushOpacityMask and add lazy 15s cache release"
```

---

### Task 3: `LiquidGlassCacheTierPolicy` (2-Tier Hysteresis Policy)

**Files:**
- Create: `src/FloatingIsland.Core/Theme/LiquidGlassCacheTierPolicy.cs`
- Test: `src/FloatingIsland.Tests/Theme/LiquidGlassCacheTierPolicyTests.cs`

**Interfaces:**
- Consumes: none.
- Produces:
  - `public enum LiquidGlassCacheTier { Expanded, Tight }`
  - `public sealed class LiquidGlassCacheTierPolicy`
    - `public static readonly TimeSpan DefaultShrinkDelay = TimeSpan.FromSeconds(5);`
    - `public LiquidGlassCacheTierPolicy(TimeSpan? shrinkDelay = null)`
    - `public LiquidGlassCacheTier CurrentTier { get; }`
    - `public LiquidGlassCacheTier Evaluate(bool useTightCollapsedCache, TimeSpan now, out bool transitionedToTight)`
    - `public void Reset()`

- [ ] **Step 1: Write failing tests in `src/FloatingIsland.Tests/Theme/LiquidGlassCacheTierPolicyTests.cs`**

- `StartsExpanded_AndWaitsFull5SecondsBeforeShrinkingToTight`: assert initial `Expanded`; at `0ms` and `4999ms` with `useTightCollapsedCache: true`, returns `Expanded` and `transitionedToTight == false`; at `5000ms`, returns `Tight` and `transitionedToTight == true`; at `6000ms`, returns `Tight` and `transitionedToTight == false`.
- `PromoteToExpanded_IsImmediate`: after shrinking to `Tight`, a single call with `useTightCollapsedCache: false` returns `Expanded` immediately with `transitionedToTight == false`.
- `InterruptionBefore5Seconds_ResetsHysteresisTimer`: `true` at `0s`, `true` at `4s`, `false` at `4.5s`, `true` at `5s` (must stay `Expanded`), `true` at `9.999s` (must stay `Expanded`), `true` at `10s` (transitions `Tight`).
- `Reset_RestoresExpandedAndClearsTimer`: after shrinking to `Tight`, `Reset()` sets `CurrentTier == Expanded` and requires a fresh 5s window.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --filter "FullyQualifiedName~LiquidGlassCacheTierPolicyTests" --nologo --verbosity minimal`
Expected: FAIL (type not found).

- [ ] **Step 3: Implement `src/FloatingIsland.Core/Theme/LiquidGlassCacheTierPolicy.cs`**

Implement the exact hysteresis state machine: if `!useTightCollapsedCache`, clear `_tightRequestedSince`, set `CurrentTier = Expanded`, `transitionedToTight = false`. If `useTightCollapsedCache` and already `Tight`, return `Tight` with `transitionedToTight = false`. Otherwise latch `_tightRequestedSince ??= now`; if `now - _tightRequestedSince.Value >= _shrinkDelay`, set `CurrentTier = Tight` and `transitionedToTight = true`.

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --filter "FullyQualifiedName~LiquidGlassCacheTierPolicyTests" --nologo --verbosity minimal`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/FloatingIsland.Core/Theme/LiquidGlassCacheTierPolicy.cs src/FloatingIsland.Tests/Theme/LiquidGlassCacheTierPolicyTests.cs
git commit -m "feat(core): add LiquidGlassCacheTierPolicy with 5s shrink hysteresis"
```

---

### Task 4: `LiquidGlassRenderer` 2-Tier Shrink & Pause Capture Suspension + Power/Lock Hooks

**Files:**
- Modify: `src/FloatingIsland.Platform/LiquidGlass/LiquidGlassFrameParams.cs`
- Modify: `src/FloatingIsland.Platform/LiquidGlass/IBackdropCaptureSource.cs`
- Modify: `src/FloatingIsland.Platform/LiquidGlass/DxgiDuplicationBackdropSource.cs`
- Modify: `src/FloatingIsland.Platform/LiquidGlass/LiquidGlassRenderer.cs`
- Modify: `src/FloatingIsland.App/Services/LiquidGlassHostController.cs`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml.cs`
- Test: `src/FloatingIsland.Tests/Platform/LiquidGlassCacheTierAndPauseTests.cs`
- Modify: `src/FloatingIsland.Tests/UI/AdaptiveTimersTests.cs`

**Interfaces:**
- Consumes: `LiquidGlassCacheTier`, `LiquidGlassCacheTierPolicy` (from Task 3).
- Produces:
  - `LiquidGlassFrameInput.UseTightCollapsedCache` (`public bool UseTightCollapsedCache { get; init; }`)
  - `IBackdropCaptureSource.CompactCacheRegion(RectPx targetRegionLocalPx) -> bool` (default interface method returning `false`)
  - `LiquidGlassRenderer.IsCaptureSuspended` (`public bool IsCaptureSuspended { get; private set; }`)
  - `LiquidGlassRenderer.SuspendCaptureForPause() -> bool`
  - `LiquidGlassRenderer.ShouldReallocateBlurTargets(int reqHalfW, int reqHalfH, int reqQW, int reqQH, int allocHalfW, int allocHalfH, int allocQW, int allocQH, bool allowShrink) -> bool` (internal static helper)
  - `LiquidGlassRenderer.ComputeEffectiveCacheRegion(LiquidGlassCacheTier tier, RectPx roiLocalPx, RectPx fullCanvasCacheLocalPx) -> RectPx` (internal static helper)
  - `LiquidGlassHostController.ShouldPauseForPowerMode(PowerModes mode) -> bool` (internal static)
  - `LiquidGlassHostController.ShouldPauseForSessionSwitch(SessionSwitchReason reason) -> bool` (internal static)
  - `NotchWindow.ShouldUseTightLiquidGlassCache(NotchVisualState state, bool isAnimating, bool isSatExiting, bool isPendingSatelliteReveal, bool isPointerInside) -> bool` (internal static)

- [ ] **Step 1: Write failing tests in `src/FloatingIsland.Tests/Platform/LiquidGlassCacheTierAndPauseTests.cs` and extend `AdaptiveTimersTests.cs`**

- `ShouldUseTightLiquidGlassCache_OnlyTrueForSettledCollapsedStates`: verify `true` for `FullPill`, `UltraThinStrip`, `AutoHidden` when all 4 bools are `false`; `false` for `Expanded`, `DropToSend`, `IncomingApproval`, `QrShare`, `CaptureResult`, `Hidden`, or when any of `isAnimating`, `isSatExiting`, `isPendingSatelliteReveal`, `isPointerInside` is `true`.
- `ComputeEffectiveCacheRegion_ReturnsTightRoiOnlyInTightTier`: verify `Expanded` returns `fullCanvasCacheLocalPx`; `Tight` returns `roiLocalPx`.
- `ShouldReallocateBlurTargets_RespectsAllowShrinkFlag`: when requested dimensions are smaller than allocated, returns `false` when `allowShrink == false` and `true` when `allowShrink == true`; when requested dimensions equal allocated, returns `false` even when `allowShrink == true`; when larger, returns `true`.
- `SuspendCaptureForPause_IsIdempotentAndDoesNotDeactivate`: verify on an uninitialized/suspended renderer that `SuspendCaptureForPause()` returns `false` without throwing and leaves `IsCaptureSuspended` consistent (and add pure `PauseResumeState` / `TrimCycleState` test verifying `OnPause` skips duplicate trim when `suspendPerformedTrim == true`).
- `ShouldPauseForPowerMode_And_SessionSwitch`: verify `PowerModes.Suspend` -> `true`, `PowerModes.Resume` -> `false`, `PowerModes.StatusChange` -> `false`; `SessionSwitchReason.SessionLock` -> `true`, `SessionSwitchReason.SessionUnlock` -> `false`.
- `TrimCycleState_PauseAfterSuspendTrim_DoesNotDoubleTrim`: verify when `Pause()` calls `SuspendCaptureForPause()` and passes `alreadyTrimmed: true` to `_trimState.MarkTrimmed(now)`, a subsequent pause without rendering does not trim again.

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --filter "FullyQualifiedName~LiquidGlassCacheTierAndPauseTests|FullyQualifiedName~AdaptiveTimersTests" --nologo --verbosity minimal`
Expected: FAIL (missing helpers/members).

- [ ] **Step 3: Implement `LiquidGlassFrameParams.cs`, `IBackdropCaptureSource.cs`, and `DxgiDuplicationBackdropSource.cs`**

- Add `public bool UseTightCollapsedCache { get; init; }` to `LiquidGlassFrameInput`.
- Add `bool CompactCacheRegion(RectPx targetRegionLocalPx) => false;` to `IBackdropCaptureSource`.
- Implement `CompactCacheRegion` in `DxgiDuplicationBackdropSource`: if `_disposed || _cachedFrameTex is null`, return `false`. Clamp `targetRegionLocalPx` inside `_cachedRegionLocalPx`. If target area is strictly smaller than current texture dimensions (`target.Width < cur.Width || target.Height < cur.Height`) and valid (`>= 4×4`), allocate a tight `Texture2D`, copy via `CopySubresourceRegion` from `_cachedFrameTex` using offset `(target.Left - _cachedRegionLocalPx.Left, target.Top - _cachedRegionLocalPx.Top)`, swap `_cachedFrameTex`, dispose the old texture, update `_cachedRegionLocalPx = target`, increment `_textureGeneration++`, and return `true`. (Handles static desktop `WAIT_TIMEOUT` shrink cleanly!)

- [ ] **Step 4: Implement 2-tier cache + `SuspendCaptureForPause()` in `LiquidGlassRenderer.cs`**

- Add `private readonly LiquidGlassCacheTierPolicy _cacheTierPolicy = new();`, `private readonly Stopwatch _tierClock = Stopwatch.StartNew();`, and `private bool _isCaptureSuspended;`. Expose `public bool IsCaptureSuspended => _isCaptureSuspended;`.
- Reset `_cacheTierPolicy.Reset()` in `Initialize(...)` and `DisposeResources()`.
- In `RenderFrame`:
  - First handle `if (_isCaptureSuspended)`: clear `_isCaptureSuspended = false` and rebuild capture via `RebuildCaptureForResume()` (calls `BackdropCaptureFactory.Create(...)` **without** calling `_recovery.RecordRebuildAttempt`, only calling `Fail(...)` / fallback if creation genuinely fails).
  - Evaluate `var tier = _cacheTierPolicy.Evaluate(input.UseTightCollapsedCache, _tierClock.Elapsed, out bool transitionedToTight);`.
  - Compute `maxCacheRegionLocalPx = ComputeEffectiveCacheRegion(tier, roiLocalPx, fullCanvasCacheLocalPx);`.
  - When `transitionedToTight`: call `_capture?.CompactCacheRegion(maxCacheRegionLocalPx)`. Do **not** early-exit with `StaticUnchanged` when `transitionedToTight` is `true` so the shrink frame actually reallocates blur targets and trims even on a completely static desktop.
  - Pass `allowShrink: transitionedToTight` to `EnsureBlurTargets(halfW, halfH, qW, qH, allowShrink)`. Inside `EnsureBlurTargets`, when `allowShrink == true`, allocate exact `(reqHalfW, reqHalfH, reqQW, reqQH)` instead of `Math.Max(req, _alloc)`.
  - After successful `Present()` when `transitionedToTight`, call `TrimGraphicsMemory()`.
- Implement `public bool SuspendCaptureForPause()`:
  - If `_disposed || !IsActive || _isCaptureSuspended`, return `false`.
  - Call `ReplaceCapture(null); ReleaseBlurTargets(); _hasRenderedOnce = false; _lastLumaRoiLocalPx = RectPx.Empty; _cacheTierPolicy.Reset(); _isCaptureSuspended = true;`.
  - Call `return TrimGraphicsMemory();`.
  - Keep `_device`, `_context`, shaders, buffers, `_backdropWindow`, and `IsActive = true` untouched.

- [ ] **Step 5: Wire `LiquidGlassHostController.cs` and `NotchWindow.xaml.cs`**

- In `LiquidGlassHostController.Pause()`: call `bool suspended = _renderer?.SuspendCaptureForPause() == true;` (avoid calling `TrimGraphicsMemory()` a second time inside `_trimState.OnPause` when `suspended` is true; mark `_trimState.MarkTrimmed(now)` so cooldown tracks cleanly).
- In `OnPowerModeChanged`: if `ShouldPauseForPowerMode(e.Mode)`, dispatch `Pause()` (keep existing `PowerModes.Resume` -> `PowerResumed` untouched).
- In `OnSessionSwitch`: if `ShouldPauseForSessionSwitch(e.Reason)`, dispatch `Pause()` (keep existing `SessionSwitchReason.SessionUnlock` -> `PowerResumed` untouched).
- Do NOT add `RegisterPowerSettingNotification` for `GUID_CONSOLE_DISPLAY_STATE`.
- In `NotchWindow.BuildLiquidGlassFrameInput()`: set `UseTightCollapsedCache = ShouldUseTightLiquidGlassCache(_viewModel.VisualState, _animator.IsRunning, _satExiting, _pendingSatelliteReveal, _isPointerInsideForGlass)`. (Note: `Hold-to-Hide` only lowers opacity and does NOT call `Pause()`.)

- [ ] **Step 6: Run tests to verify they pass**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --filter "FullyQualifiedName~LiquidGlass|FullyQualifiedName~AdaptiveTimersTests" --nologo --verbosity minimal`
Expected: PASS.

- [ ] **Step 7: Commit**

```bash
git add src/FloatingIsland.Platform/LiquidGlass/LiquidGlassFrameParams.cs src/FloatingIsland.Platform/LiquidGlass/IBackdropCaptureSource.cs src/FloatingIsland.Platform/LiquidGlass/DxgiDuplicationBackdropSource.cs src/FloatingIsland.Platform/LiquidGlass/LiquidGlassRenderer.cs src/FloatingIsland.App/Services/LiquidGlassHostController.cs src/FloatingIsland.App/Views/NotchWindow.xaml.cs src/FloatingIsland.Tests/Platform/LiquidGlassCacheTierAndPauseTests.cs src/FloatingIsland.Tests/UI/AdaptiveTimersTests.cs
git commit -m "perf(liquid-glass): add 2-tier collapsed cache and pause/suspend/lock capture release"
```

---

### Task 5: `ClipboardHistoryStore` Dedicated 16 MB RAM-Only Retention Cap

**Files:**
- Modify: `src/FloatingIsland.Core/Clipboard/ClipboardHistoryStore.cs` (`EnforceRetentionLocked`)
- Test: `src/FloatingIsland.Tests/Clipboard/ClipboardHistoryStoreTests.cs`

**Interfaces:**
- Consumes: none.
- Produces: `public const long DefaultRamOnlyMaxBytes = 16L * 1024L * 1024L;` on `ClipboardHistoryStore`.

- [ ] **Step 1: Write failing tests in `src/FloatingIsland.Tests/Clipboard/ClipboardHistoryStoreTests.cs`**

- `AddImage_RamOnly_Enforces16MbCapEvenWhenMaxDiskSizeIs50Mb`: set `ClipboardPersistToDisk = false`, `ClipboardMaxDiskSizeMb = 50`, `ClipboardMaxItems = 100`. Add four `5 MB` unpinned image byte arrays (total `20 MB`). Assert oldest entry is evicted so total stored bytes `<= ClipboardHistoryStore.DefaultRamOnlyMaxBytes` (`16 MB`), and zero files exist under `_storageRootDir`.
- `AddImage_RamOnly_RespectsSmallerConfiguredMaxAndPreservesPinned`: with `ClipboardMaxDiskSizeMb = 8`, add three `4 MB` entries (pinning the oldest), assert unpinned oldest is evicted while pinned entry stays, total `<= 8 MB`.
- `AddImage_PersistToDisk_StillAllowsUpToConfigured50Mb`: with `ClipboardPersistToDisk = true`, `ClipboardMaxDiskSizeMb = 50`, add four `5 MB` entries (`20 MB`), assert all 4 remain retained.

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --filter "FullyQualifiedName~ClipboardHistoryStoreTests" --nologo --verbosity minimal`
Expected: FAIL (`DefaultRamOnlyMaxBytes` missing and RAM-only retains all 20 MB).

- [ ] **Step 3: Implement `DefaultRamOnlyMaxBytes` cap in `ClipboardHistoryStore.EnforceRetentionLocked()`**

Add `public const long DefaultRamOnlyMaxBytes = 16L * 1024L * 1024L;` and replace the `maxBytes` calculation in `EnforceRetentionLocked()` with:
```csharp
long maxConfiguredBytes = Math.Max(1, _settings.ClipboardMaxDiskSizeMb) * 1024L * 1024L;
long maxBytes = _settings.ClipboardPersistToDisk
    ? maxConfiguredBytes
    : Math.Min(maxConfiguredBytes, DefaultRamOnlyMaxBytes);
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --filter "FullyQualifiedName~ClipboardHistoryStoreTests" --nologo --verbosity minimal`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/FloatingIsland.Core/Clipboard/ClipboardHistoryStore.cs src/FloatingIsland.Tests/Clipboard/ClipboardHistoryStoreTests.cs
git commit -m "perf(clipboard): enforce 16 MB RAM-only cap when disk persistence is off"
```

---

### Task 6: `IdleCompactingGcPolicy` & `NotchWindow` Guarded Idle Compacting GC + `LyricsCanvas.CacheReleased` Hook

**Files:**
- Create: `src/FloatingIsland.Core/Notch/IdleCompactingGcPolicy.cs`
- Modify: `src/FloatingIsland.App/Views/Tabs/NowTabView.xaml.cs`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml.cs`
- Test: `src/FloatingIsland.Tests/Notch/IdleCompactingGcPolicyTests.cs`
- Modify: `src/FloatingIsland.Tests/UI/LazyMemoryOptimizationTests.cs`

**Interfaces:**
- Consumes: `LyricsCanvas.CacheReleased` (from Task 2).
- Produces:
  - `public enum IdleGcAction { None, OptimizedNonCompacting, CompactingFull }`
  - `public static class IdleCompactingGcPolicy`
    - `public static readonly TimeSpan IdleQuietThreshold = TimeSpan.FromSeconds(45);`
    - `public const long HeapThresholdBytes = 25L * 1024L * 1024L;`
    - `public static readonly TimeSpan MinCompactingCooldown = TimeSpan.FromMinutes(5);`
    - `public static IdleGcAction Evaluate(bool isShuttingDown, bool isBusy, bool isRecording, TimeSpan quietDuration, long totalMemoryBytes, TimeSpan now, TimeSpan? lastCompactingGcElapsed)`
  - `NowTabView.LyricsCacheReleased` (`public event Action? LyricsCacheReleased;`)

- [ ] **Step 1: Write failing tests in `src/FloatingIsland.Tests/Notch/IdleCompactingGcPolicyTests.cs`**

- `Evaluate_ReturnsNone_WhenGuardBlocks`: test each of `isShuttingDown == true`, `isBusy == true`, `isRecording == true`, `quietDuration < 45s`, `totalMemoryBytes <= 25 MB` returns `IdleGcAction.None`.
- `Evaluate_FirstEligibleRun_ReturnsCompactingFull`: `lastCompactingGcElapsed == null`, all guards clear, `quietDuration == 45s`, `totalMemoryBytes == 25 MB + 1` -> `IdleGcAction.CompactingFull`.
- `Evaluate_Within5MinCooldown_ReturnsOptimizedNonCompacting`: `now - lastCompactingGcElapsed == 4m 59s` -> `IdleGcAction.OptimizedNonCompacting`.
- `Evaluate_AtOrAfter5MinCooldown_ReturnsCompactingFull`: `now - lastCompactingGcElapsed == 5m` -> `IdleGcAction.CompactingFull`.

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --filter "FullyQualifiedName~IdleCompactingGcPolicyTests" --nologo --verbosity minimal`
Expected: FAIL (type not found).

- [ ] **Step 3: Implement `src/FloatingIsland.Core/Notch/IdleCompactingGcPolicy.cs`**

Implement the exact guards and return `IdleGcAction.None`, `IdleGcAction.OptimizedNonCompacting`, or `IdleGcAction.CompactingFull`.

- [ ] **Step 4: Wire `NowTabView.LyricsCacheReleased` and `NotchWindow` 45s idle compacting GC**

- In `NowTabView.xaml.cs`: add `public event Action? LyricsCacheReleased;`, subscribe `LyricsCanvas.CacheReleased += OnLyricsCacheReleased;` in constructor, forward `LyricsCacheReleased?.Invoke();`.
- In `NotchWindow.xaml.cs`:
  - Track `_idleQuietSinceElapsed`, `_lastCompactingGcElapsed`, and `_wasMediaPlaying`.
  - When creating `_nowTabView` in `GetOrCreateTabView`, attach `v.LyricsCacheReleased += OnLyricsCacheReleased;` (detach in `OnClosed`).
  - On `LyricsCacheReleased` and when `NowTabViewModel.IsPlaying` transitions `true -> false`: if currently collapsed & `!IsBusyForBackgroundGc`, call `ScheduleIdleGcIfCollapsed(_viewModel.VisualState)`.
  - Update `CreateIdleGcTimer()` interval to `IdleCompactingGcPolicy.IdleQuietThreshold` (`45s`). On tick: stop timer, evaluate `IdleCompactingGcPolicy.Evaluate(isShuttingDown, IsBusyForBackgroundGc, _viewModel.CaptureTab?.IsRecordingActive == true, quietDuration, GC.GetTotalMemory(forceFullCollection: false), now, _lastCompactingGcElapsed)`:
    - `CompactingFull`: set `_lastCompactingGcElapsed = now;`, set `GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;`, call `GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);`.
    - `OptimizedNonCompacting`: call `GC.Collect(2, GCCollectionMode.Optimized, blocking: false);`.
    - `None`: do nothing (no retry loop).

- [ ] **Step 5: Run full test suite & verify build**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --nologo --verbosity minimal`
Expected: PASS (0 failures).

- [ ] **Step 6: Commit**

```bash
git add src/FloatingIsland.Core/Notch/IdleCompactingGcPolicy.cs src/FloatingIsland.App/Views/Tabs/NowTabView.xaml.cs src/FloatingIsland.App/Views/NotchWindow.xaml.cs src/FloatingIsland.Tests/Notch/IdleCompactingGcPolicyTests.cs src/FloatingIsland.Tests/UI/LazyMemoryOptimizationTests.cs
git commit -m "perf(gc): add guarded 45s idle compacting GC policy and lyrics release trigger"
```

---

### Final Verification & Release Build (After All Tasks Complete)

- Run full Release tests: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --nologo --verbosity minimal`.
- Run mandatory release build per `AGENTS.md`: `powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version 2.4.1`.
- Never kill the user's running `FloatingIsland.exe` without asking; provide clickable `file:///` links to `FloatingIsland-v2.4.1-Setup.exe`, portable `FloatingIsland.exe`, and `SHA256SUMS.txt`.
- Once the user runs the new build, measure before/after with `scripts/measure-footprint.ps1` across: `LiquidGlass` idle, `LiquidGlass` active music+lyrics, `LiquidGlass` paused/hidden, and `Obsidian` idle.
