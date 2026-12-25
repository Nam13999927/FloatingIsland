# Liquid Glass Theme — Design Specification

Date: 2026-12-26
Status: Approved
Repo: `G:\FloatingIsland` (`WPF`, `.NET 8`, `net8.0-windows10.0.19041.0`, `x64`)

## 1. Intent & Why

Add an Apple WWDC25-inspired **Liquid Glass** theme to FloatingIsland for visual enjoyment and polish: real-time optical refraction bending live desktop and wallpaper content behind the island, liquid gooey metaball morphing between the Main Island and the Satellite Pill, cohesive glass styling for controls inside the island, and a small set of tuning controls in Settings — while staying balanced on RAM, CPU, and GPU.

## 2. Goals, Non-Goals, Anti-Goals

### Goals
- **Real-time optical refraction:** Snell's Law edge lensing, subtle RGB chromatic dispersion, Fresnel rim lighting, and cursor-tracking specular highlights across the full Main Island (both `IslandShape.Notch` concave-ear and `IslandShape.Pill` shapes) and the `Satellite` Pill.
- **Unified liquid morphing:** Signed Distance Field (SDF) smooth-min (`smin`) metaball bridge between Main Island and Satellite during emerge/merge spring animations.
- **Crystal Adaptive legibility:** GPU-sampled background luminance drives an adaptive dark scrim so light/white text and icons remain WCAG-readable over pure-white apps (Chrome, Word) while staying crystal clear over dark or colorful wallpapers.
- **Cohesive internal controls:** Lightweight XAML frosted-glass styling for expanded-island buttons, cards, and navigation track with zero double screen-capture.
- **Tuning controls in Settings:** Plain Vietnamese controls for style (`Crystal` / `Smoky`), refraction intensity, blur intensity, liquid morphing toggle, and reset to defaults.
- **Balanced resource usage:** Zero GPU/VRAM overhead when another theme is selected; near-zero idle overhead (`<0.5%` CPU, `<1%` GPU) when desktop content behind the island is static.

### Non-Goals
- Live screen-capture glass on `SettingsWindow` (Settings uses a cohesive dark-glass static palette).
- Full light-mode text inversion (dark text on bright backgrounds) — text stays light/white with adaptive scrim for consistent contrast across all tabs and icons.
- DWM system hooking (`dwm.exe` injection) or migrating FloatingIsland from WPF to WinUI 3.

### Anti-Goals
- Hall-of-mirrors feedback loop (the island capturing itself).
- Permanent yellow capture border on Windows 10/11.
- Blurry or muddy UI text (ClearType must stay crisp: WPF text and controls remain in the normal visual layer above the `D3DImage` backdrop, never passed through blur shaders).
- Unhandled crashes, hangs, or black boxes on Sleep/Wake, monitor switch, DPI change, hybrid GPU laptops, RDP sessions, Windows High Contrast, or Windows Reduce Transparency.

## 3. Constraints

- **Existing window architecture (`src/FloatingIsland.App/Views/NotchWindow.xaml`):**
  - `WindowStyle="None"`, `AllowsTransparency="True"`, fixed `720×490` canvas with `700px` centered layout space pivoted at `(350, 0)`.
  - Dual-scaled via `MainIslandScaleTransform` and `SatelliteLayerScaleTransform`.
  - Driven by `SpringAnimator` channels: `_curW`, `_curH`, `_curTopOffset`, `Corner`, `Ear`, `_curMainScale`, `_curSatX`, `_curSatY`, `_curSatW`, `_curSatH`, `SatCorner`, `_curSatScale`, `_curSatOpacity`.
- **Self-capture exclusion:** `WDA_EXCLUDEFROMCAPTURE` via `WindowAffinityHelper.Apply(_hwnd, true)` (`src/FloatingIsland.Platform/Capture/WindowAffinityHelper.cs`) MUST be enforced whenever live Liquid Glass capture runs. Switching away from `LiquidGlass` (or falling back to non-capture mode) MUST immediately restore `_settings.HideIslandFromCapture`.
- **Localization convention:** English proper names on Island and theme segment labels (`Liquid Glass`, `Crystal`, `Smoky`); plain Vietnamese for all Settings labels, captions, and notices.
- **Accessibility:**
  - Windows `High Contrast` unconditionally overrides Liquid Glass (`ThemePaletteBuilder.BuildHighContrast`); GPU pipeline is paused and released.
  - Windows `Reduce Transparency` (`EnableTransparency == 0` or `UISettings.AdvancedEffectsEnabled == false`) pauses live capture and uses a crisp static fallback palette.
  - `ReducedMotion` disables cursor specular sweep and gooey morphing stretch while keeping clean static glass.
- **Packaging & shaders (`AGENTS.md`, `scripts/build-release.ps1`):**
  - Self-contained `win-x64` release build.
  - HLSL SM 5.0 shaders must be precompiled to `.cso` bytecode via Windows SDK `fxc.exe` at build time and embedded as resources so runtime has zero dependency on `d3dcompiler` or SDK installation.

## 4. Approaches Considered

| Approach | Summary | Trade-offs | Decision |
| --- | --- | --- | --- |
| **A: GPU Zero-Copy Pipeline** (`D3D11` + DXGI Desktop Duplication / WGC fallback + `D3D9Ex` `D3DImage` + HLSL SM 5.0) | Captures desktop ROI directly in VRAM, runs Dual Kawase blur + luminance reduction + unified SDF `smin` refraction shader in SM 5.0, presents to WPF via shared `D3D11→D3D9Ex` texture bound to `D3DImage`. | Highest optical quality & 60fps fluidity; dirty-rect skipping yields ~0% GPU when idle; ~15–25 MB VRAM active, 0 MB when off. Higher interop complexity (device-lost, DPI, sleep/wake). | **Chosen** |
| **B: Pure WPF `ShaderEffect`** (HLSL PS 3.0 + throttled `BitBlt`) | Captures rect behind island into a reused `WriteableBitmap` and renders a `ps_3_0` `ShaderEffect`. | Simple managed code and minimal binary size, but GPU→CPU→GPU `BitBlt` costs ~3–6% CPU when expanded on 60fps video, and PS 3.0's 512-instruction limit degrades blur quality. | Rejected |
| **DWM `HostBackdropBrush`** | System composition backdrop brush. | Pre-blurs backdrop before displacement (no crisp refraction) and blocks custom HLSL pixel shaders in `dwm.exe`. | Ruled out |
| **DirectComposition `HwndHost`** | Native child HWND with DirectComposition surface. | WPF airspace prevents rendering crisp WPF text/controls over the `HwndHost` without desyncing dual windows during spring animations. | Ruled out |

## 5. Detailed Design

### 5.1 Config & Theme Model (`FloatingIsland.Core`)

- **`src/FloatingIsland.Core/Config/AppSettings.cs`:**
  - Add `LiquidGlass` to `IslandTheme` enum (`Obsidian`, `MidnightGlass`, `AdaptiveTint`, `LiquidGlass`).
  - Add enum `LiquidGlassStyle { Crystal, Smoky }`.
  - Add `AppSettings` properties (serialized via `SettingsStore` as camelCase JSON, clamped on load/apply):
    - `public LiquidGlassStyle LiquidGlassStyle { get; set; } = LiquidGlassStyle.Crystal;`
    - `public double LiquidGlassRefraction { get; set; } = 0.70;` (clamped to `[0.0, 1.0]`)
    - `public double LiquidGlassBlur { get; set; } = 0.45;` (clamped to `[0.0, 1.0]`)
    - `public bool LiquidGlassMorphingEnabled { get; set; } = true;`
- **`src/FloatingIsland.Core/Theme/ThemePaletteBuilder.cs`:**
  - `Build(IslandTheme.LiquidGlass, tintSource, reduceTransparency)`:
    - **Active translucent mode (`reduceTransparency == false`) *(Design call — keeps shared non-GPU consumers intact)*:**
      - `NotchBg` and `ShellRim` keep cohesive **static dark-glass frosted colors** (not `#00000000`) so non-GPU consumers of those global brushes — `SettingsWindow`'s Live Preview Card (`SettingsWindow.xaml:489,498`), `RegionSelectWindow`'s `SizeBadge` border (`RegionSelectWindow.xaml:32`), and the `1×16` divider inside the Recording pill (`NotchWindow.xaml:1740`) — stay crisp and visible without introducing new `IslandThemePalette` token keys.
      - Exclusively inside `NotchWindow`, while the GPU Liquid Glass canvas is live, `Chrome` and `SatelliteChrome` locally override `Fill="#01000000"` (hit-testable) and `BorderBrush="Transparent"` (and hide `ShadowLayer`/`SatelliteShadowLayer`) so the D3D11 shader owns the unified shell fill, rim highlight, and drop shadow.
      - Internal expanded-island surfaces (`CardBg`, `MediaCardBg`, `CardHoverBg`, `CardSelectedBg`, `NavTrackBg`, `NavHoverBg`, `NavActiveBg`, `UtilityCircleBg`, `UtilityCircleHoverBg`, `InputBg`, `Hairline`) use cohesive frosted-glass translucent tokens with high-contrast white text (`TextPrimary = #FFFFFFFF`, brightened `TextSecondary = #CCFFFFFF` / 80% white, `TextMuted = #ADFFFFFF` / 68% white).
      - `SettingsBg`, `SettingsSidebar`, `SettingsCard`, `ToolTipBg`, `ToolTipBorder` use opaque dark-glass tones matching the theme without requiring screen capture.
    - **Fallback mode (`reduceTransparency == true` or capture degraded):**
      - `LiquidGlassFallbackPalette`: opaque/high-alpha frosted shell rendered cleanly by standard WPF `NotchChrome` without GPU capture (when GPU canvas is inactive, `NotchWindow` simply restores `{DynamicResource NotchBgBrush}` and `{DynamicResource ShellRimBrush}` bindings).
  - High Contrast continues to call `BuildHighContrast(sys)` unconditionally.

### 5.2 GPU Backdrop Capture (`FloatingIsland.Platform`)

- Interface `IBackdropCaptureSource : IDisposable`:
  - Matches a target monitor device name and operates on a caller-owned `ID3D11Device`.
  - Yields a monitor-space or cropped `ID3D11Texture2D` (`B8G8R8A8_UNORM`) and reports whether any dirty/moved rectangle intersects a requested physical-pixel ROI (`HasDirtyRegionIn(RectPx roi)`).
  - Raises `CaptureDegraded` if unrecoverable errors exceed threshold.
- **Primary backend — `DxgiDuplicationBackdropSource`:**
  - Enumerates `IDXGIAdapter1` / `IDXGIOutput1` to locate the output matching `_cachedMonitor.DeviceName` and calls `DuplicateOutput`.
  - Reads `GetFrameDirtyRects` and `GetFrameMoveRects` each acquire; if none intersect the island ROI, skips copy and shader passes entirely.
  - Zero yellow capture border on both Windows 10 and Windows 11.
  - Handles `DXGI_ERROR_WAIT_TIMEOUT` as "unchanged frame" (no-op).
- **Fallback backend — `WgcBackdropSource` *(Design call — OS-build gated)*:**
  - Activated when `DxgiDuplicationBackdropSource` fails with `DXGI_ERROR_UNSUPPORTED` or `E_ACCESSDENIED` (e.g., hybrid GPU laptops where display output is owned by a different adapter), **only on OS builds that support `GraphicsCaptureSession.IsBorderRequired = false`** (Windows 10 build `20348+` / Windows 11 `22000+`).
  - On older Windows 10 builds (`19041–19045`), skip WGC and fall straight back to `LiquidGlassFallbackPalette` so the "no permanent yellow capture border" anti-goal holds on all supported OS versions.
  - Uses `Windows.Graphics.Capture` (`IGraphicsCaptureItemInterop.CreateForMonitor`) on the same D3D11 device with `IsBorderRequired = false`.
  - Uses frame-change comparison / dirty throttling when WGC does not supply per-rect metadata.
- **HDR / scRGB display policy *(Design call — SDR-only for v1)*:**
  - v1 targets SDR `B8G8R8A8_UNORM` capture and shader pipeline (no `DuplicateOutput1` / `FP16` tone-mapping pass in v1). If an HDR-enabled display fails format negotiation or cannot deliver SDR `B8G8R8A8_UNORM`, fall back cleanly to `LiquidGlassFallbackPalette` (or WGC SDR if supported on that OS build).
- **Degraded fallback:**
  - If both backends fail or enter a reset loop (`> 3` failures within `10` seconds), raise `CaptureDegraded`.
  - `NotchWindow` tears down the GPU pipeline, switches cleanly to `LiquidGlassFallbackPalette` on `NotchChrome`, restores `_settings.HideIslandFromCapture`, and retries lazily on monitor configuration changes or power resume events.

### 5.3 D3D11 Multi-Pass Optical & Morphing Pipeline + `D3DImage` Bridge

- **Visual placement (`NotchWindow.xaml`):**
  - Place `<Image x:Name="LiquidGlassCanvas" IsHitTestVisible="False" Stretch="Fill" Visibility="Collapsed" />` inside `RootGrid` directly behind `SatelliteLayer` and `MainIslandLayer`.
  - Visible and allocated ONLY when `Theme == IslandTheme.LiquidGlass`, not High Contrast, not Reduce Transparency, and not Degraded.
- **Step 0 — ROI Cropping (VRAM-only):**
  - Compute the tight physical-pixel bounding box covering active Main Island + active Satellite (when `satOpacity > 0.01`) + `24px` (scaled by DPI) optical margin for shadow/bevel/dispersion, clamped to monitor bounds.
  - Copy only that sub-rect via `CopySubresourceRegion` into a reusable D3D11 texture (reallocated only when DPI or canvas dimensions change).
- **Pass 1 — Dual Kawase Blur + Saturation Boost (`HLSL SM 5.0`):**
  - Half-res downsample → optional quarter-res pass (strength modulated by `LiquidGlassBlur`) → half-res upsample.
  - Applies vibrancy saturation boost to prevent muddy gray frosted glass (`~1.45×` in `Crystal`, `~1.25×` in `Smoky`).
- **Pass 2 — Adaptive Background Luminance:**
  - Downsample cropped backdrop luminance to a small buffer (`4×4` → `1×1` scalar average) on GPU, read/smoothed with exponential `lerp` (`τ ≈ 150ms`) so scrolling does not strobe.
  - Maps smoothed luminance `L ∈ [0, 1]` to `adaptiveScrim` (WCAG AA 4.5:1 ceiling over `#FFFFFF`):
    - `Crystal`: `0.06` (dark background) → `0.55` (pure white `#FFFFFF` background).
    - `Smoky`: `0.26` (dark background) → `0.62` (pure white `#FFFFFF` background).
- **Pass 3 — Unified Liquid Glass SDF Composite (`HLSL SM 5.0`):**
  - Constant buffer updated per rendered frame from `NotchWindow` spring state:
    - Canvas physical size, DPI scale
    - Main Island rect (already transformed by `_curMainScale` and `_curTopOffset`), corner radius, ear radius, shape (`Notch`/`Pill`), opacity
    - Satellite rect (transformed by `_curSatScale`), corner radius, opacity
    - `morphingEnabled`, `morphK` (smooth-min radius in DIPs), `refraction`, `blur`, `style` (`Crystal`/`Smoky`), `adaptiveScrim`
    - Cursor position in canvas pixels + hover intensity `[0, 1]`, `reducedMotion`
  - **Main Island SDF:** Exact signed distance matching `NotchChrome.CreateClipGeometry` for both `IslandShape.Pill` (rounded rectangle / continuous corners) and `IslandShape.Notch` (rounded bottom body + concave top ears hugging `Y=0`), so WPF `ContentHost` clipping aligns pixel-for-pixel.
  - **Satellite SDF + Gooey Morphing (True Droplet Bud-Out / Merge-In):** Rounded pill SDF for Satellite. Exclusively when `Theme == IslandTheme.LiquidGlass && LiquidGlassMorphingEnabled && !reducedMotion` (in `IslandShape.Pill`), adjust Satellite's spring trajectory and reveal/exit gates so Satellite spawns centered near/overlapping the Main Island's right edge and springs outward to its resting `8 DIP` gap on appear, and springs back inward into the Main Island's right edge on exit (without prematurely hard-gating opacity to `0` at `>= 4 DIP` clearance while morphing). Combine via polynomial smooth-min `smin(dMain, dSat, k)` where `k` peaks (`~22 DIP`) while the gap is narrow during emerge/merge so the glossy liquid bridge stretches cleanly and snaps apart, and tapers smoothly to `0` once settled at the resting `8 DIP` gap so the two pills sit cleanly separated at rest. Existing themes (`Obsidian`, `MidnightGlass`, `AdaptiveTint`) and `LiquidGlass` with `LiquidGlassMorphingEnabled = false` keep the existing Satellite trajectories and clearance gates completely unchanged.
  - **Optical Shading (inside `d < 0`):**
    - Pseudo-normal `N` computed from SDF gradient $\nabla d$ across a convex bevel band (`~14–22 DIP` from rim).
    - Snell refraction UV offset (`IOR ≈ 1.5`, scaled by `LiquidGlassRefraction`) sampling a distance-weighted blend of sharp cropped backdrop (crisp lensing along the curved rim) and Dual-Kawase blurred backdrop (calmer interior for text readability).
    - Subtle RGB chromatic dispersion (separate R/G/B UV offsets proportional to rim steepness and `LiquidGlassRefraction`).
    - Adaptive scrim tint + Fresnel rim highlight (bright top/rim catchlight, subtle lower reflection) + cursor-tracking specular sweep (faded out when cursor leaves or `ReducedMotion` is active).
    - Unified soft drop shadow outside `d > 0` so the liquid morphing bridge casts a continuous shadow (replacing WPF `ShadowLayer`/`SatelliteShadowLayer` while GPU mode is active).
    - Premultiplied `B8G8R8A8_UNORM` alpha output with `1px` SDF anti-aliasing.
- **Zero-copy presentation (`D3D11 → D3D9Ex → D3DImage`):**
  - Final output texture created on D3D11 with `D3D11_RESOURCE_MISC_SHARED` (`DXGI_FORMAT_B8G8R8A8_UNORM`).
  - Opened on a lightweight `IDirect3DDevice9Ex` via shared `HANDLE` as an `IDirect3DTexture9` (`D3DFMT_A8R8G8B8`), and its level-0 surface bound to WPF `D3DImage.SetBackBuffer(D3DResourceType.IDirect3DSurface9, ...)`.
  - After flushing D3D11 commands for the frame, synchronize safely, then call `D3DImage.Lock()`, `AddDirtyRect(dirtyRect)`, `Unlock()`.

### 5.4 Adaptive Scheduling & Resource Budget

- Hook `CompositionTarget.Rendering` ONLY when live Liquid Glass is active and `NotchWindow` is visible.
- Frame rate budget:
  - **Up to 60 fps:** during active spring animations, cursor hover/move inside island, or expanded interactive state.
  - **30 fps cap:** when collapsed with cursor away while background content behind the island changes (e.g., video playback).
  - **0 shader passes (skip render):** when DXGI reports no dirty rects intersecting the island ROI AND springs are settled AND cursor specular/adaptive scrim are settled.
- Switching to `Obsidian`, `MidnightGlass`, or `AdaptiveTint`, or activating `High Contrast` / `Reduce Transparency`, unsubscribes rendering and immediately disposes D3D11, DXGI/WGC, D3D9Ex, and `D3DImage` resources (**0 MB** residual VRAM/RAM).
- When `NotchWindow` is hidden (e.g., exclusive fullscreen / Game Mode), pause the capture loop.

### 5.5 Internal Island Controls & Hit-Testing

- While GPU Liquid Glass is active:
  - `Chrome` and `SatelliteChrome` use `Fill="#01000000"` and `BorderBrush="Transparent"` so mouse hit-testing and `ContentHost` geometry clipping continue identically without duplicating borders or fills.
  - `ShadowLayer` and `SatelliteShadowLayer` are collapsed (`Visibility="Collapsed"`).
- Expanded-island controls (buttons, cards, nav pill track, inputs) receive cohesive frosted-glass XAML styling driven by the `LiquidGlass` dynamic resource brushes (translucent fill, subtle bright hairline rim, hover luminance lift) with zero additional capture passes.

### 5.6 Settings UI (`SettingsWindow.xaml` & `SettingsViewModel.cs`)

- Widen the theme `SegmentedControl` (e.g. `Width="440"` or responsive stretch) to fit 4 segments: `Obsidian`, `Midnight Glass`, `Adaptive Tint`, `Liquid Glass`.
- Update caption in plain Vietnamese to describe `Liquid Glass`.
- Add a conditional sub-card directly below the theme selector, visible only when `SelectedTheme == IslandTheme.LiquidGlass`:
  - **Phong cách kính:** `SegmentedControl` with options `Crystal` / `Smoky`.
  - **Độ khúc xạ:** `Slider` `0%`–`100%` (step `5%`, default `70%`).
  - **Độ mờ kính:** `Slider` `0%`–`100%` (step `5%`, default `45%`).
  - **Hiệu ứng giọt nước:** `ModernToggleSwitch` (default ON) — mô tả ngắn về hiệu ứng dính/tách giữa Đảo chính và Satellite.
  - **Đặt lại mặc định:** compact button restoring the 4 Liquid Glass defaults.
  - Inline plain Vietnamese status caption noting:
    - That Liquid Glass automatically hides the island from screenshots/screen recordings while active (shown when `HideIslandFromCapture` is off).
    - Or active fallback notice when Windows Reduce Transparency, High Contrast, or capture fallback is engaged.

### 5.7 Lifecycle & Edge Cases

- **`WDA_EXCLUDEFROMCAPTURE`:** Automatically applied (`true`) whenever live Liquid Glass capture starts; restored to `_settings.HideIslandFromCapture` immediately when leaving Liquid Glass or entering non-capture fallback.
- **Display / power / driver transitions:** Handle and cleanly rebuild capture + device resources on `MonitorConfigurationChanged`, `WM_DPICHANGED`, `SystemEvents.PowerModeChanged` (Resume), `DXGI_ERROR_ACCESS_LOST`, and `D3DERR_DEVICELOST`.
- **Interaction with `CaptureTabViewModel` / `ScreenRecorderLib`:** DXGI Desktop Duplication supports concurrent consumers on Windows; if a specific driver rejects concurrent access during recording, the WGC fallback or degraded fallback handles it without crashing.
- **DPI & multi-monitor scaling:** Island SDF rects are passed in physical pixels derived using `GetEffectiveDpiScale()` and the same `MainIslandScaleTransform`/`SatelliteLayerScaleTransform` geometry math already used by `NotchWindow`, ensuring zero drift across 100%/125%/150%/200% displays.

### 5.8 What's Left to the Builder

- Exact D3D11/DXGI/D3D9Ex COM interop approach: either lightweight NuGet packages (e.g., `Vortice.Direct3D11` + `Vortice.DXGI` + minimal D3D9Ex COM interop) or hand-written COM interfaces to minimize publish footprint — whichever keeps `scripts/build-release.ps1` clean and maintainable without runtime shader compilation.
- Exact HLSL Dual Kawase kernel offsets, Fresnel curve exponents, dispersion pixel deltas, and `smin` transition curve tuning (must visually look clean for both `Notch` and `Pill` shapes).
- Unit test scope: `ThemePaletteBuilderTests`, `SettingsStoreTests` (enum serialization, defaults, clamping), and pure-math tests for ROI calculation, SDF shape geometry alignment, adaptive scrim mapping, and adaptive frame scheduler.
