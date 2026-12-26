# iOS Control Center Clear Liquid Glass Buttons (v2) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace dark navy opaque-ish button fills on `NotchWindow` with iPhone Control Center-inspired neutral-cool translucent white glass (~18–20% over dark/tracked surfaces, ~8–10% on standalone `LiquidGlass` controls), enforce strict Cách 1 activation with keyboard focus parity, cache frozen WPF resources in `GlassBorder`, and add a shared pure-spring `LiquidGlassSelectionTrack` sliding pill across all 3 selection bars.

**Architecture:** Pure spring math (`LiquidGlassSelectionMath`) and pure material/contrast math (`LiquidGlassButtonStyleMath`) live in `FloatingIsland.Core`. WPF controls (`GlassButtonChrome`, `GlassBorder`, `LiquidGlassSelectionTrack`, `ExpandingNavTabButton`) live in `FloatingIsland.App`, keeping `SettingsWindow` completely flat and providing seamless scope-off/High Contrast fallback.

**Tech Stack:** .NET 8 (`net8.0-windows10.0.19041.0`, `x64`), WPF, xUnit (with STA thread helper for WPF control tests), Inno Setup 6 (`scripts\build-release.ps1`).

**Spec:** `docs/superpowers/specs/2026-12-26-liquid-glass-buttons-v2-ios-control-center-design.md`

## Global Constraints

- Strictly scoped to `NotchWindow` (`SettingsWindow` stays 100% flat); reuses existing `LiquidGlassButtonsEnabled`.
- Zero outer drop shadow, zero heavy meniscus band (`SheenTop.A == 0`), zero inner dark stroke (`InnerDepthStroke.A == 0`), zero caustic band, zero 2–7% horizontal squash-and-stretch.
- Zero double-layered glass inside selection tracks (`NavActiveBgBrush` and individual `GlassBorder` chrome suppressed when `IsInsideSelectionTrack && IsScopeEnabled`).
- WCAG AA `>= 4.5:1` for `#FFFFFF` text (and `Card` `TextSecondary`, `Tinted` amber/red); `>= 7:1` for `Primary` dark ink `#0C0E14`.
- `ReduceTransparency` produces opaque frosted silver-slate (`#3A404D` → `#2F3440`); `HighContrast` disables glass and hides the sliding pill; `!SystemParameters.ClientAreaAnimation` snaps without spring animation.
- Never kill a running `FloatingIsland.exe` process; package release artifacts via `powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version 2.2.0`.

## Review Focus

1. **`ExpandingNavTabButton` dynamic width expansion during tab switch** — live `TransformToAncestor` bounds sampling per frame keeps the sliding pill locked onto the active button while its label expands/collapses.
2. **Dynamic item width change without selection change** (`Agent · Review` badge appearing, `Focus` dot toggling, `PanelScale`/DPI changes) — `LayoutUpdated` auto-retargets the spring to new bounds.
3. **`IsVisibleChanged` `false -> true` snap** (switching `Lyrics/Agent/Focus` ↔ `Agents/Focus` or reopening the Island) — snaps immediately to the active item instead of sliding from a stale position.
4. **Keyboard `Tab` focus parity on standalone controls** — standalone `Circle`, `Secondary`, `Subtle`, `Card` light up with clear glass on `IsKeyboardFocused || IsKeyboardFocusWithin` without showing a pointer-tracking spotlight.
5. **`LiquidGlass` worst-case `#6B6B6B` bright wallpaper contrast** — tracked `Tab`/`Segment` pills are evaluated over `#45474A` (`#6B6B6B` + `#660C1018` `NavTrackBgBrush`) while standalone controls (Option A: ~8–10% cool silver) are evaluated over bare `#6B6B6B`.

---

### Task 1: Pure Spring Physics (`LiquidGlassSelectionMath`)

**Files:**
- Create: `src/FloatingIsland.Core/Theme/LiquidGlassSelectionMath.cs`
- Create: `src/FloatingIsland.Tests/Theme/LiquidGlassSelectionMathTests.cs`

**Interfaces:**
- Produces: `public readonly record struct LiquidGlassPillSpringState(double X, double Width, double VelocityX, double VelocityWidth, bool IsInitialized)`
- Produces: `LiquidGlassSelectionMath.Snap(double targetX, double targetWidth) -> LiquidGlassPillSpringState`
- Produces: `LiquidGlassSelectionMath.Step(LiquidGlassPillSpringState state, double targetX, double targetWidth, double dtSeconds) -> (LiquidGlassPillSpringState Next, bool IsSettled)`

- [ ] **Step 1:** Write failing unit tests in `LiquidGlassSelectionMathTests.cs` covering `Snap` sanitization, uninitialized snap, 60Hz convergence within 0.45s with minimal overshoot, large `dt` clamping, and mid-flight width/position retargeting.
- [ ] **Step 2:** Run `dotnet test src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter LiquidGlassSelectionMathTests --nologo -v minimal` and confirm failure.
- [ ] **Step 3:** Implement `LiquidGlassSelectionMath` with `DefaultStiffness = 380.0`, `DefaultDamping = 38.0`, `MaxDeltaSeconds = 1.0 / 30.0`, `PositionEpsilon = 0.25`, `VelocityEpsilon = 1.0`, sub-stepping at max `1.0 / 120.0`s via semi-implicit Euler.
- [ ] **Step 4:** Re-run the filtered tests and confirm PASS.
- [ ] **Step 5:** Commit `feat(core): add LiquidGlassSelectionMath damped spring solver`.

---

### Task 2: Clear Control Center Material & Cách 1 Activation (`LiquidGlassButtonStyleMath`)

**Files:**
- Modify: `src/FloatingIsland.Core/Theme/LiquidGlassButtonStyleMath.cs`
- Modify: `src/FloatingIsland.Tests/Theme/LiquidGlassButtonStyleMathTests.cs`

**Interfaces:**
- Modifies: `ResolveSurface(GlassSurfaceVariant variant, GlassButtonScopeState scope, bool isHovered, bool isPressed, bool isActiveSurface, ArgbColor? baseBackground = null, bool isKeyboardFocused = false) -> GlassButtonSurfaceSpec`

- [ ] **Step 1:** Update `LiquidGlassButtonStyleMathTests.cs` to assert strict Cách 1 activation (`Tab`/`Segment` active-only; standalone `Circle`/`Secondary`/`Subtle`/`Card` flat at rest and lit on hover/press/focus/active), neutral-cool RGB 58–78 over `#18181E`, `SheenTop.A == 0`, `InnerDepthStroke.A == 0`, Option A lower alpha on standalone `LiquidGlass`, transparent dark-theme backing for `Tinted` vs dark backing on `LiquidGlass`/`ReduceTransparency`, and full WCAG AA contrast matrix (`#45474A` for tracked `LiquidGlass`, `#6B6B6B` for standalone `LiquidGlass`).
- [ ] **Step 2:** Run `dotnet test src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter LiquidGlassButtonStyleMathTests --nologo -v minimal` and confirm failure.
- [ ] **Step 3:** Update `LiquidGlassButtonStyleMath.ResolveSurface` with the exact neutral-cool Control Center colors, Option A standalone `LiquidGlass` fills, keyboard focus activation, and clean zero-meniscus/zero-inner-stroke rim spec.
- [ ] **Step 4:** Re-run the filtered tests and confirm PASS.
- [ ] **Step 5:** Commit `feat(theme): switch liquid glass buttons to iOS Control Center clear glass and Way 1 activation`.

---

### Task 3: `GlassButtonChrome` & `GlassBorder` (Caching, Keyboard Focus, Track Suppression)

**Files:**
- Modify: `src/FloatingIsland.App/Controls/GlassButtonChrome.cs`
- Modify: `src/FloatingIsland.App/Controls/GlassBorder.cs`
- Modify: `src/FloatingIsland.Tests/Theme/GlassButtonChromeWpfTests.cs`

**Interfaces:**
- Produces: `GlassButtonChrome.IsInsideSelectionTrackProperty`, `GetIsInsideSelectionTrack`, `SetIsInsideSelectionTrack`
- Produces: `GlassBorder.IsTrackIndicator`, `GlassBorder.UpdateExternalPointerState(bool isHovered, bool isPressed, Point localPoint)`

- [ ] **Step 1:** Measure baseline `GlassBorder` steady-state render allocations per render via an STA `DrawingVisual.RenderOpen()` loop.
- [ ] **Step 2:** Add failing STA tests in `GlassButtonChromeWpfTests.cs` for selection-track suppression (with `IsTrackIndicator` opt-out), keyboard focus activation, and steady-state cached render allocations (`< 128` bytes/render after warmup).
- [ ] **Step 3:** Run filtered tests and confirm failure.
- [ ] **Step 4:** Implement `IsInsideSelectionTrackProperty`, `IsTrackIndicator`, `UpdateExternalPointerState`, host keyboard focus hooks (`IsKeyboardFocusedChanged` / `IsKeyboardFocusWithinChanged`), track self-glass/flat-fill suppression, clean 2-layer render (skip zero-alpha sheen/inner stroke, skip zero-alpha backing), and frozen `Geometry`/`Brush`/`Pen` caching in `GlassBorder`.
- [ ] **Step 5:** Run `dotnet test src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter GlassButtonChromeWpfTests --nologo -v minimal`, record post-caching allocation bytes/render, and confirm PASS.
- [ ] **Step 6:** Commit `feat(app): add keyboard focus, track suppression, and frozen resource caching to GlassBorder`.

---

### Task 4: `LiquidGlassSelectionTrack`, `ExpandingNavTabButton`, and 3-Bar XAML Wiring

**Files:**
- Create: `src/FloatingIsland.App/Controls/LiquidGlassSelectionTrack.cs`
- Modify: `src/FloatingIsland.App/Controls/ExpandingNavTabButton.cs`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml`
- Modify: `src/FloatingIsland.App/Views/Tabs/NowTabView.xaml`
- Create: `src/FloatingIsland.Tests/Theme/LiquidGlassSelectionTrackWpfTests.cs`

**Interfaces:**
- Consumes: `LiquidGlassSelectionMath`, `GlassButtonChrome.IsInsideSelectionTrackProperty`, `GlassBorder.IsTrackIndicator`, `GlassBorder.UpdateExternalPointerState`
- Produces: `LiquidGlassSelectionTrack.IsItemSelectedProperty`, `PillCornerRadiusProperty`, `NotifySelectionChanged(DependencyObject)`

- [ ] **Step 1:** Write failing STA tests in `LiquidGlassSelectionTrackWpfTests.cs` covering scope-off hide/show and `IsHitTestVisible == false`, initial layout snap, animated slide + live dynamic width retargeting (`Agent · Review`), `IsVisibleChanged (false -> true)` snap, and zero idle `RenderTickCount` callbacks after settle.
- [ ] **Step 2:** Implement `LiquidGlassSelectionTrack : Decorator` with underlay `GlassBorder` visual child (excluded from layout measure & hit-testing), `CompositionTarget.Rendering` active only while moving, `LayoutUpdated` retargeting, visibility/Reduce Motion snapping, unload cleanup, and pointer forwarding.
- [ ] **Step 3:** Update `ExpandingNavTabButton.cs` to call `LiquidGlassSelectionTrack.NotifySelectionChanged(btn)` on `IsActive` change and keep `_pillBorder.Background = Brushes.Transparent` when `IsScopeEnabled && IsInsideSelectionTrack`.
- [ ] **Step 4:** Wire `LiquidGlassSelectionTrack` into `NotchWindow.xaml` top nav (`PillCornerRadius="16"`), `NowTabView.xaml` media bar (`PillCornerRadius="11"`), and `NowTabView.xaml` no-media bar (`PillCornerRadius="10"`), preserving scope-off fallback triggers.
- [ ] **Step 5:** Run `dotnet test src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter LiquidGlassSelectionTrackWpfTests --nologo -v minimal` and confirm PASS.
- [ ] **Step 6:** Commit `feat(app): add LiquidGlassSelectionTrack sliding glass pill across all island selection bars`.

---

### Task 5: Full Verification & Release Build

- [ ] **Step 1:** Run `dotnet build src\FloatingIsland.App\FloatingIsland.App.csproj -c Debug --no-incremental --nologo -v minimal` and confirm 0 warnings, 0 errors.
- [ ] **Step 2:** Run `dotnet test src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --nologo -v minimal` and confirm all tests pass.
- [ ] **Step 3:** Run `powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version 2.2.0` (never killing any running `FloatingIsland.exe`).
- [ ] **Step 4:** Confirm clean `git status`, verify release artifacts & hashes in `publish\`, and report results with allocation measurements and clickable `file:///` links.
