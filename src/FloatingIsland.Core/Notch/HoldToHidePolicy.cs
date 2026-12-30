using FloatingIsland.Core.Config;

namespace FloatingIsland.Core.Notch;

[Flags]
public enum HoldToHideModifierFlags
{
    None = 0,
    Control = 1,
    Alt = 2,
    Shift = 4,
    Win = 8
}

public readonly record struct HoldKeyDecision(bool IsHoldActive, bool ShouldSwallow, bool StateChanged);

public static class HoldToHidePolicy
{
    public const double ArmingPaddingDip = 36.0;
    public const double ArmingBottomPaddingDip = 10.0;
    public const int VkZ = 0x5A;
    public const int VkLMenu = 0xA4;
    public const int VkLControl = 0xA2;
    public const int VkLShift = 0xA0;
    public const int VkCapsLock = 0x14;

    public static int GetVirtualKeyCode(HoldToHideKey key) => key switch
    {
        HoldToHideKey.Z => VkZ,
        HoldToHideKey.LeftAlt => VkLMenu,
        HoldToHideKey.LeftCtrl => VkLControl,
        HoldToHideKey.LeftShift => VkLShift,
        HoldToHideKey.CapsLock => VkCapsLock,
        _ => VkZ
    };

    public static bool ShouldSwallowKeyEvents(HoldToHideKey key) =>
        key is HoldToHideKey.Z or HoldToHideKey.CapsLock;

    public static bool HasDisallowedModifiers(HoldToHideKey key, HoldToHideModifierFlags activeModifiers) => key switch
    {
        HoldToHideKey.Z or HoldToHideKey.CapsLock => activeModifiers != HoldToHideModifierFlags.None,
        HoldToHideKey.LeftAlt => (activeModifiers & ~HoldToHideModifierFlags.Alt) != 0,
        HoldToHideKey.LeftCtrl => (activeModifiers & ~HoldToHideModifierFlags.Control) != 0,
        HoldToHideKey.LeftShift => (activeModifiers & ~HoldToHideModifierFlags.Shift) != 0,
        _ => activeModifiers != HoldToHideModifierFlags.None
    };

    public static bool ShouldArmHook(
        bool featureEnabled,
        NotchVisualState visualState,
        bool isTypingInIslandTextBox,
        bool isCurrentlyHoldActive,
        double cursorCanvasDipX,
        double cursorCanvasDipY,
        LogicalRect currentShellRect,
        LogicalRect? satelliteRect,
        LogicalRect? batteryPopoverRect,
        LogicalRect? topTriggerStripRect,
        double paddingDip = ArmingPaddingDip,
        double bottomPaddingDip = ArmingBottomPaddingDip,
        bool hasExternalTextCaret = false)
    {
        if (!featureEnabled || visualState == NotchVisualState.Hidden)
            return false;

        if (isCurrentlyHoldActive)
            return true;

        if (isTypingInIslandTextBox)
            return false;

        var union = currentShellRect;
        if (satelliteRect is { Width: > 0, Height: > 0 } sat)
            union = union.Union(sat);
        if (batteryPopoverRect is { Width: > 0, Height: > 0 } pop)
            union = union.Union(pop);
        if (topTriggerStripRect is { Width: > 0, Height: > 0 } strip)
            union = union.Union(strip);

        double hPad = Math.Max(0.0, paddingDip);
        double bPad = Math.Max(0.0, bottomPaddingDip);
        double left = union.Left - hPad;
        double top = Math.Max(0.0, union.Top - hPad);
        double right = union.Right + hPad;
        double bottom = union.Bottom + bPad;
        var armRect = new LogicalRect(left, top, Math.Max(0.0, right - left), Math.Max(0.0, bottom - top));

        if (!armRect.Contains(cursorCanvasDipX, cursorCanvasDipY))
            return false;

        if (hasExternalTextCaret && !union.Contains(cursorCanvasDipX, cursorCanvasDipY))
            return false;

        return true;
    }

    public static HoldKeyDecision EvaluateKeyEvent(
        HoldToHideKey configuredKey,
        int vkCode,
        bool isKeyDown,
        bool isKeyUp,
        bool isInjected,
        HoldToHideModifierFlags activeModifiers,
        bool isCurrentlyHoldActive)
    {
        if (isInjected || vkCode != GetVirtualKeyCode(configuredKey))
            return new HoldKeyDecision(isCurrentlyHoldActive, false, false);

        bool swallow = ShouldSwallowKeyEvents(configuredKey);

        if (isKeyDown)
        {
            if (isCurrentlyHoldActive)
                return new HoldKeyDecision(true, swallow, false);

            if (HasDisallowedModifiers(configuredKey, activeModifiers))
                return new HoldKeyDecision(false, false, false);

            return new HoldKeyDecision(true, swallow, true);
        }

        if (isKeyUp)
        {
            if (isCurrentlyHoldActive)
                return new HoldKeyDecision(false, swallow, true);

            return new HoldKeyDecision(false, false, false);
        }

        return new HoldKeyDecision(isCurrentlyHoldActive, false, false);
    }
}
