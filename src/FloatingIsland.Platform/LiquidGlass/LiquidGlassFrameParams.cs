using System.Runtime.InteropServices;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Theme;

namespace FloatingIsland.Platform.LiquidGlass;

/// <summary>
/// Exact 160-byte HLSL cbuffer GlassParams layout (16-byte aligned rows).
/// Mirrors src/FloatingIsland.Platform/Shaders/LiquidGlassComposite.ps.hlsl.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct LiquidGlassGpuConstants
{
    // Row 0 (offset 0..15)
    public float CanvasSizeX;
    public float CanvasSizeY;
    public float DpiScale;
    public float StyleMode; // 0 = Crystal, 1 = Smoky

    // Row 1 (offset 16..31)
    public float MainRectX;
    public float MainRectY;
    public float MainRectW;
    public float MainRectH;

    // Row 2 (offset 32..47)
    public float MainCornerPx;
    public float MainEarPx;
    public float MainShape; // 0 = Notch, 1 = Pill
    public float MainOpacity;

    // Row 3 (offset 48..63)
    public float SatRectX;
    public float SatRectY;
    public float SatRectW;
    public float SatRectH;

    // Row 4 (offset 64..79)
    public float SatCornerPx;
    public float SatOpacity;
    public float MorphKPx;
    public float Refraction;

    // Row 5 (offset 80..95)
    public float BlurAmount;
    public float AdaptiveScrim;
    public float ReducedMotion;
    public float TimeSec;

    // Row 6 (offset 96..111)
    public float CursorPosX;
    public float CursorPosY;
    public float HoverIntensity;
    public float ShadowOpacity;

    // Row 7 (offset 112..127)
    public float CacheOriginX;
    public float CacheOriginY;
    public float CacheSizeW;
    public float CacheSizeH;

    // Row 8 (offset 128..143)
    public float SharpUvOffsetX;
    public float SharpUvOffsetY;
    public float SharpUvScaleX;
    public float SharpUvScaleY;

    // Row 9 (offset 144..159)
    public float BlurUvScaleX;
    public float BlurUvScaleY;
    public float SharpTexelSizeX;
    public float SharpTexelSizeY;
}

/// <summary>
/// Exact 48-byte HLSL cbuffer BlurParams layout (16-byte aligned rows).
/// Mirrors src/FloatingIsland.Platform/Shaders/DualKawaseBlur.ps.hlsl.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct DualKawaseBlurConstants
{
    // Row 0 (offset 0..15)
    public float TexelSizeX;
    public float TexelSizeY;
    public float Offset;
    public float Mode;       // 0 = downsample, 1 = upsample

    // Row 1 (offset 16..31)
    public float Saturation; // <= 0 means unchanged
    public float Pad0;
    public float ActiveUvOffsetX;
    public float ActiveUvOffsetY;

    // Row 2 (offset 32..47)
    public float ActiveUvScaleX;
    public float ActiveUvScaleY;
    public float Pad1;
    public float Pad2;
}

/// <summary>
/// Exact 16-byte HLSL cbuffer LumaParams layout.
/// Mirrors src/FloatingIsland.Platform/Shaders/LuminanceReduce.ps.hlsl.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct LuminanceReduceConstants
{
    public float ActiveUvOffsetX;
    public float ActiveUvOffsetY;
    public float ActiveUvScaleX;
    public float ActiveUvScaleY;
}

public readonly struct LiquidGlassFrameInput
{
    public LiquidGlassFrameInput() { }

    public int CanvasWidthPx { get; init; }
    public int CanvasHeightPx { get; init; }
    public double DpiScale { get; init; } = 1.0;

    public RectPx MonitorBoundsPx { get; init; }
    public int CanvasOriginScreenX { get; init; }
    public int CanvasOriginScreenY { get; init; }

    public float MainLeftPx { get; init; }
    public float MainTopPx { get; init; }
    public float MainWidthPx { get; init; }
    public float MainHeightPx { get; init; }
    public float MainCornerPx { get; init; }
    public float MainEarPx { get; init; }
    public IslandShape MainShape { get; init; }
    public float MainOpacity { get; init; } = 1.0f;

    public float SatLeftPx { get; init; }
    public float SatTopPx { get; init; }
    public float SatWidthPx { get; init; }
    public float SatHeightPx { get; init; }
    public float SatCornerPx { get; init; }
    public float SatOpacity { get; init; }

    public float MorphKPx { get; init; }
    public LiquidGlassStyle Style { get; init; } = LiquidGlassStyle.Crystal;
    public float Refraction { get; init; } = (float)LiquidGlassSettingsClamp.DefaultRefraction;
    public float BlurAmount { get; init; } = (float)LiquidGlassSettingsClamp.DefaultBlur;
    public bool ReducedMotion { get; init; }

    public float CursorPosPxX { get; init; }
    public float CursorPosPxY { get; init; }
    public float HoverIntensity { get; init; }
    public float ShadowOpacity { get; init; } = 1.0f;
    public float TimeSec { get; init; }
    public bool UseTightCollapsedCache { get; init; }
}
