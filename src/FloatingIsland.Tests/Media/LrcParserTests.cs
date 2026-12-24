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

    [Fact]
    public void Parse_EnhancedLrcInlineTags_ExtractsWordTimingsWithVietnameseOffsets()
    {
        const string lrc = "[00:10.00]<00:10.00>đến, <00:10.50>thế <00:11.00>giới";

        var lines = LrcParser.Parse(lrc);

        Assert.Single(lines);
        var line = lines[0];
        Assert.Equal("đến, thế giới", line.Text);
        Assert.NotNull(line.Words);
        Assert.Equal(3, line.Words!.Count);
        foreach (var w in line.Words)
            Assert.Equal(w.Text, line.Text.Substring(w.CharStart, w.CharLength));

        Assert.Equal(TimeSpan.FromMilliseconds(10000), line.Words[0].Start);
        Assert.Equal(TimeSpan.FromMilliseconds(10500), line.Words[0].End);
        Assert.Equal(TimeSpan.FromMilliseconds(10500), line.Words[1].Start);
        Assert.Equal(TimeSpan.FromMilliseconds(11000), line.Words[1].End);
        Assert.Equal(TimeSpan.FromMilliseconds(11000), line.Words[2].Start);
        // Trailing text exists after the last inline tag, so EndTimestamp must remain null
        Assert.Null(line.EndTimestamp);
    }

    [Fact]
    public void Parse_EnhancedLrcWithExplicitTrailingEndTag_SetsEndTimestamp()
    {
        const string lrc = "[00:10.00]<00:10.00>Hello <00:10.60>world<00:11.80>";
        var lines = LrcParser.Parse(lrc);
        Assert.Single(lines);
        Assert.Equal(TimeSpan.FromMilliseconds(11800), lines[0].EndTimestamp);
    }

    [Fact]
    public void Parse_ManyBilingualDuplicateTimestampLines_PreservesPrimarySecondaryOrder()
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < 25; i++)
        {
            var sec = i * 2;
            sb.AppendLine($"[00:{sec:00}.00]Primary {i}");
            sb.AppendLine($"[00:{sec:00}.00]Translation {i}");
        }

        var lines = LrcParser.Parse(sb.ToString());
        Assert.Equal(25, lines.Count);
        for (int i = 0; i < 25; i++)
        {
            Assert.Equal($"Primary {i}", lines[i].Text);
            Assert.Equal($"Translation {i}", lines[i].SecondaryText);
        }
    }

    [Fact]
    public void Parse_DuplicateTimestampAndBackingVocal_HandledCleanly()
    {
        const string lrc = """
            [00:05.00]Hello world
            [00:05.00]Xin chào thế giới
            [00:09.00](ooh yeah)
            """;

        var lines = LrcParser.Parse(lrc);

        Assert.Equal(2, lines.Count);
        Assert.Equal("Hello world", lines[0].Text);
        Assert.Equal("Xin chào thế giới", lines[0].SecondaryText);
        Assert.True(lines[1].IsBackingVocal);
    }
}
