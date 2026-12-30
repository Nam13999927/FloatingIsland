using System.Text.Json;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Notch;
using FloatingIsland.Core.UI;

namespace FloatingIsland.Tests.Notch;

public sealed class HoldToHidePolicyTests
{
    [Fact]
    public void EvaluateKeyEvent_Z_PressRepeatRelease_SwallowsAndToggles()
    {
        var down = HoldToHidePolicy.EvaluateKeyEvent(
            HoldToHideKey.Z, HoldToHidePolicy.VkZ,
            isKeyDown: true, isKeyUp: false, isInjected: false,
            HoldToHideModifierFlags.None, isCurrentlyHoldActive: false);
        Assert.Equal(new HoldKeyDecision(true, true, true), down);

        var repeat = HoldToHidePolicy.EvaluateKeyEvent(
            HoldToHideKey.Z, HoldToHidePolicy.VkZ,
            isKeyDown: true, isKeyUp: false, isInjected: false,
            HoldToHideModifierFlags.None, isCurrentlyHoldActive: true);
        Assert.Equal(new HoldKeyDecision(true, true, false), repeat);

        var up = HoldToHidePolicy.EvaluateKeyEvent(
            HoldToHideKey.Z, HoldToHidePolicy.VkZ,
            isKeyDown: false, isKeyUp: true, isInjected: false,
            HoldToHideModifierFlags.None, isCurrentlyHoldActive: true);
        Assert.Equal(new HoldKeyDecision(false, true, true), up);

        var strayUp = HoldToHidePolicy.EvaluateKeyEvent(
            HoldToHideKey.Z, HoldToHidePolicy.VkZ,
            isKeyDown: false, isKeyUp: true, isInjected: false,
            HoldToHideModifierFlags.None, isCurrentlyHoldActive: false);
        Assert.Equal(new HoldKeyDecision(false, false, false), strayUp);
    }

    [Theory]
    [InlineData(HoldToHideModifierFlags.Control)]
    [InlineData(HoldToHideModifierFlags.Alt)]
    [InlineData(HoldToHideModifierFlags.Shift)]
    [InlineData(HoldToHideModifierFlags.Win)]
    public void EvaluateKeyEvent_Z_WithAnyModifier_IgnoresAndDoesNotSwallow(HoldToHideModifierFlags mod)
    {
        var down = HoldToHidePolicy.EvaluateKeyEvent(
            HoldToHideKey.Z, HoldToHidePolicy.VkZ,
            isKeyDown: true, isKeyUp: false, isInjected: false,
            mod, isCurrentlyHoldActive: false);
        Assert.Equal(new HoldKeyDecision(false, false, false), down);

        var up = HoldToHidePolicy.EvaluateKeyEvent(
            HoldToHideKey.Z, HoldToHidePolicy.VkZ,
            isKeyDown: false, isKeyUp: true, isInjected: false,
            mod, isCurrentlyHoldActive: false);
        Assert.Equal(new HoldKeyDecision(false, false, false), up);
    }

    [Fact]
    public void EvaluateKeyEvent_InjectedKeystroke_IsIgnoredAndNeverSwallowed()
    {
        var down = HoldToHidePolicy.EvaluateKeyEvent(
            HoldToHideKey.Z, HoldToHidePolicy.VkZ,
            isKeyDown: true, isKeyUp: false, isInjected: true,
            HoldToHideModifierFlags.None, isCurrentlyHoldActive: false);
        Assert.Equal(new HoldKeyDecision(false, false, false), down);

        var upWhileActive = HoldToHidePolicy.EvaluateKeyEvent(
            HoldToHideKey.Z, HoldToHidePolicy.VkZ,
            isKeyDown: false, isKeyUp: true, isInjected: true,
            HoldToHideModifierFlags.None, isCurrentlyHoldActive: true);
        Assert.Equal(new HoldKeyDecision(true, false, false), upWhileActive);
    }

    [Fact]
    public void EvaluateKeyEvent_CapsLock_SwallowsWithoutModifiersAndIgnoresShift()
    {
        var down = HoldToHidePolicy.EvaluateKeyEvent(
            HoldToHideKey.CapsLock, HoldToHidePolicy.VkCapsLock,
            isKeyDown: true, isKeyUp: false, isInjected: false,
            HoldToHideModifierFlags.None, isCurrentlyHoldActive: false);
        Assert.Equal(new HoldKeyDecision(true, true, true), down);

        var shifted = HoldToHidePolicy.EvaluateKeyEvent(
            HoldToHideKey.CapsLock, HoldToHidePolicy.VkCapsLock,
            isKeyDown: true, isKeyUp: false, isInjected: false,
            HoldToHideModifierFlags.Shift, isCurrentlyHoldActive: false);
        Assert.Equal(new HoldKeyDecision(false, false, false), shifted);
    }

    [Theory]
    [InlineData(HoldToHideKey.LeftAlt, HoldToHidePolicy.VkLMenu, HoldToHideModifierFlags.Alt, HoldToHideModifierFlags.Control)]
    [InlineData(HoldToHideKey.LeftCtrl, HoldToHidePolicy.VkLControl, HoldToHideModifierFlags.Control, HoldToHideModifierFlags.Shift)]
    [InlineData(HoldToHideKey.LeftShift, HoldToHidePolicy.VkLShift, HoldToHideModifierFlags.Shift, HoldToHideModifierFlags.Control)]
    public void EvaluateKeyEvent_ModifierKeys_ActivateWithoutSwallowingAndRejectOtherModifiers(
        HoldToHideKey key,
        int vk,
        HoldToHideModifierFlags ownFlag,
        HoldToHideModifierFlags otherFlag)
    {
        var down = HoldToHidePolicy.EvaluateKeyEvent(
            key, vk, isKeyDown: true, isKeyUp: false, isInjected: false,
            ownFlag, isCurrentlyHoldActive: false);
        Assert.Equal(new HoldKeyDecision(true, false, true), down);

        var up = HoldToHidePolicy.EvaluateKeyEvent(
            key, vk, isKeyDown: false, isKeyUp: true, isInjected: false,
            HoldToHideModifierFlags.None, isCurrentlyHoldActive: true);
        Assert.Equal(new HoldKeyDecision(false, false, true), up);

        var combo = HoldToHidePolicy.EvaluateKeyEvent(
            key, vk, isKeyDown: true, isKeyUp: false, isInjected: false,
            ownFlag | otherFlag, isCurrentlyHoldActive: false);
        Assert.Equal(new HoldKeyDecision(false, false, false), combo);
    }

    [Fact]
    public void ShouldArmHook_RespectsGeometryFlagsAndActiveHold()
    {
        var shell = new LogicalRect(260, 0, 200, 36);
        var sat = new LogicalRect(470, 0, 96, 36);
        var popover = new LogicalRect(260, 44, 300, 120);
        var strip = new LogicalRect(250, 0, 220, 4);

        // Inside shell
        Assert.True(HoldToHidePolicy.ShouldArmHook(true, NotchVisualState.FullPill, false, false, 350, 18, shell, null, null, null));
        // Inside +36 DIP horizontal / +10 DIP bottom padding
        Assert.True(HoldToHidePolicy.ShouldArmHook(true, NotchVisualState.FullPill, false, false, 224, 46, shell, null, null, null));
        // Outside +36 DIP horizontal / +10 DIP bottom padding
        Assert.False(HoldToHidePolicy.ShouldArmHook(true, NotchVisualState.FullPill, false, false, 223, 18, shell, null, null, null));
        Assert.False(HoldToHidePolicy.ShouldArmHook(true, NotchVisualState.FullPill, false, false, 350, 47, shell, null, null, null));
        // Inside satellite + padding
        Assert.True(HoldToHidePolicy.ShouldArmHook(true, NotchVisualState.FullPill, false, false, 600, 20, shell, sat, null, null));
        // Inside battery popover + padding
        Assert.True(HoldToHidePolicy.ShouldArmHook(true, NotchVisualState.Expanded, false, false, 400, 174, shell, null, popover, null));
        Assert.False(HoldToHidePolicy.ShouldArmHook(true, NotchVisualState.Expanded, false, false, 400, 175, shell, null, popover, null));
        // Inside top trigger strip + padding
        Assert.True(HoldToHidePolicy.ShouldArmHook(true, NotchVisualState.AutoHidden, false, false, 220, 10, new LogicalRect(310, 0, 100, 3), null, null, strip));
        // Hidden state disarms even when inside and held
        Assert.False(HoldToHidePolicy.ShouldArmHook(true, NotchVisualState.Hidden, false, true, 350, 18, shell, null, null, null));
        // Feature disabled disarms
        Assert.False(HoldToHidePolicy.ShouldArmHook(false, NotchVisualState.FullPill, false, true, 350, 18, shell, null, null, null));
        // Typing in island textbox disarms when not held
        Assert.False(HoldToHidePolicy.ShouldArmHook(true, NotchVisualState.Expanded, true, false, 350, 18, shell, null, null, null));
        // Active hold keeps hook armed even far away
        Assert.True(HoldToHidePolicy.ShouldArmHook(true, NotchVisualState.FullPill, false, true, 10, 480, shell, null, null, null));
    }

    [Fact]
    public void ShouldArmHook_ExternalTextCaret_BlocksOuterHaloButAllowsDirectlyOverShell()
    {
        var shell = new LogicalRect(260, 0, 200, 36);

        // In horizontal padding halo while typing in another app -> must NOT arm
        Assert.False(HoldToHidePolicy.ShouldArmHook(
            true, NotchVisualState.FullPill, false, false, 230, 18, shell, null, null, null,
            hasExternalTextCaret: true));

        // In bottom padding halo (e.g. browser address bar) while typing in another app -> must NOT arm
        Assert.False(HoldToHidePolicy.ShouldArmHook(
            true, NotchVisualState.FullPill, false, false, 350, 44, shell, null, null, null,
            hasExternalTextCaret: true));

        // Directly over the island shell -> still arms even when another app has a caret
        Assert.True(HoldToHidePolicy.ShouldArmHook(
            true, NotchVisualState.FullPill, false, false, 350, 18, shell, null, null, null,
            hasExternalTextCaret: true));
    }

    [Fact]
    public void SettingsStore_RoundTripsHoldToHideAndNormalizesInvalidEnum()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"fi-h2h-{Guid.NewGuid():N}.json");
        try
        {
            var store = new SettingsStore(tempPath);
            var settings = new AppSettings
            {
                HoldToHideEnabled = false,
                HoldToHideKey = HoldToHideKey.CapsLock
            };
            store.Save(settings);

            var loaded = store.Load();
            Assert.False(loaded.HoldToHideEnabled);
            Assert.Equal(HoldToHideKey.CapsLock, loaded.HoldToHideKey);

            // Simulate corrupted enum value on disk
            File.WriteAllText(tempPath, JsonSerializer.Serialize(new { holdToHideEnabled = true, holdToHideKey = 999 }));
            var normalized = store.Load();
            Assert.True(normalized.HoldToHideEnabled);
            Assert.Equal(HoldToHideKey.Z, normalized.HoldToHideKey);

            // Direct clamp helper
            normalized.HoldToHideKey = (HoldToHideKey)123;
            HoldToHideSettingsClamp.Normalize(normalized);
            Assert.Equal(HoldToHideKey.Z, normalized.HoldToHideKey);
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    [Fact]
    public void SettingsSearchIndex_FindsHoldToHideEntry()
    {
        Assert.Contains(SettingsSearchIndex.Search("tam an"), e => e.Id == "general.holdtohide");
        Assert.Contains(SettingsSearchIndex.Search("xuyen chuot"), e => e.Id == "general.holdtohide");
    }
}
