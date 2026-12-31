# Liquid Glass Satellite Droplet Merge & Split Plan

**Spec:** `docs/superpowers/specs/2026-12-31-liquid-glass-droplet-merge-design.md`

- [x] **Step 1:** Write approved spec and implementation plan docs.
- [x] **Step 2:** Add unit tests and update `LiquidGlassMath.cs` (bell-curve height-scaled `ComputeMorphRadiusDip`, `ComputeDropletContractedWidthDip`, clamped `ComputeSatelliteMorphSpawnX`/`ExitX`, `ComputeDropletContentVisibility`, `IsSatelliteAbsorbedInMain`).
- [x] **Step 3:** Add vertical-envelope `CombineMorphSdf` in `LiquidGlassComposite.ps.hlsl` and verify shader compilation & constant buffer tests.
- [x] **Step 4:** Wire droplet merge/split choreography, `SatContentOpacity` spring, dynamic tracking, and zero-pop completion in `NotchWindow.xaml.cs`.
- [x] **Step 5:** Run full Release test suite (`dotnet test -c Release`) and build release artifacts via `scripts\build-release.ps1 -Version 2.4.2`.
