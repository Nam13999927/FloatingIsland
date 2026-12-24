# Satellite Persistence Across Collapse Levels & Stateful Arbitrator Plan

> **Spec:** [2026-12-24-satellite-persistence-arbitrator-design.md](file:///G:/FloatingIsland/docs/superpowers/specs/2026-12-24-satellite-persistence-arbitrator-design.md)

**Goal:** Decouple satellite visibility from the main island's collapse state with a stateful arbitrator, `AutoHidden` thin strip + glowing segment, and unified `HeaderActivityChip`.

## Checklist
- [x] **Task 1:** Update `LiveActivityModels`, make `LiveActivityArbitrator` stateful with `1.5s` hysteresis and unified rules, extend `PillLayoutMath` with `AutoHidden` strip constants/layout, and allow `IslandPointerTracker` `AutoHidden` hover on satellite hit rect.
- [x] **Task 2:** Wire stateful `_arbitrator`, `IsSatelliteAutoHidden`, `HeaderActivityKind`, `IsHeaderActivityCompact`, and shared primary/secondary activity click commands in `NotchViewModel`.
- [x] **Task 3:** Update `NotchWindow.xaml` and `NotchWindow.xaml.cs` with `AutoHiddenStripView`, `SatelliteAutoHiddenBar`, refined `UltraThinStrip` satellite typography, unified `HeaderActivityChip`, and reactive refresh triggers including `ActiveSatelliteKind`.
- [x] **Task 4:** Update `LiveActivityArbitratorTests`, `PillLayoutMathTests`, and `IslandPointerTrackerTests`, build and run full test suite.
- [x] **Task 5:** Run `scripts\build-release.ps1 -Version 2.0.0` and report clickable artifact links + manual verification checklist.
