using FloatingIsland.Core.Media;

namespace FloatingIsland.Tests.Media;

public sealed class LyricsFileYamlParserTests
{
    [Fact]
    public void Parse_VietnameseWordTimings_PreservesUtf16OffsetsAndEndMs()
    {
        const string yaml = """
            lines:
            - text: đến, thế giới sẽ dịu dàng với em hơn
              start_ms: 1000
              end_ms: 5200
              words:
              - text: đến,
                start_ms: 1000
                end_ms: 2500
              - text: thế
                start_ms: 2500
                end_ms: 2700
              - text: giới
                start_ms: 3400
              - text: sẽ
                start_ms: 3800
                end_ms: 4100
              - text: dịu
                start_ms: 4100
                end_ms: 4400
              - text: dàng
                start_ms: 4400
                end_ms: 4650
              - text: với
                start_ms: 4650
                end_ms: 4850
              - text: em
                start_ms: 4850
                end_ms: 5000
              - text: hơn
                start_ms: 5000
                end_ms: 5200
            """;

        var lines = LyricsFileYamlParser.Parse(yaml);

        Assert.Single(lines);
        var line = lines[0];
        Assert.Equal(TimeSpan.FromMilliseconds(1000), line.Timestamp);
        Assert.Equal(TimeSpan.FromMilliseconds(5200), line.EndTimestamp);
        Assert.NotNull(line.Words);
        Assert.Equal(9, line.Words!.Count);

        // Verify exact UTF-16 slice integrity for Vietnamese diacritics
        foreach (var w in line.Words)
            Assert.Equal(w.Text, line.Text.Substring(w.CharStart, w.CharLength));

        Assert.Equal(TimeSpan.FromMilliseconds(2500), line.Words[0].End);
        Assert.Equal(TimeSpan.FromMilliseconds(2700), line.Words[1].End);
        Assert.Null(line.Words[2].End);

        // Missing end_ms uses next word start capped by syllable heuristic
        var effEnd = LrcParser.ComputeEffectiveWordEnd(line, 2, null);
        Assert.Equal(TimeSpan.FromMilliseconds(3800), effEnd);
    }

    [Fact]
    public void Parse_WordWithoutEndMs_LongGapCappedBySyllableDuration()
    {
        const string yaml = """
            lines:
            - text: được chờ
              start_ms: 1000
              end_ms: 6000
              words:
              - text: được
                start_ms: 1000
              - text: chờ
                start_ms: 5000
            """;

        var lines = LyricsFileYamlParser.Parse(yaml);
        Assert.Single(lines);
        var eff = LrcParser.ComputeEffectiveWordEnd(lines[0], 0, null);
        // Vietnamese single-syllable word "được" => 300 + 1 * 550 = 850ms max
        Assert.Equal(TimeSpan.FromMilliseconds(1850), eff);
    }

    [Fact]
    public void Parse_QuotedEscapesAndByModelFlag_HandledSafely()
    {
        const string yaml = """
            by_model: true
            lines:
            - text: "don't \u0111i"
              start_ms: 2000
              end_ms: 4000
            - text: '(ooh yeah)'
              start_ms: 4500
              end_ms: 6000
            """;

        Assert.True(LyricsFileYamlParser.HasByModelFlag(yaml));
        var lines = LyricsFileYamlParser.Parse(yaml);

        Assert.Equal(2, lines.Count);
        Assert.Equal("don't đi", lines[0].Text);
        Assert.True(lines[1].IsBackingVocal);
        Assert.Equal("(ooh yeah)", lines[1].Text);
    }

    [Fact]
    public void Parse_DuplicateTimestampLines_MergedIntoSecondaryText()
    {
        const string yaml = """
            lines:
            - text: Hello world
              start_ms: 1000
              end_ms: 3000
              words:
              - text: Hello
                start_ms: 1000
                end_ms: 1800
              - text: world
                start_ms: 1800
                end_ms: 3000
            - text: Xin chào thế giới
              start_ms: 1010
              end_ms: 3000
            """;

        var lines = LyricsFileYamlParser.Parse(yaml);
        Assert.Single(lines);
        Assert.Equal("Hello world", lines[0].Text);
        Assert.Equal("Xin chào thế giới", lines[0].SecondaryText);
        Assert.Equal(2, lines[0].Words!.Count);
    }

    [Fact]
    public void Parse_NonMonotonicWordTimestamps_DropsWordsButKeepsLine()
    {
        const string yaml = """
            lines:
            - text: Bad words line
              start_ms: 1000
              end_ms: 3000
              words:
              - text: Bad
                start_ms: 2000
              - text: words
                start_ms: 1500
            """;

        var lines = LyricsFileYamlParser.Parse(yaml);
        Assert.Single(lines);
        Assert.Equal("Bad words line", lines[0].Text);
        Assert.Null(lines[0].Words);
    }

    [Fact]
    public void Parse_ExceedsMaxWordsPerLine_DropsWordsSafely()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("lines:");
        sb.AppendLine("- text: word");
        sb.AppendLine("  start_ms: 1000");
        sb.AppendLine("  words:");
        for (int i = 0; i < LyricsFileYamlParser.MaxWordsPerLine + 5; i++)
        {
            sb.AppendLine("  - text: word");
            sb.AppendLine($"    start_ms: {1000 + i * 10}");
        }

        var lines = LyricsFileYamlParser.Parse(sb.ToString());
        Assert.Single(lines);
        Assert.Null(lines[0].Words);
    }

    [Fact]
    public void Parse_InlineWordExceedingMaxWordChars_DropsWordsSafely()
    {
        string hugeWord = new('x', LyricsFileYamlParser.MaxWordChars + 10);
        string yaml = $"""
            lines:
            - text: {hugeWord}
              start_ms: 1000
              words:
              - text: {hugeWord}
                start_ms: 1000
            """;

        var lines = LyricsFileYamlParser.Parse(yaml);
        Assert.Single(lines);
        Assert.Null(lines[0].Words);
    }

    [Fact]
    public void Parse_UnicodeEscape8HexAndSmallInversionAndNfd_HandledCleanly()
    {
        string nfdText = "đến thế giới".Normalize(System.Text.NormalizationForm.FormD);
        string yaml = $"""
            lines:
            - text: "\U0001F3B5 {nfdText}"
              start_ms: 1000
              words:
              - text: đến
                start_ms: 1000
                end_ms: 1400
              - text: thế
                start_ms: 998
                end_ms: 1800
            """;

        var lines = LyricsFileYamlParser.Parse(yaml);
        Assert.Single(lines);
        Assert.StartsWith("🎵 ", lines[0].Text);
        Assert.NotNull(lines[0].Words);
        Assert.Equal(2, lines[0].Words!.Count);
        Assert.Equal(TimeSpan.FromMilliseconds(1000), lines[0].Words![1].Start);
    }
}
