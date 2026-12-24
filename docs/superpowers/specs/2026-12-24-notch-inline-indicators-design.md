# Notch Inline Indicators Design (Pill-Only Satellite)

Date: 2026-12-24
Status: Approved

## Intent
Keep the floating satellite pill strictly for `IslandShape.Pill` (Dynamic Island), where a detached pill floating 8px from the top edge reads naturally. For `IslandShape.Notch` (MacBook-style attached notch with concave ears), eliminate floating satellites entirely and surface background activity and privacy indicators cleanly inside the main Notch body via two ultra-compact trailing slots.

## Scope & Decisions
- **`IslandShape.Pill`**: Unchanged. Keeps detached floating satellite pill across `FullPill`, `UltraThinStrip`, and `AutoHidden`, plus the 2-icon (Mic / Camera) privacy cluster.
- **`IslandShape.Notch`**:
  - **Floating satellite disabled**: `SatelliteContainer` is always collapsed and non-hit-testable.
  - **`AutoHidden` (4px)**: Keeps only the single main thin strip (no detached satellite segment).
  - **`Expanded` (panel open)**: Keeps existing header activity chip behavior unchanged.
  - **`FullPill` (36px/44px) & `UltraThinStrip` (24px)**: Adds a 2-slot compact trailing cluster inside the right edge of the main Notch body:
    - **Slot 1 — Single inline activity icon (`18×18` button, 14px max icon, zero text/timer)**
      - Arbitrated via `LiveActivityArbitrator` with the existing 1.5s incumbent hold and urgent preemption, skipping whatever activity already occupies the main face.
      - Priority order:
        1. `Recording` → 6px pulsing red dot (static amber when paused), click opens Capture.
        2. `AgentWaitingApproval` → 14px agent logo with 5px amber corner dot, click opens Now → Agent.
        3. `FocusTimer` → 12px `IconTimer` (indigo; amber when paused), click opens Focus, right-click toggles pause/resume.
        4. `ActiveTransfer` → 12px `IconSend` (accent blue), click opens LocalSend.
        5. `AgentWorking` → 14px agent logo only (no elapsed text), hover shows workspace + elapsed, click opens Now → Agent.
      - **Hidden secondary `Media`**: Background music is omitted from Slot 1 when another activity owns the main face.
      - **Merged `Meeting`**: Background meeting is represented by Slot 2's privacy dot rather than duplicating Slot 1.
    - **Slot 2 — Single Apple Privacy dot (`14×18` button, 6px dot, fixed & never occluded by Slot 1)**
      - Green (`#22C55E`) when Camera is active (including Camera + Mic).
      - Amber (`#F59E0B`) when only Mic is active.
      - Gray (`#6B7280`) when Mic is muted.
      - Hidden automatically when the main Notch face is `Meeting` or `CameraMic`.
      - Hover shows combined privacy tooltip; click toggles mic mute when mic is active, otherwise opens Camera privacy settings.
    - **`PillCameraMicHost` (when `CameraMic` owns main Notch face)**: Uses the same single 6px Apple dot on Notch (Pill keeps its 2 shape icons).

## Width & Interaction
- `PillLayoutMath.AddNotchInlineIndicatorsWidth`:
  - Slot 1 only: `+26px`
  - Slot 2 only: `+22px`
  - Both slots: `+44px`
- Trailing hover guard extends to `ContentHost.Padding.Right + 48px` when both Notch slots are visible (otherwise `+32px`) so clicking inline indicators does not accidentally trigger hover expand.
- Live shape switching (`Pill` ↔ `Notch`) in Settings resets the arbitrator and updates cleanly.

## Verification
- Unit tests in `LiveActivityArbitratorTests` and `PillLayoutMathTests` covering Notch inline priority, hidden secondary Media, merged Meeting, privacy dot coexistence, hysteresis, and width budgets (including `FullPill` with Pill Lyrics + both Notch slots + ears within the 700px canvas).
- Release build (0 warnings, 0 errors), full test suite, `scripts\build-release.ps1`, and live startup smoke test confirming no crash.
