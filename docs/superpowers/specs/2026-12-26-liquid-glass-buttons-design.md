# Liquid Glass Buttons (Island-Only) — Design Spec

**Date:** 2026-12-26  
**Branch:** `feat/liquid-glass-theme`  
**Status:** Draft — awaiting user approval  
**Scope Size:** Small, self-contained UI feature (1 setting toggle, 1 reusable WPF chrome control, scoped exclusively to `NotchWindow`)

---

## 1. Intent & Why
Give users an independent toggle to render interactive buttons on the Island in an Apple-style **Liquid Glass** material:
- Provides visual cohesion when the Island shell is in the **Liquid Glass** theme (while still allowing users to turn button glass off if they prefer flatter controls).
- Lets users enjoy glossy, tactile Liquid Glass buttons on **any standard theme** (`Obsidian`, `Midnight Glass`, `Adaptive Tint`) without enabling full-island screen capture or paying its RAM/GPU cost.

## 2. Goals, Non-Goals & Anti-Goals
**Goals:**
- Independent on/off toggle in Settings (`LiquidGlassButtonsEnabled`, default `false`), always visible under **Chất liệu đảo** regardless of active theme; switching themes never silently toggles it.
- Island-only scope: applies exclusively inside `NotchWindow` and its hosted tab views (`Now`, `Clipboard`, `LocalSend`, `FileTray`, `Notes`, `Capture`).
- Live, immediate visual update without restarting the app.
- Near-zero additional RAM (~0 MB) and zero idle GPU/CPU wakeups.
- WCAG AA text/icon legibility (`>= 4.5:1`) preserved across all themes and button variants.

**Non-Goals:**
- Styling buttons, toggles, or segmented controls inside `SettingsWindow` (user explicitly chose Island-only).
- Adding per-button live desktop refraction in the DirectComposition HLSL shader.
- Wrapping tiny 18×24 icon controls in the collapsed slim bar with heavy glass frames.

**Anti-Goals:**
- Increasing idle RAM or activating DXGI/WGC capture when the Island theme is `Obsidian`, `Midnight Glass`, or `Adaptive Tint`.
- Breaking Windows High Contrast, Reduce Motion, keyboard focus rings, or hit-testing/click targets.
- Visual clutter around resting subtle/ghost icon buttons (must remain clean at rest and bloom into glass on hover/active).

## 3. Approaches Considered
1. **Interactive WPF Specular Liquid Glass — Pointer Highlight + Elastic Press *(Selected)***
   - Renders layered translucent glass fill, 2-pass directional Fresnel rim, cursor-tracking radial specular highlight on hover/press, and subtle elastic scale (`1.025x` hover / `0.955x` press) via a custom `GlassBorder` scoped to `NotchWindow` through an inherited WPF attached property.
   - **Trade-offs:** ~0 MB RAM, 0% idle GPU, works on every theme, crisp on all DPIs, zero ScrollViewer clipping issues. On `LiquidGlass` theme, translucent button bodies naturally let the DirectComposition refracted shell shine through; individual buttons do not run separate desktop-refraction shader passes.
2. **Static WPF Frosted-Glass Brushes *(Rejected)***
   - Static gradient fills and borders only, no pointer-tracking light or elastic press.
   - **Trade-offs:** Minimal code, but reads like legacy frosted glass rather than tactile Liquid Glass.
3. **Per-Button DirectComposition Shader Refraction *(Rejected)***
   - Feed live button rects to `LiquidGlassComposite.ps.hlsl` every frame.
   - **Trade-offs:** True per-button optical distortion, but cannot work on opaque themes without forcing DXGI/WGC capture (+80–120 MB RAM) and risks 1–2 px layout lag during scroll/spring animations.

## 4. Design Details

### 4.1 Setting & UI Placement
- **`AppSettings` (`FloatingIsland.Core/Config/AppSettings.cs`):**
  - Add `public bool LiquidGlassButtonsEnabled { get; set; } = false;`.
  - Keep `LiquidGlassSettingsClamp.ResetToDefaults` scoped to Liquid Glass shell parameters (`Style`, `Refraction`, `Blur`, `MorphingEnabled`) so resetting shell sliders does not unexpectedly alter the independent button preference.
- **`SettingsViewModel` & `SettingsWindow.xaml`:**
  - Add `[ObservableProperty] private bool _liquidGlassButtonsEnabled;` wired to `ApplyVisualLive()` and `SaveSettings()`.
  - Place a toggle row directly beneath the **Chất liệu đảo** section (outside the `IsLiquidGlassSelected`-only sub-card, inside the same Appearance card with a hairline separator) so it stays accessible on every theme:
    - Title: `Nút bấm kính lỏng`
    - Caption: `Áp dụng hiệu ứng kính nổi, viền sáng và ánh loáng theo chuột cho các nút trên Đảo (dùng được ở mọi chất liệu).`
    - Control: `ModernToggleSwitch` (`AutomationProperties.Name="Nút bấm kính lỏng"`).

### 4.2 Island-Only Scoping (`GlassButtonChrome`)
- Create `GlassButtonChrome` static class (`FloatingIsland.App/Controls/GlassButtonChrome.cs`) with inherited attached properties (`FrameworkPropertyMetadataOptions.Inherits`):
  - `IsScopeEnabled` (`bool`, default `false`) — set **only** on `NotchWindow` from `settings.LiquidGlassButtonsEnabled && !themeService.IsHighContrastActive`. `SettingsWindow` never sets it (`false`), guaranteeing zero bleed into Settings.
  - `IsLiquidGlassTheme` (`bool`, default `false`) — set on `NotchWindow` from `settings.Theme == IslandTheme.LiquidGlass`.
  - `ReduceTransparency` (`bool`, default `false`) — set on `NotchWindow` from `themeService.IsReduceTransparencyActive`.
- Re-syncs automatically whenever `VisualSettingsChanged` or `IslandThemeService.EnvironmentStateChanged` fires.

### 4.3 Rendering & Interaction (`GlassBorder : Border`)
- Create `GlassBorder` (`FloatingIsland.App/Controls/GlassBorder.cs`), a lightweight `Border` subclass with `Variant` (`GlassSurfaceVariant`: `Secondary`, `Primary`, `Subtle`, `Circle`, `Card`, `Tab`, `Segment`) and `IsActiveSurface` (`bool`, for selected tabs/segments/preset chips).
- **Zero-cost passthrough:** When `GlassButtonChrome.GetIsScopeEnabled(this)` is `false`, `GlassBorder` behaves identically to stock `Border` (`base.OnRender(dc)` only, no transforms, no pointer listeners).
- **When active (`IsScopeEnabled == true`):**
  - Renders clipped to exact `CornerRadius` inside `OnRender(DrawingContext)`:
    1. **Layered glass body fill:** Vertical translucent tint gradient adapted to `(Variant, IsLiquidGlassTheme, ReduceTransparency)` — clearer on `LiquidGlass` so the live refracted backdrop shows through; richer dark-tinted glass on opaque themes (`Obsidian`, `MidnightGlass`, `AdaptiveTint`).
    2. **Top meniscus inner sheen:** Subtle luminous highlight band across the upper curved edge.
    3. **Pointer-tracking specular highlight:** Soft `RadialGradientBrush` following cursor coordinates `(mx, my)` on the hovered/pressed button, brightening both the glass surface and nearest rim edge; stops invalidating completely once the pointer leaves.
    4. **Directional 2-pass Fresnel rim:** Bright top-left outer highlight (`#80FFFFFF`–`#D0FFFFFF`) fading to subtle bottom-right bounce light (`#30FFFFFF`), paired with a crisp inner depth stroke.
  - **Elastic scale feedback:** Centered `ScaleTransform` (`RenderTransformOrigin = 0.5, 0.5`) animating smoothly (~120 ms `CubicEase` EaseOut):
    - Pills / circles / tabs / chips: `1.025` hover, `0.955` press.
    - Larger cards (Capture mode cards): `1.012` hover, `0.980` press.
    - Respects `SystemParameters.ClientAreaAnimation`: skips scale animation when Reduce Motion is active.
- **Accessibility fallbacks:**
  - **High Contrast:** `IsScopeEnabled` forced `false` → stock system High Contrast colors preserved untouched.
  - **Reduce Transparency:** Keeps sculpted bevel/rim and pointer sheen on an opaque glass surface (no alpha bleed) so contrast remains solid.

### 4.4 Island Controls & Variant Mapping (Explicit Design Calls)
| Control / Style on Island | Variant | Resting Look | Hover / Press Look |
|---|---|---|---|
| `PrimaryLightActionPillStyle` + `NowTabView` 38×38 Play/Pause button | `Primary` | Luminous Frosted White glass capsule (`> 10:1` contrast for dark foreground) with bright white Fresnel rim | Brightens with specular pointer sheen + elastic press |
| `PillActionButtonStyle`, `SecondaryDarkActionPillStyle`, Focus preset chips (`15m/25m/45m`) | `Secondary` | Translucent tinted glass pill with directional Fresnel rim (selected chips glow brighter) | Pointer specular spotlight + stronger rim + elastic press |
| `UtilityCircleButtonStyle`, `IconCircleButtonStyle` | `Circle` | Circular glass jewel with curved top sheen + crisp rim | Pointer rim glow + elastic press |
| `SubtleActionPillStyle`, `NavIconButtonStyle` | `Subtle` | Clean/transparent at rest (avoids visual clutter) | Blooms into translucent glass pill/circle with Fresnel rim + pointer glow |
| `ExpandingNavTabButton` (6 top nav tabs), `NowTabView` `Lyrics/Agent/Focus` switcher | `Tab` | Inactive tabs stay clean; active tab renders as elevated Liquid Glass capsule | Hovered tab blooms into soft glass; active capsule tracks pointer sheen |
| `SegmentedControl` (Capture `Screenshot \| Record` inside `NotchWindow`) | `Segment` | Track keeps subtle glass rim; selected thumb renders as Liquid Glass capsule (Settings `SegmentedControl` unaffected) | Hover highlight + pointer specular |
| `CaptureTabView` 3 mode cards (`Region`, `Full Screen`, `Window`) | `Card` | Subtle glass tile with top meniscus sheen + hairline Fresnel rim | Soft pointer spotlight + gentle `1.012x` lift |
| `NotchWindow` `HeaderActivityChip` | `Secondary` | Preserves semantic tint (indigo Focus / amber Review / blue Agent) blended with glass sheen + Fresnel rim | Pointer specular + elastic press |
| Collapsed slim pill 18×24 mini icons | *Excluded* | Unchanged so the compact 36 px slim bar stays razor-sharp | Unchanged |

## 5. Verification Strategy (for Builder)
- **Unit tests (`FloatingIsland.Core` / `FloatingIsland.Tests`):**
  - `AppSettings` serialization/defaults & `LiquidGlassSettingsClamp.ResetToDefaults` independence for `LiquidGlassButtonsEnabled`.
  - Pure palette/opacity & hover/press scale/clamping math helper tests (including WCAG contrast verification for `Primary` and `Secondary` variants across `LiquidGlass` and opaque themes).
- **WPF STA tests:**
  - Verify `GlassButtonChrome.IsScopeEnabled` inherits into `NotchWindow` children and remains `false` in `SettingsWindow` / unscoped trees.
  - Verify High Contrast forces effective glass rendering off and `!ClientAreaAnimation` bypasses scale animation.
- **Build & release verification (post-implementation):**
  - Full + incremental `dotnet build`, full `dotnet test`, and `scripts/build-release.ps1`.

## 6. Left to the Builder
- Exact alpha/gradient color stops within the WCAG AA `>= 4.5:1` constraint and visual polish tuning.
- Brush caching/freezing strategy inside `GlassBorder` to minimize per-frame GC allocations during pointer tracking.
- Updating `NowTabView`, `CaptureTabView`, `NotchWindow`, `Styles.xaml`, `ExpandingNavTabButton`, and `SegmentedControl` templates cleanly without breaking existing AutomationProperties or keyboard focus visuals.
