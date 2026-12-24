using FloatingIsland.Core.Media;

namespace FloatingIsland.Tests.Media;

public sealed class TtmlLyricsParserTests
{
    [Fact]
    public void Parse_WordTimedTtmlWithTranslationAndBackingVocal_ParsesAccurately()
    {
        const string ttml = """
            <tt xmlns="http://www.w3.org/ns/ttml" xmlns:ttm="http://www.w3.org/ns/ttml#metadata">
              <body>
                <div>
                  <p begin="00:10.000" end="00:14.000">
                    <span begin="00:10.000" end="00:10.800">Hello</span> <span begin="00:10.800" end="00:11.600">world</span>
                    <span ttm:role="x-translation">Xin chào thế giới</span>
                    <span ttm:role="x-bg" begin="00:12.000" end="00:13.500"><span begin="00:12.000" end="00:12.600">(ooh</span> <span begin="00:12.600" end="00:13.500">yeah)</span></span>
                  </p>
                </div>
              </body>
            </tt>
            """;

        var lines = TtmlLyricsParser.Parse(ttml);

        Assert.Equal(2, lines.Count);
        var main = lines[0];
        Assert.Equal("Hello world", main.Text);
        Assert.Equal("Xin chào thế giới", main.SecondaryText);
        Assert.NotNull(main.Words);
        Assert.Equal(2, main.Words!.Count);
        Assert.Equal("Hello", main.Text.Substring(main.Words[0].CharStart, main.Words[0].CharLength));
        Assert.Equal("world", main.Text.Substring(main.Words[1].CharStart, main.Words[1].CharLength));
        Assert.Equal(TimeSpan.FromMilliseconds(10800), main.Words[1].Start);

        var bg = lines[1];
        Assert.True(bg.IsBackingVocal);
        Assert.Equal("(ooh yeah)", bg.Text);
        Assert.Equal(2, bg.Words!.Count);
    }

    [Fact]
    public void Parse_TimestampFormats_HandledCorrectly()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(1234), TtmlLyricsParser.TryParseTimestamp("1234ms"));
        Assert.Equal(TimeSpan.FromSeconds(12.5), TtmlLyricsParser.TryParseTimestamp("12.5s"));
        Assert.Equal(TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(2.3), TtmlLyricsParser.TryParseTimestamp("01:02.300"));
        Assert.Equal(TimeSpan.FromHours(1) + TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(3.4), TtmlLyricsParser.TryParseTimestamp("01:02:03.400"));
        Assert.Null(TtmlLyricsParser.TryParseTimestamp("invalid"));
    }

    [Fact]
    public void Parse_MalformedOrDtdXml_ReturnsEmptySafely()
    {
        Assert.Empty(TtmlLyricsParser.Parse("<!DOCTYPE tt [<!ENTITY xxe 'boom'>]><tt><body><div><p begin='0:01'>&xxe;</p></div></body></tt>"));
        Assert.Empty(TtmlLyricsParser.Parse("<tt><body><p>broken"));
        Assert.Empty(TtmlLyricsParser.Parse(null));
    }

    [Fact]
    public void Parse_NfdVietnameseWordSpans_PreservesExactCharSlices()
    {
        string nfdHello = "H\u0061\u0303y".Normalize(System.Text.NormalizationForm.FormD);
        string nfdWorld = "Vie\u0302\u0323t".Normalize(System.Text.NormalizationForm.FormD);
        string nfdLast = "Nam".Normalize(System.Text.NormalizationForm.FormD);
        string ttml = $"""
            <tt xmlns="http://www.w3.org/ns/ttml">
              <body><div>
                <p begin="00:01.000" end="00:04.000">
                  <span begin="00:01.000" end="00:02.000">{nfdHello}</span> <span begin="00:02.000" end="00:03.000">{nfdWorld}</span> <span begin="00:03.000" end="00:04.000">{nfdLast}</span>
                </p>
              </div></body>
            </tt>
            """;

        var lines = TtmlLyricsParser.Parse(ttml);

        Assert.Single(lines);
        var line = lines[0];
        Assert.Equal("Hãy Việt Nam", line.Text);
        Assert.NotNull(line.Words);
        Assert.Equal(3, line.Words!.Count);
        Assert.Equal("Hãy", line.Text.Substring(line.Words[0].CharStart, line.Words[0].CharLength));
        Assert.Equal("Việt", line.Text.Substring(line.Words[1].CharStart, line.Words[1].CharLength));
        Assert.Equal("Nam", line.Text.Substring(line.Words[2].CharStart, line.Words[2].CharLength));
    }

    [Theory]
    [InlineData("1e20s")]
    [InlineData("1e20ms")]
    [InlineData("99999999")]
    [InlineData("9999:00.000")]
    [InlineData("100:00:00.000")]
    [InlineData("99:00:00:00")]
    public void TryParseTimestamp_HugeOrOverflowValues_ReturnsNull(string raw)
    {
        Assert.Null(TtmlLyricsParser.TryParseTimestamp(raw));
    }

    [Fact]
    public void Parse_BackingVocalAtSameTimestampAsParent_PreservesSeparateWordTimedLineAndSkipsXRoman()
    {
        const string ttml = """
            <tt xmlns="http://www.w3.org/ns/ttml" xmlns:ttm="http://www.w3.org/ns/ttml#metadata">
              <body><div>
                <p begin="00:05.000" end="00:08.000">
                  <span begin="00:05.000" end="00:06.500">Main</span> <span begin="00:06.500" end="00:08.000">line</span>
                  <span ttm:role="x-bg" begin="00:05.000" end="00:07.500">
                    <span begin="00:05.000" end="00:06.000">(ooh</span> <span begin="00:06.000" end="00:07.500">yeah)</span>
                    <span ttm:role="x-roman">romanized bg</span>
                  </span>
                </p>
              </div></body>
            </tt>
            """;

        var lines = TtmlLyricsParser.Parse(ttml);

        Assert.Equal(2, lines.Count);
        Assert.Equal("Main line", lines[0].Text);
        Assert.Null(lines[0].SecondaryText);
        Assert.True(lines[1].IsBackingVocal);
        Assert.Equal("(ooh yeah)", lines[1].Text);
        Assert.NotNull(lines[1].Words);
        Assert.Equal(2, lines[1].Words!.Count);
    }
}
