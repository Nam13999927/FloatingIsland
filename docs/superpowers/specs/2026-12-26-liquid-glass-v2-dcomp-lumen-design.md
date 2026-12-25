# Liquid Glass v2 — DirectComposition Backdrop + Lumen-Grade Optical Pipeline

**Date:** 2026-12-26  
**Branch:** `feat/liquid-glass-theme`  
**Status:** Approved

## 1. Intent & Why

Real-world testing of FloatingIsland v2.2.0 (`D3D11` → `D3D9Ex` → WPF `D3DImage`) alongside `nhatnguyends/Lumen` surfaced three concrete issues:

1. **Stutter / frame lag on 120–144+ Hz displays:** `D3DImage` inside WPF's `AllowsTransparency="True"` layered window + 1-frame `EventQuery` present delay + `16 ms` active cap causes the glass shell to lag 1–2 frames behind `SpringAnimator`, while Dual Kawase blur re-executes on every animation frame even when the desktop is static.
2. **High RAM footprint (~270–281 MB WS):** Keeping `D3D9Ex` (`d3d9.dll`) alive alongside `D3D11` + WPF, allocating double-buffered shared surfaces + `_roiSharpTex` + oversized blur pools, and allocating managed arrays per frame inflate working set and GC churn.
3. **Optical fidelity gap:** Standard `SdRoundedBox` creates 45° diagonal interior creases at rounded corners; 3-tap RGB dispersion aliases on high-contrast text; linear scrim dimming (`0.06–0.58`) makes Crystal glass look muddy on dark wallpapers; exponential shadow is harsher than macOS/Lumen's soft `tanh` shadow.

Separately, AI Agent status tracking suffered from hook reliability issues: Antigravity's `PreToolUse` event was not registered, nested `toolCall.name` was not extracted, `FloatingIsland.Hook.exe` used a tight `35 ms` pipe connect timeout (`150 ms` stdin read), `HookConfigManager` escaped quotes as `\u0022` in `hooks.json`, and Codex startup auto-repair was missing.

## 2. Goals, Non-Goals & Anti-Goals

**Goals:**
- Real-time optical refraction bending live desktop content (active windows, browsers, video, wallpaper) behind the island.
- Native refresh-rate smoothness (60/120/144/165 Hz) synchronized directly with `SpringAnimator.FrameStepped` with zero 1-frame `EventQuery` delay.
- Lower RAM & zero per-frame managed heap allocations by removing `D3D9Ex`, `D3DImage`, `LiquidGlassCanvas`, and `_roiSharpTex`.
- Clean-room Lumen-grade optical glass shader quality while preserving WCAG AA `4.5:1` contrast on `#FFFFFF` and droplet `smin` morphing between Main Island and Satellite Pill.
- Reliable Antigravity, Codex, and Claude Code hook capture (`PreToolUse`, nested `toolCall.name`, `300 ms` pipe connect, relaxed JSON encoding, Codex startup sync).

**Non-Goals:**
- Wallpaper-only backdrop mode (live refraction of real windows is required).
- Rewriting WPF UI controls into Rust/WinUI or removing `ScreenRecorderLib`.
- Native HDR/scRGB capture (SDR `B8G8R8A8_UNORM` only with static fallback on HDR monitors).
- Live GPU glass on `SettingsWindow`.

**Anti-Goals:**
- Hall-of-mirrors self-capture recursion (both `_glassHwnd` and `_notchHwnd` enforce `WDA_EXCLUDEFROMCAPTURE` while live).
- Z-order inversion putting `_glassHwnd` above `_notchHwnd` or intercepting input.
- Leaving `_glassHwnd` visible when `NotchWindow` is hidden, switching themes away, or in static fallback.
- Running Dual Kawase blur on animation frames when desktop pixels behind the island did not change.

## 3. Approaches Considered

- **Approach 1 (Selected):** Dedicated unowned click-through Win32 `WS_EX_NOREDIRECTIONBITMAP` companion HWND driven by `IDCompositionDevice` + `IDXGISwapChain1` (`B8G8R8A8_UNorm`, `BufferCount = 2`, `FlipDiscard`, `Premultiplied`), anchored immediately behind `NotchWindow`, paired with cached Dual Kawase blur, `SpringAnimator`-driven rendering, and clean-room Lumen-grade optical HLSL shaders.
- **Approach 2 (Rejected):** Keep `D3DImage` + `D3D9Ex` inside `NotchWindow` and only upgrade shaders/caching. Keeps `d3d9.dll` overhead (~30–50 MB) and WPF `AllowsTransparency` + `D3DImage.Lock()` pacing latency at 120–144 Hz.

## 4. Architecture & Decisions

### 4.1 Companion DirectComposition Backdrop Window
- Delete `D3D9ExSharedSurfaceBridge.cs` (`d3d9.dll` fully removed).
- Add `DirectCompositionBackdropWindow.cs` creating an unowned `WS_POPUP` HWND with `WS_EX_NOREDIRECTIONBITMAP | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST` and `WDA_EXCLUDEFROMCAPTURE`.
- Bind `IDXGISwapChain1` (`FlipDiscard`, `Premultiplied`, 2 buffers) to `IDCompositionVisual` → `IDCompositionTarget` → `Commit()`.
- Sync bounds and z-order via `SetWindowPos(_glassHwnd, notchHwnd, ...)` and re-anchor on `WM_WINDOWPOSCHANGED` in `NotchWindow.WndProc`.

### 4.2 Zero-Lag Sync & Cached Blur Pipeline
- Remove `<Image x:Name="LiquidGlassCanvas" />` from `NotchWindow.xaml`.
- `NotchWindow.OnAnimatorFrameStepped()` calls `LiquidGlassHostController.RenderAnimationFrameNow()` directly on the same tick with uncapped native refresh rate and same-tick deduplication.
- `LiquidGlassHostController` retains `CompositionTarget.Rendering` only for idle desktop updates (`<= 30 Hz`), hover/cursor specular sweeps, and luminance settle.
- Eliminate `_roiSharpTex`; bind an SRV directly on `acquire.Texture` (recreated only when the texture pointer changes).
- Run Dual Kawase blur (Pass 1) only when `acquire.CacheUpdated`, blur/style changed, or cache region changed.
- Run scoped `LuminanceReduce` (Pass 2, `1×1 px`) strictly inside the active island ROI sub-rect of `_blurHalfASrv` when Pass 1 runs, first sample is pending, or the ROI shifted significantly (`>= 8 px`).
- Pre-allocate all D3D11 binding arrays as fields for 0 per-frame managed heap allocations.

### 4.3 Clean-Room Lumen-Grade Optical Shaders
- `SdRoundedRectC1` for Pill & Satellite (C¹-continuous interior corner normals, eliminating 45° creases); `SdNotchWithEars` for Notch; `SmoothMin` droplet morphing (`MorphKPx`).
- Broad convex meniscus lens (`38 DIP` clamped to `42%` of min shape dim) with `k²(2 - k)` slope profile and automatic no-fold strain clamp scaled by `Refraction`.
- 5-tap continuous anisotropic chromatic dispersion (`3` radial + `2` tangential taps with quintic `opticalFade` transition above `0.05 px`).
- Outer meniscus rim clarity blend (`clarityReach = 0.88 - 0.48 * blurT`) blending refracted sharp pixels over refracted blurred pixels.
- Directional screen-blend bevel (`2.5 DIP` crisp edge + cubic meniscus key/bounce highlight + rim-weighted hover specular), `128×128` tileable procedural film grain (`t2`, wrap sampler), and soft rational-approximation `tanh` drop shadow (`offset (4, 7) DIP`, spread `16 DIP`, alpha `0.36 * ShadowOpacity`).
- Curved adaptive scrim (`luma^1.35`): Crystal `0.02 → 0.58`, Smoky `0.18 → 0.65` (ultra-clear on dark wallpapers while keeping WCAG AA `>= 4.5:1` for `#FFFFFF` and `#E0FFFFFF` over pure `#FFFFFF`).

### 4.4 Agent Hook Reliability Fixes
- `HookConfigManager`: use `JavaScriptEncoder.UnsafeRelaxedJsonEscaping`, include `PreToolUse` in Antigravity install/current check, add `IsCodexHookCurrent()`.
- `NamedPipeHookServer` & `FloatingIsland.Hook`: extract nested `toolCall.name`, raise stdin read timeout (`150 → 350 ms`) and pipe connect timeout (`35 → 300 ms`).
- `App.xaml.cs`: ensure Codex hook is kept current on startup when enabled and `.codex` exists.
