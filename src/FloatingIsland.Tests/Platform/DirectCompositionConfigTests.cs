using FloatingIsland.Platform.LiquidGlass;

namespace FloatingIsland.Tests.Platform;

public sealed class DirectCompositionConfigTests
{
    [Fact]
    public void SwapChain_UsesTripleBuffering_AndNonBlockingPresent()
    {
        Assert.Equal(3u, DirectCompositionBackdropWindow.SwapChainBufferCount);
        Assert.Equal(0u, DirectCompositionBackdropWindow.PresentSyncInterval);
    }
}
