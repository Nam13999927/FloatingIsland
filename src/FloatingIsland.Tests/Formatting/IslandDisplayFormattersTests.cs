using FloatingIsland.Core.Formatting;

namespace FloatingIsland.Tests.Formatting;

public sealed class IslandDisplayFormattersTests
{
    [Theory]
    [InlineData(0, 0L, "0 files · 0 B")]
    [InlineData(1, 2048L, "1 file · 2.0 KB")]
    [InlineData(3, 14_889_779L, "3 files · 14.2 MB")]
    [InlineData(2, 2_147_483_648L, "2 files · 2.00 GB")]
    public void FormatFileTraySummary_FormatsCountAndSize(int count, long bytes, string expected)
    {
        Assert.Equal(expected, IslandDisplayFormatters.FormatFileTraySummary(count, bytes));
    }

    [Fact]
    public void FormatTrackDuration_ReturnsPlaceholderForUnknownOrZero()
    {
        Assert.Equal("--:--", IslandDisplayFormatters.FormatTrackDuration(TimeSpan.Zero));
        Assert.Equal("--:--", IslandDisplayFormatters.FormatTrackDuration(TimeSpan.FromSeconds(-5)));
        Assert.Equal("3:45", IslandDisplayFormatters.FormatTrackDuration(TimeSpan.FromSeconds(225)));
        Assert.Equal("1:01:05", IslandDisplayFormatters.FormatTrackDuration(TimeSpan.FromSeconds(3665)));
    }

    [Fact]
    public void FormatNoteSidebarTimestamp_SameDayShowsTime_EarlierDayShowsDate()
    {
        var now = new DateTimeOffset(2026, 12, 23, 18, 0, 0, TimeSpan.FromHours(7));
        var sameDay = new DateTimeOffset(2026, 12, 23, 14, 5, 0, TimeSpan.FromHours(7));
        var earlierDay = new DateTimeOffset(2026, 12, 22, 9, 30, 0, TimeSpan.FromHours(7));

        Assert.Equal("14:05", IslandDisplayFormatters.FormatNoteSidebarTimestamp(sameDay, now));
        Assert.Equal("22/12 09:30", IslandDisplayFormatters.FormatNoteSidebarTimestamp(earlierDay, now));
    }

    [Fact]
    public void FormatNoteSavedStatus_FormatsSavedWithTime()
    {
        var saved = new DateTimeOffset(2026, 12, 23, 14, 5, 0, TimeSpan.FromHours(7));
        Assert.Equal("Saved · 14:05", IslandDisplayFormatters.FormatNoteSavedStatus(saved));
    }
}
