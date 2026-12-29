namespace FloatingIsland.Core.Theme;

public enum ClockFaceStyle
{
    Default,
    Rounded,
    Stencil,
    Serif,
    Slab,
    Rails,
    Mono,
    Condensed
}

public enum ClockFaceMaterial
{
    Solid,
    Glass
}

public enum ClockFaceSurfaceKind
{
    Pill36,
    UltraThin24,
    Preview36,
    Preview24,
    Swatch12
}

public sealed record ClockFaceStyleSpec(
    ClockFaceStyle Style,
    string DisplayName,
    string NarratorNameVi,
    string? FontFolder,
    string? PackFontUri,
    bool UsesVectorRails,
    bool UsesInterDateFallback,
    bool HasNativeTabularDigits,
    double Pill36FontSize,
    double UltraThin24FontSize,
    int[] StaticWeights,
    int DefaultWeightStep,
    int UltraThin24MinWeightStep,
    string LicenseName);

public sealed record ClockFacePresetColor(
    string NameVi,
    string Hex);

public sealed record ClockFaceGlassLayerSpec(
    double GroundingAlpha,
    double GroundingOffsetY,
    double BodyOpacityTop,
    double BodyOpacityBottom,
    bool DrawInnerHighlight,
    double InnerHighlightAlpha,
    double RimThickness,
    double RimTopLeftAlpha,
    double RimMidAlpha,
    double RimBottomRightAlpha);

public sealed record ClockFaceResolvedAppearance(
    ClockFaceStyleSpec Spec,
    ClockFaceSurfaceKind Surface,
    double FontSize,
    int EffectiveWeight,
    ClockFaceMaterial EffectiveMaterial,
    ArgbColor SolidColor,
    ArgbColor GlassTintColor,
    bool WasContrastClamped,
    bool UsesHighContrastSystemBrush,
    ClockFaceGlassLayerSpec? GlassSpec);
