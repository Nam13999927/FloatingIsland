# Liquid Glass Buttons (Island-Only) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add an independent `LiquidGlassButtonsEnabled` toggle that renders interactive Apple-style specular Liquid Glass buttons (with pointer-tracking highlight and elastic hover/press feedback) exclusively on the Island (`NotchWindow`) across all themes.

**Architecture:** Pure button-glass rules, contrast-verified surface specs, pointer clamping, and scale math live in `FloatingIsland.Core` (`LiquidGlassButtonStyleMath`) so `FloatingIsland.Tests` can unit-test them directly. In `FloatingIsland.App`, an inherited attached-property scope (`GlassButtonChrome`) is set solely on `NotchWindow` (leaving `SettingsWindow` untouched) and consumed by a lightweight `GlassBorder : Border` control wired into Island button styles, `ExpandingNavTabButton`, `SegmentedControl`, and inline Island templates.

**Tech Stack:** .NET 8 (`net8.0-windows10.0.19041.0`), WPF (`DrawingContext`, `DependencyProperty` inheritance, `ScaleTransform`), CommunityToolkit.Mvvm, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-26-liquid-glass-buttons-design.md`

## Global Constraints
- Setting key: `AppSettings.LiquidGlassButtonsEnabled`, default `false`, independent of `AppSettings.Theme` and untouched by `LiquidGlassSettingsClamp.ResetToDefaults`.
- Island-only scope: `SettingsWindow` (including its `PillActionButtonStyle`, `SubtleActionPillStyle`, and `SegmentedControl`) must remain completely flat and unchanged.
- Zero extra RAM / zero idle GPU wakeups; never activate DXGI/WGC capture on `Obsidian`, `MidnightGlass`, or `AdaptiveTint`.
- WCAG AA legibility (`>= 4.5:1`) preserved on all variants (`Primary` dark `#0C0E14` foreground `>= 7.0:1`; `Secondary`/`Circle`/`Tab`/`Card` white `#FFFFFF` foreground `>= 4.5:1`).
- Accessibility: `SystemParameters.HighContrast` forces glass chrome off; `ReduceTransparency` uses opaque glass fill (`A == 255`); `!SystemParameters.ClientAreaAnimation` bypasses elastic scale animation.
- Copy: plain Vietnamese in Settings UI (`Nút bấm kính lỏng`), English proper names on Island.
- Final delivery per `AGENTS.md`: build `Setup.exe` + portable `.exe` + `SHA256SUMS.txt` via `scripts/build-release.ps1 -Version 2.2.0` after implementation is complete and verified; never kill running `FloatingIsland.exe` without asking.

## Review Focus
1. **Zero-size / non-finite pointer input:** `NormalizePointer` and `GlassBorder.OnRender` when `ActualWidth <= 0`, `ActualHeight <= 0`, or pointer coordinates are `NaN`/`Infinity` must clamp cleanly to `(0.5, 0.5)` and skip drawing without throwing.
2. **Live OS accessibility transitions:** Toggling High Contrast ON or Transparency OFF at runtime must immediately suppress glass rendering or switch to opaque fills (`A == 255`) via `SetLiquidGlassEnvironment`.
3. **Strict `SettingsWindow` isolation:** Enabling `LiquidGlassButtonsEnabled` must never alter controls inside `SettingsWindow`, especially shared styles and `SegmentedControl`.
4. **No stuck hover/press or scale state:** Rapid pointer exit, mouse release outside bounds, disabling a button mid-hover, `Unloaded`, or toggling `LiquidGlassButtonsEnabled` OFF mid-hover must reset hover/press highlight and restore scale to `1.0`.
5. **Worst-case WCAG contrast floor:** `Primary` dark text `#0C0E14` and `Secondary` white text `#FFFFFF` must meet contrast requirements on both `LiquidGlass` (composited over light/dark backdrops) and opaque dark themes (`Obsidian`), including under `ReduceTransparency`.

---

### Task 1: Core Setting & Pure Liquid Glass Button Style Math

**Files:**
- Modify: `src/FloatingIsland.Core/Config/AppSettings.cs:40-75`
- Create: `src/FloatingIsland.Core/Theme/LiquidGlassButtonStyleMath.cs`
- Create: `src/FloatingIsland.Tests/Theme/LiquidGlassButtonStyleMathTests.cs`

**Interfaces:**
- Consumes: `FloatingIsland.Core.Config.AppSettings`, `IslandTheme`, `LiquidGlassSettingsClamp`, `FloatingIsland.Core.Theme.ArgbColor`, `LiquidGlassMath` (for WCAG contrast check helper in tests).
- Produces:
  - `AppSettings.LiquidGlassButtonsEnabled` (`bool`, default `false`)
  - `FloatingIsland.Core.Theme.GlassSurfaceVariant` enum: `None`, `Secondary`, `Primary`, `Subtle`, `Circle`, `Card`, `Tab`, `Segment`, `Tinted`
  - `FloatingIsland.Core.Theme.GlassButtonScopeState` readonly record struct: `(bool IsEnabled, bool IsLiquidGlassTheme, bool ReduceTransparency)`
  - `FloatingIsland.Core.Theme.GlassButtonSurfaceSpec` readonly record struct: `(bool ShouldRenderGlass, bool PreserveBaseFill, ArgbColor FillTop, ArgbColor FillBottom, ArgbColor SheenTop, ArgbColor RimTopLeft, ArgbColor RimBottomRight, ArgbColor InnerDepthStroke, ArgbColor PointerGlowColor, double PointerGlowOpacity, double PointerGlowRadiusRatio, double HoverScale, double PressScale)`
  - `LiquidGlassButtonStyleMath.ResolveScope(bool buttonsEnabled, IslandTheme theme, bool isHighContrast, bool reduceTransparency) -> GlassButtonScopeState`
  - `LiquidGlassButtonStyleMath.ResolveSurface(GlassSurfaceVariant variant, GlassButtonScopeState scope, bool isHovered, bool isPressed, bool isActiveSurface) -> GlassButtonSurfaceSpec`
  - `LiquidGlassButtonStyleMath.ComputeTargetScale(GlassSurfaceVariant variant, bool isHovered, bool isPressed, bool clientAreaAnimationEnabled) -> double`
  - `LiquidGlassButtonStyleMath.NormalizePointer(double x, double y, double width, double height) -> (double U, double V)`

- [ ] **Step 1: Write failing unit tests in `src/FloatingIsland.Tests/Theme/LiquidGlassButtonStyleMathTests.cs`**

Include xUnit tests pinning:
- `AppSettings_LiquidGlassButtonsEnabled_DefaultsFalse_AndSurvivesResetToDefaults`: default `false`; setting `true` and calling `LiquidGlassSettingsClamp.ResetToDefaults(settings)` keeps `LiquidGlassButtonsEnabled == true`; `System.Text.Json.JsonSerializer` round-trip preserves `true`.
- `ResolveScope_DisablesUnderHighContrast_AndTracksThemeAndReduceTransparency`:
  - `(true, IslandTheme.Obsidian, false, false)` -> `(IsEnabled: true, IsLiquidGlassTheme: false, ReduceTransparency: false)`
  - `(true, IslandTheme.LiquidGlass, false, false)` -> `(IsEnabled: true, IsLiquidGlassTheme: true, ReduceTransparency: false)`
  - `(true, IslandTheme.LiquidGlass, true, false)` -> `IsEnabled == false`
  - `(false, IslandTheme.LiquidGlass, false, false)` -> `IsEnabled == false`
  - `(true, IslandTheme.Obsidian, false, true)` -> `(IsEnabled: true, IsLiquidGlassTheme: false, ReduceTransparency: true)`
- `ResolveSurface_DisabledOrNone_NeverRendersGlass`: `!scope.IsEnabled` or `GlassSurfaceVariant.None` returns `ShouldRenderGlass == false`.
- `ResolveSurface_SubtleTabSegment_CleanAtRest_BloomsOnHoverOrActive`:
  - `Subtle`, `Tab`, `Segment` with `(isHovered: false, isPressed: false, isActiveSurface: false)` -> `ShouldRenderGlass == false`.
  - `Subtle` hovered -> `ShouldRenderGlass == true`.
  - `Tab` or `Segment` with `isActiveSurface: true` -> `ShouldRenderGlass == true`.
- `ResolveSurface_Tinted_PreservesBaseFill_AndAddsGlassChrome`: `GlassSurfaceVariant.Tinted` returns `ShouldRenderGlass == true && PreserveBaseFill == true`.
- `ResolveSurface_ReduceTransparency_ProducesOpaqueFills`: when `scope.ReduceTransparency == true`, `Primary`, `Secondary`, `Circle`, `Card`, active `Tab`, active `Segment` all return `FillTop.A == 255 && FillBottom.A == 255`.
- `ResolveSurface_LiquidGlassTheme_IsMoreTranslucentThanOpaqueTheme`: for `Secondary` (with `ReduceTransparency == false`), `FillTop.A` on `LiquidGlass` is strictly lower than on `Obsidian`.
- `ResolveSurface_ContrastMeetsWcagAA`:
  - `Primary` composited over dark `#0C0C0F` backdrop has contrast `>= 7.0` against dark foreground `#0C0E14` (both `LiquidGlass` and `Obsidian`, and `ReduceTransparency`).
  - `Secondary` composited over `#0C0C0F` (Obsidian) and over a mid-bright Liquid Glass scrim (`#5C5E64`, representing white desktop behind the 0.58–0.65 scrim) has contrast `>= 4.5` against `#FFFFFF` foreground.
- `ComputeTargetScale_MatchesSpec_AndRespectsReduceMotion`:
  - `clientAreaAnimationEnabled == false` -> always `1.0`.
  - `Secondary`/`Primary`/`Circle`/`Tab`/`Segment`: idle `1.0`, hover `1.025`, press `0.955`.
  - `Card`: idle `1.0`, hover `1.012`, press `0.980`.
  - `None` -> `1.0`.
- `NormalizePointer_ClampsAndHandlesInvalidInputs`:
  - `(50, 16, 100, 32)` -> `(0.5, 0.5)`
  - `(-10, 999, 100, 32)` -> `(0.0, 1.0)`
  - `(10, 10, 0, 32)`, `(double.NaN, 10, 100, 32)`, `(double.PositiveInfinity, double.NegativeInfinity, 100, 32)` -> `(0.5, 0.5)` (or clamped finite in `[0, 1]`).

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter LiquidGlassButtonStyleMathTests -v minimal`
Expected: FAIL (compile error: `LiquidGlassButtonsEnabled` / `LiquidGlassButtonStyleMath` not found).

- [ ] **Step 3: Add `AppSettings.LiquidGlassButtonsEnabled` and implement `LiquidGlassButtonStyleMath.cs`**

- In `src/FloatingIsland.Core/Config/AppSettings.cs`: add `public bool LiquidGlassButtonsEnabled { get; set; } = false;` next to `LiquidGlassMorphingEnabled`; keep `LiquidGlassSettingsClamp.ResetToDefaults` unchanged.
- In `src/FloatingIsland.Core/Theme/LiquidGlassButtonStyleMath.cs`: implement the enums, records, and pure methods matching the Interfaces block and WCAG AA contrast targets above.

- [ ] **Step 4: Run tests to verify pass**

Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter LiquidGlassButtonStyleMathTests -v minimal`
Expected: PASS (all new tests green, 0 errors).

- [ ] **Step 5: Commit**

```powershell
git add src/FloatingIsland.Core/Config/AppSettings.cs src/FloatingIsland.Core/Theme/LiquidGlassButtonStyleMath.cs src/FloatingIsland.Tests/Theme/LiquidGlassButtonStyleMathTests.cs
git commit -m "feat(liquid-glass): add core setting and specular button style math"
```

---

### Task 2: WPF `GlassButtonChrome` Inherited Scope & `GlassBorder` Interactive Control

**Files:**
- Create: `src/FloatingIsland.App/Controls/GlassButtonChrome.cs`
- Create: `src/FloatingIsland.App/Controls/GlassBorder.cs`

**Interfaces:**
- Consumes: `GlassSurfaceVariant`, `GlassButtonScopeState`, `GlassButtonSurfaceSpec`, `LiquidGlassButtonStyleMath` (from Task 1).
- Produces:
  - `FloatingIsland.App.Controls.GlassButtonChrome`:
    - Inherited attached properties (`FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender`):
      - `IsScopeEnabledProperty` (`bool`, default `false`) + `GetIsScopeEnabled` / `SetIsScopeEnabled`
      - `IsLiquidGlassThemeProperty` (`bool`, default `false`) + `GetIsLiquidGlassTheme` / `SetIsLiquidGlassTheme`
      - `ReduceTransparencyProperty` (`bool`, default `false`) + `GetReduceTransparency` / `SetReduceTransparency`
    - Non-inherited attached property on buttons for template binding:
      - `VariantProperty` (`GlassSurfaceVariant`, default `GlassSurfaceVariant.Secondary`) + `GetVariant` / `SetVariant`
    - Helper: `ApplyToWindow(DependencyObject target, GlassButtonScopeState scope)`
  - `FloatingIsland.App.Controls.GlassBorder : Border`:
    - `VariantProperty` (`GlassSurfaceVariant`, default `GlassSurfaceVariant.None`, `AffectsRender`)
    - `IsActiveSurfaceProperty` (`bool`, default `false`, `AffectsRender`)

- [ ] **Step 1: Implement `src/FloatingIsland.App/Controls/GlassButtonChrome.cs`**

Define the 3 inherited scope attached properties, the `VariantProperty` attached property (for shared templates like `SpaciousActionPillBaseStyle`), and `ApplyToWindow(DependencyObject target, GlassButtonScopeState scope)`.

- [ ] **Step 2: Implement `src/FloatingIsland.App/Controls/GlassBorder.cs`**

Implement `GlassBorder : Border`:
- Subscribe on `Loaded` / unsubscribe on `Unloaded` to the interaction host (`TemplatedParent as UIElement ?? this`) for `MouseEnter`, `MouseMove`, `MouseLeave`, `PreviewMouseLeftButtonDown`, `PreviewMouseLeftButtonUp`, `LostMouseCapture`, `IsEnabledChanged` (no `DependencyPropertyDescriptor` leaks).
- Also override `OnPropertyChanged` for `GlassButtonChrome.IsScopeEnabledProperty`, `GlassButtonChrome.IsLiquidGlassThemeProperty`, `GlassButtonChrome.ReduceTransparencyProperty`, `VariantProperty`, and `IsActiveSurfaceProperty` so live toggling resets hover/press/scale cleanly when turned off and invalidates visual immediately.
- In `OnRender(DrawingContext dc)`:
  - Read scope via `GlassButtonChrome.GetIsScopeEnabled/IsLiquidGlassTheme/ReduceTransparency(this)` and call `LiquidGlassButtonStyleMath.ResolveSurface(...)`.
  - If `!spec.ShouldRenderGlass`, call `base.OnRender(dc)` and return (zero-cost passthrough).
  - If `ActualWidth <= 0 || ActualHeight <= 0`, return safely.
  - If `spec.PreserveBaseFill`, call `base.OnRender(dc)` first.
  - Build a rounded-rectangle `Geometry` clipped to exact `CornerRadius` (supporting both uniform and non-uniform corners) over `Rect(0, 0, ActualWidth, ActualHeight)`.
  - Inside `dc.PushClip(clipGeometry)`:
    1. Glass body vertical `LinearGradientBrush` (`FillTop` → `FillBottom`) when `!spec.PreserveBaseFill`.
    2. Top meniscus inner sheen band (`SheenTop` → transparent across top ~48% height).
    3. Pointer-tracking `RadialGradientBrush` spotlight when `(_isHovered || _isPressed) && IsEnabled`, centered at normalized `(u, v)` from `LiquidGlassButtonStyleMath.NormalizePointer(...)` with `PointerGlowColor` / `PointerGlowOpacity` / `PointerGlowRadiusRatio`.
    4. Inner 1 px depth stroke inset by `1.0` DIP (`InnerDepthStroke`).
  - Outside inner clip (inset `0.5` DIP for crisp hairline): draw 1 px directional outer Fresnel rim (`LinearGradientBrush` from top-left `RimTopLeft` to bottom-right `RimBottomRight`, plus a localized pointer-proximity rim highlight when hovered/pressed).
- Elastic scale feedback:
  - Compute target via `LiquidGlassButtonStyleMath.ComputeTargetScale(Variant, _isHovered && IsEnabled, _isPressed && IsEnabled, SystemParameters.ClientAreaAnimation)`.
  - Only attach `ScaleTransform` (`RenderTransformOrigin = new Point(0.5, 0.5)`) when scope is active and target != 1.0 (or animating back to 1.0); animate `ScaleX`/`ScaleY` over `120 ms` `CubicEase` EaseOut. Reset to `1.0` immediately on `Unloaded`, `!IsEnabled`, or when scope turns off.

- [ ] **Step 3: Build to verify compilation**

Run: `dotnet build src/FloatingIsland.App/FloatingIsland.App.csproj -c Debug --no-incremental`
Expected: `0 Warning(s), 0 Error(s)`.

- [ ] **Step 4: Commit**

```powershell
git add src/FloatingIsland.App/Controls/GlassButtonChrome.cs src/FloatingIsland.App/Controls/GlassBorder.cs
git commit -m "feat(liquid-glass): add GlassButtonChrome scope and interactive GlassBorder"
```

---

### Task 3: Wire Island Button Styles, Custom Controls & Inline Island Templates

**Files:**
- Modify: `src/FloatingIsland.App/Theme/Styles.xaml`
- Modify: `src/FloatingIsland.App/Controls/ExpandingNavTabButton.cs`
- Modify: `src/FloatingIsland.App/Controls/SegmentedControl.cs`
- Modify: `src/FloatingIsland.App/Views/Tabs/NowTabView.xaml`
- Modify: `src/FloatingIsland.App/Views/Tabs/CaptureTabView.xaml`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml`

**Interfaces:**
- Consumes: `GlassBorder`, `GlassButtonChrome`, `GlassSurfaceVariant` (from Tasks 1–2).
- Produces: All interactive Island buttons, nav tabs, segmented pills (in Capture), preset chips, mode cards, Play/Pause circle, Record/Stop pills, and `HeaderActivityChip` react automatically to `GlassButtonChrome.IsScopeEnabled` on `NotchWindow`, while `SettingsWindow` controls stay completely unchanged.

- [ ] **Step 1: Update shared button styles in `src/FloatingIsland.App/Theme/Styles.xaml`**

Swap template `<Border x:Name="Bd" ...>` to `<controls:GlassBorder x:Name="Bd" ...>` in:
- `PillActionButtonStyle` (`Variant="Secondary"`)
- `SpaciousActionPillBaseStyle` (bind `Variant="{Binding RelativeSource={RelativeSource TemplatedParent}, Path=(controls:GlassButtonChrome.Variant)}"`, with default setter `controls:GlassButtonChrome.Variant="Secondary"` on `SpaciousActionPillBaseStyle` and `controls:GlassButtonChrome.Variant="Primary"` on `PrimaryLightActionPillStyle`)
- `SubtleActionPillStyle` (`Variant="Subtle"`)
- `IconCircleButtonStyle` (`Variant="Circle"`)
- `NavIconButtonStyle` (`Variant="Subtle"`)
- `UtilityCircleButtonStyle` (`Variant="Circle"`)
- `ExpandingNavTabButton` default style: `PART_Pill` -> `<controls:GlassBorder x:Name="PART_Pill" Variant="Tab" IsActiveSurface="{TemplateBinding IsActive}" ... />`
- Guard stock opacity-dimming hover/press triggers (`Opacity="0.88"` / `"0.72"` / `"0.75"` / `"0.78"`) using `MultiDataTrigger` / `MultiTrigger` so they only apply when `(controls:GlassButtonChrome.IsScopeEnabled)` is `False` (when glass is active, `GlassBorder` provides elastic press + specular glow without dulling button text/icons).

- [ ] **Step 2: Update `ExpandingNavTabButton.cs` and `SegmentedControl.cs`**

- In `src/FloatingIsland.App/Controls/ExpandingNavTabButton.cs`: skip `_pillBorder.Opacity = IsPressed ? 0.82 : 1.0;` when `GlassButtonChrome.GetIsScopeEnabled(this)` is `true` (keep `Opacity = 1.0`).
- In `src/FloatingIsland.App/Controls/SegmentedControl.cs`: in `BuildSegmentTemplate()`, instantiate `FrameworkElementFactory(typeof(GlassBorder))` for `SegBd` with `GlassBorder.VariantProperty = GlassSurfaceVariant.Segment` and bind `GlassBorder.IsActiveSurfaceProperty` to `ToggleButton.IsChecked` (`RelativeSource.TemplatedParent`). Because `SettingsWindow` never enables `GlassButtonChrome.IsScopeEnabled`, all `SegmentedControl` instances in Settings remain 100% flat.

- [ ] **Step 3: Update inline Island buttons in `NowTabView.xaml`, `CaptureTabView.xaml`, and `NotchWindow.xaml`**

- `NowTabView.xaml`:
  - Focus preset chips `15m`/`25m`/`45m`: `<controls:GlassBorder x:Name="Bd" Variant="Secondary" ...>` with `Setter TargetName="Bd" Property="IsActiveSurface" Value="True"` inside each selected `DataTrigger`.
  - 38×38 Play/Pause circle button: `<controls:GlassBorder x:Name="Bd" Variant="Primary" ...>` (with opacity hover/press triggers scoped to `IsScopeEnabled == False`).
  - `Lyrics` / `Agent` / `Focus` pane switcher buttons (both with-media and no-media layouts): `<controls:GlassBorder x:Name="Bd" Variant="Tab" ...>` with `IsActiveSurface="True"` when selected.
- `CaptureTabView.xaml`:
  - 3 Screenshot mode cards (`Region`, `Full Screen`, `Window`): `<controls:GlassBorder x:Name="Bd" Variant="Card" ...>`.
  - 2 Record source cards (`Full Screen`, `Region`): `<controls:GlassBorder x:Name="Bd" Variant="Card" ...>` with `IsActiveSurface="True"` when selected.
  - Red `Stop` and `Start recording` pills: `<controls:GlassBorder x:Name="Bd" Variant="Tinted" ...>`.
- `NotchWindow.xaml`:
  - `HeaderActivityChip`: `<controls:GlassBorder x:Name="ChipBd" Variant="Tinted" ...>`.
  - Leave collapsed slim bar 18×24 icon buttons untouched.

- [ ] **Step 4: Build to verify XAML & C# compile cleanly**

Run: `dotnet build src/FloatingIsland.App/FloatingIsland.App.csproj -c Debug`
Expected: `0 Warning(s), 0 Error(s)`.

- [ ] **Step 5: Commit**

```powershell
git add src/FloatingIsland.App/Theme/Styles.xaml src/FloatingIsland.App/Controls/ExpandingNavTabButton.cs src/FloatingIsland.App/Controls/SegmentedControl.cs src/FloatingIsland.App/Views/Tabs/NowTabView.xaml src/FloatingIsland.App/Views/Tabs/CaptureTabView.xaml src/FloatingIsland.App/Views/NotchWindow.xaml
git commit -m "feat(liquid-glass): wire GlassBorder across Island button styles and views"
```

---

### Task 4: Settings Toggle, Live `NotchWindow` Scope Wiring, Full Verification & Release Build

**Files:**
- Modify: `src/FloatingIsland.App/ViewModels/SettingsViewModel.cs`
- Modify: `src/FloatingIsland.App/Views/SettingsWindow.xaml`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml.cs`

**Interfaces:**
- Consumes: `AppSettings.LiquidGlassButtonsEnabled`, `LiquidGlassButtonStyleMath.ResolveScope`, `GlassButtonChrome.ApplyToWindow`.
- Produces: Live toggle in Settings (always visible under **Chất liệu đảo**) that immediately updates `NotchWindow`'s glass button scope on toggle, theme change, and OS High Contrast / Transparency change.

- [ ] **Step 1: Wire `SettingsViewModel.cs` and `SettingsWindow.xaml`**

- In `SettingsViewModel.cs`:
  - Add `[ObservableProperty] private bool _liquidGlassButtonsEnabled;`
  - Load `LiquidGlassButtonsEnabled = _settings.LiquidGlassButtonsEnabled;` in `LoadFromSettings()`.
  - Add `partial void OnLiquidGlassButtonsEnabledChanged(bool value) => ApplyVisualLive();`
  - Persist `_settings.LiquidGlassButtonsEnabled = LiquidGlassButtonsEnabled;` in `ApplyVisualLive()`.
  - Do **not** touch `LiquidGlassButtonsEnabled` in `ResetLiquidGlassDefaults()`.
- In `SettingsWindow.xaml`:
  - Immediately after the `Chất liệu đảo` `<StackPanel>` and its `<Separator Background="{DynamicResource HairlineBrush}" />`, add a `<Grid Margin="0,12">` row (outside the `IsLiquidGlassSelected`-only sub-card) followed by `<Separator Background="{DynamicResource HairlineBrush}" />`:
    - Title: `Nút bấm kính lỏng` (`TitleTextStyle`, `FontSize="12"`)
    - Caption: `Áp dụng hiệu ứng kính nổi, viền sáng và ánh loáng theo chuột cho các nút trên Đảo (dùng được ở mọi chất liệu).` (`CaptionTextStyle`, `TextWrapping="Wrap"`, `Margin="0,4,0,0"`)
    - `<controls:ModernToggleSwitch Grid.Column="1" AutomationProperties.Name="Nút bấm kính lỏng" VerticalAlignment="Center" IsChecked="{Binding LiquidGlassButtonsEnabled, Mode=TwoWay}" />`

- [ ] **Step 2: Wire `NotchWindow.xaml.cs`**

- Add `private void SyncLiquidGlassButtonScope()` computing:
  ```csharp
  var scope = LiquidGlassButtonStyleMath.ResolveScope(
      _settings.LiquidGlassButtonsEnabled,
      _settings.Theme,
      _isHighContrastActive,
      _isReduceTransparencyActive);
  GlassButtonChrome.ApplyToWindow(this, scope);
  ```
- Call `SyncLiquidGlassButtonScope()` in:
  1. `NotchWindow` constructor (right after initial visual setup)
  2. `RefreshSettings()`
  3. `SetLiquidGlassEnvironment(bool isHighContrast, bool reduceTransparency)` (unconditionally on any change or call)

- [ ] **Step 3: Run full build + incremental build + full test suite**

Run:
```powershell
dotnet build src/FloatingIsland.App/FloatingIsland.App.csproj -c Debug --no-incremental; dotnet build src/FloatingIsland.App/FloatingIsland.App.csproj -c Debug; dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj -v minimal
```
Expected: `0 Warning(s), 0 Error(s)` on both builds; all tests pass (`0 Failed`).

- [ ] **Step 4: Commit implementation**

```powershell
git add src/FloatingIsland.App/ViewModels/SettingsViewModel.cs src/FloatingIsland.App/Views/SettingsWindow.xaml src/FloatingIsland.App/Views/NotchWindow.xaml.cs
git commit -m "feat(liquid-glass): add independent Island glass buttons toggle and live scope sync"
```

- [ ] **Step 5: Build release artifacts (`Setup.exe` + Portable + `SHA256SUMS.txt`)**

Run (never killing any running `FloatingIsland.exe`):
```powershell
powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version 2.2.0
```
Expected: succeeds with `0 Warning(s), 0 Error(s)`, producing `publish\FloatingIsland-v2.2.0-Setup.exe`, `publish\FloatingIsland-v2.2.0-win-x64\FloatingIsland.exe`, and `publish\SHA256SUMS.txt`.
