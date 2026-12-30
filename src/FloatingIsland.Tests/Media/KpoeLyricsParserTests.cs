using System.Text.Json;
using FloatingIsland.Core.Media;

namespace FloatingIsland.Tests.Media;

public sealed class KpoeLyricsParserTests
{
    [Fact]
    public void Parse_WordSyncedApplePayload_BuildsExactCharSpansAndPartConcatenation()
    {
        const string json = """
            {
              "type": "Word",
              "metadata": { "source": "apple", "title": "Hello", "artist": "Adele", "duration": 180 },
              "lyrics": [
                {
                  "time": 1000,
                  "duration": 1200,
                  "text": "Hello world",
                  "syllabus": [
                    { "text": "Hel", "time": 1000, "duration": 300, "part": true },
                    { "text": "lo", "time": 1300, "duration": 300, "part": false },
                    { "text": "world", "time": 1700, "duration": 500, "part": false }
                  ]
                }
              ]
            }
            """;

        var result = KpoeLyricsParser.Parse(json);
        Assert.NotNull(result);
        Assert.True(result!.IsWordSynced);
        Assert.Equal("Apple Music", result.ProviderLabel);
        Assert.Equal("Hello", result.Title);
        Assert.Equal("Adele", result.Artist);
        Assert.Equal(180.0, result.DurationSeconds);

        var line = Assert.Single(result.Lines);
        Assert.Equal("Hello world", line.Text);
        Assert.NotNull(line.Words);
        Assert.Equal(3, line.Words!.Count);
        Assert.Equal("Hel", line.Words[0].Text);
        Assert.Equal(0, line.Words[0].CharStart);
        Assert.Equal(3, line.Words[0].CharLength);
        Assert.Equal("lo", line.Words[1].Text);
        Assert.Equal(3, line.Words[1].CharStart);
        Assert.Equal(2, line.Words[1].CharLength);
        Assert.Equal("world", line.Words[2].Text);
        Assert.Equal(6, line.Words[2].CharStart);
        Assert.Equal(5, line.Words[2].CharLength);
    }

    [Fact]
    public void Parse_AcceptsDataLyricsAndDataArrayShapes()
    {
        const string shape1 = """{"data":{"lyrics":[{"time":1000,"duration":1000,"text":"Shape one"}]}}""";
        const string shape2 = """{"data":[{"time":2000,"duration":1000,"text":"Shape two"}]}""";

        var r1 = KpoeLyricsParser.Parse(shape1);
        var r2 = KpoeLyricsParser.Parse(shape2);

        Assert.NotNull(r1);
        Assert.Equal("Shape one", r1!.Lines[0].Text);
        Assert.NotNull(r2);
        Assert.Equal("Shape two", r2!.Lines[0].Text);
    }

    [Fact]
    public void Parse_CjkLineWithoutSpaces_DoesNotInsertPhantomSpaces()
    {
        const string json = """
            {
              "type": "Word",
              "lyrics": [
                {
                  "time": 1000,
                  "duration": 1000,
                  "text": "世界你好",
                  "syllabus": [
                    { "text": "世", "time": 1000, "duration": 250, "part": false },
                    { "text": "界", "time": 1250, "duration": 250, "part": false },
                    { "text": "你", "time": 1500, "duration": 250, "part": false },
                    { "text": "好", "time": 1750, "duration": 250, "part": false }
                  ]
                }
              ]
            }
            """;

        var result = KpoeLyricsParser.Parse(json);
        Assert.NotNull(result);
        var line = Assert.Single(result!.Lines);
        Assert.Equal("世界你好", line.Text);
        Assert.Equal(4, line.Words!.Count);
        Assert.Equal(0, line.Words[0].CharStart);
        Assert.Equal(1, line.Words[1].CharStart);
        Assert.Equal(2, line.Words[2].CharStart);
        Assert.Equal(3, line.Words[3].CharStart);
    }

    [Fact]
    public void Parse_BackgroundVocalAndTransliteration_EmitsBackingLineAndSecondaryText()
    {
        const string json = """
            {
              "type": "Word",
              "lyrics": [
                {
                  "time": 1000,
                  "duration": 2000,
                  "text": "Main line",
                  "transliteration": { "text": "Romaji line" },
                  "syllabus": [
                    { "text": "Main", "time": 1000, "duration": 500 },
                    { "text": "line", "time": 1500, "duration": 500 },
                    { "text": "ooh", "time": 2000, "duration": 600, "isBackground": true }
                  ]
                },
                {
                  "time": 4000,
                  "duration": 1000,
                  "text": "Same",
                  "transliteration": { "text": "Same" }
                }
              ]
            }
            """;

        var result = KpoeLyricsParser.Parse(json);
        Assert.NotNull(result);
        Assert.Equal(3, result!.Lines.Count);

        var main = result.Lines.First(l => l.Text == "Main line");
        Assert.False(main.IsBackingVocal);
        Assert.Equal("Romaji line", main.SecondaryText);

        var backing = result.Lines.First(l => l.IsBackingVocal);
        Assert.Equal("ooh", backing.Text);

        var same = result.Lines.First(l => l.Text == "Same");
        Assert.Null(same.SecondaryText);
    }

    [Fact]
    public void Parse_LineTypePayload_SkipsSyllablesAndMarksLineSynced()
    {
        const string json = """
            {
              "type": "Line",
              "lyrics": [
                {
                  "time": 1000,
                  "duration": 2000,
                  "text": "Whole line",
                  "syllabus": [
                    { "text": "Whole", "time": 1000, "duration": 500 },
                    { "text": "line", "time": 1500, "duration": 500 }
                  ]
                }
              ]
            }
            """;

        var result = KpoeLyricsParser.Parse(json);
        Assert.NotNull(result);
        Assert.False(result!.IsWordSynced);
        Assert.Null(result.Lines[0].Words);
    }

    [Fact]
    public void Parse_ZeroDurationAndOverlappingSyllables_ProducesSafeFiniteSpans()
    {
        const string json = """
            {
              "type": "Word",
              "lyrics": [
                {
                  "time": 1000,
                  "duration": 1000,
                  "text": "One two three",
                  "syllabus": [
                    { "text": "One", "time": 1000, "duration": 0 },
                    { "text": "two", "time": 1100, "duration": 800 },
                    { "text": "three", "time": 1300, "duration": 400 }
                  ]
                }
              ]
            }
            """;

        var result = KpoeLyricsParser.Parse(json);
        Assert.NotNull(result);
        var words = result!.Lines[0].Words!;
        Assert.Equal(3, words.Count);
        foreach (var w in words)
        {
            Assert.NotNull(w.End);
            Assert.True(w.End >= w.Start);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{bad")]
    [InlineData("{\"lyrics\":[]}")]
    public void Parse_MalformedOrEmptyJson_ReturnsNull(string? json)
    {
        Assert.Null(KpoeLyricsParser.Parse(json));
    }

    [Fact]
    public void ToMilliseconds_MatchesAmLyricsIntegerVsFractionalSecondsRule()
    {
        using var doc = JsonDocument.Parse("""[1500, 1.5, "2400", -5]""");
        var arr = doc.RootElement;
        Assert.Equal(1500.0, KpoeLyricsParser.ToMilliseconds(arr[0]), 6);
        Assert.Equal(1500.0, KpoeLyricsParser.ToMilliseconds(arr[1]), 6);
        Assert.Equal(2400.0, KpoeLyricsParser.ToMilliseconds(arr[2]), 6);
        Assert.Equal(0.0, KpoeLyricsParser.ToMilliseconds(arr[3]), 6);
    }

    [Fact]
    public void Parse_MixedCjkLatinAndSpacedKorean_PreservesNaturalSpacing()
    {
        const string json = """
            {
              "type": "Word",
              "lyrics": [
                {
                  "time": 1000,
                  "duration": 1500,
                  "text": "사랑해 baby",
                  "syllabus": [
                    { "text": "사", "time": 1000, "duration": 200, "part": false },
                    { "text": "랑", "time": 1200, "duration": 200, "part": false },
                    { "text": "해", "time": 1400, "duration": 200, "part": false },
                    { "text": "baby", "time": 1700, "duration": 400, "part": false }
                  ]
                },
                {
                  "time": 3000,
                  "duration": 1500,
                  "text": "사랑해 너를",
                  "syllabus": [
                    { "text": "사", "time": 3000, "duration": 200, "part": false },
                    { "text": "랑", "time": 3200, "duration": 200, "part": false },
                    { "text": "해 ", "time": 3400, "duration": 200, "part": false },
                    { "text": "너", "time": 3700, "duration": 200, "part": false },
                    { "text": "를", "time": 3900, "duration": 200, "part": false }
                  ]
                }
              ]
            }
            """;

        var result = KpoeLyricsParser.Parse(json);
        Assert.NotNull(result);
        Assert.Equal("사랑해 baby", result!.Lines[0].Text);
        Assert.Equal("사랑해 너를", result.Lines[1].Text);
    }

    [Fact]
    public void Parse_AsciiApostropheAndNestedDataMetadata_HandledCleanly()
    {
        const string json = """
            {
              "data": {
                "type": "Word",
                "metadata": { "source": "apple", "title": "Nested", "artist": "Art", "duration": "180" },
                "lyrics": [
                  {
                    "time": 1000,
                    "duration": 1000,
                    "text": "I'm home",
                    "syllabus": [
                      { "text": "I", "time": 1000, "duration": 250, "part": false },
                      { "text": "'m", "time": 1250, "duration": 250, "part": false },
                      { "text": "home", "time": 1500, "duration": 500, "part": false }
                    ]
                  }
                ]
              }
            }
            """;

        var result = KpoeLyricsParser.Parse(json);
        Assert.NotNull(result);
        Assert.True(result!.IsWordSynced);
        Assert.Equal("Apple Music", result.ProviderLabel);
        Assert.Equal("Nested", result.Title);
        Assert.Equal(180.0, result.DurationSeconds);
        Assert.Equal("I'm home", result.Lines[0].Text);
    }
}
