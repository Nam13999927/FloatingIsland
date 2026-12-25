using System.Runtime.InteropServices;
using FloatingIsland.Platform.LiquidGlass;

namespace FloatingIsland.Tests.Platform;

public sealed class LiquidGlassConstantBufferTests
{
    [Fact]
    public void LiquidGlassGpuConstants_HasExact16ByteAlignedHlslLayout()
    {
        int size = Marshal.SizeOf<LiquidGlassGpuConstants>();
        Assert.Equal(128, size);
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
        Assert.Equal(112, (int)Marshal.OffsetOf<LiquidGlassGpuConstants>(nameof(LiquidGlassGpuConstants.RoiOriginX)));
    }
}
