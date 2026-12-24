# FloatingIsland — Satellite Persistence Across Collapse Levels & Stateful Arbitrator

**Date:** 2026-12-24
**Status:** Approved

## Intent
Decouple satellite visibility from the main island's collapse state. Previously, `LiveActivityArbitrator` blocked `AgentWorking`, `AgentWaitingApproval`, `Recording`, and `ActiveTransfer` inside `UltraThinStrip` (`24px`) and hid all satellites inside `AutoHidden`, causing active agents to disappear when the island collapsed to the spectrum strip and only reappear transiently during notifications.

## Approaches Considered
- **Option 1 — Stateful `LiveActivityArbitrator` in `Core` + unified `HeaderActivityChip` (Selected):**
  Adds incumbent hysteresis (`1.5s`), consistent priority and deduplication across `FullPill`, `UltraThinStrip`, and `AutoHidden` (`4px` dim strip + glowing satellite segment), moves the active non-Media activity into a single compact `HeaderActivityChip` when `Expanded`, and keeps all arbitration testable in `FloatingIsland.Core`.
- **Option 2 — Keep static arbitrator + add separate header chips (Rejected):**
  Lacks anti-flicker hysteresis on peer changes and risks crowding the expanded header alongside deferred `Incoming` / `Saved` pills.

## Approved Design

### Priority & Hysteresis
- Long-running activity priority order:
  `Recording > AgentWaitingApproval > Meeting > FocusTimer > ActiveTransfer > AgentWorking > Media`.
- `CameraMic` never appears as a satellite; it remains on the main island's fixed privacy dot (`ShowStandaloneMicDot`).
- Stateful incumbent hold: `1500ms` before switching to another active candidate. Immediate preemption occurs when:
  - the incumbent ends or moves onto the main island,
  - the incoming winner is `Recording` or `AgentWaitingApproval`, or
  - `FocusTimer` newly transitions from inactive to active.

### Collapse-Level Rules
- **`FullPill` (`36/44`):** Exclude the single activity currently displayed on `MainMode` (`Recording`, `AgentWorking`/`AgentWaitingApproval`, `Media`, `Meeting`, `ActiveTransfer`). During `TransientToast`, `SystemFlyout`, `Clock`, or `CameraMic`, do not exclude any long-running activity so satellites stay steady across toasts and solo activities shift cleanly onto the satellite.
- **`UltraThinStrip` (`24`, Notch height `20`):** Exclude `Media` only when `ShowSpectrumOnUltraThin` is `true`; all other long-running activities stay visible on the satellite even when running solo. Compact typography (`10–10.5px`) and icons (`10–12px`) prevent clipping inside `20px` Notch height.
- **`AutoHidden` (`4px` — Option A):** Main island renders as a dim `96×4px` strip near the top edge (`topOffset = 2px` Pill, `0px` Notch) with a subtle hairline indicator; satellite renders as a `24×4px` glowing segment at the same row `y`, `8px` horizontal gap, colored by activity kind. `IslandPointerTracker` hovers both the main strip and the satellite hit rect (`120ms` dwell → expand).
- **Hidden / Overlay States:** Hide the satellite in `Hidden` (fullscreen/game) and overlay states (`Expanded`, `DropToSend`, `IncomingApproval`, `QrShare`, `CaptureResult`).

### Expanded Header Chip (`HeaderActivityChip`)
- Replaces `HeaderFocusChip` with one unified chip representing the highest-priority non-Media activity (`Recording`, `AgentWaitingApproval`, `Meeting`, `FocusTimer`, `ActiveTransfer`, `AgentWorking`). `Media` is omitted because the Now tab already displays the player.
- Occupies space only while active; auto-compacts (hides icon, tighter padding) when both `Incoming` and `Saved` deferred pills are visible.
- Primary and secondary clicks reuse the exact same handlers as the satellite.

### Geometry Invariants (Unchanged)
- **Pill:** height `H`, same `topOffset`, corner `H/2`, horizontal gap `8px`.
- **Notch (`EarRadius = 6`):** `y = 4..H` (height `H - 4`), corner `(H - 4)/2`, bottom locked to main island bottom, horizontal gap `8px` from vertical body.
- Shadow stays unclipped (`BlurRadius = 9`, `Opacity = 0.20`, `ShadowDepth = 5`).
- Hit rectangle extends up to `y = 0` and `±4px` horizontally, matching `WM_NCHITTEST` and `SatelliteContainer`.

## Non-Goals
- Multi-satellite overflow (`+n`), side-flipping, or shifting the main island horizontally.
- Changes to Game Mode / exclusive fullscreen detection.

## Verification
- Unit tests covering `LiveActivityArbitrator` (3 collapse levels, toast steadiness, priority, `CameraMic` exclusion, `1.5s` hysteresis, `Expanded` header chip), `PillLayoutMath` (`AutoHidden` layout), and `IslandPointerTracker` (`AutoHidden` satellite hover dwell).
- Full Release test suite (`dotnet test`).
- Release packaging via `scripts\build-release.ps1 -Version 2.0.0`.
- Manual desktop verification across Pill and Notch at `FullPill`, `UltraThinStrip`, and `AutoHidden`.
