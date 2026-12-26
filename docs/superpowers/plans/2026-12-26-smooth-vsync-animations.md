# Smooth Zero-Layout & VSync Animations Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Eliminate expand/collapse layout thrashing on both the main island and satellite pill, replace the hardcoded 60 FPS `DateTimeOffset` Liquid Glass scheduler with a monotonic `Stopwatch` scheduler synced to the active monitor's real refresh rate, triple-buffer DirectComposition without blocking the UI thread, and prove every improvement with before/after and 144 Hz vs 60 Hz A/B measurements.

**Architecture:** Decouple rendered shell geometry (`NotchChrome.VisualWidth`/`VisualHeight` render-only + exact `HitTestCore`) from WPF layout, lock heavy content views (`ExpandedView`, modal cards) to target dimensions once per state/tab/lyrics-height transition, coalesce satellite geometry updates to once per frame, cache/scale both `ShadowLayer` and `SatelliteShadowLayer` on GPU during morphs with guaranteed cache cleanup, and move `LiquidGlassSelectionTrack` horizontal sliding to a GPU `TranslateTransform`. Sync frame pacing through `DisplayRefreshMath` + `MonitorBounds.RefreshRateHz` + monotonic `LiquidGlassFrameScheduler` (keeping passive video at 30 FPS and idle untouched) while upgrading DirectComposition swapchains to `BufferCount = 3` with non-blocking `Present(0)`.

**Tech Stack:** .NET 8 (`net8.0-windows10.0.19041.0`), WPF, Direct3D11 / DXGI / DirectComposition (Vortice), xUnit, PowerShell 5.1.

**Spec:** [docs/superpowers/specs/2026-12-26-smooth-vsync-animations-design.md](file:///G:/FloatingIsland/docs/superpowers/specs/2026-12-26-smooth-vsync-animations-design.md)

## Global Constraints

- **Baseline first (Mandatory Condition #1):** Capture `FLOATINGISLAND_PERF_LOG=1` frame deltas (`avg/p50/p95/max`) + morph & idle CPU/GPU on the 144 Hz display **before** starting Task 2, and re-measure under identical conditions in Task 9. Never claim smoother/lighter without recorded before/after numbers.
- **No reliance on `Timeline.DesiredFrameRate` (Mandatory Condition #2):** WPF defaults `Timeline.DesiredFrameRate` to `null` (system-managed). Do not treat setting it as a primary sync lever; primary Hz sync lives in `LiquidGlassFrameScheduler` (`Stopwatch` + monitor `RefreshRateHz`).
- **Fixed-canvas invariant:** Never mutate `Window.Width`/`Window.Height` or call `SetWindowPos` per spring frame.
- **No blocking UI-thread VSync:** Never call `IDXGISwapChain.Present(1, PresentFlags.None)` on the WPF UI thread. Keep `Present(0, PresentFlags.None)` with `BufferCount = 3` and DWM composition pacing.
- **Zero idle regression:** Keep `_pointerTimer` at 25 ms, `_clockTimer` at 250 ms, `LiquidGlassFrameScheduler` passive video cap at 30 FPS, and idle CPU/GPU at or below baseline (`0 FPS` idle WPF; dirty-ROI-only Liquid Glass).
- **Preserve existing features:** Keep album-art adaptive spectrum, LocalSend LAN, `Notch` and `Pill` shapes, multi-monitor mixed Hz, DPI scaling, and `ReducedMotion`.
- **Workspace release rule (`AGENTS.md`):** After completing code changes, run `powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version 2.3.0` and report clickable `file:///` links to `Setup.exe`, portable `FloatingIsland.exe`, and `SHA256SUMS.txt`. **Never** kill a running `FloatingIsland.exe` without asking the user first.
- **Shell environment:** Windows PowerShell 5.1 (`;` and `$LASTEXITCODE`, never `&&`/`||` or POSIX flags).

## Review Focus

1. Transparent canvas outside `NotchChrome`'s `VisualWidth × VisualHeight` swallowing mouse clicks when the island is collapsed or mid-morph (pinned in Task 5).
2. Mid-morph tab switch or `NowTabView` dynamic lyrics height hint leaving `ExpandedView` clipped or locked at stale dimensions (pinned in Task 6).
3. Mid-morph state abort, `snap: true`, or `ReducedMotion` leaving temporary `BitmapCache` stuck on `ExpandedView`, `ShadowLayer`, or `SatelliteShadowLayer` (pinned in Tasks 6 & 7).
4. Mixed-Hz multi-monitor transitions or Windows fractional Hz reports (`59`/`119`/`143`/`164`/`239` Hz) dropping every second frame under ±1 ms DWM VSync jitter (pinned in Tasks 2 & 3).
5. Raising active Liquid Glass scheduling to native Hz (144 Hz) accidentally lifting passive background video above 30 FPS or bypassing dirty-ROI / spring-dedupe guards (pinned in Tasks 3 & 9).

---

## File Structure Map

| File | Responsibility |
|---|---|
| `src/FloatingIsland.Core/Animation/MorphPerfStats.cs` (Create) | Pure frame-delta telemetry stats (`p50`, `p95`, `max`, `avg`, `effectiveFps`, `overBudgetFrames`). |
| `src/FloatingIsland.Core/Animation/DisplayRefreshMath.cs` (Create) | Refresh-rate normalization (`59→60`, `143→144`, clamp `[30, 360]`) and jitter-tolerant frame interval math. |
| `src/FloatingIsland.Core/Notch/TargetContentSizeCalculator.cs` (Create) | Pure calculation of locked target `(Width, Height)` for `ExpandedView` and modal card views including `Notch` ear inset. |
| `src/FloatingIsland.Core/Theme/LiquidGlassMath.cs` (Modify) | Monotonic `TimeSpan` + dynamic `RefreshRateHz` support in `LiquidGlassFrameScheduler` with strict 30 FPS passive cap. |
| `src/FloatingIsland.Platform/Windowing/NativeMethods.cs` (Modify) | P/Invoke declarations for `EnumDisplaySettingsW`, `DEVMODEW`, `DwmGetCompositionTimingInfo`, `DWM_TIMING_INFO`. |
| `src/FloatingIsland.Platform/Windowing/MonitorInfoHelper.cs` (Modify) | Populate `MonitorBounds.RefreshRateHz` per monitor via `EnumDisplaySettingsW` → DWM fallback → `60`. |
| `src/FloatingIsland.Platform/LiquidGlass/DirectCompositionBackdropWindow.cs` (Modify) | Triple-buffer swapchain (`SwapChainBufferCount = 3`) with non-blocking `PresentSyncInterval = 0`. |
| `src/FloatingIsland.App/Animation/SpringAnimator.cs` (Modify) | Track `TargetRefreshRateHz` and emit extended `MorphPerfStats` lines to `morph-perf.log` when `FLOATINGISLAND_PERF_LOG=1`. |
| `src/FloatingIsland.App/Services/LiquidGlassHostController.cs` (Modify) | Monotonic `Stopwatch` timestamps, dynamic `SetRefreshRate(int)`, and optional `FLOATINGISLAND_GLASS_MAX_HZ` A/B cap env var. |
| `src/FloatingIsland.App/Controls/NotchChrome.cs` (Modify) | Render-only `VisualWidth`/`VisualHeight`, exact `HitTestCore`, reusable Pill `RectangleGeometry` clip helper, centered Notch clip helper. |
| `src/FloatingIsland.App/Controls/LiquidGlassSelectionTrack.cs` (Modify) | GPU-only `TranslateTransform` horizontal sliding without per-frame parent/child `InvalidateArrange()`. |
| `src/FloatingIsland.App/Views/NotchWindow.xaml` (Modify) | Fixed-size `IslandContainer`/`Chrome`/`ContentHost`, top-center locked views, `MainShadowScaleTransform`, `SatelliteShadowScaleTransform`. |
| `src/FloatingIsland.App/Views/NotchWindow.xaml.cs` (Modify) | Zero-layout main & satellite morphs, coalesced `_satelliteGeometryDirty`, target-size locking, clip reuse/epsilon guard, `ClearTemporaryMorphCaches()`, Hz propagation, `PreviewMouseMove` specular tracking. |
| `scripts/measure-animation-perf.ps1` (Create) | Repeatable PowerShell CPU/GPU + `morph-perf.log` sampler for baseline, post-fix, and 144 Hz vs 60 Hz A/B checks. |
| `docs/superpowers/plans/2026-12-26-smooth-vsync-animations-baseline.md` (Create) | Committed raw baseline & post-fix benchmark records. |
| `src/FloatingIsland.Tests/Animation/MorphPerfStatsTests.cs` (Create) | Unit tests for `MorphPerfStats`. |
| `src/FloatingIsland.Tests/Animation/DisplayRefreshMathTests.cs` (Create) | Unit tests for `DisplayRefreshMath`. |
| `src/FloatingIsland.Tests/Theme/LiquidGlassMathTests.cs` (Modify) | Tests for dynamic Hz, monotonic `TimeSpan`, jitter tolerance, passive 30 FPS cap, idle skip. |
| `src/FloatingIsland.Tests/Platform/DirectCompositionConfigTests.cs` (Create) | Guard tests for `SwapChainBufferCount == 3` and `PresentSyncInterval == 0`. |
| `src/FloatingIsland.Tests/Controls/NotchChromeVisualGeometryTests.cs` (Create) | STA tests for `VisualWidth`/`VisualHeight` render-only updates and exact `HitTestCore`. |
| `src/FloatingIsland.Tests/Notch/NotchWindowZeroLayoutTests.cs` (Create) | Tests for `TargetContentSizeCalculator`, lyrics height re-lock, mid-morph tab switch, and `BitmapCache` cleanup invariants. |
| `src/FloatingIsland.Tests/Notch/SatelliteZeroLayoutTests.cs` (Create) | Tests for satellite dirty-flag coalescing and shadow cache cleanup on settle/exit/ReducedMotion. |
| `src/FloatingIsland.Tests/Theme/LiquidGlassSelectionTrackWpfTests.cs` (Modify) | STA test verifying horizontal slide does not re-arrange `Child` panel. |

---

### Task 1: Extended Morph Telemetry & Mandatory Baseline Capture

**Files:**
- Create: `src/FloatingIsland.Core/Animation/MorphPerfStats.cs`
- Modify: `src/FloatingIsland.App/Animation/SpringAnimator.cs`
- Create: `scripts/measure-animation-perf.ps1`
- Create: `src/FloatingIsland.Tests/Animation/MorphPerfStatsTests.cs`
- Create: `docs/superpowers/plans/2026-12-26-smooth-vsync-animations-baseline.md`

**Interfaces:**
- Produces:
  - `public readonly record struct MorphPerfSummary(int Frames, double AvgMs, double P50Ms, double P95Ms, double MaxMs, double EffectiveFps, int TargetHz, int OverBudgetFrames);`
  - `public static class MorphPerfStats { public static MorphPerfSummary Compute(ReadOnlySpan<double> deltasMs, int targetHz); public static string FormatLogLine(DateTimeOffset timestamp, MorphPerfSummary summary); }`
  - `SpringAnimator.TargetRefreshRateHz` (`public int TargetRefreshRateHz { get; set; } = 60;`)

- [ ] **Step 1: Write the failing test in `src/FloatingIsland.Tests/Animation/MorphPerfStatsTests.cs`**

```csharp
[Fact]
public void Compute_CalculatesPercentilesFpsAndOverBudgetFrames_At144Hz()
{
    // Budget at 144Hz = 6.944ms; 1.25x budget = 8.68ms
    double[] deltas = [6.9, 7.0, 6.8, 7.1, 14.0, 6.9, 7.0, 10.2];
    var s = MorphPerfStats.Compute(deltas, targetHz: 144);

    Assert.Equal(8, s.Frames);
    Assert.Equal(144, s.TargetHz);
    Assert.InRange(s.AvgMs, 8.2, 8.3);
    Assert.InRange(s.P50Ms, 6.9, 7.1);
    Assert.InRange(s.P95Ms, 10.2, 14.1);
    Assert.Equal(14.0, s.MaxMs, 2);
    Assert.Equal(2, s.OverBudgetFrames); // 10.2ms and 14.0ms > 8.68ms
    Assert.InRange(s.EffectiveFps, 118.0, 123.0);
}

[Fact]
public void Compute_EmptyInput_ReturnsZeroSummaryWithoutThrowing()
{
    var s = MorphPerfStats.Compute(ReadOnlySpan<double>.Empty, targetHz: 60);
    Assert.Equal(0, s.Frames);
    Assert.Equal(0.0, s.EffectiveFps);
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter MorphPerfStatsTests --nologo -v minimal`
Expected: FAIL (`MorphPerfStats` not found).

- [ ] **Step 3: Implement `MorphPerfStats`, wire into `SpringAnimator`, and create `scripts/measure-animation-perf.ps1`**
  - Implement `MorphPerfStats.Compute` in `src/FloatingIsland.Core/Animation/MorphPerfStats.cs` using nearest-rank percentiles (`P50Ms`, `P95Ms`), clamping `targetHz` to `>= 1`, computing `budgetMs = 1000.0 / targetHz`, counting `deltaMs > 1.25 * budgetMs`, and formatting `FormatLogLine` as `"{timestamp:O} frames=... avg=...ms p50=...ms p95=...ms max=...ms fps=... targetHz=... overBudget=..."`.
  - Update `SpringAnimator.FlushPerfBurstIfEnabled()` in `src/FloatingIsland.App/Animation/SpringAnimator.cs` to add `public int TargetRefreshRateHz { get; set; } = 60;` and call `MorphPerfStats.Compute` + `MorphPerfStats.FormatLogLine` (keeping existing `%LocalAppData%\FloatingIsland\morph-perf.log` path).
  - Create `scripts/measure-animation-perf.ps1` accepting `-ProcessName FloatingIsland -DurationSeconds 10 -Phase idle|morph|hover -LogPath "$env:LOCALAPPDATA\FloatingIsland\morph-perf.log"`: samples normalized process CPU % (total CPU delta / wall seconds / logical cores) and GPU engine utilization via `Get-Counter '\GPU Engine(*pid_<PID>*)\Utilization Percentage'` (with graceful `N/A` fallback if counter unavailable), and summarizes new `morph-perf.log` lines into a Markdown table.

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter MorphPerfStatsTests --nologo -v minimal`
Expected: PASS (2/2).

- [ ] **Step 5: Capture Mandatory Baseline (BEFORE any optimization!)**
  - Build current baseline binary into a temp staging dir (do NOT kill any existing running `FloatingIsland.exe` without asking the user; if already running, ask user before launching a second instance or ask them to close it and run the command):
    - Launch with `$env:FLOATINGISLAND_PERF_LOG = "1"`.
    - Run `scripts/measure-animation-perf.ps1 -Phase idle -DurationSeconds 15`.
    - Perform 10 expand/collapse bursts (both Obsidian/Frosted and Liquid Glass if enabled) and hover sweep on the 144 Hz display while running `scripts/measure-animation-perf.ps1 -Phase morph -DurationSeconds 20`.
    - Record exact raw numbers (`avg/p50/p95/max`, `fps`, `overBudget`, CPU %, GPU %) into `docs/superpowers/plans/2026-12-26-smooth-vsync-animations-baseline.md` under `## Baseline (Before Optimization)`.

- [ ] **Step 6: Commit**

```powershell
git add src/FloatingIsland.Core/Animation/MorphPerfStats.cs src/FloatingIsland.App/Animation/SpringAnimator.cs scripts/measure-animation-perf.ps1 src/FloatingIsland.Tests/Animation/MorphPerfStatsTests.cs docs/superpowers/plans/2026-12-26-smooth-vsync-animations-baseline.md; git commit -m "chore: add extended morph perf telemetry and record 144Hz baseline"
```

---

### Task 2: Display Refresh Rate Math & Per-Monitor Hz Detection

**Files:**
- Create: `src/FloatingIsland.Core/Animation/DisplayRefreshMath.cs`
- Modify: `src/FloatingIsland.Platform/Windowing/NativeMethods.cs`
- Modify: `src/FloatingIsland.Platform/Windowing/MonitorInfoHelper.cs`
- Create: `src/FloatingIsland.Tests/Animation/DisplayRefreshMathTests.cs`

**Interfaces:**
- Produces:
  - `public static class DisplayRefreshMath { public const int MinHz = 30; public const int MaxHz = 360; public const int DefaultHz = 60; public const double ActiveIntervalJitterFactor = 0.82; public static int NormalizeDisplayHz(int rawHz); public static TimeSpan ComputeActiveFrameInterval(int refreshRateHz); }`
  - `MonitorBounds` gains trailing optional property `int RefreshRateHz = 60`.

- [ ] **Step 1: Write the failing test in `src/FloatingIsland.Tests/Animation/DisplayRefreshMathTests.cs`**

```csharp
[Theory]
[InlineData(59, 60)]
[InlineData(60, 60)]
[InlineData(119, 120)]
[InlineData(120, 120)]
[InlineData(143, 144)]
[InlineData(144, 144)]
[InlineData(164, 165)]
[InlineData(239, 240)]
[InlineData(0, 60)]
[InlineData(1, 60)]
[InlineData(15, 30)]
[InlineData(500, 360)]
public void NormalizeDisplayHz_SnapsFractionalReportsAndClamps(int raw, int expected)
{
    Assert.Equal(expected, DisplayRefreshMath.NormalizeDisplayHz(raw));
}

[Fact]
public void ComputeActiveFrameInterval_At144Hz_Includes18PercentJitterTolerance()
{
    var interval = DisplayRefreshMath.ComputeActiveFrameInterval(143); // snaps to 144
    double expectedMs = 1000.0 * 0.82 / 144.0; // ~5.694ms
    Assert.InRange(interval.TotalMilliseconds, expectedMs - 0.05, expectedMs + 0.05);
    Assert.True(interval.TotalMilliseconds < 6.0); // ±1ms jitter on 6.94ms VSync never drops a frame
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter DisplayRefreshMathTests --nologo -v minimal`
Expected: FAIL (`DisplayRefreshMath` not found).

- [ ] **Step 3: Implement `DisplayRefreshMath`, P/Invokes, and `MonitorInfoHelper.RefreshRateHz`**
  - Implement `DisplayRefreshMath` in `src/FloatingIsland.Core/Animation/DisplayRefreshMath.cs` with `NormalizeDisplayHz` (<= 1 falls back to `DefaultHz = 60`, snaps `59→60`, `119→120`, `143→144`, `164→165`, `239→240`, clamps `[30, 360]`) and `ComputeActiveFrameInterval` (`TimeSpan.FromTicks((long)(TimeSpan.TicksPerSecond * ActiveIntervalJitterFactor / NormalizeDisplayHz(refreshRateHz)))`).
  - Add `ENUM_CURRENT_SETTINGS = -1`, `DEVMODEW`, `EnumDisplaySettingsW`, `UNSIGNED_RATIO`, `DWM_TIMING_INFO`, and `DwmGetCompositionTimingInfo` (`dwmapi.dll`) to `src/FloatingIsland.Platform/Windowing/NativeMethods.cs`.
  - Add `int RefreshRateHz = 60` as the final parameter on `MonitorBounds` (backwards compatible with existing positional callers if any — verify solution compiles). Add helper `QueryRefreshRateHz(string deviceName)` in `MonitorInfoHelper.cs`: tries `EnumDisplaySettingsW(deviceName, ENUM_CURRENT_SETTINGS, ref dm)` -> `dm.dmDisplayFrequency`; if `<= 1`, falls back to `DwmGetCompositionTimingInfo` (`rateRefresh.uiNumerator / rateRefresh.uiDenominator`); finally `DisplayRefreshMath.DefaultHz`. Normalize with `DisplayRefreshMath.NormalizeDisplayHz`.

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter DisplayRefreshMathTests --nologo -v minimal`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/FloatingIsland.Core/Animation/DisplayRefreshMath.cs src/FloatingIsland.Platform/Windowing/NativeMethods.cs src/FloatingIsland.Platform/Windowing/MonitorInfoHelper.cs src/FloatingIsland.Tests/Animation/DisplayRefreshMathTests.cs; git commit -m "feat: add DisplayRefreshMath and per-monitor RefreshRateHz detection"
```

---

### Task 3: Monotonic `Stopwatch` `LiquidGlassFrameScheduler` at Native Hz

**Files:**
- Modify: `src/FloatingIsland.Core/Theme/LiquidGlassMath.cs`
- Modify: `src/FloatingIsland.App/Services/LiquidGlassHostController.cs`
- Modify: `src/FloatingIsland.Tests/Theme/LiquidGlassMathTests.cs`

**Interfaces:**
- Consumes: `DisplayRefreshMath.NormalizeDisplayHz(int)`, `DisplayRefreshMath.ComputeActiveFrameInterval(int)`
- Produces:
  - `LiquidGlassFrameScheduler`:
    - `public LiquidGlassFrameScheduler(int refreshRateHz = 60)`
    - `public int RefreshRateHz { get; private set; }`
    - `public TimeSpan ActiveFrameInterval { get; private set; }`
    - `public static readonly TimeSpan PassiveVideoFrameInterval = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / 30);`
    - `public void SetRefreshRate(int refreshRateHz)`
    - `public bool ShouldRenderFrame(TimeSpan elapsedNow, bool isAnimating, bool isHoveredOrExpanded, bool hasIntersectingDirtyRect, bool isLuminanceSettled)`
    - `public void MarkRendered(TimeSpan elapsedNow)`
    - Keep `DateTimeOffset` overloads delegating to monotonic offset relative to first seen timestamp (or remove only if no external caller remains).
  - `LiquidGlassHostController`:
    - `public void SetRefreshRate(int refreshRateHz)` (honoring optional `FLOATINGISLAND_GLASS_MAX_HZ` env var cap strictly for A/B 144 Hz vs 60 Hz benchmarking!).
    - `public int EffectiveRefreshRateHz { get; }`

- [ ] **Step 1: Write failing tests in `src/FloatingIsland.Tests/Theme/LiquidGlassMathTests.cs`**
  - Add:
    - `LiquidGlassFrameScheduler_Dynamic144Hz_AllowsJitteredVsync_AndKeepsPassive30Fps`: construct `new LiquidGlassFrameScheduler(144)`, assert active frame allowed at `6.0 ms` (simulating ±1 ms jitter on 6.94 ms VSync), rejected at `3.0 ms`; assert passive dirty video (`isAnimating: false, isHoveredOrExpanded: false, hasIntersectingDirtyRect: true, isLuminanceSettled: true`) rejected at `20 ms` and allowed at `34 ms` (strict 30 FPS cap even on 144 Hz monitor!).
    - `LiquidGlassFrameScheduler_SetRefreshRate_UpdatesActiveIntervalDynamically`: switch `60 -> 144 -> 240` Hz and assert `ActiveFrameInterval` updates without breaking `Reset()`.
    - `LiquidGlassFrameScheduler_NegativeElapsedTimestamp_RendersSafely`: assert clock rollback (`elapsedNow < _lastRenderElapsed`) returns `true`.
    - `LiquidGlassFrameScheduler_IdleNoDirty_ReturnsFalse`: assert `false` when `!isAnimating && !isHoveredOrExpanded && !hasIntersectingDirtyRect && isLuminanceSettled`.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter LiquidGlassMathTests --nologo -v minimal`
Expected: FAIL (constructor/overload missing).

- [ ] **Step 3: Implement monotonic `LiquidGlassFrameScheduler` & `LiquidGlassHostController` updates**
  - Update `LiquidGlassFrameScheduler` in `src/FloatingIsland.Core/Theme/LiquidGlassMath.cs` to use `TimeSpan? _lastRenderElapsed`, `DisplayRefreshMath.ComputeActiveFrameInterval(refreshRateHz)`, and keep `PassiveVideoFrameInterval = 1/30s`.
  - Update `LiquidGlassHostController.cs`:
    - Add `private readonly long _monotonicOriginTicks = Stopwatch.GetTimestamp();` and helper `GetMonotonicElapsed() => TimeSpan.FromTicks((long)((Stopwatch.GetTimestamp() - _monotonicOriginTicks) * (double)TimeSpan.TicksPerSecond / Stopwatch.Frequency));`.
    - Read optional `FLOATINGISLAND_GLASS_MAX_HZ` env var once (valid integer in `[30, 360]`) to cap `SetRefreshRate(hz)` for repeatable 144 Hz vs 60 Hz A/B testing (`EffectiveRefreshRateHz = _maxHzOverride.HasValue ? Math.Min(normalized, _maxHzOverride.Value) : normalized`).
    - Use `GetMonotonicElapsed()` for `dtSeconds`, `_scheduler.ShouldRenderFrame(...)`, and `_scheduler.MarkRendered(...)` (replacing `DateTimeOffset.UtcNow`).
    - Preserve `< 2.0 ms` spring-frame deduplication, dirty-ROI skip in `LiquidGlassRenderer`, and 33 ms `_idleTimer` fallback unchanged.

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter LiquidGlassMathTests --nologo -v minimal`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/FloatingIsland.Core/Theme/LiquidGlassMath.cs src/FloatingIsland.App/Services/LiquidGlassHostController.cs src/FloatingIsland.Tests/Theme/LiquidGlassMathTests.cs; git commit -m "feat: switch LiquidGlassFrameScheduler to monotonic Stopwatch and native Hz"
```

---

### Task 4: DirectComposition Triple Buffering & Event-Driven Hover Specular

**Files:**
- Modify: `src/FloatingIsland.Platform/LiquidGlass/DirectCompositionBackdropWindow.cs`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml.cs`
- Create: `src/FloatingIsland.Tests/Platform/DirectCompositionConfigTests.cs`

**Interfaces:**
- Consumes: `MonitorBounds.RefreshRateHz`, `LiquidGlassHostController.SetRefreshRate(int)`, `SpringAnimator.TargetRefreshRateHz`
- Produces:
  - `DirectCompositionBackdropWindow.SwapChainBufferCount = 3u` (`internal const uint`)
  - `DirectCompositionBackdropWindow.PresentSyncInterval = 0u` (`internal const uint`)

- [ ] **Step 1: Write the failing test in `src/FloatingIsland.Tests/Platform/DirectCompositionConfigTests.cs`**

```csharp
[Fact]
public void SwapChain_UsesTripleBuffering_AndNonBlockingPresent()
{
    Assert.Equal(3u, DirectCompositionBackdropWindow.SwapChainBufferCount);
    Assert.Equal(0u, DirectCompositionBackdropWindow.PresentSyncInterval);
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter DirectCompositionConfigTests --nologo -v minimal`
Expected: FAIL (constants missing).

- [ ] **Step 3: Implement triple buffering, Hz propagation, and `PreviewMouseMove` specular updates**
  - In `src/FloatingIsland.Platform/LiquidGlass/DirectCompositionBackdropWindow.cs`, define `internal const uint SwapChainBufferCount = 3;` and `internal const uint PresentSyncInterval = 0;`, use `SwapChainBufferCount` in both `Initialize` (`BufferCount`) and `Resize` (`ResizeBuffers`), and pass `PresentSyncInterval` to `_swapChain.Present(...)`.
  - In `src/FloatingIsland.App/Views/NotchWindow.xaml.cs`:
    - In `RefreshMonitorAndScaleProfile()`, set `_animator.TargetRefreshRateHz = _cachedMonitor.RefreshRateHz;` and call `_liquidGlassHost?.SetRefreshRate(_cachedMonitor.RefreshRateHz);`.
    - In `SyncLiquidGlassHost(...)`, call `_liquidGlassHost.SetRefreshRate(_cachedMonitor.RefreshRateHz);` after creating/starting `_liquidGlassHost`.
    - Hook `PreviewMouseMove += OnNotchWindowPreviewMouseMove;` in constructor (unhook in `OnClosed`). In `OnNotchWindowPreviewMouseMove`: only when `IsLiquidGlassLiveActive && _isPointerInsideForGlass && Visibility == Visibility.Visible`, convert cursor point via `e.GetPosition(RootGrid)` (or screen coordinates) to `_lastCursorCanvasDipX/Y`, update `_lastCursorMoveUtc = DateTimeOffset.UtcNow`, and call `_liquidGlassHost?.Invalidate()` if moved > 0.5 DIP. Leave `_pointerTimer` untouched at 25 ms.

- [ ] **Step 4: Run test & verify build**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter DirectCompositionConfigTests --nologo -v minimal`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/FloatingIsland.Platform/LiquidGlass/DirectCompositionBackdropWindow.cs src/FloatingIsland.App/Views/NotchWindow.xaml.cs src/FloatingIsland.Tests/Platform/DirectCompositionConfigTests.cs; git commit -m "feat: triple-buffer DirectComposition swapchain and propagate monitor Hz"
```

---

### Task 5: `NotchChrome` Render-Only Visual Geometry & Exact Hit-Test

**Files:**
- Modify: `src/FloatingIsland.App/Controls/NotchChrome.cs`
- Create: `src/FloatingIsland.Tests/Controls/NotchChromeVisualGeometryTests.cs`

**Interfaces:**
- Produces:
  - `NotchChrome.VisualWidthProperty` / `double VisualWidth` (default `double.NaN`, `AffectsRender` ONLY — never `AffectsMeasure`/`AffectsArrange`)
  - `NotchChrome.VisualHeightProperty` / `double VisualHeight` (default `double.NaN`, `AffectsRender` ONLY)
  - `public Rect GetRenderedBounds()` (returns centered `Rect((ActualWidth - w) / 2.0, 0, w, h)` using `VisualWidth`/`VisualHeight` when finite and `> 0`, else `(0, 0, ActualWidth, ActualHeight)`)
  - `public static void UpdatePillClipGeometry(RectangleGeometry reusable, double canvasWidth, double visualWidth, double visualHeight, double cornerRadius)`
  - `public Geometry CreateCenteredClipGeometry(double canvasWidth, double visualWidth, double visualHeight)`
  - `protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters)`

- [ ] **Step 1: Write failing STA tests in `src/FloatingIsland.Tests/Controls/NotchChromeVisualGeometryTests.cs`**
  - `VisualWidthHeight_Change_DoesNotInvalidateMeasureOrArrange`: place `NotchChrome` in a `Grid(700, 460)`, call `Measure`/`Arrange`, set `VisualWidth = 200; VisualHeight = 40;`, assert `IsMeasureValid == true && IsArrangeValid == true`, and assert `GetRenderedBounds()` equals `new Rect(250, 0, 200, 40)`.
  - `HitTestCore_ReturnsNullOutsideVisualBounds_AndHitsInside_BothPillAndNotch`: verify points at `(10, 10)` and `(690, 10)` on a `700×460` chrome with `VisualWidth = 140, VisualHeight = 36` return `null` (transparent area NEVER swallows clicks), while center point `(350, 18)` returns a hit; verify rounded corner cutout outside the Pill arc returns `null`.
  - `UpdatePillClipGeometry_MutatesInPlaceCentered`: verify calling twice updates `.Rect`, `.RadiusX`, `.RadiusY` on the same `RectangleGeometry` instance centered horizontally on `700`.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter NotchChromeVisualGeometryTests --nologo -v minimal`
Expected: FAIL.

- [ ] **Step 3: Implement `VisualWidth`/`VisualHeight`, `HitTestCore`, and clip helpers in `src/FloatingIsland.App/Controls/NotchChrome.cs`**
  - Register `VisualWidthProperty` and `VisualHeightProperty` with default `double.NaN` and `FrameworkPropertyMetadataOptions.AffectsRender` only.
  - Add `GetRenderedBounds()` (clamping rendered `w`/`h` to `>= 0`).
  - In `OnRender`, translate draw coordinates by `bounds.X` (using `dc.PushTransform` when `Math.Abs(bounds.X) > 0.01`) and draw with `(bounds.Width, bounds.Height)`. Keep `BorderBrush` / `Fill` behavior identical to existing code.
  - Override `HitTestCore(PointHitTestParameters)`: return `null` if `Fill is null && BorderBrush is null` or `!IsHitTestVisible`; check `hitTestParameters.HitPoint` against the exact translated geometry (`FillContains` using local `p.X - bounds.X, p.Y`) — returning `new PointHitTestResult(this, p)` only when inside the rendered shape.
  - Implement `UpdatePillClipGeometry` (mutating `reusable.Rect`, `RadiusX`, `RadiusY` in place) and `CreateCenteredClipGeometry` (translating a `StreamGeometry` by `(canvasWidth - visualWidth) / 2.0` for `Notch`).

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter NotchChromeVisualGeometryTests --nologo -v minimal`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/FloatingIsland.App/Controls/NotchChrome.cs src/FloatingIsland.Tests/Controls/NotchChromeVisualGeometryTests.cs; git commit -m "feat: add render-only VisualWidth/VisualHeight and exact HitTestCore to NotchChrome"
```

---

### Task 6: Zero-Layout Main Island Expand/Collapse, Target-Size Lock & `BitmapCache` Cleanup

**Files:**
- Create: `src/FloatingIsland.Core/Notch/TargetContentSizeCalculator.cs`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml.cs`
- Create: `src/FloatingIsland.Tests/Notch/NotchWindowZeroLayoutTests.cs`

**Interfaces:**
- Consumes: `NotchChrome.VisualWidth`/`VisualHeight`, `NotchChrome.UpdatePillClipGeometry`, `NotchChrome.CreateCenteredClipGeometry`
- Produces:
  - `public readonly record struct TargetContentSize(double Width, double Height);`
  - `public static class TargetContentSizeCalculator { public static TargetContentSize Compute(double targetShellW, double targetShellH, double earInset, double marginLeftRight, double marginTopBottom); }`
  - `NotchWindow.ClearTemporaryMorphCaches()` (`internal void ClearTemporaryMorphCaches()`)

- [ ] **Step 1: Write failing tests in `src/FloatingIsland.Tests/Notch/NotchWindowZeroLayoutTests.cs`**
  - `TargetContentSizeCalculator_SubtractsNotchEarsAndMargins_AndClampsNonNegative`: verify `Pill` (`earInset=0`) and `Notch` (`earInset=12`) dimensions for `ExpandedView` (`marginX=32, marginY=32`) and `DropToSendView` (`marginX=24, marginY=24`).
  - `TargetContentSizeCalculator_RecomputesCleanly_OnLyricsHeightHintOrTabSwitch`: verify switching height `210 -> 340` (simulating `NowTabView` lyrics expand) and width `620 -> 460` (mid-morph tab switch) returns exact new target dimensions.
  - `ClearTemporaryMorphCaches_ClearsExpandedAndShadowCaches_AndResetsScale`: verify via an internal helper / STA smoke helper (or `NotchWindow` cache lifecycle helper struct/class extracted as `MorphCacheController` if cleaner) that calling clear after reveal complete, mid-morph state switch, `snap: true`, or `ReducedMotion` leaves `CacheMode == null` and `ScaleX == 1, ScaleY == 1`.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter NotchWindowZeroLayoutTests --nologo -v minimal`
Expected: FAIL.

- [ ] **Step 3: Implement `TargetContentSizeCalculator`, XAML fixed container, zero-layout spring callbacks, clip reuse, and cache cleanup**
  - Create `src/FloatingIsland.Core/Notch/TargetContentSizeCalculator.cs`.
  - In `src/FloatingIsland.App/Views/NotchWindow.xaml`:
    - Give `IslandContainer`, `Chrome`, and `ContentHost` fixed `Width="700" Height="460"` (`HorizontalAlignment="Center" VerticalAlignment="Top"`).
    - Keep `ShadowLayer` centered horizontally with a named `ScaleTransform x:Name="MainShadowScaleTransform" ScaleX="1" ScaleY="1"` (with `CenterX`/`CenterY = 0` updated once per target change at `(_shadowTargetW / 2.0, 0)`).
    - Set `HorizontalAlignment="Center" VerticalAlignment="Top"` on `ExpandedView`, `DropToSendView`, `IncomingApprovalView`, `QrShareView`, `CaptureResultView` so they stay pinned top-center while locked at target dimensions. Keep `AutoHiddenStripView`, `UltraThinView`, `FullPillView` centered cleanly inside the fixed clip region (lock their target width/height once inside `ApplyVisualStateCore` too so collapsed pills stay visually centered and identical).
  - In `src/FloatingIsland.App/Views/NotchWindow.xaml.cs`:
    - Change `SpringAnimator` `Width` and `Height` callbacks to update **only** `_curW`/`_curH`, `Chrome.VisualWidth`/`Chrome.VisualHeight`, `UpdateMainShadowGpuScale()`, and `_contentClipDirty = true` (NEVER touch `Chrome.Width/Height`, `ShadowLayer.Width/Height`, or `ContentHost.Width/Height` per frame!).
    - Add `LockTargetContentSize(FrameworkElement view, double shellW, double shellH, double earInset)` calling `TargetContentSizeCalculator.Compute` and setting `view.Width`/`view.Height` **once** inside `ApplyVisualStateCore` whenever state, active tab, `OnNowTabLayoutHeightHintChanged`, or `OnCaptureTabPropertyChanged` changes target dimensions (including mid-morph tab switches!).
    - Replace `UpdateContentClip()` with:
      - In `Pill` mode: reuse single `private readonly RectangleGeometry _pillClipGeometry = new();`, mutating in place via `NotchChrome.UpdatePillClipGeometry`.
      - In `Notch` mode: only recreate `StreamGeometry` via `Chrome.CreateCenteredClipGeometry` when `(_curW, _curH, Chrome.CornerRadius, Chrome.EarRadius)` changed by `> 0.25`.
      - Stop writing `ContentHost.Padding` inside `UpdateContentClip()`.
    - Implement `ClearTemporaryMorphCaches()`:
      - Clear `ExpandedView.CacheMode = null;` (cancel any stale reveal token via an incrementing `int _revealGeneration` counter so a superseded animation's `Completed` handler cannot clobber a newer reveal!).
      - For `ShadowLayer`: clear `CacheMode = null`, reset `MainShadowScaleTransform.ScaleX/Y = 1.0`, and sync resting `ShadowLayer.Width/Height = (_curW, _curH)` when not in Liquid Glass live mode.
      - Call `ClearTemporaryMorphCaches()` on: reveal `Completed` (matching `_revealGeneration`), spring settle (when `!_animator.IsRunning` in `OnAnimatorFrameStepped`), any mid-morph state switch entering `ApplyVisualStateCore`, `snap: true`, and `ReducedMotion`.
    - During `ExpandedView` reveal fade/slide (non-snap, non-ReducedMotion), attach `new BitmapCache { RenderAtScale = dpi, EnableClearType = true }` and clear on `Completed` (guarded by `_revealGeneration`).
    - On non-Liquid-Glass themes when starting a morph (`!snap && !_animator.ReducedMotion`), size `ShadowLayer` to `(targetW, targetH)`, attach `new BitmapCache { RenderAtScale = dpi }`, and animate `MainShadowScaleTransform.ScaleX = _curW / _shadowTargetW`, `ScaleY = _curH / _shadowTargetH`.

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter NotchWindowZeroLayoutTests --nologo -v minimal`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/FloatingIsland.Core/Notch/TargetContentSizeCalculator.cs src/FloatingIsland.App/Views/NotchWindow.xaml src/FloatingIsland.App/Views/NotchWindow.xaml.cs src/FloatingIsland.Tests/Notch/NotchWindowZeroLayoutTests.cs; git commit -m "feat: decouple main island morphs from WPF layout with target-size lock and GPU shadow cache"
```

---

### Task 7: Zero-Layout Satellite Coalescing & GPU-Scaled Satellite Shadow

**Files:**
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml.cs`
- Create: `src/FloatingIsland.Tests/Notch/SatelliteZeroLayoutTests.cs`

**Interfaces:**
- Consumes: `NotchChrome.VisualWidth`/`VisualHeight`, `NotchWindow.ClearTemporaryMorphCaches()`
- Produces:
  - Internal coalescing logic (`_satelliteGeometryDirty` flushed at most once per `OnAnimatorFrameStepped()`)
  - GPU-scaled `SatelliteShadowScaleTransform` + temporary `BitmapCache` on `SatelliteShadowLayer`, cleared on settle / exit / `snap: true` / `ReducedMotion`.

- [ ] **Step 1: Write failing tests in `src/FloatingIsland.Tests/Notch/SatelliteZeroLayoutTests.cs`**
  - Verify a small testable `SatelliteMorphFrameState` (or direct internal flag test) ensures setting `SatX`, `SatTop`, `SatWidth`, `SatHeight` in the same frame triggers **exactly 1** geometry flush rather than 4, and clearing morph caches removes `SatelliteShadowLayer.CacheMode` and resets scale to `(1, 1)` on settle, exit, `snap`, and `ReducedMotion`.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter SatelliteZeroLayoutTests --nologo -v minimal`
Expected: FAIL.

- [ ] **Step 3: Implement coalesced satellite updates & GPU-scaled `SatelliteShadowLayer`**
  - In `src/FloatingIsland.App/Views/NotchWindow.xaml`, add `ScaleTransform x:Name="SatelliteShadowScaleTransform" ScaleX="1" ScaleY="1"` on `SatelliteShadowLayer` (matching `SatelliteChrome` top-center/left-top origin).
  - In `src/FloatingIsland.App/Views/NotchWindow.xaml.cs`:
    - Replace direct `SyncSatelliteVisualGeometry()` calls in the `SatX`, `SatTop`, `SatWidth`, `SatHeight` spring callbacks with `_satelliteGeometryDirty = true;`.
    - Flush `if (_satelliteGeometryDirty) { _satelliteGeometryDirty = false; SyncSatelliteVisualGeometry(); }` once at the top of `OnAnimatorFrameStepped()` (and immediately on `snap: true`).
    - In `SyncSatelliteVisualGeometry()`, use `SatelliteChrome.VisualWidth = _curSatW; SatelliteChrome.VisualHeight = _curSatH;` (avoiding chrome layout invalidation) and update `SatelliteShadowScaleTransform.ScaleX/Y` relative to `(_satShadowTargetW, _satShadowTargetH)` while caching `SatelliteShadowLayer` (`BitmapCache { RenderAtScale = dpi }`) during active non-Liquid-Glass satellite morphs.
    - Extend `ClearTemporaryMorphCaches()` to also clear `SatelliteShadowLayer.CacheMode = null`, reset `SatelliteShadowScaleTransform` to `(1, 1)`, and sync resting `SatelliteShadowLayer.Width/Height = (_curSatW, _curSatH)`.

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter SatelliteZeroLayoutTests --nologo -v minimal`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/FloatingIsland.App/Views/NotchWindow.xaml src/FloatingIsland.App/Views/NotchWindow.xaml.cs src/FloatingIsland.Tests/Notch/SatelliteZeroLayoutTests.cs; git commit -m "feat: coalesce satellite geometry sync per frame and GPU-scale satellite shadow"
```

---

### Task 8: GPU-Only `LiquidGlassSelectionTrack` Sliding

**Files:**
- Modify: `src/FloatingIsland.App/Controls/LiquidGlassSelectionTrack.cs`
- Modify: `src/FloatingIsland.Tests/Theme/LiquidGlassSelectionTrackWpfTests.cs`

**Interfaces:**
- Produces:
  - `LiquidGlassSelectionTrack` drives `_indicatorPill` horizontal offset via a `TranslateTransform _pillTranslate` (composed cleanly so `GlassBorder`'s hover/press `ScaleTransform` is never overwritten — wrap `_indicatorPill` or use a `TransformGroup` on a dedicated `Border`/property that `GlassBorder` does not overwrite).
  - `CurrentPillRect` still returns `new Rect(_spring.X, _targetY, Math.Max(0.0, _spring.Width), Math.Max(0.0, _targetHeight))`.

- [ ] **Step 1: Write failing STA test in `src/FloatingIsland.Tests/Theme/LiquidGlassSelectionTrackWpfTests.cs`**
  - Add `Track_HorizontalSlide_DoesNotRearrangeChildPanel`: subclass a tiny `CountingPanel : StackPanel` incrementing `ArrangeCount` inside `ArrangeOverride`. Place two equal-width (`60×32`) buttons inside `LiquidGlassSelectionTrack`, snap selection to button 1, record `arrangeBefore = panel.ArrangeCount`, switch selection to button 2, pump dispatcher through spring frames while `track.IsAnimating`, and assert:
    - `track.RenderTickCount > 0`
    - `track.CurrentPillRect.X` moved toward button 2 (`> 30`)
    - `panel.ArrangeCount == arrangeBefore` (zero child panel re-arranges during horizontal slide!).

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter Track_HorizontalSlide_DoesNotRearrangeChildPanel --nologo -v minimal`
Expected: FAIL (`panel.ArrangeCount` increments every tick because of `InvalidateArrange()`).

- [ ] **Step 3: Implement GPU `TranslateTransform` sliding in `src/FloatingIsland.App/Controls/LiquidGlassSelectionTrack.cs`**
  - Create `private readonly TranslateTransform _pillTranslate = new();` and assign it to `_indicatorPill` via a dedicated visual offset (wrapping `_indicatorPill` inside a lightweight `ContainerVisual`/host or assigning a `TransformGroup` with `_pillTranslate` inside a host `Decorator` so `GlassBorder.UpdateVisualState`'s `ScaleTransform` on `_indicatorPill.RenderTransform` remains untouched).
  - In `ArrangeOverride`, arrange `_indicatorPill` at `(0.0, _targetY, _spring.Width, _targetHeight)` and set `_pillTranslate.X = _spring.X;`, recording `_lastArrangedWidth`, `_lastArrangedY`, `_lastArrangedHeight`.
  - In `OnRendering`, always update `_pillTranslate.X = _spring.X;` directly on GPU without calling `InvalidateArrange()` on `LiquidGlassSelectionTrack`. Only call `_indicatorPill.Arrange(new Rect(0.0, _targetY, _spring.Width, _targetHeight))` directly when `Math.Abs(_spring.Width - _lastArrangedWidth) > 0.25 || Math.Abs(_targetY - _lastArrangedY) > 0.25 || Math.Abs(_targetHeight - _lastArrangedHeight) > 0.25` (updating `_lastArranged*`).

- [ ] **Step 4: Run all `LiquidGlassSelectionTrack` tests to verify they pass**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter LiquidGlassSelectionTrackWpfTests --nologo -v minimal`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/FloatingIsland.App/Controls/LiquidGlassSelectionTrack.cs src/FloatingIsland.Tests/Theme/LiquidGlassSelectionTrackWpfTests.cs; git commit -m "feat: slide LiquidGlassSelectionTrack pill via GPU TranslateTransform without re-arrange"
```

---

### Task 9: Full Verification, Before/After & A/B 144 Hz vs 60 Hz Benchmark, and Release Build

**Files:**
- Modify: `docs/superpowers/plans/2026-12-26-smooth-vsync-animations-baseline.md` (append `## After Optimization` + `## A/B: Liquid Glass 144 Hz vs 60 Hz` tables)

- [ ] **Step 1: Run the full unit test suite**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --nologo -v minimal`
Expected: 100% PASS, 0 failed.

- [ ] **Step 2: Build ready-to-install release artifacts (`AGENTS.md` mandatory rule)**

Run: `powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version 2.3.0`
Expected: Succeeded; portable `publish\FloatingIsland-v2.3.0-win-x64\FloatingIsland.exe`, `publish\FloatingIsland-v2.3.0-Setup.exe`, and `publish\SHA256SUMS.txt` generated; Hook smoke test PASSED. (Do NOT kill any running `FloatingIsland.exe` without asking!)

- [ ] **Step 3: Measure Post-Fix (144 Hz) and A/B (144 Hz vs 60 Hz cap)**
  - Run against the newly built portable `FloatingIsland.exe` with identical conditions to Task 1 Baseline:
    1. **After (native 144 Hz):** `$env:FLOATINGISLAND_PERF_LOG="1"; Remove-Item Env:FLOATINGISLAND_GLASS_MAX_HZ -ErrorAction SilentlyContinue` → run `scripts/measure-animation-perf.ps1` for `idle`, `hover`, and 10 expand/collapse bursts (`morph`).
    2. **A/B (60 Hz cap):** `$env:FLOATINGISLAND_PERF_LOG="1"; $env:FLOATINGISLAND_GLASS_MAX_HZ="60"` → run identical `hover` + `morph` bursts for Liquid Glass.
  - Append raw comparison tables to `docs/superpowers/plans/2026-12-26-smooth-vsync-animations-baseline.md`.
  - Confirm empirically:
    - Idle CPU/GPU ≤ Baseline.
    - Expand/collapse `p95`/`max` frame deltas and `overBudget` frames improved vs Baseline.
    - 144 Hz vs 60 Hz A/B CPU/GPU trade-off is documented plainly.

- [ ] **Step 4: Manual regression checklist**
  - Verify `Notch` and `Pill` shapes (including Satellite pill pop-in/out).
  - Verify clicking transparent area just outside collapsed pill passes through to the window behind.
  - Verify `NowTabView` dynamic lyrics height expand/collapse keeps content properly sized/unclipped.
  - Verify rapid mid-morph tab switching and `ReducedMotion` leave sharp ClearType text with no stuck blur/cache artifacts.
  - Verify album-art adaptive spectrum colors, LocalSend LAN discovery/transfer, and multi-monitor move / Hz update.

- [ ] **Step 5: Commit benchmark results**

```powershell
git add docs/superpowers/plans/2026-12-26-smooth-vsync-animations-baseline.md; git commit -m "docs: record before/after 144Hz and A/B 60Hz animation perf benchmarks"
```
