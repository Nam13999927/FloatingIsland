# Liquid Glass Satellite Droplet Merge & Split Design

## Intent & Why
Eliminate the upward/downward top-edge bulge ("gợn nhẹ lên phía trên đảo") when the satellite pill merges into the main island under Liquid Glass, and achieve an iPhone Dynamic Island-like smooth water-droplet merge and split animation in both scenarios:
1. Satellite auto-dismissal while the main island is collapsed.
2. Main island expansion swallowing the satellite pill.

## Scope, Constraints & Anti-Goals
- **In scope:** `IslandTheme.LiquidGlass` + `IslandShape.Pill` + `LiquidGlassMorphingEnabled == true` + `!ReducedMotion`; covers both merge (exit) and split-out (spawn) symmetrically.
- **Out of scope / unchanged:** GPU constant buffer (`GlassParams`) layout remains unchanged; non-LiquidGlass themes (`Obsidian`, `MidnightGlass`, `AdaptiveTint`), `Notch` shape, `ReducedMotion`, and `AutoHidden` retain their existing behavior.
- **Anti-goal:** No bulge above the top edge or below the bottom edge of the island at any height (`FullPill`, `UltraThinStrip`, or during `Expanded`); no main-island width oscillation/jiggle.

## Approaches Considered
1. **C#-only `MorphK` bell curve** — Minimal diff, but forces the bridge off too early on contact and leaves long satellites fading half-exposed.
2. **Shader vertical-envelope clamping + Dynamic Island droplet trajectory (Selected)** — Eliminates the top/bottom bulge mathematically via a vertical smoothstep window in `LiquidGlassComposite.ps.hlsl`, caps and tapers `MorphK` in a height-scaled bell curve, tucks a contracted solid-glass droplet fully inside the main island, and separates inner content opacity from glass shell opacity.
3. **Approach 2 + main-island horizontal swell impulse** — Adds volume-conservation bounce, but risks jitter when main island width changes concurrently.

## Approach 2 Details
1. **Shader (`LiquidGlassComposite.ps.hlsl`):** Combine main and satellite SDFs through `CombineMorphSdf`, multiplying `MorphKPx` by a vertical `smoothstep` envelope that goes to `0` exactly at `envTop` and `envBottom`. Top/bottom edges remain perfectly flat while the concave bridge forms smoothly through the middle.
2. **Math (`LiquidGlassMath.cs`):**
   - `ComputeMorphRadiusDip` uses a bell curve over `gapDip`: `0` at rest (`>= cutoffGap`), peaks near contact (`gapDip = 0`), and tapers smoothly back to `0` on deep overlap. Amplitude scales with `minHeightDip` (`Clamp(effectiveH * 0.52, 4.0, MaxMorphRadiusDip)`).
   - `ComputeDropletContractedWidthDip`, `ComputeSatelliteMorphSpawnX`, and `ComputeSatelliteMorphExitX` contract wide satellites into a compact circular droplet and compute clamped spawn/exit positions strictly inside the main island bounds.
   - `ComputeDropletContentVisibility` gates inner content opacity by gap so icons/text vanish before crossing the main island rim and fade in cleanly upon detachment.
   - `IsSatelliteAbsorbedInMain` checks full containment with tolerance for zero-pop completion.
3. **Choreography (`NotchWindow.xaml.cs`):**
   - Add `"SatContentOpacity"` spring channel and widen `"SatScale"` clamp to `[0.65, 1.05]`.
   - On exit (merge): keep glass shell solid (`SatOpacity -> 1.0`), fade content fast (`SatContentOpacity -> 0.0`), contract to droplet (`SatWidth -> dropletW`, `SatScale -> 0.80`, `SatCorner -> _curSatH / 2.0`), slide inside main island bounds (`SatX`, `SatTop` tracking main island dynamically without pulling backward during expansion), and complete exit cleanly once absorbed with `morphKDip <= 0.15` and content faded (with `OnAnimatorSettled` safety net).
   - On spawn (split-out): start tucked inside main island as a compact droplet (`SatOpacity = 1.0`, `SatContentOpacity = 0.0`, `SatScale = 0.80`), pull out with concave bridge, expand to target width, and reveal content.
