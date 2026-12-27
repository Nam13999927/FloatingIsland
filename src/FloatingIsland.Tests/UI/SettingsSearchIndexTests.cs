using FloatingIsland.Core.UI;

namespace FloatingIsland.Tests.UI;

public sealed class SettingsSearchIndexTests
{
    [Theory]
    [InlineData("phim tat", SettingsSectionId.Capture, SettingsSubPageId.None)]
    [InlineData("kinh long", SettingsSectionId.Appearance, SettingsSubPageId.None)]
    [InlineData("telegram", SettingsSectionId.AiAgents, SettingsSubPageId.TelegramBot)]
    [InlineData("loi bai hat", SettingsSectionId.MediaClock, SettingsSubPageId.None)]
    [InlineData("do lech", SettingsSectionId.MediaClock, SettingsSubPageId.LyricsOffsets)]
    [InlineData("da sao chep", SettingsSectionId.Clipboard, SettingsSubPageId.None)]
    [InlineData("nho muc", SettingsSectionId.General, SettingsSubPageId.None)]
    [InlineData("driver json", SettingsSectionId.Battery, SettingsSubPageId.BatteryAdvanced)]
    [InlineData("thiet bi tin cay", SettingsSectionId.LocalSend, SettingsSubPageId.LocalSendDevices)]
    [InlineData("cap nhat", SettingsSectionId.General, SettingsSubPageId.AboutUpdate)]
    [InlineData("độ lệch lời", SettingsSectionId.MediaClock, SettingsSubPageId.LyricsOffsets)]
    [InlineData("ĐỒNG HỒ 24 GIỜ", SettingsSectionId.MediaClock, SettingsSubPageId.None)]
    public void Search_MatchesVietnameseWithoutDiacriticsAndRelocatedItems(
        string query, SettingsSectionId expectedSection, SettingsSubPageId expectedSubPage)
    {
        var results = SettingsSearchIndex.Search(query);
        Assert.Contains(results, r => r.Section == expectedSection && r.SubPage == expectedSubPage);
    }

    [Fact]
    public void NormalizeVietnamese_FoldsDiacriticsAndDStroke()
    {
        Assert.Equal("do lech loi bai hat", SettingsSearchIndex.NormalizeVietnamese("  Độ lệch   lời bài hát "));
        Assert.Equal("dong ho 24 gio", SettingsSearchIndex.NormalizeVietnamese("Đồng hồ 24 giờ"));
        Assert.Equal(string.Empty, SettingsSearchIndex.NormalizeVietnamese("   "));
    }

    [Fact]
    public void Search_EmptyOrWhitespace_ReturnsEmpty()
    {
        Assert.Empty(SettingsSearchIndex.Search(null));
        Assert.Empty(SettingsSearchIndex.Search(""));
        Assert.Empty(SettingsSearchIndex.Search("   "));
    }

    [Fact]
    public void Search_RanksTitlePrefixAboveKeywordMatch()
    {
        var results = SettingsSearchIndex.Search("clipboard");
        Assert.NotEmpty(results);
        Assert.StartsWith("Clipboard", results[0].Title, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Search_SupportsMultiTokenAndAcrossTitleAndKeywords()
    {
        var results = SettingsSearchIndex.Search("mic rieng tu");
        Assert.Contains(results, r => r.Section == SettingsSectionId.IndicatorsPrivacy && r.SubPage == SettingsSubPageId.None);
    }

    [Fact]
    public void AllEntries_HaveUniqueIdsValidParentsAndCoverEveryRootAndSubPage()
    {
        var ids = SettingsSearchIndex.AllEntries.Select(e => e.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());

        foreach (SettingsSectionId sec in Enum.GetValues<SettingsSectionId>())
            Assert.Contains(SettingsSearchIndex.AllEntries, e => e.Section == sec);

        foreach (SettingsSubPageId sub in Enum.GetValues<SettingsSubPageId>())
        {
            if (sub == SettingsSubPageId.None) continue;
            var parent = SettingsNavigationRouter.GetParentSection(sub);
            Assert.Contains(SettingsSearchIndex.AllEntries, e => e.SubPage == sub && e.Section == parent);
        }

        Assert.All(SettingsSearchIndex.AllEntries, e =>
        {
            Assert.DoesNotContain("bot_token", e.Keywords, StringComparison.OrdinalIgnoreCase);
            Assert.False(string.IsNullOrWhiteSpace(e.Title));
            Assert.False(string.IsNullOrWhiteSpace(e.Breadcrumb));
        });
    }
}
