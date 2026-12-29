using FloatingIsland.Core.Theme;

namespace FloatingIsland.Tests.Theme;

public sealed class ClockFaceCatalogTests
{
    [Fact]
    public void Styles_ContainsEightOrderedStylesWithExactSpecValues()
    {
        var styles = ClockFaceCatalog.Styles;
        Assert.Equal(8, styles.Count);

        var expected = new[]
        {
            (ClockFaceStyle.Default, "Default", 17.0, 12.5, 5, false, false, true, "Inter"),
            (ClockFaceStyle.Rounded, "Rounded", 18.0, 13.0, 5, false, false, false, "Nunito"),
            (ClockFaceStyle.Stencil, "Stencil", 20.0, 15.0, 5, false, true, false, "BigShouldersStencil"),
            (ClockFaceStyle.Serif, "Serif", 19.0, 13.5, 5, false, false, true, "SourceSerif4"),
            (ClockFaceStyle.Slab, "Slab", 17.0, 12.5, 5, false, false, false, "RobotoSlab"),
            (ClockFaceStyle.Rails, "Rails", 18.5, 13.5, 1, true, true, true, null),
            (ClockFaceStyle.Mono, "Mono", 16.5, 12.0, 5, false, false, true, "JetBrainsMono"),
            (ClockFaceStyle.Condensed, "Condensed", 20.0, 14.5, 5, false, false, false, "BarlowCondensed"),
        };

        for (int i = 0; i < expected.Length; i++)
        {
            var e = expected[i];
            var s = styles[i];
            Assert.Equal(e.Item1, s.Style);
            Assert.Equal(e.Item2, s.DisplayName);
            Assert.Equal(e.Item3, s.Pill36FontSize);
            Assert.Equal(e.Item4, s.UltraThin24FontSize);
            Assert.Equal(e.Item5, s.StaticWeights.Length);
            Assert.Equal(e.Item6, s.UsesVectorRails);
            Assert.Equal(e.Item7, s.UsesInterDateFallback);
            Assert.Equal(e.Item8, s.HasNativeTabularDigits);
            Assert.Equal(e.Item9, s.FontFolder);
            Assert.False(string.IsNullOrWhiteSpace(s.NarratorNameVi));
            Assert.False(string.IsNullOrWhiteSpace(s.LicenseName));

            if (s.PackFontUri is not null)
            {
                var prefix = $"pack://application:,,,/FloatingIsland;component/Assets/Fonts/{s.FontFolder}/#";
                Assert.StartsWith(prefix, s.PackFontUri, StringComparison.Ordinal);
                Assert.DoesNotContain("Assets/Fonts/#", s.PackFontUri, StringComparison.Ordinal);
                Assert.True(s.PackFontUri.Length > prefix.Length);
            }
            else
            {
                Assert.True(s.UsesVectorRails);
            }
        }
    }

    [Fact]
    public void PresetColors_StartsWithWhiteAndHasEightEntries()
    {
        var presets = ClockFaceCatalog.PresetColors;
        Assert.Equal(8, presets.Count);

        var expectedHex = new[]
        {
            "#FFFFFF",
            "#7DD3FC",
            "#93C5FD",
            "#D8B4FE",
            "#F0ABFC",
            "#FDA4AF",
            "#FCD34D",
            "#6EE7B7"
        };

        for (int i = 0; i < expectedHex.Length; i++)
        {
            Assert.Equal(expectedHex[i], presets[i].Hex);
            Assert.False(string.IsNullOrWhiteSpace(presets[i].NameVi));
        }
    }

    [Fact]
    public void Get_ReturnsMatchingSpecOrDefaultForInvalidEnum()
    {
        Assert.Equal("Rails", ClockFaceCatalog.Get(ClockFaceStyle.Rails).DisplayName);
        Assert.Equal("Mono", ClockFaceCatalog.Get(ClockFaceStyle.Mono).DisplayName);
        Assert.Equal(ClockFaceStyle.Default, ClockFaceCatalog.Get((ClockFaceStyle)999).Style);
    }
}
