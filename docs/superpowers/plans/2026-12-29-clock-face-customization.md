# Clock Face Customization ("Phông chữ & Màu") Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Deliver synchronized 8-style iOS 26 "Phông chữ & Màu" clock customization (`Thủy tinh` / `Khối`, 5-step static weights, custom color + shade slider, bespoke vector `Rails`) across `Pill 36`, `UltraThin 24`, and `SettingsWindow` Live Preview with near-zero idle RAM overhead.

**Architecture:** Approach A — pure optical catalog, contrast/shade math, settings normalization, and widest-sample formatting live in `FloatingIsland.Core`; a single lightweight WPF vector control `ClockFaceText` (`DrawingContext`, frozen `FormattedText.BuildGeometry` 4-layer glass, parametric `StreamGeometry` for `Rails`, per-digit fixed-width advance slots, single-slot bounded cache) and lazy per-folder `ClockFontRegistry` live in `FloatingIsland.App`; flat dark Settings controls live in `SettingsWindow.xaml` while `NowTabView.xaml` remains untouched.

**Tech Stack:** .NET 8 (`net8.0-windows10.0.19041.0`), WPF (`DrawingContext`, `FormattedText`, `StreamGeometry`), CommunityToolkit.Mvvm 8.3.2, xUnit (`FloatingIsland.Tests` using the STA thread helper pattern from `src/FloatingIsland.Tests/Theme/GlassButtonChromeWpfTests.cs`), PowerShell (`scripts/measure-footprint.ps1`, `scripts/build-release.ps1`).

**Spec:** `docs/superpowers/specs/2026-12-29-clock-face-customization-design.md`

## Global Constraints

- Applies ONLY to `PillClockHost` (`36px`), `UltraThinView` (`24px`), and `SettingsWindow` Live Preview (`36 | 24`); `NowTabView.xaml` expanded header stays untouched `Inter 15px`.
- 8 styles (4×2 grid): `Default` (`Inter`), `Rounded` (`Nunito`), `Stencil` (`Big Shoulders Stencil`), `Serif` (`Source Serif 4` 18pt Text cut, NOT `opsz 60`), `Slab` (`Roboto Slab`), `Rails` (original bespoke `StreamGeometry` `0–9`, `:`; meridiem in `Inter`), `Mono` (`JetBrains Mono`), `Condensed` (`Barlow Condensed`).
- Static `.ttf` weights only (no variable fonts); each font family MUST live in its own subfolder `src/FloatingIsland.App/Assets/Fonts/<Family>/` with lazy `FontFamily` resolution.
- Zero `DropShadowEffect`, `BitmapCache`, or `RenderTargetBitmap` on clock text; single-slot bounded cache per `ClockFaceText` instance with frozen `Geometry`/`Brush`/`Pen`.
- Vietnamese UI labels: `Phông chữ & Màu`, `Thủy tinh` (`Glass`), `Khối` (`Solid`), `Bình thường (36)`, `Siêu mỏng (24)`.
- Contrast floors (render-time only, NEVER mutating persisted `AppSettings.ClockColorHex`): `>= 4.5:1` on `Obsidian` (`#0C0C0F`), `MidnightGlass` (`#181A24`), `AdaptiveTint` (`#181A24`); `>= 3.0:1` on `LiquidGlass` worst-case `#6B6B6B` (with `~34–40%` grounding edge and `+10–15%` glass body opacity boost).
- `ClockColorShade` `0.0..1.0` default `0.75` (neutral baseline); `Khối` always stays 100% opaque; `Thủy tinh` adjusts both tint and `±15%` body opacity.
- `SettingsWindow` stays 100% flat dark (no `GlassBorder`, no WinForms `ColorDialog`).
- Release build `0 warning`; existing + new tests pass; never kill a running `FloatingIsland.exe`; package final release via `scripts/build-release.ps1` (current `<Version>` in `FloatingIsland.App.csproj` is `2.4.0`).

## Review Focus

1. **12-hour culture meridiem suffixes (`"SA"`/`"CH"` on `vi-VN`, `"AM"`/`"PM"` on `en-US`)** in `Rails` rendering and locked pill width calculation — pinned in Tasks 1, 3, and 4.
2. **Corrupt or legacy `settings.json` inputs** (`ClockColorHex = "bad"`, `ClockColorShade = NaN / -1 / 9`, invalid enum `999`, missing new keys) normalizing cleanly without throwing or mutating valid user hex during render-time contrast clamping — pinned in Task 1.
3. **Non-`tnum` display fonts (`Big Shoulders Stencil`)** ticking from narrow `"11:11"` to wide `"08:08"` (and `"11:11:11"` → `"08:08:08"`): zero outer pill width delta AND constant per-digit X advance — pinned in Tasks 4 and 5.
4. **WPF `Assets/Fonts/` directory-scan RAM regression & static `.ttf` weight collapse**: zero loose `.ttf` in root `Assets/Fonts/`, lazy loading loads only 1 family on `Default`, and all 5 static weights per non-`Rails` font produce distinct rendered metrics/outlines — pinned in Task 2.
5. **Bounded cache & system accessibility fallbacks**: 120+ minute/second ticks keep `ClockFaceText` cache at 1 slot; `HighContrast` forces `Khối` + `SystemColors.WindowTextBrush`; `ReduceTransparency` degrades `Thủy tinh` to `>= 92%` frosted solid — pinned in Task 4.

---

### Task 1: Core Clock Face Models, Catalog, Math & Settings Persistence (`FloatingIsland.Core`)

**Files:**
- Create: `src/FloatingIsland.Core/Theme/ClockFaceModels.cs`
- Create: `src/FloatingIsland.Core/Theme/ClockFaceCatalog.cs`
- Create: `src/FloatingIsland.Core/Theme/ClockFaceMath.cs`
- Modify: `src/FloatingIsland.Core/Config/AppSettings.cs`
- Modify: `src/FloatingIsland.Core/Config/SettingsStore.cs`
- Modify: `src/FloatingIsland.Core/UI/SettingsSearchIndex.cs`
- Test: `src/FloatingIsland.Tests/Theme/ClockFaceCatalogTests.cs`
- Test: `src/FloatingIsland.Tests/Theme/ClockFaceMathTests.cs`
- Test: `src/FloatingIsland.Tests/Config/ClockFaceSettingsTests.cs`

**Interfaces:**
- Consumes: `FloatingIsland.Core.Config.IslandTheme`, `FloatingIsland.Core.Config.AppSettings`, `FloatingIsland.Core.Theme.ArgbColor`.
- Produces:
  - `enum ClockFaceStyle { Default, Rounded, Stencil, Serif, Slab, Rails, Mono, Condensed }`
  - `enum ClockFaceMaterial { Solid, Glass }`
  - `enum ClockFaceSurfaceKind { Pill36, UltraThin24, Preview36, Preview24, Swatch12 }`
  - `record ClockFaceStyleSpec(ClockFaceStyle Style, string DisplayName, string NarratorNameVi, string? FontFolder, string? PackFontUri, bool UsesVectorRails, bool UsesInterDateFallback, bool HasNativeTabularDigits, double Pill36FontSize, double UltraThin24FontSize, int[] StaticWeights, int DefaultWeightStep, int UltraThin24MinWeightStep, string LicenseName)`
  - `record ClockFacePresetColor(string NameVi, string Hex)`
  - `record ClockFaceGlassLayerSpec(double GroundingAlpha, double GroundingOffsetY, double BodyOpacityTop, double BodyOpacityBottom, bool DrawInnerHighlight, double InnerHighlightAlpha, double RimThickness, double RimTopLeftAlpha, double RimMidAlpha, double RimBottomRightAlpha)`
  - `record ClockFaceResolvedAppearance(ClockFaceStyleSpec Spec, ClockFaceSurfaceKind Surface, double FontSize, int EffectiveWeight, ClockFaceMaterial EffectiveMaterial, ArgbColor SolidColor, ArgbColor GlassTintColor, bool WasContrastClamped, bool UsesHighContrastSystemBrush, ClockFaceGlassLayerSpec? GlassSpec)`
  - `ClockFaceCatalog.Styles` (`IReadOnlyList<ClockFaceStyleSpec>`, 8 entries), `ClockFaceCatalog.PresetColors` (`IReadOnlyList<ClockFacePresetColor>`, 8 entries: `#FFFFFF`, `#7DD3FC`, `#93C5FD`, `#D8B4FE`, `#F0ABFC`, `#FDA4AF`, `#FCD34D`, `#6EE7B7`), `ClockFaceCatalog.Get(ClockFaceStyle)`.
  - `ClockFaceMath.ResolveWeight(ClockFaceStyle style, int weightStep, ClockFaceSurfaceKind surface) -> int`
  - `ClockFaceMath.TryParseHexColor(string? hex, out ArgbColor color) -> bool`
  - `ClockFaceMath.ComputeContrastRatio(ArgbColor fg, ArgbColor bg) -> double`
  - `ClockFaceMath.ResolveEffectiveColor(string colorHex, double shade, ClockFaceMaterial material, IslandTheme theme, out bool wasClamped) -> ArgbColor`
  - `ClockFaceMath.ResolveAppearance(ClockFaceStyle style, int weightStep, ClockFaceSurfaceKind surface, string colorHex, double shade, ClockFaceMaterial material, IslandTheme theme, bool isHighContrast, bool reduceTransparency) -> ClockFaceResolvedAppearance`
  - `ClockFaceMath.BuildWidestTimeSample(bool use24Hour, bool showSeconds, CultureInfo culture) -> string`
  - `ClockFaceSettingsClamp.Normalize(AppSettings settings)`
  - `AppSettings` properties: `ClockStyle` (`Default`), `ClockWeightStep` (`0`), `ClockColorHex` (`"#FFFFFF"`), `ClockColorShade` (`0.75`), `ClockMaterial` (`Solid`).

- [ ] **Step 1: Write failing tests**
  - `ClockFaceCatalogTests`:
    - `Styles_ContainsEightOrderedStylesWithExactSpecValues()` — asserts order, `DisplayName`, `Pill36FontSize`/`UltraThin24FontSize` (`17/12.5`, `18/13`, `20/15`, `19/13.5`, `17/12.5`, `18.5/13.5`, `16.5/12`, `20/14.5`), 5 weights per non-`Rails` style, `UsesInterDateFallback == true` for `Stencil` and `Rails`, `UsesVectorRails == true` only for `Rails`, every non-null `PackFontUri` matches `pack://application:,,,/Assets/Fonts/<Folder>/#` (no root `Assets/Fonts/#`).
    - `PresetColors_StartsWithWhiteAndHasEightEntries()` — asserts exact 8 hex values from spec §6.3.
  - `ClockFaceMathTests`:
    - `ResolveWeight_EnforcesUltraThin24FloorForStep1Only()` — `Inter` step 1 → `400` on `UltraThin24` / `300` on `Pill36`; step 0 → `600`; `Rounded` step 0 → `700`, step 1 on `UltraThin24` → `600`; `Rails` always `400`.
    - `ResolveEffectiveColor_Shade075IsExactNeutralBaselineInSolid()` — every preset hex at `shade = 0.75` on `Obsidian` returns exact hex with `A == 255` and `wasClamped == false`.
    - `ResolveEffectiveColor_SolidAlwaysOpaqueAcrossAllShades()` — `shade` in `{0.0, 0.25, 0.5, 0.75, 1.0}` returns `A == 255`.
    - `ResolveEffectiveColor_DarkThemesEnforceAtLeast45To1()` — `#101018` and `#2A0A3D` on `Obsidian`, `MidnightGlass`, `AdaptiveTint` return `wasClamped == true` and `ComputeContrastRatio >= 4.5`.
    - `ResolveEffectiveColor_LiquidGlassEnforcesAtLeast3To1AndBoostsGlassBacking()` — dark/mid colors on `LiquidGlass` (`#6B6B6B`) return `ComputeContrastRatio >= 3.0`; `ResolveAppearance` in `Glass` on `LiquidGlass` sets `GroundingAlpha` in `[0.34, 0.40]` and `BodyOpacityTop` higher than on `Obsidian` by `[0.10, 0.15]`.
    - `ResolveAppearance_DoesNotBreakGlassOpacityDeltaForShade()` — moving `shade` from `0.0 → 1.0` strictly increases `GlassSpec.BodyOpacityTop` on `Pill36` and `Preview36`.
    - `ResolveAppearance_HighContrastAndReduceTransparencyFallbacks()` — `isHighContrast == true` sets `EffectiveMaterial == Solid` and `UsesHighContrastSystemBrush == true`; `reduceTransparency == true` with `Glass` keeps `BodyOpacityTop >= 0.92` and `BodyOpacityBottom >= 0.92`.
    - `BuildWidestTimeSample_Covers24hAnd12hCultures()` — `24h` → `"88:88"` / `"88:88:88"`; `en-US` `12h` → `"88:88 PM"` (or widest of AM/PM) / `"88:88:88 PM"`; `vi-VN` `12h` → `"88:88 CH"` (or widest of SA/CH).
  - `ClockFaceSettingsTests`:
    - `SettingsStore_RoundTripsClockFaceProperties()` — saves and reloads non-default values.
    - `SettingsStore_LegacyJsonWithoutClockFields_UsesDefaults()` — deserializes `{}` and asserts `Default`, `0`, `"#FFFFFF"`, `0.75`, `Solid`.
    - `ClockFaceSettingsClamp_NormalizesCorruptValues()` — `ClockColorHex = "bad"`, `ClockColorShade = double.NaN / -1 / 9`, `ClockWeightStep = -5 / 99`, `(ClockFaceStyle)999`, `(ClockFaceMaterial)999` normalize safely without throwing.
    - `SettingsSearchIndex_FindsClockFaceKeywords()` — queries `"phông chữ"`, `"thủy tinh"`, `"rails"`, `"giấy phép phông chữ"` return hits in `MediaClock` / `About`.

- [ ] **Step 2: Run tests to verify failure**
  - Run: `dotnet test src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter "FullyQualifiedName~ClockFace"`
  - Expected: build fails (types/properties missing).

- [ ] **Step 3: Implement models, catalog, math, settings & search entries**
  - Implement `ClockFaceModels.cs`, `ClockFaceCatalog.cs` (exact spec §5.1 values + Vietnamese Narrator names), `ClockFaceMath.cs` (WCAG relative luminance formula, HSV/HSL lightness clamping preserving hue, optical glass layer specs for `Preview`/`Pill36`/`UltraThin24`, `ClockFaceSettingsClamp.Normalize`).
  - Add the 5 properties to `AppSettings.cs`; invoke `ClockFaceSettingsClamp.Normalize(settings)` in `SettingsStore.Load` and `SettingsStore.Save`.
  - Add `media.clock.face`, `media.clock.material`, and `about.licenses` entries in `SettingsSearchIndex.cs`.

- [ ] **Step 4: Run tests to verify pass**
  - Run: `dotnet test src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter "FullyQualifiedName~ClockFace"`
  - Expected: PASS (0 failures).

- [ ] **Step 5: Commit**
  - `git add src/FloatingIsland.Core/Theme/ClockFace*.cs src/FloatingIsland.Core/Config/AppSettings.cs src/FloatingIsland.Core/Config/SettingsStore.cs src/FloatingIsland.Core/UI/SettingsSearchIndex.cs src/FloatingIsland.Tests/Theme/ClockFace*.cs src/FloatingIsland.Tests/Config/ClockFaceSettingsTests.cs`
  - `git commit -m "feat(core): add clock face catalog, optical math, and settings persistence"`

---

### Task 2: Per-Family Font Assets, Licenses & Lazy `ClockFontRegistry` (`FloatingIsland.App`)

**Files:**
- Move: `src/FloatingIsland.App/Assets/Fonts/Inter-{Regular,Medium,SemiBold,Bold}.ttf` → `src/FloatingIsland.App/Assets/Fonts/Inter/`
- Create: static `.ttf` weights + `OFL.txt` / `LICENSE-APACHE.txt` in:
  - `src/FloatingIsland.App/Assets/Fonts/Inter/` (add `Inter-Light.ttf` `300` + `OFL.txt`)
  - `src/FloatingIsland.App/Assets/Fonts/Nunito/` (`400, 600, 700, 800, 900` + `OFL.txt`)
  - `src/FloatingIsland.App/Assets/Fonts/BigShouldersStencil/` (`400, 500, 600, 700, 800` + `OFL.txt`)
  - `src/FloatingIsland.App/Assets/Fonts/SourceSerif4/` (`SourceSerif4_18pt` `400, 500, 600, 700, 800` + `OFL.txt`)
  - `src/FloatingIsland.App/Assets/Fonts/RobotoSlab/` (`400, 500, 600, 700, 800` + `LICENSE-APACHE.txt`)
  - `src/FloatingIsland.App/Assets/Fonts/JetBrainsMono/` (`300, 400, 500, 600, 700` + `OFL.txt`)
  - `src/FloatingIsland.App/Assets/Fonts/BarlowCondensed/` (`400, 500, 600, 700, 800` + `OFL.txt`)
- Modify: `src/FloatingIsland.App/FloatingIsland.App.csproj`
- Modify: `src/FloatingIsland.App/Theme/DesignTokens.xaml:5`
- Modify: `src/FloatingIsland.App/Controls/PillWidthMeasurer.cs:10`
- Modify: `THIRD_PARTY_NOTICES.md`
- Create: `src/FloatingIsland.App/Services/ClockFontRegistry.cs`
- Test: `src/FloatingIsland.Tests/Theme/ClockFontRegistryWpfTests.cs`

**Interfaces:**
- Consumes: `ClockFaceCatalog`, `ClockFaceStyle`.
- Produces:
  - `ClockFontRegistry.GetFontFamily(ClockFaceStyle style) -> FontFamily` (lazy dictionary cached per family; `Rails` returns `Inter`)
  - `ClockFontRegistry.GetDateFontFamily(ClockFaceStyle style) -> FontFamily` (`Stencil`/`Rails` return `Inter`, others return matching family)
  - `internal int ClockFontRegistry.LoadedFamilyCount { get; }` (for test verification)
  - `internal void ClockFontRegistry.ResetCacheForTests()`

- [ ] **Step 1: Acquire official static `.ttf` files and license texts from Google Fonts / upstream repos**
  - Verify `SourceSerif4` uses the **18pt Text** optical cut (NOT `opsz 60` / Display), and every `.ttf` is a static weight (no `wght` variable font).
  - Verify zero loose `.ttf` files remain directly in `src/FloatingIsland.App/Assets/Fonts/`.
  - Record exact copyright lines and license type (`OFL 1.1` / `Apache 2.0`) for all 7 families in `THIRD_PARTY_NOTICES.md`.

- [ ] **Step 2: Update `.csproj`, `DesignTokens.xaml`, and `PillWidthMeasurer.cs`**
  - In `FloatingIsland.App.csproj`: replace `<Resource Include="Assets\Fonts\*.ttf" />` with `<Resource Include="Assets\Fonts\**\*.ttf" />` and `<Content Include="Assets\Fonts\**\*.txt" CopyToOutputDirectory="PreserveNewest" />` (ensuring license files are present in both repo and published output next to `FloatingIsland.exe`).
  - Update `AppFontFamily` in `DesignTokens.xaml:5` and `InterFamily` in `PillWidthMeasurer.cs:10` to `pack://application:,,,/Assets/Fonts/Inter/#Inter, Segoe UI Variable Display, Segoe UI`.

- [ ] **Step 3: Write failing `ClockFontRegistryWpfTests`** (using STA helper)
  - `RootFontsDirectory_HasNoLooseTtfFiles()` — checks `Assets/Fonts/*.ttf` is empty.
  - `Registry_LazyLoadsOnlyRequestedFamily()` — calls `ResetCacheForTests()`, requests `Default`, asserts `LoadedFamilyCount == 1`; requests `Rails`, asserts `LoadedFamilyCount == 1` (reuses `Inter`); requests `Serif`, asserts `LoadedFamilyCount == 2`.
  - `AllSevenFamilies_ResolveFiveDistinctStaticWeights()` — for each non-`Rails` style, builds `FormattedText("1280")` across all 5 `StaticWeights` and asserts at least 5 distinct geometry bounds/ink-area signatures (catches WPF weight collapsing or missing static file).
  - `AllSevenFontFolders_ContainLicenseFile()` — asserts `OFL.txt` or `LICENSE-APACHE.txt` exists and is non-empty inside each folder.

- [ ] **Step 4: Run test to verify failure**
  - Run: `dotnet test src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter "FullyQualifiedName~ClockFontRegistry"`
  - Expected: build fails (`ClockFontRegistry` not defined).

- [ ] **Step 5: Implement `ClockFontRegistry.cs`**
  - Thread-safe lazy cache (`Dictionary<string, FontFamily>` keyed by `spec.FontFolder ?? "Inter"`) with `Default`/`Rails` sharing the `"Inter"` key; verify exact WPF `#FamilyName` inside each `.ttf` matches `ClockFaceCatalog.PackFontUri`.

- [ ] **Step 6: Run tests to verify pass**
  - Run: `dotnet test src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter "FullyQualifiedName~ClockFontRegistry"`
  - Expected: PASS (all 7 families, 35 static weights distinct, 7 license files present).

- [ ] **Step 7: Commit**
  - `git add src/FloatingIsland.App/Assets/Fonts src/FloatingIsland.App/FloatingIsland.App.csproj src/FloatingIsland.App/Theme/DesignTokens.xaml src/FloatingIsland.App/Controls/PillWidthMeasurer.cs src/FloatingIsland.App/Services/ClockFontRegistry.cs THIRD_PARTY_NOTICES.md src/FloatingIsland.Tests/Theme/ClockFontRegistryWpfTests.cs`
  - `git commit -m "feat(app): isolate static Google Font families with licenses and lazy registry"`

---

### Task 3: Bespoke Parametric Vector `Rails` Glyph Builder (`FloatingIsland.App`)

**Files:**
- Create: `src/FloatingIsland.App/Controls/ClockRailsGlyphBuilder.cs`
- Test: `src/FloatingIsland.Tests/Theme/ClockRailsGlyphBuilderWpfTests.cs`

**Interfaces:**
- Consumes: `ClockFaceSurfaceKind`.
- Produces:
  - `readonly record struct RailsTimeBuildResult(Geometry NumericGeometry, double NumericWidth, double Height, double DigitCellWidth, string TrailingMeridiem)`
  - `ClockRailsGlyphBuilder.BuildTimeGeometry(string text, double fontSize, ClockFaceSurfaceKind surface, double pixelsPerDip) -> RailsTimeBuildResult`
  - `ClockRailsGlyphBuilder.MeasureNumericWidth(string text, double fontSize, ClockFaceSurfaceKind surface) -> double`
  - `ClockRailsGlyphBuilder.SplitNumericAndMeridiem(string text) -> (string Numeric, string Meridiem)`

- [ ] **Step 1: Write failing `ClockRailsGlyphBuilderWpfTests`**
  - `BuildTimeGeometry_ProducesFrozenNonEmptyGeometryForAllDigitsAndColon()` — tests `"0123456789:"` on both `Pill36` and `UltraThin24`, asserts `!result.NumericGeometry.IsEmpty()` and `result.NumericGeometry.IsFrozen`.
  - `BuildTimeGeometry_EnforcesIdenticalWidthForNarrowAndWideDigits()` — asserts `NumericWidth("11:11") == NumericWidth("08:08")` and `NumericWidth("11:11:11") == NumericWidth("08:08:08")` on both `Pill36` and `UltraThin24`.
  - `SplitNumericAndMeridiem_HandlesVietnameseAndEnglish12h()` — `"08:30 CH"` → `("08:30", "CH")`, `"12:00:59 AM"` → `("12:00:59", "AM")`, `"23:59"` → `("23:59", "")`.
  - `UltraThin24_UsesWideGapTwoRailModeDistinctFromPill36()` — asserts geometry bounds/outline differs between `Pill36` (`MultiRail`) and `UltraThin24` (`TwoRail` wide-gap with `>= 1.2px` inner gap at 96 DPI).

- [ ] **Step 2: Run tests to verify failure**
  - Run: `dotnet test src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter "FullyQualifiedName~ClockRailsGlyphBuilder"`
  - Expected: build fails.

- [ ] **Step 3: Implement `ClockRailsGlyphBuilder.cs`**
  - Define original geometric skeleton strokes for digits `'0'..'9'` in normalized `100×140` em-box (open-cap architectural parallel rail tracks; zero copied Apple glyph paths) and concentric dual-ring `:` glyph.
  - Pre-build and `.Freeze()` unit-scale `StreamGeometry` per glyph lazily once for each optical mode (`MultiRail` for `Pill36`/`Preview36`/`Swatch12`; `TwoRail` wide-gap for `UltraThin24`/`Preview24`, enforcing gap `>= 1.2 DIP` at 96 DPI).
  - Compose requested time string with fixed digit cell advance (`0.68 * em` + tracking) and narrow colon cell (`0.30 * em`), snapping key offsets via `pixelsPerDip` and freezing the returned `GeometryGroup`.

- [ ] **Step 4: Run tests to verify pass**
  - Run: `dotnet test src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter "FullyQualifiedName~ClockRailsGlyphBuilder"`
  - Expected: PASS.

- [ ] **Step 5: Commit**
  - `git add src/FloatingIsland.App/Controls/ClockRailsGlyphBuilder.cs src/FloatingIsland.Tests/Theme/ClockRailsGlyphBuilderWpfTests.cs`
  - `git commit -m "feat(app): add bespoke vector Rails glyph builder with 24px optical mode"`

---

### Task 4: Unified Vector `ClockFaceText` Control & `ClockFaceMeasurer` (`FloatingIsland.App`)

**Files:**
- Create: `src/FloatingIsland.App/Controls/ClockFaceMeasurer.cs`
- Create: `src/FloatingIsland.App/Controls/ClockFaceText.cs`
- Test: `src/FloatingIsland.Tests/Theme/ClockFaceTextWpfTests.cs`

**Interfaces:**
- Consumes: `ClockFaceCatalog`, `ClockFaceMath`, `ClockFontRegistry`, `ClockRailsGlyphBuilder`.
- Produces:
  - `ClockFaceMeasurer.MeasureLockedClockWidth(bool use24Hour, bool showSeconds, CultureInfo culture, ClockFaceStyle style, int weightStep, ClockFaceSurfaceKind surface, double pixelsPerDip) -> double`
  - `ClockFaceText : FrameworkElement` with DependencyProperties:
    - `Text` (`string`, default `"12:00"`)
    - `ClockStyle` (`ClockFaceStyle`, default `Default`)
    - `WeightStep` (`int`, default `0`)
    - `SurfaceKind` (`ClockFaceSurfaceKind`, default `Pill36`)
    - `ColorHex` (`string`, default `"#FFFFFF"`)
    - `ColorShade` (`double`, default `0.75`)
    - `Material` (`ClockFaceMaterial`, default `Solid`)
    - `IslandTheme` (`IslandTheme`, default `Obsidian`)
    - `IsHighContrast` (`bool`, default `false`)
    - `ReduceTransparency` (`bool`, default `false`)
  - Internal test hooks: `CacheEntryCount`, `LastResolvedAppearance`, `LastRenderedWidth`, `LastDigitXOffsets` (`IReadOnlyList<double>`).

- [ ] **Step 1: Write failing `ClockFaceTextWpfTests`**
  - `AllEightStyles_RenderSolidAndGlassOnPill36AndUltraThin24WithoutError()` — calls `Measure`, `Arrange`, and `RenderOpen()` into a `DrawingVisual` for all `8 × 2 × 2 = 32` combinations; asserts positive `DesiredSize.Width` and `DesiredSize.Height` and `Effect == null && CacheMode == null`.
  - `NonTabularFonts_LockDigitAdvanceAndOuterWidth()` — measures and renders `"11:11"` vs `"08:08"` (and `"11:11:11"` vs `"08:08:08"`) on `Stencil` and `Rails`; asserts identical `LastRenderedWidth` and identical `LastDigitXOffsets`.
  - `Cache_RemainsSingleSlotAcross120MinuteTicks()` — updates `Text` through 120 distinct times (`"00:00"`..`"01:59"`), renders each, asserts `CacheEntryCount == 1`.
  - `AccessibilityFallbacks_HighContrastAndReduceTransparency()` — asserts `HighContrast` forces `Solid` + `SystemColors.WindowTextBrush`; `ReduceTransparency` on `Glass` produces `BodyOpacityTop >= 0.92`.
  - `RailsWith12HourVietnameseMeridiem_RendersNumericVectorPlusInterSuffix()` — renders `"08:30 CH"` on `Rails` `Pill36` and `UltraThin24` with non-zero width wider than `"08:30"`.
  - `ClockFaceMeasurer_LockedWidthIsAtLeastAsWideAsLiveTime()` — asserts `MeasureLockedClockWidth` `>=` measured width for `"08:08"` and `"11:11"` across all 8 styles.

- [ ] **Step 2: Run tests to verify failure**
  - Run: `dotnet test src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter "FullyQualifiedName~ClockFaceText"`
  - Expected: build fails.

- [ ] **Step 3: Implement `ClockFaceMeasurer.cs` and `ClockFaceText.cs`**
  - `ClockFaceText` maintains a single cached build record (`CacheKey`, frozen `Geometry`, frozen `Brush`/`Pen` set, `LastDigitXOffsets`, `TotalWidth`) overwritten whenever key inputs change; zero `DropShadowEffect`, zero `BitmapCache`, zero `RenderTargetBitmap`.
  - For non-`Rails` fonts lacking native `tnum` (detected by comparing measured `'1'` vs `'8'` advance or `!spec.HasNativeTabularDigits`), build per-digit centered geometry cells of width `maxDigitAdvance` and fixed colon cell width.
  - `Thủy tinh` (`Glass`) renders the 4-layer stack from spec §6.1: (1) grounding offset `(0, +0.75px)` dark brush, (2) diagonal translucent tinted `LinearGradientBrush`, (3) clipped `(0, +0.6px)` white inner highlight (skipped on `UltraThin24`/`Preview24`), (4) directional Fresnel bevel `Pen` (top-left bright → mid dim → bottom-right catchlight).
  - For `Rails`, append compact `Inter` trailing meridiem (`"AM"`, `"PM"`, `"SA"`, `"CH"`) using the same resolved material/brush.
  - `ClockFaceMeasurer` computes locked width using `ClockFaceMath.BuildWidestTimeSample` with identical digit-cell math so `NotchWindow` and `ClockFaceText` never disagree.

- [ ] **Step 4: Run tests to verify pass**
  - Run: `dotnet test src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter "FullyQualifiedName~ClockFaceText"`
  - Expected: PASS.

- [ ] **Step 5: Commit**
  - `git add src/FloatingIsland.App/Controls/ClockFaceMeasurer.cs src/FloatingIsland.App/Controls/ClockFaceText.cs src/FloatingIsland.Tests/Theme/ClockFaceTextWpfTests.cs`
  - `git commit -m "feat(app): add unified vector ClockFaceText control and ClockFaceMeasurer"`

---

### Task 5: `NotchWindow` Integration (`Pill 36` & `UltraThin 24`)

**Files:**
- Modify: `src/FloatingIsland.App/ViewModels/NotchViewModel.cs`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml` (around lines 777–794 and 1598–1632 only; **do NOT modify `NowTabView.xaml`**)
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml.cs` (around lines 1416, 2149, 2624, and theme environment sync)
- Test: `src/FloatingIsland.Tests/Notch/ClockPillWidthStabilityTests.cs`

**Interfaces:**
- Consumes: `ClockFaceText`, `ClockFaceMeasurer`, `ClockFontRegistry`, `IslandThemeService.IsHighContrastActive` / `IsReduceTransparencyActive` / `EnvironmentStateChanged`.
- Produces:
  - `NotchViewModel` observable properties: `ClockStyle`, `ClockWeightStep`, `ClockColorHex`, `ClockColorShade`, `ClockMaterial`, `ActiveIslandTheme`, `IsHighContrastActive`, `IsReduceTransparencyActive`, `ClockDateFontFamily` (`FontFamily`), `ClockDateBrush` (`Brush`).
  - `NotchViewModel.SyncAccessibilityState(bool isHighContrast, bool reduceTransparency)`.
  - Updated pill ceilings in `NotchWindow.xaml.cs`: `FullPill` clock-only `132..196`, `FullPill` clock+date `196..284`, `UltraThinStrip` `96..160`.

- [ ] **Step 1: Write failing `ClockPillWidthStabilityTests`**
  - `ComputeLockedClockPillWidths_AreInvariantAcrossMinuteAndSecondTicks()` — asserts `FullPill` (with/without date) and `UltraThinStrip` widths are identical for `"11:11"`, `"08:08"`, `"23:59"` (and seconds variants) across all 8 styles.
  - `ComputeLockedClockPillWidths_RespectSpecCeilings()` — asserts clock-only `<= 196`, clock+date `<= 284`, `UltraThinStrip` `<= 160` at 100% DPI (before trailing mic/inline indicators).
  - `NotchViewModel_SyncVisualSettings_PropagatesClockFaceAndDateFallback()` — verifies `Stencil`/`Rails` set `ClockDateFontFamily` to `Inter` and propagate all 5 clock settings.

- [ ] **Step 2: Run tests to verify failure**
  - Run: `dotnet test src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter "FullyQualifiedName~ClockPillWidthStability"`
  - Expected: build fails.

- [ ] **Step 3: Update `NotchViewModel.cs`, `NotchWindow.xaml`, and `NotchWindow.xaml.cs`**
  - Wire new observable properties and `SyncVisualSettings()` / `SyncAccessibilityState(...)` in `NotchViewModel.cs`.
  - Replace clock `TextBlock` in `UltraThinView` (`NotchWindow.xaml` ~777) and `PillClockHost` (`NotchWindow.xaml` ~1626) with `controls:ClockFaceText` bound to all properties (`SurfaceKind="UltraThin24"` / `"Pill36"`); bind date `TextBlock` in `PillClockHost` to `ClockDateFontFamily` and `ClockDateBrush`.
  - Update `NotchWindow.xaml.cs` to call `ClockFaceMeasurer.MeasureLockedClockWidth(...)` with ceilings `196`/`284`/`160`, react to clock property changes in `OnViewModelPropertyChanged`, and subscribe to `IslandThemeService.EnvironmentStateChanged` (unsubscribe on window close).
  - Extract a small `internal static` width helper on `NotchWindow` (or `PillLayoutMath`) so tests verify exact `NotchWindow` calculation directly.

- [ ] **Step 4: Run tests to verify pass**
  - Run: `dotnet test src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter "FullyQualifiedName~ClockPillWidthStability|FullyQualifiedName~Notch"`
  - Expected: PASS (all existing notch tests remain green).

- [ ] **Step 5: Commit**
  - `git add src/FloatingIsland.App/ViewModels/NotchViewModel.cs src/FloatingIsland.App/Views/NotchWindow.xaml src/FloatingIsland.App/Views/NotchWindow.xaml.cs src/FloatingIsland.Tests/Notch/ClockPillWidthStabilityTests.cs`
  - `git commit -m "feat(notch): wire synchronized ClockFaceText into Pill 36 and UltraThin 24"`

---

### Task 6: Settings UI `"Phông chữ & Màu"` & `"Giấy phép mã nguồn mở & Phông chữ"`

**Files:**
- Create: `src/FloatingIsland.App/Controls/TaperedWeightSlider.cs`
- Create: `src/FloatingIsland.App/Controls/ClockColorPickerPopover.xaml`
- Create: `src/FloatingIsland.App/Controls/ClockColorPickerPopover.xaml.cs`
- Modify: `src/FloatingIsland.App/ViewModels/SettingsViewModel.cs`
- Modify: `src/FloatingIsland.App/Views/SettingsWindow.xaml` (sections *Nhạc & Đồng hồ → Đồng hồ* and *Giới thiệu & Cập nhật*)
- Modify: `src/FloatingIsland.App/Views/SettingsWindow.xaml.cs`
- Test: `src/FloatingIsland.Tests/UI/ClockSettingsViewModelTests.cs`

**Interfaces:**
- Consumes: `ClockFaceCatalog`, `ClockFaceMath`, `ClockFaceText`, `ClockFontRegistry`, `SegmentedControl`, `ModernToggleSwitch`, `SettingsStore`.
- Produces:
  - `TaperedWeightSlider : Slider` (flat dark 5-step discrete `1..5` slider with thin→thick wedge track, `A` thin ↔ `A` bold endpoints, `AutomationProperties.Name="Độ đậm chữ đồng hồ"`).
  - `ClockColorPickerPopover : UserControl` (flat dark WPF `Popup` with 2D Saturation/Brightness canvas, Hue slider, `#HEX` input with validation, `"Đã tự tăng độ sáng để dễ đọc"` warning line bound to `IsColorContrastClamped` DP fed by VM's `IsClockColorContrastClamped`, Reset-to-white button, `Escape` close, full keyboard tabbing).
  - `SettingsViewModel` members: `ClockStyleOptions` (8 tile items with `Style`, `DisplayName`, `NarratorNameVi`, `IsSelected`), `ClockPresetColorOptions` (8 preset items), `ClockMaterialOptions` (`Thủy tinh` / `Khối`), `ClockPreviewSurfaceOptions` (`Bình thường (36)` / `Siêu mỏng (24)`), `SelectedClockStyle`, `ClockWeightStep`, `ClockWeightSliderValue` (`1..5`), `IsClockWeightSliderEnabled`, `ClockColorHex`, `ClockColorShade`, `SelectedClockMaterial`, `SelectedClockPreviewSurface`, `IsClockColorContrastClamped`, `ClockPreviewDateFontFamily`, `SelectClockStyleCommand`, `SelectClockPresetColorCommand`, `ResetClockColorCommand`, `FontLicensesSummary`.

- [ ] **Step 1: Write failing `ClockSettingsViewModelTests`**
  - `SelectClockStyle_ResetsWeightStepToZeroAndPersists()` — drag weight step to `2`, switch from `Default` to `Rounded`, asserts `ClockWeightStep == 0`, slider displays `Rounded` default step (`3` → `700` in `400/600/700/800/900`), and saved `AppSettings` has `ClockStyle = Rounded`, `ClockWeightStep = 0`.
  - `SelectRails_DisablesWeightSlider()` — asserts `IsClockWeightSliderEnabled == false` on `Rails` and `true` on all other 7 styles.
  - `ColorShadeAndMaterial_UpdateAndPersist()` — updates `ClockColorHex`, `ClockColorShade`, `SelectedClockMaterial = Glass`, asserts saved `AppSettings` matches.
  - `IsClockColorContrastClamped_TracksActiveIslandTheme()` — sets dark `#101018`, asserts `IsClockColorContrastClamped == true` on both `Obsidian` and `LiquidGlass`; sets `#7DD3FC` (Cyan), asserts `false` on `Obsidian` and `false` on `LiquidGlass` (`>= 3.0:1`), and `ClockColorHex` remains unmodified.

- [ ] **Step 2: Run tests to verify failure**
  - Run: `dotnet test src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter "FullyQualifiedName~ClockSettingsViewModel"`
  - Expected: build fails.

- [ ] **Step 3: Implement `TaperedWeightSlider`, `ClockColorPickerPopover`, `SettingsViewModel`, and `SettingsWindow` UI**
  - Keep `SettingsWindow` 100% flat dark (no `GlassBorder`).
  - `Nhạc & Đồng hồ` → `Đồng hồ` card order (matching spec §8.1):
    1. Live Preview frame showing real-time clock (+ date when `ShowClockDateOnPill` is on) + `Bình thường (36) | Siêu mỏng (24)` `SegmentedControl`.
    2. 4×2 grid of `"12"` tiles (`ClockFaceText` `SurfaceKind="Swatch12"` using each style's default weight + active color/material); selected tile has `#383844` (`NavActiveBgBrush`) rounded capsule + `HairlineBrush` rim, unselected flat; full keyboard navigation (Tab / arrow keys / Enter / Space) + `AutomationProperties.Name`.
    3. `TaperedWeightSlider` + muted caption `"Rails dùng độ dày cố định"` when `Rails` selected.
    4. 8 preset circular color swatches (selected has crisp white outer ring) + rainbow/custom picker button opening `ClockColorPickerPopover`.
    5. Shade slider (`0.0..1.0`) directly below the color row.
    6. `Thủy tinh | Khối` `SegmentedControl`.
    7. Existing 3 toggles (`Đồng hồ 24 giờ`, `Hiển thị giây trên đồng hồ`, `Hiển thị ngày cạnh giờ`) directly below, synced live with Preview.
  - `Giới thiệu & Cập nhật` page: add compact flat card `"Giấy phép mã nguồn mở & Phông chữ"` below *Cam kết cục bộ* listing Wireless-Device-Battery-Monitor (GPL-3.0) + all 7 Google Fonts with license name and link/button to open the bundled license folder.

- [ ] **Step 4: Run tests to verify pass**
  - Run: `dotnet test src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter "FullyQualifiedName~ClockSettingsViewModel|FullyQualifiedName~Settings"`
  - Expected: PASS (all existing settings & navigation tests stay green).

- [ ] **Step 5: Commit**
  - `git add src/FloatingIsland.App/Controls/TaperedWeightSlider.cs src/FloatingIsland.App/Controls/ClockColorPickerPopover.xaml src/FloatingIsland.App/Controls/ClockColorPickerPopover.xaml.cs src/FloatingIsland.App/ViewModels/SettingsViewModel.cs src/FloatingIsland.App/Views/SettingsWindow.xaml src/FloatingIsland.App/Views/SettingsWindow.xaml.cs src/FloatingIsland.Tests/UI/ClockSettingsViewModelTests.cs`
  - `git commit -m "feat(settings): add iOS 26 Clock Face Phông chữ & Màu panel and license notices"`

---

### Task 7: Verification, 100% DPI Visual Matrix, Footprint Audit & Release Build

**Files:**
- Artifact (scratch): `C:\Users\banam\.gemini\antigravity\brain\40d1f01d-6880-47e1-bf3e-0a97a623d6ff\scratch\clock-face-matrix.png` (and Settings panel screenshot) — do not pollute repo root.
- Verify: `publish\FloatingIsland-v2.4.0-Setup.exe`, `publish\FloatingIsland-v2.4.0-win-x64\FloatingIsland.exe`, `publish\SHA256SUMS.txt`.

- [ ] **Step 1: Full Release build (0 warnings) & full test suite**
  - Run: `dotnet build FloatingIsland.sln -c Release --nologo`
  - Run: `dotnet test src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --no-build`
  - Expected: `0 Warning(s)`, `0 Error(s)`, all tests pass.

- [ ] **Step 2: Render & visually inspect 100% DPI screenshots**
  - Render an offscreen 96 DPI (100% scale) contact sheet using `ClockFaceText` covering all 8 styles × (`Pill 36` + `UltraThin 24`) × (`Thủy tinh` + `Khối`) over both `#0C0C0F` (`Obsidian`) and `#6B6B6B` (`LiquidGlass` worst-case), plus Settings `"Phông chữ & Màu"` panel (including `Rails` locked slider state and open color popover).
  - Visually inspect with `read_file` for: crisp `Rails` gaps at 24px, distinct Fresnel bevel on `Thủy tinh`, readable `Source Serif 4 18pt`, 5 distinct weights, zero clipping/overlap, and clean Vietnamese diacritics. Apply any ±`0.5px` / ±`5%` alpha tuning directly if needed and re-run affected tests + contact sheet.

- [ ] **Step 3: Measure RAM / CPU footprint (`scripts/measure-footprint.ps1`)**
  - Without killing any user-running `FloatingIsland.exe`, measure a fresh test run (or inspect delta) for:
    1. `Default` style idle (`Private WS`, `Private Bytes`, `CPU`).
    2. Switching to a non-default font (e.g. `Serif` or `Condensed`) and closing `SettingsWindow`.
  - Report measured numbers honestly in the final summary.

- [ ] **Step 4: Build ready-to-install release package (`AGENTS.md`)**
  - Run: `powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version 2.4.0`
  - Verify `Assets\Fonts\*\OFL.txt` / `LICENSE-APACHE.txt` are present in `publish\FloatingIsland-v2.4.0-win-x64\`, and verify `Setup.exe`, `.zip`, and `SHA256SUMS.txt` exist.

- [ ] **Step 5: Final commit (if any polish tweaks occurred in Step 2) and report clickable links**
  - Report clickable `file:///` links to `FloatingIsland-v2.4.0-Setup.exe`, `FloatingIsland.exe`, and `SHA256SUMS.txt`.
