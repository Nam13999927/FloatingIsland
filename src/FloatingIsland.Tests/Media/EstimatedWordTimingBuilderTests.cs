using FloatingIsland.Core.Media;

namespace FloatingIsland.Tests.Media;

public sealed class EstimatedWordTimingBuilderTests
{
    [Fact]
    public void Build_VietnamesePunctuationAndLongGap_RespectsWeightsAndTrailingClearance()
    {
        var lines = new[]
        {
            new LyricLine(TimeSpan.FromSeconds(0), "em ơi, chờ anh về."),
            new LyricLine(TimeSpan.FromSeconds(2.5), "ngày mai sẽ nắng lên"),
            new LyricLine(TimeSpan.FromSeconds(15.0), "kết thúc rồi")
        };

        var result = EstimatedWordTimingBuilder.Build(lines);

        Assert.Equal(3, result.Count);
        Assert.True(result[0].ShouldSweep);
        Assert.Equal(5, result[0].Words.Count);
        Assert.Equal("ơi,", result[0].Words[1].Text);
        Assert.True(result[0].Words[1].EndMs - result[0].Words[1].StartMs >
                    result[0].Words[0].EndMs - result[0].Words[0].StartMs);

        // Must stay strictly monotonic and finish >= 120ms before the next line
        for (int i = 1; i < result[0].Words.Count; i++)
            Assert.True(result[0].Words[i].StartMs >= result[0].Words[i - 1].EndMs - 0.01);
        Assert.True(result[0].Words[^1].EndMs <= 2500.0 - EstimatedWordTimingBuilder.MinTrailingClearanceMs + 0.01);

        // Second line before a long 12.5s instrumental gap must finish by learned pace, NOT drag 12.5s
        Assert.True(result[1].ShouldSweep);
        double line1DurMs = result[1].Words[^1].EndMs - result[1].Words[0].StartMs;
        Assert.True(line1DurMs < 4000.0, $"Expected line to finish by learned pace, got {line1DurMs}ms");
    }

    [Fact]
    public void Build_SpacelessCjk_SplitsPerCharacterWithoutSpaces()
    {
        var lines = new[]
        {
            new LyricLine(TimeSpan.FromSeconds(0), "今日はいい天気。"),
            new LyricLine(TimeSpan.FromSeconds(3.0), "明日")
        };

        var result = EstimatedWordTimingBuilder.Build(lines);

        Assert.True(result[0].ShouldSweep);
        Assert.True(result[0].Words.Count >= 6);
        Assert.All(result[0].Words, w => Assert.False(w.PrecededBySpace));
        Assert.EndsWith("。", result[0].Words[^1].Text);
    }

    [Fact]
    public void Build_SingleWordLine_DoesNotSweep()
    {
        var lines = new[]
        {
            new LyricLine(TimeSpan.FromSeconds(0), "Oh"),
            new LyricLine(TimeSpan.FromSeconds(2), "Hello there friend")
        };

        var result = EstimatedWordTimingBuilder.Build(lines);
        Assert.False(result[0].ShouldSweep);
        Assert.True(result[1].ShouldSweep);
    }
}
