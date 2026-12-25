namespace FloatingIsland.Tests.Platform;

public sealed class LiquidGlassShaderResourcesTests
{
    [Theory]
    [InlineData("FloatingIsland.Platform.Shaders.FullscreenQuad.vs.cso")]
    [InlineData("FloatingIsland.Platform.Shaders.DualKawaseBlur.ps.cso")]
    [InlineData("FloatingIsland.Platform.Shaders.LuminanceReduce.ps.cso")]
    [InlineData("FloatingIsland.Platform.Shaders.LiquidGlassComposite.ps.cso")]
    public void EmbeddedShaderBytecode_ExistsAndHasDxbcMagicHeader(string resourceName)
    {
        var assembly = typeof(FloatingIsland.Platform.Windowing.NativeMethods).Assembly;
        using var stream = assembly.GetManifestResourceStream(resourceName);

        Assert.NotNull(stream);
        Assert.True(stream.Length > 64, $"Shader {resourceName} is unexpectedly small ({stream.Length} bytes).");

        var header = new byte[4];
        int read = stream.Read(header, 0, 4);
        Assert.Equal(4, read);
        Assert.Equal((byte)'D', header[0]);
        Assert.Equal((byte)'X', header[1]);
        Assert.Equal((byte)'B', header[2]);
        Assert.Equal((byte)'C', header[3]);
    }
}
