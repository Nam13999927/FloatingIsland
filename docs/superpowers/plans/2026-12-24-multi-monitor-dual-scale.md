# Multi-Monitor Follow-Primary, DPI Centering Fix & Dual Auto-Scale Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Ensure FloatingIsland automatically follows the Windows primary monitor across `Win+P` transitions without horizontal DPI drift, and scales cleanly across laptop/desktop resolutions using separate `CollapsedScale` and `PanelScale` factors.

**Architecture:** Introduce a pure `IslandScaleCalculator` in `FloatingIsland.Core` paired with `ScaleTransform` layers (`SatelliteLayer` under `MainIslandLayer`) inside an expanded `720×490` DIP canvas (`700×460` base layout centered at `360`). Keep `HeaderActivityChip` intact inside `ExpandedView`, enforce deterministic satellite clearance/reveal gating and single-pass hit-test coordinate scaling, and fix target-monitor DPI positioning plus legacy `DISPLAY1` migration.

**Tech Stack:** .NET 8 WPF (`net8.0-windows10.0.19041.0`), Win32 interop (`WM_DISPLAYCHANGE`, `SetWindowPos`, `GetDpiForMonitor`), CommunityToolkit.Mvvm, xUnit.

**Spec:** [2026-12-24-multi-monitor-dual-scale-design.md](file:///g:/FloatingIsland/docs/superpowers/specs/2026-12-24-multi-monitor-dual-scale-design.md)

## Global Constraints
- `CollapsedScale = clamp(LogicalHeight / 1014.0, 0.75, 1.00)`.
- `PanelScale = clamp(min(LogicalHeight / 1080.0, 0.36 * LogicalWidth / 620.0), 0.75, 1.00)`.
- Manual `IslandScale` replaces Auto completely (no compounding) and is clamped to `[0.75, 1.00]` in `0.05` steps.
- Fixed canvas `720 × 490` DIP, base layout `700 × 460` DIP, pivot `(350, 0)` in layer space mapping to `(360, 0)` in canvas space.
- `Expanded` and `DropToSend` use `PanelScale`; all states with base body width `≤ 400` DIP (`AutoHidden`, `UltraThinStrip`, `FullPill`, `CaptureResult`, `QrShare`, `IncomingApproval`) use `CollapsedScale`.
- Keep `HeaderActivityChip` unchanged inside `ExpandedView`.
- Never pass `keepOpenRect` to `WM_NCHITTEST`.
- Release packaging via `scripts\build-release.ps1 -Version 2.1.0` without killing any running `FloatingIsland.exe`.

## Review Focus
- `TopDragCatchStrip` height stays `>= 3.0` DIP even at `CollapsedScale = 0.75` (never `2.25`).
- Single-pass `ScaleRectAroundTopCenter` ensures no double-scaling of shell, satellite, or pointer coordinates.
- Satellite opacity cannot exceed clearance cap during exit morph and never overlaps `MainIslandLayer` (0% overlap cutoff).
- `WM_DPICHANGED` firing synchronously inside `SetWindowPos` triggers retry instead of being silently dropped.
- Legacy `settings.json` with implicit `\\.\DISPLAY1` and no `monitorSelectionVersion` migrates cleanly to Auto Primary (`null`), while v2 pinned monitors persist.

---

### Task 1: `IslandScaleCalculator` + Unit Tests (TDD)
- [ ] Write `src/FloatingIsland.Tests/Notch/IslandScaleCalculatorTests.cs` covering all 11 screens, invalid inputs, `ResolveScales`, `UsesPanelScale`, `ScaleRectAroundTopCenter`, `ComputeTopDragCatchStripRect`, `ComputeSatelliteClearanceDip`, `ComputeSatelliteExitOpacityCap`, `CanRevealSatelliteAfterCollapse`.
- [ ] Implement `src/FloatingIsland.Core/Notch/IslandScaleCalculator.cs`.
- [ ] Run `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter IslandScaleCalculatorTests`.

### Task 2: `IslandPointerTracker` Updates + Unit Tests (TDD)
- [ ] Add tests in `src/FloatingIsland.Tests/Notch/IslandPointerTrackerTests.cs` for `topDragStripRect: null` click-through, `FullPill` mid-morph union, and `TopTriggerStripRect`.
- [ ] Update `src/FloatingIsland.Core/Notch/IslandPointerTracker.cs` (`TopTriggerStripRect`, `FullPill`/`UltraThinStrip` union, nullable `topDragStripRect`).
- [ ] Run `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter IslandPointerTrackerTests`.

### Task 3: `AppSettings` & `SettingsStore` Migration + Unit Tests (TDD)
- [ ] Add tests in `src/FloatingIsland.Tests/Config/SettingsStoreTests.cs` for v2 defaults, legacy `DISPLAY1` migration, and v2 pinned monitor + manual scale round-trip.
- [ ] Update `src/FloatingIsland.Core/Config/AppSettings.cs` and `src/FloatingIsland.Core/Config/SettingsStore.cs`.
- [ ] Run `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter SettingsStoreTests`.

### Task 4: Platform Windowing Helpers
- [ ] Add `WM_DISPLAYCHANGE = 0x007E` to `NativeMethods.cs` and `WmDisplayChange` to `WindowActivationHelper.cs`.
- [ ] Add `AutoPrimaryDeviceName = ""` and `CreateAutoPrimaryOption()` to `MonitorInfoHelper.cs`.

### Task 5: `SpringAnimator` Opt-In Frame-Time Telemetry
- [ ] Record frame deltas in `SpringAnimator.cs` only when `FLOATINGISLAND_PERF_LOG=1` and append burst `avg / p95 / max` ms to `%LocalAppData%\FloatingIsland\morph-perf.log`.

### Task 6: `NotchWindow.xaml`, `NotchWindow.xaml.cs` & `App.xaml.cs`
- [ ] Update `NotchWindow.xaml` to `720×490`, put `SatelliteLayer` before `MainIslandLayer` (both `700` DIP centered, `ScaleTransform` anchored at `(350, 0)`), keep `TopDragCatchStrip` directly on `RootGrid` outside transforms, leave `HeaderActivityChip` untouched.
- [ ] Update `NotchWindow.xaml.cs` for target-monitor DPI placement, `_pendingRepositionAfterDpi` retry guard, `WM_DISPLAYCHANGE`, `MonitorConfigurationChanged`, `MainScale` spring channel, single-pass `ScaleRectAroundTopCenter`, satellite clearance cutoff & reveal gate, `TopDragCatchStrip` per-group toggle, scaled `trailingGuard`.
- [ ] Wire `MonitorConfigurationChanged` in `App.xaml.cs`.

### Task 7: Settings UI (`SettingsViewModel.cs` & `SettingsWindow.xaml`)
- [ ] Add Auto Primary option without overwriting `null`, plus `Tự động` / `Tùy chỉnh` island scale segmented control, conditional `75%–100%` slider, and live `ScaleStatusCaption`.

### Task 8: Full Test Suite, Release Build & Verification Report
- [ ] Run `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj -c Release`.
- [ ] Run `powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version 2.1.0`.
- [ ] Report clickable artifact links and honest on-device verification checklist for `2560×1600 @ 175%` (frame-time log, 100% crop screenshots, `Win+P` toggle).
