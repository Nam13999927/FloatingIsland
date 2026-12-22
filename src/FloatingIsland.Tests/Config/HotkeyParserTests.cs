using FloatingIsland.Core.Config;

namespace FloatingIsland.Tests.Config;

public sealed class HotkeyParserTests
{
    [Fact]
    public void TryParse_ValidCombinations_NormalizesModifiersAndVk()
    {
        Assert.True(HotkeyParser.TryParse("ctrl + shift + s", out var hk1));
        Assert.Equal(HotkeyModifiers.Control | HotkeyModifiers.Shift, hk1.Modifiers);
        Assert.Equal((uint)0x53, hk1.VirtualKey);
        Assert.Equal("Ctrl+Shift+S", hk1.NormalizedText);

        Assert.True(HotkeyParser.TryParse("Alt+F9", out var hk2));
        Assert.Equal(HotkeyModifiers.Alt, hk2.Modifiers);
        Assert.Equal((uint)0x78, hk2.VirtualKey);
        Assert.Equal("Alt+F9", hk2.NormalizedText);

        Assert.True(HotkeyParser.TryParse("Win+Shift+R", out var hk3));
        Assert.Equal(HotkeyModifiers.Win | HotkeyModifiers.Shift, hk3.Modifiers);
        Assert.Equal((uint)0x52, hk3.VirtualKey);
        Assert.Equal("Shift+Win+R", hk3.NormalizedText);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("S")]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+Ctrl+S")]
    [InlineData("Ctrl+UnknownKey")]
    [InlineData("Ctrl+Shift+A+B")]
    public void TryParse_InvalidOrMissingModifier_ReturnsFalse(string input)
    {
        Assert.False(HotkeyParser.TryParse(input, out _));
    }
}
