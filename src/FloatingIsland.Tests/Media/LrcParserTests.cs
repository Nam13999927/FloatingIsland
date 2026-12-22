using FloatingIsland.Core.Media;

namespace FloatingIsland.Tests.Media;

public sealed class LrcParserTests
{
    [Fact]
    public void Parse_MultiTimestampAndMetadataTags_ExpandsAndSortsCorrectly()
    {
        const string lrc = """
            [ti:Test Song]
            [ar:marzuz]
            [01:02.30][00:12.50]Chorus
            [00:05.100]Intro
            """;

        var lines = LrcParser.Parse(lrc);

        Assert.Equal(3, lines.Count);
        Assert.Equal(TimeSpan.FromMilliseconds(5100), lines[0].Timestamp);
        Assert.Equal("Intro", lines[0].Text);
        Assert.Equal(TimeSpan.FromMilliseconds(12500), lines[1].Timestamp);
        Assert.Equal("Chorus", lines[1].Text);
        Assert.Equal(TimeSpan.FromMilliseconds(62300), lines[2].Timestamp);
        Assert.Equal("Chorus", lines[2].Text);
    }

    [Fact]
    public void FindActiveIndex_TracksTimestampsAccurately()
    {
        var lines = LrcParser.Parse("""
            [00:05.100]Intro
            [00:12.50]Verse
            [01:02.30]Chorus
            """);

        Assert.Equal(-1, LrcParser.FindActiveIndex(Array.Empty<LyricLine>(), TimeSpan.FromSeconds(10)));
        Assert.Equal(-1, LrcParser.FindActiveIndex(lines, TimeSpan.FromSeconds(2)));
        Assert.Equal(0, LrcParser.FindActiveIndex(lines, TimeSpan.FromSeconds(5.1)));
        Assert.Equal(1, LrcParser.FindActiveIndex(lines, TimeSpan.FromSeconds(20)));
        Assert.Equal(2, LrcParser.FindActiveIndex(lines, TimeSpan.FromMinutes(2)));
    }

    [Fact]
    public void Parse_OffsetTag_ShiftsTimestampsEarlierOrLaterAndClampsAtZero()
    {
        var earlier = LrcParser.Parse("""
            [offset:+500]
            [00:00.300]TooEarly
            [00:02.000]LineA
            """);

        Assert.Equal(2, earlier.Count);
        Assert.Equal(TimeSpan.Zero, earlier[0].Timestamp);
        Assert.Equal("TooEarly", earlier[0].Text);
        Assert.Equal(TimeSpan.FromMilliseconds(1500), earlier[1].Timestamp);
        Assert.Equal("LineA", earlier[1].Text);

        var later = LrcParser.Parse("""
            [offset:-750]
            [00:02.000]LineB
            """);

        Assert.Single(later);
        Assert.Equal(TimeSpan.FromMilliseconds(2750), later[0].Timestamp);
        Assert.Equal("LineB", later[0].Text);
    }
}
