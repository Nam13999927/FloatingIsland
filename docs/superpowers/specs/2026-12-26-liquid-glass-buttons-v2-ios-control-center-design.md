# iOS Control Center Clear Liquid Glass Buttons (v2) — Design Spec

- **Date:** 2026-12-26
- **Branch:** `feat/liquid-glass-theme`
- **Status:** Draft — awaiting user approval before planning/implementation
- **Supersedes (visual & track behavior):** `docs/superpowers/specs/2026-12-26-liquid-glass-buttons-design.md`

---

## 1. Intent & Target Look

Replace the dark navy, opaque-ish fills currently used by `LiquidGlassButtonStyleMath.cs` (`#161A24`–`#222736`, alpha 61–85%) with the visual feel of **resting buttons in the iPhone Control Center** (flashlight, QR, battery):

- **Neutral-cool translucent white glass wash (~18–20% white):** Blends over the dark `#18181E` track backdrop to approximately **RGB 63–70** (matching measurements from the user's reference screenshot), with no heavy gradient, no colored tint, and no dark plastic backing.
- **One crisp, thin directional specular rim:** Bright white at the top-left fading lightly around the mid-edge with a subtle catchlight on the bottom-right edge. Crisp `#FFFFFF` text/icon foreground.
- **Strict "Cách 1" activation (Selected / Interacted Only):**
  - On selection tracks, **only the currently selected item** wears the clear glass pill. Unselected items stay flat and open (hover only lifts icon/text foreground).
  - Standalone buttons without a selected state remain flat/clean at rest and light up with clear glass on **hover, press, or keyboard focus (`Tab`)**.
- **Single shared sliding glass pill (`LiquidGlassSelectionTrack`):** One clear glass pill springs smoothly between items across all 3 selection tracks on `NotchWindow` with pure `(X, Width)` physics and zero squash distortion.

---

## 2. Goals, Non-Goals, and Anti-Goals

### Goals
- Deliver authentic neutral-cool clear translucent glass matching iPhone Control Center on `NotchWindow`.
- Enforce strict Cách 1 activation with full keyboard focus parity (`IsKeyboardFocused || IsKeyboardFocusWithin`).
- Add a single shared pure-spring sliding glass pill (`LiquidGlassSelectionTrack`) across all 3 selection tracks without double-glass layering.
- Track live target bounds accurately during `ExpandingNavTabButton` label expand/collapse, dynamic content width changes (`Agent · Review`, `Focus` dot), and `PanelScale`/DPI changes.
- Cache frozen WPF `Brush`, `Pen`, and `Geometry` resources in `GlassBorder` and report **measured before/after idle RAM and CPU**.
- Maintain WCAG AA (`>= 4.5:1`) legibility across `Obsidian`, `MidnightGlass`, `AdaptiveTint`, and `LiquidGlass` (including worst-case bright wallpaper scrim).

### Non-Goals
- No per-button DirectComposition/HLSL refraction shader.
- No visual changes to `SettingsWindow` (remains 100% flat).
- No new Settings toggles (reuses existing `LiquidGlassButtonsEnabled`).

### Anti-Goals
- **No 5-layer optical clutter** on 20–32 DIP controls (scaled down to ~20–27 DIP at lower `PanelScale`):
  - **NO outer drop shadow** (gets clipped inside 2–4 DIP track padding and `GlassBorder` bounds).
  - **NO heavy top meniscus sheen band**.
  - **NO separate bottom caustic bounce band**.
  - **NO 2–7% horizontal squash-and-stretch** (bleeds onto adjacent labels inside tight selection tracks).
- **NO double-layered glass:** Never draw both a sliding track pill and an item's own `GlassBorder` / `NavActiveBgBrush`.
- **NO unmeasured "0 MB RAM / 0% CPU" claims:** Idle memory and CPU numbers must be measured before and after implementation.

---

## 3. Approaches Considered

| Approach | Summary | Trade-offs | Decision |
| --- | --- | --- | --- |
| **A. Static `GlassBorder` clear material only** | Upgrade button fills to neutral-cool translucent white + thin rim, no sliding pill. | Simplest and lowest code surface, but switching tabs/segments feels abrupt rather than liquid. | Not selected |
| **B. Refined Clear Glass + Pure-Spring `LiquidGlassSelectionTrack`** | iPhone Control Center clear translucent glass (no shadow/meniscus/caustic/squash) + one shared pure-spring sliding pill on `(X, Width)`. | Smooth liquid transition with clean minimal optics; requires live bounds tracking and self-glass suppression inside tracks. | **Selected** |
| **C. Per-button DComp/HLSL refraction shader** | Real backdrop refraction shader per button. | Invisible over solid dark `Obsidian`/`MidnightGlass` shells; high GPU/RAM overhead and resize/sync drift risk. | Rejected |

---

## 4. Material & Contrast Specification (`LiquidGlassButtonStyleMath`)

### 4.1 Dark Themes (`Obsidian`, `MidnightGlass`, `AdaptiveTint`) & Tracked Pills on `LiquidGlass` (`Tab` / `Segment` inside `NavTrackBgBrush` `#660C1018`)
- **Fill (neutral-cool translucent white, no heavy gradient):**
  - Active at rest: `FillTop = (0x34, 0xF4, 0xF7, 0xFC)` (~20.4%), `FillBottom = (0x2A, 0xEB, 0xF0, 0xF8)` (~16.5%).
  - Hover / Keyboard focus: subtle lift (`FillTop` alpha `0x3E`, `FillBottom` alpha `0x32`).
  - Press: `FillTop` alpha `0x46`, `FillBottom` alpha `0x38`.
  - Contrast check:
    - Over dark track `#18181E`: blends to ~RGB 64–70, `#FFFFFF` text contrast **`~9.5:1`**.
    - On `LiquidGlass` over worst-case white wallpaper (`#6B6B6B` HLSL scrim + 40% `#660C1018` `NavTrackBgBrush` ≈ `#46464A`): `#FFFFFF` text contrast **`~5.3:1`** (`>= 4.5:1`).
- **Rim:** 1px directional Fresnel stroke (`RimTopLeft` crisp white alpha `~140–185`, airy mid-edge, subtle `RimBottomRight` catchlight alpha `~55–85`).
- **Optics:** Zero outer shadow, zero heavy meniscus (`SheenTop` disabled or alpha `<= 8`), zero caustic band.
- **Pointer spotlight:** Subtle radial specular highlight (`PointerGlowOpacity ~0.08–0.12`) only while hovered/pressed.

### 4.2 Standalone Controls Outside `NavTrackBgBrush` on `LiquidGlass` (Option A — User Selected)
Applies to `Circle`, `Secondary`, `Subtle`, and `Card` when `IsLiquidGlassTheme == true` and not inside a `NavTrackBgBrush` track:
- Lower neutral-cool white tint (**~8–10% white**):
  - `Circle` / `Secondary` / `Subtle`: `FillTop` alpha `0x16`–`0x1A`, `FillBottom` alpha `0x10`–`0x14`.
  - `Card`: `FillTop` alpha `0x14`, `FillBottom` alpha `0x0E`.
- Same crisp 1px directional Fresnel rim.
- Ensures `#FFFFFF` text (and `Card` `#E0FFFFFF` secondary text) maintains **`>= 4.5:1`** even directly over the bare worst-case `#6B6B6B` bright-wallpaper HLSL scrim.

### 4.3 Special Surfaces & System Accessibility
- **`Primary` CTA (`Start Focus`):** Retains luminous frosted white (`#F7FAFE` → `#DCE6F2`) with `#0C0E14` dark ink (`>= 7:1`).
- **`Tinted` / semantic fills (`HeaderActivityChip`, colored status badges):** Preserves semantic base color + thin Fresnel rim and subtle hover sheen. Applies dark backing **only** on `LiquidGlass` theme or `ReduceTransparency` — no heavy black backing plate darkening chips on `Obsidian`/`MidnightGlass`.
- **`ReduceTransparency`:** Opaque frosted silver-slate (`#3A404D` → `#2F3440`, `>= 7:1` contrast with `#FFFFFF`).
- **`HighContrast`:** Glass disabled (`ShouldRenderGlass = false`) and sliding pill hidden.

---

## 5. Activation Rules (Strict Cách 1 + Keyboard Focus)

| Surface Kind | At Rest (Unselected) | Selected (`IsActiveSurface`) | Hover / Press | Keyboard Focus (`Tab`) |
| --- | --- | --- | --- | --- |
| Tracked `Tab` / `Segment` (`Now..Capture`, `Lyrics/Agent/Focus`, `Agents/Focus`) | Flat & open (no glass) | Shared sliding glass pill | Unselected: icon/text foreground lifts to `TextPrimaryBrush` (no pill). Selected: subtle pill lift + pointer spotlight. | Same visual prominence as hover (or active lift if selected). |
| Standalone `Circle` (`⚙`), `Secondary`, `Subtle`, `Card` | Flat & clean (`ShouldRenderGlass = false`) | N/A | Clear glass ON + subtle spotlight | Clear glass ON (`IsKeyboardFocused \|\| IsKeyboardFocusWithin`) |
| Selection chips (`15m/25m/45m`, Capture mode cards) | Flat & clean | Clear glass ON | Clear glass ON + subtle lift | Clear glass ON |

Non-color selection cues remain intact: `FontWeight="SemiBold"`, `SelectionFgBrush`/`TextPrimaryBrush` foreground contrast, and `ExpandingNavTabButton` label reveal.

---

## 6. Sliding Pill Architecture

### 6.1 Pure Spring Physics (`src/FloatingIsland.Core/Theme/LiquidGlassSelectionMath.cs`)
- Damped spring integrator stepping `(X, Width)` and their velocities `(Vx, Vw)` toward live target bounds `(TargetX, TargetWidth)`.
- Clamped frame `dt` to prevent instability across stalls/wakeups.
- Settle threshold: `|posErr| <= 0.25 DIP` and `|vel| <= 1.0 DIP/s` on both `X` and `Width`, snapping cleanly to exact target when settled.
- **Zero squash-and-stretch distortion** (pure horizontal slide + width interpolation only).

### 6.2 Track Control (`src/FloatingIsland.App/Controls/LiquidGlassSelectionTrack.cs`)
- Hosts:
  1. An underlay `Canvas` with `IsHitTestVisible="False"` (excluded from child layout measure/arrange so it never shifts items or steals clicks) containing a single shared `GlassBorder` (`Variant="Tab"`, `IsActiveSurface="True"`, `CornerRadius="{TemplateBinding PillCornerRadius}"`).
  2. The track's interactive items layered above the underlay so colored status dots (`Review` amber, `Focus` indigo) and text always render **above** the glass pill.
- **No double-glass (inherited attached properties):**
  - `IsInsideSelectionTrack` (inherited bool): tells descendant `GlassBorder` items inside the track to suppress their own glass rendering when `GlassButtonChrome.IsScopeEnabled == true`.
  - `IsItemSelected` (bool attached property, with automatic support for `ExpandingNavTabButton.IsActive`): identifies which item the sliding pill tracks.
  - Item templates inside tracked bars must also suppress their flat `NavActiveBgBrush` background while `GlassButtonChrome.IsScopeEnabled == true` (and `IsInsideSelectionTrack == true`).
- **Scope-off / High Contrast fallback:** When `GlassButtonChrome.IsScopeEnabled == false` (including `HighContrast` or `LiquidGlassButtonsEnabled == false`), the sliding pill is `Collapsed` and individual buttons seamlessly revert to their default flat `NavActiveBgBrush`.
- **Live bounds tracking & lifecycle:**
  - `CompositionTarget.Rendering` attaches **only while moving** and unsubscribes immediately upon settling.
  - Each active frame samples live `TransformToAncestor(this)` bounds of the selected item so the pill tracks `ExpandingNavTabButton` label expansion/collapse smoothly without lag.
  - Auto-retargets on `LayoutUpdated` / active item `SizeChanged` when item width changes without changing selection (e.g., `Agent · Review` badge appearing, `Focus` dot toggling, `PanelScale`/DPI changes).
  - **Snap (no slide animation):**
    - On first layout after load.
    - On `IsVisibleChanged` transitioning `false -> true` (e.g., switching `Lyrics/Agent/Focus` ↔ `Agents/Focus`, or reopening the Island).
    - When `!SystemParameters.ClientAreaAnimation` (Windows Reduce Motion).
- **Applied to all 3 selection tracks:**
  1. `NotchWindow.xaml` top navigation bar (`Now · Clipboard · LocalSend · FileTray · Notes · Capture`).
  2. `NowTabView.xaml` media-active segment bar (`Lyrics · Agent · Focus`).
  3. `NowTabView.xaml` no-media segment bar (`Agents · Focus`).

---

## 7. Resource Caching, Performance Measurement & Verification

### 7.1 `GlassBorder` Resource Caching
- Cache frozen `Brush` (fill, rim), `Pen` (rim, semantic rim), and rounded-rect `Geometry` inside `GlassBorder`.
- Invalidate cached body/rim/geometry only when the resolved surface spec, control size, or `CornerRadius` changes.
- Only allocate/update the radial pointer highlight brush while hovered/pressed/focused and when normalized pointer movement exceeds the `0.005` threshold.

### 7.2 Performance Measurement (Mandatory)
- Capture actual **idle Working Set / Private Bytes (RAM)** and **idle CPU %** measurements before and after the change (with Island idle on `Obsidian` and `LiquidGlass`) and report real figures in the completion summary.

### 7.3 Automated Test Coverage
- `LiquidGlassButtonStyleMathTests`: verify neutral-cool ~18–20% fill on dark/tracked surfaces, ~8–10% Option A standalone `LiquidGlass` fills, WCAG AA `>= 4.5:1` across all states and themes, zero heavy meniscus/shadow, `ReduceTransparency`, `HighContrast`, keyboard focus activation, and dark-backing scoping for `Tinted` chips.
- `LiquidGlassSelectionMathTests`: spring convergence, `dt` clamping, settle threshold, retargeting mid-flight, zero squash invariant.
- `GlassButtonChromeWpfTests` (STA): keyboard focus activation parity, `IsInsideSelectionTrack` suppression (no double-glass), `HighContrast` suppression.
- `LiquidGlassSelectionTrackWpfTests` (STA): initial snap, animated slide toward new selection, live retarget on width change without selection change, snap on `IsVisibleChanged (false -> true)`, snap on Reduce Motion, scope-off hides pill and restores flat `NavActiveBgBrush`, underlay `IsHitTestVisible == false`.
- Full `dotnet test src\FloatingIsland.Tests\FloatingIsland.Tests.csproj`.

### 7.4 Release Packaging
- After implementation and tests pass, run `powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version 2.2.0` per `G:\FloatingIsland\AGENTS.md` (without killing any running `FloatingIsland.exe`).

---

## 8. Left to the Builder
- Exact XAML resource/template plumbing for suppressing `NavActiveBgBrush` when `IsInsideSelectionTrack` and `GlassButtonChrome.IsScopeEnabled` are both true (keep existing templates clean and DRY).
- Exact spring stiffness/damping constants tuned for crisp ~180–260ms Apple-like settling with minimal/no overshoot inside tight tracks.
- Whether `LiquidGlassSelectionTrack` inherits from `Border` or `Grid`/`Decorator` so long as the underlay `Canvas` never alters child measure/arrange or hit-testing.
