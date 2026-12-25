using System.Runtime.InteropServices;
using FloatingIsland.Platform.LiquidGlass;

namespace FloatingIsland.Tests.Platform;

public sealed class LiquidGlassConstantBufferTests
{
    [Fact]
    public void LiquidGlassGpuConstants_HasExact16ByteAlignedHlslLayout()
    {
        int size = Marshal.SizeOf<LiquidGlassGpuConstants>();
        Assert.Equal(160, size);
        Assert.Equal(0, size % 16);

        Assert.Equal(0, (int)Marshal.OffsetOf<LiquidGlassGpuConstants>(nameof(LiquidGlassGpuConstants.CanvasSizeX)));
        Assert.Equal(8, (int)Marshal.OffsetOf<LiquidGlassGpuConstants>(nameof(LiquidGlassGpuConstants.DpiScale)));
        Assert.Equal(12, (int)Marshal.OffsetOf<LiquidGlassGpuConstants>(nameof(LiquidGlassGpuConstants.StyleMode)));
        Assert.Equal(16, (int)Marshal.OffsetOf<LiquidGlassGpuConstants>(nameof(LiquidGlassGpuConstants.MainRectX)));
        Assert.Equal(32, (int)Marshal.OffsetOf<LiquidGlassGpuConstants>(nameof(LiquidGlassGpuConstants.MainCornerPx)));
        Assert.Equal(48, (int)Marshal.OffsetOf<LiquidGlassGpuConstants>(nameof(LiquidGlassGpuConstants.SatRectX)));
        Assert.Equal(64, (int)Marshal.OffsetOf<LiquidGlassGpuConstants>(nameof(LiquidGlassGpuConstants.SatCornerPx)));
        Assert.Equal(80, (int)Marshal.OffsetOf<LiquidGlassGpuConstants>(nameof(LiquidGlassGpuConstants.BlurAmount)));
        Assert.Equal(96, (int)Marshal.OffsetOf<LiquidGlassGpuConstants>(nameof(LiquidGlassGpuConstants.CursorPosX)));
        Assert.Equal(108, (int)Marshal.OffsetOf<LiquidGlassGpuConstants>(nameof(LiquidGlassGpuConstants.ShadowOpacity)));
        Assert.Equal(112, (int)Marshal.OffsetOf<LiquidGlassGpuConstants>(nameof(LiquidGlassGpuConstants.CacheOriginX)));
        Assert.Equal(128, (int)Marshal.OffsetOf<LiquidGlassGpuConstants>(nameof(LiquidGlassGpuConstants.SharpUvOffsetX)));
        Assert.Equal(136, (int)Marshal.OffsetOf<LiquidGlassGpuConstants>(nameof(LiquidGlassGpuConstants.SharpUvScaleX)));
        Assert.Equal(144, (int)Marshal.OffsetOf<LiquidGlassGpuConstants>(nameof(LiquidGlassGpuConstants.BlurUvScaleX)));
        Assert.Equal(152, (int)Marshal.OffsetOf<LiquidGlassGpuConstants>(nameof(LiquidGlassGpuConstants.SharpTexelSizeX)));
    }

    [Fact]
    public void AuxiliaryConstantBuffers_HaveExact16ByteAlignedHlslLayout()
    {
        int blurSize = Marshal.SizeOf<DualKawaseBlurConstants>();
        Assert.Equal(48, blurSize);
        Assert.Equal(0, blurSize % 16);
        Assert.Equal(16, (int)Marshal.OffsetOf<DualKawaseBlurConstants>(nameof(DualKawaseBlurConstants.Saturation)));
        Assert.Equal(24, (int)Marshal.OffsetOf<DualKawaseBlurConstants>(nameof(DualKawaseBlurConstants.ActiveUvOffsetX)));
        Assert.Equal(32, (int)Marshal.OffsetOf<DualKawaseBlurConstants>(nameof(DualKawaseBlurConstants.ActiveUvScaleX)));

        int lumaSize = Marshal.SizeOf<LuminanceReduceConstants>();
        Assert.Equal(16, lumaSize);
        Assert.Equal(0, lumaSize % 16);
        Assert.Equal(0, (int)Marshal.OffsetOf<LuminanceReduceConstants>(nameof(LuminanceReduceConstants.ActiveUvOffsetX)));
        Assert.Equal(8, (int)Marshal.OffsetOf<LuminanceReduceConstants>(nameof(LuminanceReduceConstants.ActiveUvScaleX)));
    }
}
