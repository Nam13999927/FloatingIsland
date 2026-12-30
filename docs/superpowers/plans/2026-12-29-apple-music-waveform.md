# Apple Music / iOS 18.2 Dynamic Island Waveform Implementation Plan

**Goal:** Upgrade FloatingIsland's music waveform to faithfully reproduce Apple Music / iOS 18.2 Dynamic Island (`MRUWaveform*` + `kmgcc/apple-like-waves`) without widening any island container.

**Spec:** [2026-12-29-apple-music-waveform-design.md](../specs/2026-12-29-apple-music-waveform-design.md)

## Tasks
1. **Core DSP (`AppleWaveformAnalyzer.cs`)** + `AppleWaveformAnalyzerTests.cs`
   - 2048-pt Hann-windowed FFT, 6 octave bands, calibration, 3-tap transient punch, soft deadband, Windows Soft Bounded Auto-Gain.
2. **Spring & Geometry (`CapsuleSpringSolver.cs`, `CapsuleWaveformLayout.cs`)** + `CapsuleSpringAndLayoutTests.cs`
   - Analytical 2nd-order damped harmonic oscillator (playing `0.325s/0.83`, paused `0.60s/1.0`, `120 Hz` sub-stepping).
   - Apple 6-bar capsule metrics (`baseW = slotW * 0.5`, `+14.5%` peak width expansion, circular dot at rest).
3. **Artwork Processor (`WaveformArtworkProcessor.cs`)** + `WaveformArtworkProcessorTests.cs`
   - 3-pass separable box blur + saturation boost + dark/light luminance balancing + dark floor `36`.
4. **Platform Service (`WasapiSpectrumService.cs`)** + tests in `SpectrumOptimizationTests.cs`
   - Switch live capture pipeline to `AppleWaveformAnalyzer` (6 bands, `16 ms` ~60 Hz emit interval), keeping static `ComputeBands(...)` helpers intact for legacy tests.
5. **App Control, ViewModel & XAML (`SpectrumBars.cs`, `NowTabViewModel.cs`, `NotchWindow.xaml`, `SettingsWindow.xaml`)**
   - Single `StreamGeometry` vector mask with `ImageBrush` artwork crossfade (`0.5s`) and fallback gradient.
   - `IsPlaying` and `ArtworkSource` dependency properties driving smooth pause-to-6-dots settle and zero-CPU idle stop.
   - Exact zero-widening host dimensions across FullPill (`24×16`), UltraThinStrip (`24×13`), Satellite (`22×14` / UltraThin `20×11`), and Settings Preview (`24×16`).
6. **Verification & Release Build**
   - Run full `FloatingIsland.Tests` suite in Release mode.
   - Run `scripts\build-release.ps1 -Version 2.4.1` and report clickable artifact links.
