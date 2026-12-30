# Rounded Album Artwork Design

**Date:** 2026-12-30  
**Status:** Approved

## Intent & Why
- In WPF, `<Border CornerRadius="..." ClipToBounds="True">` clips children only to its rectangular bounding box, leaving child `<Image>` album art with sharp 90° corners.
- Match the Apple Music Mini Player aesthetic: tighter rounded corners (~15–20% of side length), crisp high-quality scaling, and a subtle `1px` concentric translucent inner rim so dark covers separate cleanly from dark/glass island backgrounds.

## Scope
Apply consistently to all 3 album artwork surfaces:
- **Now tab** (`src/FloatingIsland.App/Views/Tabs/NowTabView.xaml`): `48×48`, `CornerRadius="8"`, fallback icon `16px`.
- **Full Pill** (`src/FloatingIsland.App/Views/NotchWindow.xaml`): `24×24`, `CornerRadius="5"`, fallback icon `12px`.
- **Satellite** (`src/FloatingIsland.App/Views/NotchWindow.xaml`): `20×20`, `CornerRadius="4"` (`16×16`, `CornerRadius="3.5"` when `IsSatelliteUltraThin="True"`), fallback icon `10px`.

**Out of scope:** Thumbnail cards in Capture/Clipboard tabs, resizing album artwork, or changing media card layout.

## Approaches Considered
1. **Shared `RoundedArtwork` control (`DrawingContext`) [Chosen]**
   - Draws rounded background → cached `ImageBrush` (`UniformToFill`, `HighQuality`) or centered fallback vector icon → concentric `1px` inner rim (`inset = RimThickness / 2`, `innerRadius = max(0, r - inset)`).
   - No `OpacityMask` offscreen surface overhead; handles Satellite dynamic resize cleanly; sharp corners and rim at 125%–150% DPI; straightforward WPF pixel/geometry tests.
2. **Inline 3-layer XAML `<Border>` + `ImageBrush` at each surface**
   - Avoids a C# file but duplicates boilerplate across 3 sites and makes Satellite's trigger-driven `CornerRadius`/size harder to maintain.
3. **Attached property setting `UIElement.Clip = RectangleGeometry`**
   - Keeps `<Image>` but requires syncing a separate rim border and can show faint edge fringing at fractional DPI scales.

## Technical Summary
- Add `ArtworkRim` (`ArgbColor`) to `IslandThemePalette` in `ThemePaletteBuilder.cs`, `ArtworkRimColor` / `ArtworkRimBrush` (`#2EFFFFFF` default) in `DesignTokens.xaml`, and bind `ArtworkRimBrush` in `IslandThemeService.cs` (adapting automatically to High Contrast / Reduce Transparency).
- Add `src/FloatingIsland.App/Controls/RoundedArtwork.cs` with `ComputeGeometry` helper, cached `ImageBrush` / rim `Pen` (guarded with `CanFreeze`), and uniform-scaled vector fallback icon matching `LucideIconPathStyle` stroke weight.
- Add unit tests in `RoundedArtworkTests.cs` (geometry + `RenderTargetBitmap` corner transparency, rim, fallback icon, Satellite dynamic resize, and 16:9 `UniformToFill`) and `ThemePaletteBuilderTests.cs` (`ArtworkRim` assertions).
