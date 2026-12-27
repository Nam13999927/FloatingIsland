using FloatingIsland.Core.UI;

namespace FloatingIsland.Tests.UI;

public sealed class SettingsNavigationTests
{
    [Theory]
    [InlineData("DynamicIsland", SettingsSectionId.Appearance)]
    [InlineData("SystemFlyouts", SettingsSectionId.IndicatorsPrivacy)]
    [InlineData("Telegram", SettingsSectionId.AiAgents)]
    [InlineData("About", SettingsSectionId.General)]
    [InlineData("battery", SettingsSectionId.Battery)]
    [InlineData("MediaClock", SettingsSectionId.MediaClock)]
    [InlineData("General", SettingsSectionId.General)]
    [InlineData("Appearance", SettingsSectionId.Appearance)]
    [InlineData("IndicatorsPrivacy", SettingsSectionId.IndicatorsPrivacy)]
    [InlineData("Capture", SettingsSectionId.Capture)]
    [InlineData("Clipboard", SettingsSectionId.Clipboard)]
    [InlineData("LocalSend", SettingsSectionId.LocalSend)]
    [InlineData("AiAgents", SettingsSectionId.AiAgents)]
    public void TryParseSectionId_HandlesCurrentAndLegacyNames(string raw, SettingsSectionId expected)
    {
        Assert.True(SettingsNavigationRouter.TryParseSectionId(raw, out var actual));
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("UnknownSection")]
    public void TryParseSectionId_RejectsInvalidValues(string? raw)
    {
        Assert.False(SettingsNavigationRouter.TryParseSectionId(raw, out _));
    }

    [Fact]
    public void ResolveInitialDestination_DeepLinkOverridesRememberedSection()
    {
        var about = SettingsNavigationRouter.ResolveInitialDestination(true, "Capture", "About");
        Assert.Equal(new SettingsDestination(SettingsSectionId.General, SettingsSubPageId.AboutUpdate), about);

        var battery = SettingsNavigationRouter.ResolveInitialDestination(false, "Clipboard", "Battery");
        Assert.Equal(new SettingsDestination(SettingsSectionId.Battery, SettingsSubPageId.None), battery);

        var telegram = SettingsNavigationRouter.ResolveInitialDestination(true, "General", "Telegram");
        Assert.Equal(new SettingsDestination(SettingsSectionId.AiAgents, SettingsSubPageId.TelegramBot), telegram);

        var legacyIsland = SettingsNavigationRouter.ResolveInitialDestination(true, "General", "DynamicIsland");
        Assert.Equal(new SettingsDestination(SettingsSectionId.Appearance, SettingsSubPageId.None), legacyIsland);
    }

    [Fact]
    public void ResolveInitialDestination_RestoresOnlyWhenEnabledAndValid()
    {
        Assert.Equal(
            new SettingsDestination(SettingsSectionId.LocalSend, SettingsSubPageId.None),
            SettingsNavigationRouter.ResolveInitialDestination(true, "LocalSend", null));
        Assert.Equal(
            new SettingsDestination(SettingsSectionId.Appearance, SettingsSubPageId.None),
            SettingsNavigationRouter.ResolveInitialDestination(true, "DynamicIsland", null));
        Assert.Equal(
            new SettingsDestination(SettingsSectionId.AiAgents, SettingsSubPageId.None),
            SettingsNavigationRouter.ResolveInitialDestination(true, "Telegram", null));
        Assert.Equal(
            new SettingsDestination(SettingsSectionId.General, SettingsSubPageId.None),
            SettingsNavigationRouter.ResolveInitialDestination(false, "LocalSend", null));
        Assert.Equal(
            new SettingsDestination(SettingsSectionId.General, SettingsSubPageId.None),
            SettingsNavigationRouter.ResolveInitialDestination(true, "CorruptValue", null));
        Assert.Equal(
            new SettingsDestination(SettingsSectionId.General, SettingsSubPageId.None),
            SettingsNavigationRouter.ResolveInitialDestination(true, null, null));
    }

    [Theory]
    [InlineData(SettingsSubPageId.AboutUpdate, SettingsSectionId.General)]
    [InlineData(SettingsSubPageId.LyricsOffsets, SettingsSectionId.MediaClock)]
    [InlineData(SettingsSubPageId.BatteryAdvanced, SettingsSectionId.Battery)]
    [InlineData(SettingsSubPageId.LocalSendDevices, SettingsSectionId.LocalSend)]
    [InlineData(SettingsSubPageId.TelegramBot, SettingsSectionId.AiAgents)]
    public void GetParentSection_ReturnsExpectedParent(SettingsSubPageId subPage, SettingsSectionId expected)
    {
        Assert.Equal(expected, SettingsNavigationRouter.GetParentSection(subPage));
    }

    [Fact]
    public void GetWindowTitle_ReflectsRootOrSubPage()
    {
        Assert.Equal("Cài đặt FloatingIsland — Giao diện & Đảo",
            SettingsNavigationRouter.GetWindowTitle(SettingsSectionId.Appearance, SettingsSubPageId.None));
        Assert.Equal("Cài đặt FloatingIsland — Giới thiệu & Cập nhật",
            SettingsNavigationRouter.GetWindowTitle(SettingsSectionId.General, SettingsSubPageId.AboutUpdate));
    }
}
