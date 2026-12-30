# Apple Music / iOS 18.2 Dynamic Island Waveform Design

## Intent & Why
Upgrade FloatingIsland's music waveform to feel and look like Apple Music / iOS 18.2 Dynamic Island (`MRUWaveform*` + `kmgcc/apple-like-waves`) in rhythm, spring dynamics, organic capsule geometry, and blurred album-artwork color masking — without widening any island surface or bloating Settings.

## Goals
- Replace the 4-band EMA waveform with a calibrated **2048-pt 6-band octave FFT** (`[20, 81, 170, 527, 1500, 4500, 10000] Hz`) with 3-tap transient punch boost and soft deadband gating.
- Add **Soft Bounded Auto-Gain** for Windows WASAPI loopback so low system volume stays lively without inflating silence or noise floor.
- Drive capsule height and width with a **closed-form 2nd-order damped harmonic oscillator** (`Playing: 0.325s / 0.83`, `Paused: 0.60s / 1.0`, sub-stepped at `120 Hz`).
- Render 6 capsules with Apple's **50% bar / 50% gap** slot ratio, **+14.5% width expansion** at peak, and **circular dots at rest / when paused**.
- Mask **blurred, saturation-boosted, luminance-balanced album artwork** seamlessly across all 6 bars with a **0.5s crossfade** on track change.
- Stop the render loop (`0% CPU`) once springs, crossfade, and fallback color transitions settle.

## Non-Goals
- No extra Settings sliders/toggles (keep the single Music Spectrum toggle).
- No widening of `FullPill`, `UltraThinStrip`, or `Satellite` containers (`Satellite` remains `76px`).
- Do not remove existing static `WasapiSpectrumService.ComputeBands(...)` helpers used by legacy unit tests.

## Approaches Considered
1. **Approach 1 — Full Apple Pipeline + Windows Soft Bounded Auto-Gain (Selected):**
   - Port `apple-like-waves` 2048-pt 6-band DSP + transient punch + `CapsuleSpringSolver` + `MRUWaveformView` blurred/luminance-balanced artwork mask, adding bounded RMS auto-gain for Windows loopback volume.
   - Trade-off: Touches DSP, renderer, and artwork pipeline, but delivers the authentic Apple Music / Dynamic Island feel across rhythm, bounce, and color.
2. **Approach 2 — Apple DSP & Spring with 6 Flat Palette Bars:**
   - Skip blurred artwork masking and expand `AlbumPaletteExtractor` from 4 to 6 flat colors.
   - Trade-off: Simpler artwork path, but bars look like separate flat sticks instead of Apple's unified soft wash.
3. **Approach 3 — Lightweight 6-Bar + Spring on Legacy 1024-pt FFT:**
   - Upgrade only rendering/spring while keeping 1024-pt FFT and legacy AGC.
   - Trade-off: Fastest change, but misses bass resolution and transient punch feel.

## Specifications
### DSP (`AppleWaveformAnalyzer`)
- `FftSize = 2048`, `HalfSize = 1024`, `BandCount = 6`, periodic Hann window, `CoherentGainFactor = 2 * sqrt(8/3)`.
- `BaseEdges = [20, 81, 170, 527, 1500, 4500, 10000] Hz`
- `WindowCalibration = [1.828, 1.765, 1.324, 1.351, 1.369, 1.424]`
- `Gains = [0.706, 0.706, 0.433, 0.433, 0.339, 0.300]`
- `Exponents = [1.15, 0.85, 0.75, 0.85, 0.70, 0.75]`
- `Punch = [3.45, 2.07, 3.45, 11.5, 1.38, 1.38]`, `PunchBase = 1.05`
- `ReferenceKernel = [0.5, 0.3, 0.2]`, `SlowTau = 0.8s`, `GateLow = 0.35`, `Deadband = [0.01, 0.06]`
- Windows Soft Bounded Auto-Gain: `TargetRms = 0.18`, `SilenceRmsFloor = 0.0018`, `MinAutoGain = 0.65`, `MaxAutoGain = 6.5`, attack `0.15s`, release `3.0s`, silence relaxation `1.5s`.
- Live emit interval: `16 ms` (`~60 Hz`), warmup threshold `256` samples.

### Spring & Geometry (`CapsuleSpringSolver`, `CapsuleWaveformLayout`)
- `omega = 8.95 / duration`.
- `Playing`: `duration = 0.325s`, `damping = 0.83`.
- `Paused`: `duration = 0.60s`, `damping = 1.0` (settles to 6 circular dots at `opacity = 1.0`).
- Slot division: `slotW = W / 6`, `baseW = slotW * 0.5`, `minH = min(baseW, H)`, `maxH = max(minH, H * 0.92)`, `w = baseW * (1 + 0.145 * v)`, `cornerRadius = w / 2`.

### Artwork Mask (`WaveformArtworkProcessor`)
- Input: `32×32` BGRA32 decoded on background thread.
- 3-pass separable box blur (`radius = clamp(min(W, H) / 6, 1, 8)` -> `5` on `32×32`).
- `BaseSaturation = 1.65`, `MinArtworkLuminance = 0.34`, `MaxArtworkLuminance = 0.82`, `DarkFloorByte = 36`.
- Crossfade duration: `0.5s`; fallback smoothly to `BarColors` gradient or `BarBrush` when no artwork is available.

### Layout (Zero Island Widening)
| Host | Old | New | Notes |
|---|---|---|---|
| FullPill (`OuterSpectrumBars`) | `24×14` | `24×16` | Exact Dynamic Island ratio (`2px` bar / `2px` gap) |
| UltraThinStrip | `24×12` | `24×13` | Centered inside `24px` strip (reverts to clock on pause) |
| Satellite Media (`76px`) | `20×12` (`8px` gap) | `22×14` (`6px` gap; UltraThin `20×11`) | Content width stays `48px` |
| Settings Preview | `24×14` | `24×16` | Gradient matching sample `#EC4899 → #F59E0B` cover |

## Verification
- Unit tests for `AppleWaveformAnalyzer`, `CapsuleSpringSolver`, `CapsuleWaveformLayout`, `WaveformArtworkProcessor`, and `WasapiSpectrumService` live 6-band emission.
- Full test suite: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --nologo --verbosity minimal` (0 failed).
- Release build: `powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version 2.4.1` (Exit code 0).
