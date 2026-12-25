# Liquid Glass Theme Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add a real-time, optical Apple-inspired **Liquid Glass** theme to FloatingIsland with live GPU backdrop refraction, Dual Kawase blur, adaptive WCAG AA scrim, true droplet `smin` morphing between Main Island and Satellite Pill, cohesive XAML internal glass styling, and interactive Settings tuning controls.

**Architecture:** Zero-copy GPU pipeline in `FloatingIsland.Platform` (D3D11 + DXGI Desktop Duplication with OS-gated Windows.Graphics.Capture fallback → Dual Kawase blur + luminance reduction + unified SM 5.0 SDF/Snell/dispersion composite shader → D3D11-to-D3D9Ex shared texture → WPF `D3DImage`), driven by pure testable math in `FloatingIsland.Core` and hosted cleanly inside `NotchWindow` behind `SatelliteLayer` and `MainIslandLayer` with zero VRAM cost when disabled.

**Tech Stack:** C# / WPF (.NET 8, `net8.0-windows10.0.19041.0`, `x64`), `Vortice.Direct3D11` `3.9.0`, `Vortice.DXGI` `3.9.0`, minimal hand-written `IDirect3D9Ex` COM interop, HLSL SM 5.0 precompiled to `.cso` via Windows SDK `fxc.exe`, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-26-liquid-glass-theme-design.md`

## Global Constraints

- Target framework: `net8.0-windows10.0.19041.0`, `PlatformTarget: x64`, self-contained publish via `scripts/build-release.ps1`.
- `WDA_EXCLUDEFROMCAPTURE` via `WindowAffinityHelper.Apply(_hwnd, true)` MUST be enforced whenever live Liquid Glass capture runs; restore `_settings.HideIslandFromCapture` immediately on theme switch or non-capture fallback.
- Localization: English proper names on Island & theme segment labels (`Liquid Glass`, `Crystal`, `Smoky`); plain Vietnamese for all Settings labels, captions, and notices.
- Accessibility: Windows `High Contrast` overrides Liquid Glass unconditionally (`BuildHighContrast`, GPU pipeline paused & released); Windows `Reduce Transparency` pauses GPU capture and uses `LiquidGlassFallbackPalette`; `ReducedMotion` disables cursor specular sweep and gooey morphing stretch.
- `WgcBackdropSource` MUST be gated strictly to Windows 10 build `20348+` / Windows 11 `22000+` (`IsBorderRequired = false`); Win10 `19041–19045` falls straight to `LiquidGlassFallbackPalette` (no permanent yellow capture border).
- HDR / scRGB: SDR `B8G8R8A8_UNORM` only for v1; fall back cleanly to `LiquidGlassFallbackPalette` if HDR negotiation fails.
- Shaders MUST be precompiled to `.cso` bytecode via Windows SDK `fxc.exe` at build time and embedded as `EmbeddedResource` (zero runtime `d3dcompiler` dependency).
- Shared global brushes `NotchBg`/`ShellRim` in `ThemePaletteBuilder.Build(LiquidGlass)` stay static frosted dark-glass for non-GPU consumers (`SettingsWindow` Live Preview Card, `RegionSelectWindow` `SizeBadge`, Recording pill divider); only `NotchWindow` locally overrides `Chrome`/`SatelliteChrome` to `#01000000` fill / `Transparent` rim while live GPU canvas is active.
- Zero GPU/VRAM allocated when `Obsidian`, `MidnightGlass`, or `AdaptiveTint` is selected.
- Existing baseline tests (597 passing) must stay green.

## Review Focus

1. **Negative multi-monitor coordinates** (secondary monitor positioned left of or above primary) producing negative/out-of-bounds `CopySubresourceRegion` rects → pinned in Task 2 (`LiquidGlassMathTests.ComputeCropRoiPx_NegativeMonitorOrigin_ClampsToMonitorLocal`).
2. **Pure `#FFFFFF` background luminance** failing WCAG AA `4.5:1` contrast with `TextPrimary` on `Crystal` or `Smoky` → pinned in Task 2 (`LiquidGlassMathTests.ComputeAdaptiveScrim_PureWhite_MeetsWcagAAForWhiteText`) & Task 1 (`ThemePaletteBuilderTests`).
3. **Corrupt or out-of-range persisted JSON values** (`NaN`, `Infinity`, `-5`, `999`) for `LiquidGlassRefraction` / `LiquidGlassBlur` breaking shader constants or sliders → pinned in Task 1 (`SettingsStoreTests.Load_InvalidLiquidGlassValues_ClampsToSafeDefaults`).
4. **Capture failure loop** (`>3` errors in `10s`) spinning CPU/GPU instead of tripping cleanly to static fallback → pinned in Task 4 (`BackdropCaptureCircuitBreakerTests.RecordFailure_ExceedingThresholdInWindow_TripsCircuit`).
5. **Morphing `smin` radius `k` leaking into resting `8 DIP` gap** or activating in `IslandShape.Notch` / `ReducedMotion` / `MorphingEnabled = false` / legacy themes → pinned in Task 2 (`LiquidGlassMathTests.ComputeMorphRadiusDip_RestingOrDisabled_ReturnsZero`).

---

### Task 1: Config, Theme Palette & Settings Clamping (`FloatingIsland.Core`)

**Files:**
- Modify: `src/FloatingIsland.Core/Config/AppSettings.cs`
- Modify: `src/FloatingIsland.Core/Config/SettingsStore.cs`
- Modify: `src/FloatingIsland.Core/Theme/ThemePaletteBuilder.cs`
- Test: `src/FloatingIsland.Tests/Theme/ThemePaletteBuilderTests.cs`
- Test: `src/FloatingIsland.Tests/Config/SettingsStoreTests.cs`

**Interfaces:**
- Consumes: existing `IslandTheme`, `ArgbColor`, `IslandThemePalette`, `AppSettings`, `SettingsStore`.
- Produces:
  - `IslandTheme.LiquidGlass`
  - `public enum LiquidGlassStyle { Crystal, Smoky }`
  - `AppSettings.LiquidGlassStyle` (default `LiquidGlassStyle.Crystal`)
  - `AppSettings.LiquidGlassRefraction` (default `0.70`, `[0.0, 1.0]`)
  - `AppSettings.LiquidGlassBlur` (default `0.45`, `[0.0, 1.0]`)
  - `AppSettings.LiquidGlassMorphingEnabled` (default `true`)
  - `public static class LiquidGlassSettingsClamp { public const double DefaultRefraction = 0.70; public const double DefaultBlur = 0.45; public static double ClampUnit(double value, double fallback); public static void Normalize(AppSettings settings); public static void ResetToDefaults(AppSettings settings); }`
  - `ThemePaletteBuilder.Build(IslandTheme.LiquidGlass, tintSource, reduceTransparency)`

- [ ] **Step 1: Write failing tests in `ThemePaletteBuilderTests.cs` and `SettingsStoreTests.cs`**

In `ThemePaletteBuilderTests.cs`, add tests asserting:
- `LiquidGlass_TranslucentAndFallback_PreserveSharedStaticShellAndBrightTextTokens`:
  - Active (`reduceTransparency: false`): `NotchBg.A > 0` & `ShellRim.A > 0` (shared static dark-glass kept for non-GPU consumers), `TextPrimary == #FFFFFFFF`, `TextSecondary == #CCFFFFFF`, `TextMuted == #ADFFFFFF`, `SettingsBg.A == 0xFF`, `SettingsSidebar.A == 0xFF`, `SettingsCard.A == 0xFF`, `ToolTipBg.A == 0xFF`, translucent internal card/nav/input alphas (`CardBg.A < 0xFF`, `NavTrackBg.A < 0xFF`).
  - Fallback (`reduceTransparency: true`): `NotchBg.A == 0xFF`, `SidebarBg.A == 0xFF`, `CardBg.A == 0xFF`, `ShadowLayerFill.A == 0xFF`, `ToolTipBg.A == 0xFF`.
  - Add `IslandTheme.LiquidGlass` (both `false` and `true`) to `AllThemes_ToolTipBgIsOpaque_AndMeetsWcagAAOnWhiteBackground` and `AssertDualStrokeFocusContrast`.

In `SettingsStoreTests.cs`, add tests asserting:
- `LiquidGlass_DefaultsAndRoundTrip_SerializeProperly` (enum string `"LiquidGlass"` / `"Smoky"`, `0.70`, `0.45`, `true`).
- `Load_InvalidLiquidGlassValues_ClampsToSafeDefaults` (tests `-5.0 → 0.0`, `999.0 → 1.0`, `NaN → 0.70/0.45`, `Infinity → 0.70/0.45` via `LiquidGlassSettingsClamp.Normalize`).

- [ ] **Step 2: Run tests to verify failure**

Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~ThemePaletteBuilderTests|FullyQualifiedName~SettingsStoreTests" --nologo -v quiet`
Expected: FAIL (compile error: `LiquidGlass` / `LiquidGlassStyle` / `LiquidGlassSettingsClamp` missing).

- [ ] **Step 3: Implement Task 1 changes**

- Add `LiquidGlass` to `IslandTheme`, add `LiquidGlassStyle`, add the 4 properties to `AppSettings`, and add `LiquidGlassSettingsClamp` in `AppSettings.cs`.
- Call `LiquidGlassSettingsClamp.Normalize(settings)` inside `SettingsStore.Load()` (after deserialization) and before serializing in `SettingsStore.Save()`.
- Add `LiquidGlassPalette` and `LiquidGlassFallbackPalette` in `ThemePaletteBuilder.cs` matching spec §5.1 (Decision 2A text tokens `#FFFFFFFF` / `#CCFFFFFF` / `#ADFFFFFF`; static dark-glass `NotchBg`/`ShellRim` kept for non-GPU consumers; opaque `Settings*` and `ToolTip*`; opaque fallback surfaces preserving RGB when `reduceTransparency == true`).

- [ ] **Step 4: Run tests to verify pass**

Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~ThemePaletteBuilderTests|FullyQualifiedName~SettingsStoreTests" --nologo -v quiet`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/FloatingIsland.Core/Config/AppSettings.cs src/FloatingIsland.Core/Config/SettingsStore.cs src/FloatingIsland.Core/Theme/ThemePaletteBuilder.cs src/FloatingIsland.Tests/Theme/ThemePaletteBuilderTests.cs src/FloatingIsland.Tests/Config/SettingsStoreTests.cs; git commit -m "feat(core): add LiquidGlass theme config, clamping, and WCAG palette"
```

---

### Task 2: Pure Liquid Glass Math, ROI, Adaptive Scrim, Morphing, Trajectory & Scheduler (`FloatingIsland.Core`)

**Files:**
- Create: `src/FloatingIsland.Core/Theme/LiquidGlassMath.cs`
- Test: `src/FloatingIsland.Tests/Theme/LiquidGlassMathTests.cs`

**Interfaces:**
- Consumes: `IslandTheme`, `IslandShape`, `LiquidGlassStyle`.
- Produces:
  - `public readonly record struct RectPx(int Left, int Top, int Width, int Height)` with `bool IsEmpty`, `int Right`, `int Bottom`, `bool Intersects(RectPx other)`, `static RectPx Empty`.
  - `public static class LiquidGlassMath`:
    - `public const int DefaultRoiMarginDip = 24;`
    - `public const double MaxMorphRadiusDip = 22.0;`
    - `public const double DefaultRestingGapDip = 8.0;`
    - `public static RectPx ComputeCropRoiPx(RectPx monitorBoundsPx, RectPx mainScreenPx, RectPx? satScreenPx, double dpiScale, int marginDip = DefaultRoiMarginDip)` (returns monitor-local coordinates clamped inside `[0, monitorWidth] × [0, monitorHeight]`; empty if invalid or non-overlapping).
    - `public static double ComputeAdaptiveScrim(LiquidGlassStyle style, double luminance)` (`Crystal`: `0.06 → 0.55`, `Smoky`: `0.26 → 0.62`, luminance clamped to `[0, 1]`).
    - `public static double SmoothLuminance(double current, double target, double dtSeconds, double tauSeconds = 0.15)` (exponential smoothing `current + (target - current) * (1 - exp(-dt / tau))`).
    - `public static double ComputeMorphRadiusDip(bool morphingEnabled, bool reducedMotion, IslandShape shape, double satOpacity, double gapDip, double restingGapDip = DefaultRestingGapDip)` (`0.0` when disabled, `reducedMotion`, `shape != IslandShape.Pill`, `satOpacity <= 0.01`, or `gapDip >= restingGapDip - 0.5`; smoothly peaks at `MaxMorphRadiusDip` while emerging/merging across narrow gap).
    - `public static bool ShouldUseDropletMorphTrajectory(IslandTheme theme, bool morphingEnabled, bool reducedMotion, IslandShape shape)`
    - `public static double ComputeSatelliteMorphSpawnX(double mainRightDip, double satWidthDip)` (positions satellite center overlapping main right edge so it buds out cleanly).
    - `public static double ComputeSatelliteMorphExitX(double mainRightDip, double satWidthDip)` (pulls satellite back into main right edge on exit).
  - `public sealed class LiquidGlassFrameScheduler`:
    - `public static readonly TimeSpan ActiveFrameInterval = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / 60);`
    - `public static readonly TimeSpan PassiveVideoFrameInterval = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / 30);`
    - `public bool ShouldRenderFrame(DateTimeOffset nowUtc, bool isAnimating, bool isHoveredOrExpanded, bool hasIntersectingDirtyRect, bool isLuminanceSettled)`
    - `public void MarkRendered(DateTimeOffset nowUtc)`
    - `public void Reset()`

- [ ] **Step 1: Write failing tests in `LiquidGlassMathTests.cs`**

Include assertions for:
- `ComputeCropRoiPx_NegativeMonitorOrigin_ClampsToMonitorLocal` (monitor `(-1920, -1080, 1920, 1080)`, main straddling edge → returns positive monitor-local `RectPx` within `[0..1920, 0..1080]` with `24 * dpiScale` margin).
- `ComputeCropRoiPx_CombinesMainAndSatellite` (union covers both plus margin).
- `ComputeAdaptiveScrim_PureWhite_MeetsWcagAAForWhiteText` (`Crystal` at `1.0` == `0.55`, `Smoky` at `1.0` == `0.62`, composited `#000000` at scrim over `#FFFFFF` yields contrast ratio `>= 4.5` against `#FFFFFF` text; dark bg `0.0` yields `0.06` / `0.26`).
- `SmoothLuminance_ExponentiallyConvergesWithoutOvershoot`.
- `ComputeMorphRadiusDip_RestingOrDisabled_ReturnsZero` (checks `gapDip = 8.0`, `IslandShape.Notch`, `reducedMotion = true`, `morphingEnabled = false`, `satOpacity = 0.0`).
- `ComputeMorphRadiusDip_NarrowGapDuringTransition_PeaksPositive` (at `gapDip = 1.0`, `satOpacity = 0.8`, `IslandShape.Pill` → `> 12.0` and `<= 22.0`).
- `ShouldUseDropletMorphTrajectory_OnlyTrueForLiquidGlassPillWithMorphEnabledAndNoReducedMotion`.
- `LiquidGlassFrameScheduler_Enforces60Active_30Passive_0Idle`.

- [ ] **Step 2: Run tests to verify failure**

Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~LiquidGlassMathTests" --nologo -v quiet`
Expected: FAIL (type `LiquidGlassMath` not found).

- [ ] **Step 3: Implement `src/FloatingIsland.Core/Theme/LiquidGlassMath.cs`**

Implement the exact public types and signatures listed above with pure deterministic math (zero WPF/Win32 dependencies).

- [ ] **Step 4: Run tests to verify pass**

Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~LiquidGlassMathTests" --nologo -v quiet`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/FloatingIsland.Core/Theme/LiquidGlassMath.cs src/FloatingIsland.Tests/Theme/LiquidGlassMathTests.cs; git commit -m "feat(core): add LiquidGlass ROI, scrim, morphing, and frame scheduler math"
```

---

### Task 3: HLSL SM 5.0 Shaders & MSBuild `fxc.exe` Precompile Target (`FloatingIsland.Platform`)

**Files:**
- Create: `src/FloatingIsland.Platform/Shaders/FullscreenQuad.vs.hlsl`
- Create: `src/FloatingIsland.Platform/Shaders/DualKawaseBlur.ps.hlsl`
- Create: `src/FloatingIsland.Platform/Shaders/LuminanceReduce.ps.hlsl`
- Create: `src/FloatingIsland.Platform/Shaders/LiquidGlassComposite.ps.hlsl`
- Modify: `src/FloatingIsland.Platform/FloatingIsland.Platform.csproj`
- Test: `src/FloatingIsland.Tests/Platform/LiquidGlassShaderResourcesTests.cs`

**Interfaces:**
- Consumes: Windows SDK `fxc.exe` at build time (`Windows Kits\10\bin\*\x64\fxc.exe`).
- Produces: 4 embedded `.cso` resources inside `FloatingIsland.Platform.dll`:
  - `FloatingIsland.Platform.Shaders.FullscreenQuad.vs.cso` (`vs_5_0`, entry `main`)
  - `FloatingIsland.Platform.Shaders.DualKawaseBlur.ps.cso` (`ps_5_0`, entry `main`)
  - `FloatingIsland.Platform.Shaders.LuminanceReduce.ps.cso` (`ps_5_0`, entry `main`)
  - `FloatingIsland.Platform.Shaders.LiquidGlassComposite.ps.cso` (`ps_5_0`, entry `main`)
- Shader contracts:
  - `DualKawaseBlur.ps.hlsl`: cbuffer `BlurParams` (`float2 TexelSize`, `float Offset`, `float Mode`, `float Saturation`, `float3 _pad`); `Mode < 0.5` = downsample 5-tap Dual Kawase, `Mode >= 0.5` = upsample 8-tap Dual Kawase; optional saturation boost applied on final upsample.
  - `LuminanceReduce.ps.hlsl`: samples cropped backdrop in a `4×4` grid and outputs scalar Rec.709 luminance in RGB channels.
  - `LiquidGlassComposite.ps.hlsl`:
    - `t0`: sharp cropped backdrop (`B8G8R8A8_UNORM`)
    - `t1`: Dual Kawase blurred + vibrancy-boosted backdrop
    - `s0`: linear clamp sampler
    - `cbuffer GlassParams : register(b0)` (exact 16-byte aligned layout mirrored in Task 5 `LiquidGlassGpuConstants`):
      - `float2 CanvasSizePx`, `float DpiScale`, `float StyleMode` (`0`=Crystal, `1`=Smoky)
      - `float4 MainRectPx` (`x, y, w, h` in canvas pixels)
      - `float MainCornerPx`, `float MainEarPx`, `float MainShape` (`0`=Notch, `1`=Pill), `float MainOpacity`
      - `float4 SatRectPx` (`x, y, w, h` in canvas pixels)
      - `float SatCornerPx`, `float SatOpacity`, `float MorphKPx`, `float Refraction`
      - `float BlurAmount`, `float AdaptiveScrim`, `float ReducedMotion`, `float TimeSec`
      - `float2 CursorPosPx`, `float HoverIntensity`, `float _pad0`
      - `float4 RoiOriginSizePx` (`roiX, roiY, roiW, roiH` relative to canvas)
    - SDF math:
      - `sdRoundedBox` for `Pill` and `Satellite`.
      - `sdNotchWithEars` matching `NotchChrome.CreateClipGeometry` (body rounded bottom + concave top ears at `Y=0`).
      - Polynomial `smin(dMain, dSat, MorphKPx)` when `MorphKPx > 0.01 && SatOpacity > 0.01`.
    - Shading:
      - Outside `d > 0`: soft unified drop shadow + transparent premultiplied alpha outside shadow.
      - Inside `d <= 0` with `1px` AA edge: finite-difference SDF pseudo-normal `N`, convex bevel band (`16 DIP` scaled by `DpiScale`), Snell refraction UV offset (`IOR = 1.52`, scaled by `Refraction`), chromatic RGB dispersion near curved rim, distance-weighted blend of sharp `t0` (rim) & blurred `t1` (interior, driven by `BlurAmount`), `AdaptiveScrim` dark tint overlay, Fresnel rim highlight (top/rim catchlight + subtle lower bounce), cursor-tracking specular sweep (zeroed when `ReducedMotion > 0.5`), premultiplied `B8G8R8A8_UNORM` output.

- [ ] **Step 1: Write failing test `LiquidGlassShaderResourcesTests.cs`**

Assert all 4 resource names exist in `typeof(FloatingIsland.Platform.Windowing.NativeMethods).Assembly.GetManifestResourceNames()`, have length `> 64`, and begin with ASCII bytes `D, X, B, C`.

- [ ] **Step 2: Run test to verify failure**

Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~LiquidGlassShaderResourcesTests" --nologo -v quiet`
Expected: FAIL (missing embedded `.cso` resources).

- [ ] **Step 3: Author the 4 HLSL SM 5.0 shaders and add MSBuild `CompileLiquidGlassShaders` target**

In `FloatingIsland.Platform.csproj`, add a `BeforeTargets="BeforeResGen;CoreCompile"` target that locates the newest `fxc.exe` under `C:\Program Files (x86)\Windows Kits\10\bin\*\x64\fxc.exe` (with clear error if missing), compiles `.vs.hlsl` with `/T vs_5_0 /E main /O3 /Fo ...` and `.ps.hlsl` with `/T ps_5_0 /E main /O3 /Fo ...` into `$(IntermediateOutputPath)Shaders\`, and includes them as `<EmbeddedResource>` with explicit `<LogicalName>FloatingIsland.Platform.Shaders.<Filename>.cso</LogicalName>`.

- [ ] **Step 4: Build & run shader resource tests**

Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~LiquidGlassShaderResourcesTests" --nologo -v quiet`
Expected: PASS (all 4 shaders compile cleanly with zero warnings/errors and contain valid `DXBC` headers).

- [ ] **Step 5: Commit**

```powershell
git add src/FloatingIsland.Platform/Shaders src/FloatingIsland.Platform/FloatingIsland.Platform.csproj src/FloatingIsland.Tests/Platform/LiquidGlassShaderResourcesTests.cs; git commit -m "feat(platform): add precompiled HLSL SM 5.0 Liquid Glass shaders"
```

---

### Task 4: GPU Backdrop Capture Backends & Failure Circuit Breaker (`FloatingIsland.Platform`)

**Files:**
- Modify: `src/FloatingIsland.Platform/FloatingIsland.Platform.csproj` (add `Vortice.Direct3D11` `3.9.0`, `Vortice.DXGI` `3.9.0`)
- Create: `src/FloatingIsland.Platform/LiquidGlass/IBackdropCaptureSource.cs`
- Create: `src/FloatingIsland.Platform/LiquidGlass/CaptureFailureCircuitBreaker.cs`
- Create: `src/FloatingIsland.Platform/LiquidGlass/DxgiDuplicationBackdropSource.cs`
- Create: `src/FloatingIsland.Platform/LiquidGlass/WgcBackdropSource.cs`
- Create: `src/FloatingIsland.Platform/LiquidGlass/BackdropCaptureFactory.cs`
- Test: `src/FloatingIsland.Tests/Platform/BackdropCaptureCircuitBreakerTests.cs`

**Interfaces:**
- Consumes: `RectPx` (`FloatingIsland.Core.Theme`), `Vortice.Direct3D11`, `Vortice.DXGI`, `Windows.Graphics.Capture`.
- Produces:
  - `public enum CaptureBackendKind { None, DxgiDuplication, Wgc }`
  - `public readonly record struct BackdropAcquireResult(bool Success, bool HasNewFrame, bool HasIntersectingDirtyRect, bool ShouldFallbackToWgc, bool AccessLost, ID3D11Texture2D? Texture)`
  - `public interface IBackdropCaptureSource : IDisposable { CaptureBackendKind BackendKind { get; } RectPx MonitorBoundsPx { get; } BackdropAcquireResult AcquireFrame(RectPx monitorLocalRoiPx, int timeoutMs = 0); event Action<string>? CaptureDegraded; }`
  - `public sealed class CaptureFailureCircuitBreaker { public CaptureFailureCircuitBreaker(int maxFailures = 3, TimeSpan? window = null); public bool RecordFailure(DateTimeOffset nowUtc); public void RecordSuccess(); public void Reset(); }`
  - `public static class BackdropCaptureFactory { public static bool IsWgcBorderlessSupported(); public static IBackdropCaptureSource? Create(ID3D11Device device, string? monitorDeviceName, RectPx monitorBoundsPx, out string? fallbackReason); }`

- [ ] **Step 1: Write failing tests in `BackdropCaptureCircuitBreakerTests.cs`**

Assert:
- `RecordFailure_BelowThreshold_ReturnsFalse` (3 failures in 10s do not trip).
- `RecordFailure_ExceedingThresholdInWindow_TripsCircuit` (4th failure within 10s returns `true`).
- `RecordFailure_SpreadBeyondWindow_PrunesOldFailuresAndDoesNotTrip`.
- `RecordSuccess_ResetsFailureHistory`.
- `IsWgcBorderlessSupported_ReflectsOsBuildGate` (smoke check matching `OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348)`).

- [ ] **Step 2: Run tests to verify failure**

Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~BackdropCaptureCircuitBreakerTests" --nologo -v quiet`
Expected: FAIL (`CaptureFailureCircuitBreaker` missing).

- [ ] **Step 3: Add Vortice packages & implement capture backends**

- Add `PackageReference` for `Vortice.Direct3D11` (`3.9.0`) and `Vortice.DXGI` (`3.9.0`) to `FloatingIsland.Platform.csproj`.
- `DxgiDuplicationBackdropSource`: locates `IDXGIOutput1` matching `monitorDeviceName` (or primary output); checks `DXGI_FORMAT_B8G8R8A8_UNORM` SDR support (signals fallback if HDR/unsupported); calls `DuplicateOutput`; on `AcquireNextFrame(timeoutMs)` handles `WAIT_TIMEOUT` (`HasNewFrame = false`), `ACCESS_LOST` (`AccessLost = true`), `UNSUPPORTED` / `ACCESS_DENIED` (`ShouldFallbackToWgc = true`); inspects `GetFrameDirtyRects` and `GetFrameMoveRects` against `monitorLocalRoiPx` to set `HasIntersectingDirtyRect`; releases frame cleanly on next acquire/dispose.
- `WgcBackdropSource`: strictly guarded by `OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348)`; creates `GraphicsCaptureItem` via `IGraphicsCaptureItemInterop.CreateForMonitor`, wraps `ID3D11Device` via `CreateDirect3D11DeviceFromDXGIDevice`, creates `Direct3D11CaptureFramePool.CreateFreeThreaded(..., DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size)`, sets `session.IsBorderRequired = false`, tracks latest frame safely without stalling UI thread.
- `BackdropCaptureFactory`: tries `DxgiDuplicationBackdropSource` first; if unavailable or HDR/unsupported and `IsWgcBorderlessSupported()`, tries `WgcBackdropSource`; otherwise returns `null` with plain diagnostic `fallbackReason` so caller drops cleanly to `LiquidGlassFallbackPalette`.

- [ ] **Step 4: Run tests to verify pass**

Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~BackdropCaptureCircuitBreakerTests" --nologo -v quiet`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/FloatingIsland.Platform/FloatingIsland.Platform.csproj src/FloatingIsland.Platform/LiquidGlass src/FloatingIsland.Tests/Platform/BackdropCaptureCircuitBreakerTests.cs; git commit -m "feat(platform): add DXGI Duplication and OS-gated WGC backdrop capture"
```

---

### Task 5: D3D11 Optical Renderer, D3D9Ex Shared Surface Bridge & WPF Host Controller (`FloatingIsland.Platform` + `FloatingIsland.App`)

**Files:**
- Create: `src/FloatingIsland.Platform/LiquidGlass/LiquidGlassFrameParams.cs`
- Create: `src/FloatingIsland.Platform/LiquidGlass/D3D9ExSharedSurfaceBridge.cs`
- Create: `src/FloatingIsland.Platform/LiquidGlass/LiquidGlassRenderer.cs`
- Create: `src/FloatingIsland.App/Services/LiquidGlassHostController.cs`
- Test: `src/FloatingIsland.Tests/Platform/LiquidGlassConstantBufferTests.cs`

**Interfaces:**
- Consumes: Task 2 (`RectPx`, `LiquidGlassMath`, `LiquidGlassFrameScheduler`), Task 3 embedded `.cso` shaders, Task 4 (`IBackdropCaptureSource`, `BackdropCaptureFactory`, `CaptureFailureCircuitBreaker`).
- Produces:
  - `public struct LiquidGlassGpuConstants` (`[StructLayout(LayoutKind.Sequential)]`, exact match to `cbuffer GlassParams` in `LiquidGlassComposite.ps.hlsl`, size multiple of 16).
  - `public sealed class LiquidGlassFrameInput` (canvas px size, DPI scale, monitor bounds px, main/sat canvas-local px rects, corners, ear, shape, opacities, morphK px, refraction, blur, style, reducedMotion, cursor pos px, hover intensity, time sec).
  - `public sealed class D3D9ExSharedSurfaceBridge : IDisposable` (minimal COM interop `Direct3DCreate9Ex` + hidden message-only window/desktop HWND + `CreateTexture` with shared `HANDLE` + `GetSurfaceLevel(0)` returning `IntPtr` for WPF `D3DImage.SetBackBuffer`).
  - `public sealed class LiquidGlassRenderer : IDisposable`:
    - `public bool IsActive { get; }`
    - `public CaptureBackendKind ActiveBackend { get; }`
    - `public string? FallbackReason { get; }`
    - `public IntPtr SharedD3D9Surface { get; }`
    - `public event Action<string>? Degraded;`
    - `public bool Initialize(string? monitorDeviceName, RectPx monitorBoundsPx, int canvasWidthPx, int canvasHeightPx)`
    - `public bool ResizeCanvas(int canvasWidthPx, int canvasHeightPx)`
    - `public bool RenderFrame(in LiquidGlassFrameInput input, double dtSeconds, out RectPx dirtyCanvasRectPx)` (handles `CopySubresourceRegion` ROI crop, Pass 1 Dual Kawase blur + saturation `1.45×`/`1.25×`, Pass 2 luminance reduction + `SmoothLuminance`, Pass 3 SDF composite to shared D3D11 texture, D3D11 `Flush()`, circuit breaker, automatic DXGI→WGC switch on `ShouldFallbackToWgc`, device-lost rebuild).
  - `public sealed class LiquidGlassHostController : IDisposable` (owns `D3DImage`, `LiquidGlassRenderer`, `LiquidGlassFrameScheduler`, `CompositionTarget.Rendering` subscription, `Start`/`Stop`/`Pause`/`Resume`/`RebuildForMonitor`/`IsLiveActive`/`FallbackReason`/`StateChanged`).

- [ ] **Step 1: Write failing test `LiquidGlassConstantBufferTests.cs`**

Assert `Marshal.SizeOf<LiquidGlassGpuConstants>() % 16 == 0` and verify exact byte offsets match HLSL `cbuffer GlassParams` (`MainRectPx` at 16, `SatRectPx` at 48, `CursorPosPx` at 96, `RoiOriginSizePx` at 112, total size `128`).

- [ ] **Step 2: Run test to verify failure**

Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~LiquidGlassConstantBufferTests" --nologo -v quiet`
Expected: FAIL (`LiquidGlassGpuConstants` missing).

- [ ] **Step 3: Implement `LiquidGlassFrameParams.cs`, `D3D9ExSharedSurfaceBridge.cs`, `LiquidGlassRenderer.cs`, and `LiquidGlassHostController.cs`**

- Ensure `D3D11` device is created with `DeviceCreationFlags.BgraSupport` and `D3D11_RESOURCE_MISC_SHARED` on the final output `Texture2D` (`Format.B8G8R8A8_UNorm`).
- Synchronize D3D11 writes before `D3DImage.Lock()` / `AddDirtyRect()` / `Unlock()` (call `context.Flush()` and use a shared keyed mutex or event query so no tearing/flicker occurs).
- Read back only the `1×1` luminance staging pixel at most every 4 frames (or via non-blocking `MapFlags.DoNotWait`) so the GPU pipeline never stalls waiting on CPU readback.
- On `Stop()` / `Dispose()`, unsubscribe `CompositionTarget.Rendering`, clear `Image.Source = null`, dispose `D3D9ExSharedSurfaceBridge`, shaders, textures, capture source, and D3D11 device completely.

- [ ] **Step 4: Run test & compile App**

Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~LiquidGlassConstantBufferTests" --nologo -v quiet; dotnet build src/FloatingIsland.App/FloatingIsland.App.csproj --nologo -v quiet`
Expected: PASS and 0 build errors.

- [ ] **Step 5: Commit**

```powershell
git add src/FloatingIsland.Platform/LiquidGlass/LiquidGlassFrameParams.cs src/FloatingIsland.Platform/LiquidGlass/D3D9ExSharedSurfaceBridge.cs src/FloatingIsland.Platform/LiquidGlass/LiquidGlassRenderer.cs src/FloatingIsland.App/Services/LiquidGlassHostController.cs src/FloatingIsland.Tests/Platform/LiquidGlassConstantBufferTests.cs; git commit -m "feat(gpu): add D3D11 multi-pass Liquid Glass renderer and D3DImage host"
```

---

### Task 6: `IslandThemeService` Events, `NotchWindow` Integration, Droplet Morphing & Affinity Lifecycle (`FloatingIsland.App`)

**Files:**
- Modify: `src/FloatingIsland.App/Services/IslandThemeService.cs`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml.cs`
- Modify: `src/FloatingIsland.App/App.xaml.cs`

**Interfaces:**
- Consumes: Task 1 (`IslandTheme.LiquidGlass`, `LiquidGlassSettingsClamp`), Task 2 (`LiquidGlassMath`), Task 5 (`LiquidGlassHostController`, `LiquidGlassFrameInput`).
- Produces:
  - `IslandThemeService.IsHighContrastActive` (`bool`)
  - `IslandThemeService.IsReduceTransparencyActive` (`bool`)
  - `IslandThemeService.EnvironmentStateChanged` (`event Action?`)
  - `NotchWindow.LiquidGlassStatusChanged` (`event Action<string?>?`)
  - `NotchWindow.IsLiquidGlassLiveActive` (`bool`)
  - `NotchWindow.LiquidGlassFallbackReason` (`string?`)
  - `NotchWindow.SetLiquidGlassEnvironment(bool isHighContrast, bool reduceTransparency)`

- [ ] **Step 1: Update `IslandThemeService.cs`**

Expose `IsHighContrastActive`, `IsReduceTransparencyActive`, and `EnvironmentStateChanged` (raised whenever High Contrast or Reduce Transparency changes or `Apply()` runs). Keep existing brush application logic intact.

- [ ] **Step 2: Add `LiquidGlassCanvas` layer in `NotchWindow.xaml`**

Insert `<Image x:Name="LiquidGlassCanvas" IsHitTestVisible="False" Stretch="Fill" Visibility="Collapsed" />` inside `RootGrid` strictly BEFORE `SatelliteLayer` and `MainIslandLayer` (so all WPF text/controls render crisply with ClearType above the GPU glass surface).

- [ ] **Step 3: Wire `LiquidGlassHostController`, local chrome override, `WDA_EXCLUDEFROMCAPTURE`, lifecycle & Decision 1A droplet morphing in `NotchWindow.xaml.cs`**

- Instantiate/activate `LiquidGlassHostController` ONLY when `_settings.Theme == IslandTheme.LiquidGlass && !isHighContrast && !reduceTransparency && IsVisible`.
- When live GPU canvas is active:
  - Override `Chrome.Fill` & `SatelliteChrome.Fill` to `#01000000` (hit-testable) and `BorderBrush` to `Brushes.Transparent`.
  - Collapse `ShadowLayer` and `SatelliteShadowLayer` (`Visibility.Collapsed`).
  - Force `WindowAffinityHelper.Apply(_hwnd, true)` regardless of `_settings.HideIslandFromCapture`.
- When leaving `LiquidGlass`, entering High Contrast / Reduce Transparency / Degraded fallback, or closing window:
  - Stop and dispose `LiquidGlassHostController` completely.
  - Restore dynamic resource bindings (`NotchBgBrush`, `ShellRimBrush`) on `Chrome` and `SatelliteChrome` and `Visibility.Visible` on `ShadowLayer` / `SatelliteShadowLayer`.
  - Restore `WindowAffinityHelper.Apply(_hwnd, _settings.HideIslandFromCapture)`.
- Feed `LiquidGlassFrameInput` per frame using `_cachedMonitor`, `GetEffectiveDpiScale()`, `IslandScaleCalculator.ScaleRectAroundTopCenter(...)`, spring states (`_curW`, `_curH`, `_curTopOffset`, `_curMainScale`, `_curSatX`, `_curSatY`, `_curSatW`, `_curSatH`, `_curSatScale`, `_curSatOpacity`, `Chrome.CornerRadius`, `Chrome.EarRadius`, `SatelliteChrome.CornerRadius`), cursor canvas coordinates + hover intensity, `ReducedMotion`, and `LiquidGlassMath.ComputeMorphRadiusDip(...)`.
- Implement Decision 1A in `UpdateSatelliteLayout(...)` and `OnAnimatorFrameStepped()`: when `LiquidGlassMath.ShouldUseDropletMorphTrajectory(_settings.Theme, _settings.LiquidGlassMorphingEnabled, _animator.ReducedMotion, _settings.IslandShape)` is `true`, spawn Satellite at `ComputeSatelliteMorphSpawnX(mainRightDip, satW)`, pull it back to `ComputeSatelliteMorphExitX(mainRightDip, satW)` on exit, and bypass `_pendingSatelliteReveal` & `ComputeSatelliteExitOpacityCap` early opacity clamps so the liquid bridge stretches and snaps organically. Existing themes and `MorphingEnabled = false` stay completely untouched.
- Pause capture loop when `NotchWindow` is hidden (exclusive fullscreen / Game Mode); rebuild on `MonitorConfigurationChanged`, `OnDpiChanged`, and `SystemEvents.PowerModeChanged` (`PowerModes.Resume`). Dispose cleanly on `Closed`.

- [ ] **Step 4: Wire `IslandThemeService` ↔ `NotchWindow` in `App.xaml.cs`**

Subscribe `_themeService.EnvironmentStateChanged` to push `IsHighContrastActive` / `IsReduceTransparencyActive` to `_notchWindow.SetLiquidGlassEnvironment(...)` and refresh on startup + `VisualSettingsChanged`.

- [ ] **Step 5: Build & run full test suite**

Run: `dotnet build src/FloatingIsland.App/FloatingIsland.App.csproj --nologo -v quiet; dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --nologo -v quiet`
Expected: 0 build errors, all tests PASS.

- [ ] **Step 6: Commit**

```powershell
git add src/FloatingIsland.App/Services/IslandThemeService.cs src/FloatingIsland.App/Views/NotchWindow.xaml src/FloatingIsland.App/Views/NotchWindow.xaml.cs src/FloatingIsland.App/App.xaml.cs; git commit -m "feat(app): integrate Liquid Glass GPU host and droplet morphing into NotchWindow"
```

---

### Task 7: Settings UI & Tuning Controls (`FloatingIsland.App`)

**Files:**
- Modify: `src/FloatingIsland.App/ViewModels/SettingsViewModel.cs`
- Modify: `src/FloatingIsland.App/Views/SettingsWindow.xaml`
- Modify: `src/FloatingIsland.App/App.xaml.cs`

**Interfaces:**
- Consumes: Task 1 (`IslandTheme.LiquidGlass`, `LiquidGlassStyle`, `LiquidGlassSettingsClamp`), Task 6 (`NotchWindow.LiquidGlassStatusChanged`, `NotchWindow.IsLiquidGlassLiveActive`).
- Produces:
  - `ThemeOptions` includes `new SegmentOption("Liquid Glass", IslandTheme.LiquidGlass)`.
  - `LiquidGlassStyleOptions` (`Crystal`, `Smoky`).
  - Observable properties on `SettingsViewModel`: `SelectedLiquidGlassStyle`, `LiquidGlassRefraction`, `LiquidGlassBlur`, `LiquidGlassMorphingEnabled`, `IsLiquidGlassSelected`, `LiquidGlassStatusNotice`, `HasLiquidGlassStatusNotice`.
  - Command: `ResetLiquidGlassDefaultsCommand`.

- [ ] **Step 1: Update `SettingsViewModel.cs`**

- Add `Liquid Glass` to `ThemeOptions` and add `LiquidGlassStyleOptions` (`Crystal`, `Smoky`).
- Load, clamp (via `LiquidGlassSettingsClamp`), bind, and persist `SelectedLiquidGlassStyle`, `LiquidGlassRefraction`, `LiquidGlassBlur`, and `LiquidGlassMorphingEnabled` in `LoadSettings()` and `ApplyVisualLive()` (round sliders to 0.05 steps).
- Implement `ResetLiquidGlassDefaults()` calling `LiquidGlassSettingsClamp.ResetToDefaults(_settings)` and syncing UI properties + `ApplyVisualLive()`.
- Compute `LiquidGlassStatusNotice` in plain Vietnamese:
  - Fallback notice when High Contrast, Reduce Transparency, or capture fallback reason is active.
  - Capture-exclusion notice when `!_settings.HideIslandFromCapture && IsLiquidGlassSelected` (explaining Liquid Glass automatically hides the island from screenshots/screen recordings while active).

- [ ] **Step 2: Update `SettingsWindow.xaml`**

- Widen theme `SegmentedControl` to `Width="440"` (or responsive horizontal stretch) so all 4 labels fit without clipping.
- Update caption in plain Vietnamese mentioning `Liquid Glass`.
- Add conditional sub-card (`Visibility="{Binding IsLiquidGlassSelected, Converter={StaticResource BoolToVis}}"`) with full `AutomationProperties.Name`:
  - **Phong cách kính**: `SegmentedControl` (`Crystal` / `Smoky`)
  - **Độ khúc xạ**: `Slider` `0.0`–`1.0` (step `0.05`, label formatted `{0:P0}`)
  - **Độ mờ kính**: `Slider` `0.0`–`1.0` (step `0.05`, label formatted `{0:P0}`)
  - **Hiệu ứng giọt nước**: `ModernToggleSwitch` with short Vietnamese description (dính/tách giữa Đảo chính và Satellite)
  - **Đặt lại mặc định**: compact button bound to `ResetLiquidGlassDefaultsCommand`
  - Inline plain Vietnamese status/fallback notice `TextBlock` visible when `HasLiquidGlassStatusNotice` is `true`.

- [ ] **Step 3: Wire status propagation in `App.xaml.cs`**

Pass `_notchWindow.LiquidGlassFallbackReason` / `IsLiquidGlassLiveActive` into `SettingsViewModel` and keep it updated via `NotchWindow.LiquidGlassStatusChanged`.

- [ ] **Step 4: Build & run tests**

Run: `dotnet build src/FloatingIsland.App/FloatingIsland.App.csproj --nologo -v quiet; dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --nologo -v quiet`
Expected: 0 build errors, all tests PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/FloatingIsland.App/ViewModels/SettingsViewModel.cs src/FloatingIsland.App/Views/SettingsWindow.xaml src/FloatingIsland.App/App.xaml.cs; git commit -m "feat(settings): add Liquid Glass theme option and tuning controls"
```

---

### Task 8: Final Verification, Version Bump & Ready-to-Install Release Build

**Files:**
- Modify: `src/FloatingIsland.App/FloatingIsland.App.csproj` (`<Version>2.2.0</Version>`)
- Verify artifacts in `publish\` (per `AGENTS.md`)

- [ ] **Step 1: Bump version to `2.2.0` in `FloatingIsland.App.csproj`**

- [ ] **Step 2: Run full test suite**

Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --nologo -v minimal`
Expected: 0 failed, all existing 597 + new Liquid Glass tests PASS.

- [ ] **Step 3: Run release build script (per `AGENTS.md`)**

Run: `powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version 2.2.0`
Expected: Builds self-contained `win-x64` portable `FloatingIsland.exe`, `.zip`, `FloatingIsland-v2.2.0-Setup.exe`, and `publish\SHA256SUMS.txt` containing both hashes. Do NOT kill any running `FloatingIsland.exe` process.

- [ ] **Step 4: Verify release outputs & commit version bump**

Check that `FloatingIsland-v2.2.0-Setup.exe`, `publish\FloatingIsland-v2.2.0-win-x64\FloatingIsland.exe`, `FloatingIsland-v2.2.0-win-x64.zip`, and `publish\SHA256SUMS.txt` all exist and are non-empty. Commit `FloatingIsland.App.csproj` (`release: bump version to v2.2.0`).

- [ ] **Step 5: Report clickable `file:///` links to Setup.exe, portable FloatingIsland.exe, and SHA256SUMS.txt + manual smoke-test checklist**

Include quick user checklist for visual verification: switch to `Liquid Glass`, drag bright/dark window behind island, compare `Crystal` vs `Smoky`, adjust Refraction/Blur sliders, trigger Satellite Pill appear/exit to verify droplet morphing, toggle Windows Reduce Transparency / High Contrast, switch back to `Obsidian` and check Task Manager GPU/VRAM drops to idle baseline.
