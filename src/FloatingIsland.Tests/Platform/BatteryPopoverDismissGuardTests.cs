using FloatingIsland.Platform.Windowing;
using Xunit;

namespace FloatingIsland.Tests.Platform;

public sealed class BatteryPopoverDismissGuardTests
{
    private sealed class FakeHookBackend : IBatteryDismissHookBackend
    {
        public bool FailMouseInstall { get; set; }
        public bool FailKeyboardInstall { get; set; }
        public bool MouseInstalled { get; private set; }
        public bool KeyboardInstalled { get; private set; }
        public int MouseUnhookCount { get; private set; }
        public int KeyboardUnhookCount { get; private set; }
        public Func<int, int, bool>? MouseDownCallback { get; private set; }
        public Func<int, bool>? KeyDownCallback { get; private set; }
        public IntPtr CurrentForeground { get; set; } = new(100);

        public bool InstallMouseHook(Func<int, int, bool> onMouseDown)
        {
            if (FailMouseInstall)
                return false;
            MouseInstalled = true;
            MouseDownCallback = onMouseDown;
            return true;
        }

        public bool InstallKeyboardHook(Func<int, bool> onKeyDown)
        {
            if (FailKeyboardInstall)
                return false;
            KeyboardInstalled = true;
            KeyDownCallback = onKeyDown;
            return true;
        }

        public void UninstallMouseHook()
        {
            if (MouseInstalled)
                MouseUnhookCount++;
            MouseInstalled = false;
            MouseDownCallback = null;
        }

        public void UninstallKeyboardHook()
        {
            if (KeyboardInstalled)
                KeyboardUnhookCount++;
            KeyboardInstalled = false;
            KeyDownCallback = null;
        }

        public IntPtr GetForegroundWindowHandle() => CurrentForeground;
    }

    [Fact]
    public void MouseDownOutsideBounds_InvokesDismissAndReturnsFalseToPassClickThrough()
    {
        var backend = new FakeHookBackend();
        int dismissed = 0;
        using var guard = new BatteryPopoverDismissGuard(backend);

        guard.Activate(new BatteryScreenRect(100, 100, 300, 200), new IntPtr(100), () => dismissed++);

        bool consumed = backend.MouseDownCallback!(50, 50);

        Assert.False(consumed);
        Assert.Equal(1, dismissed);
    }

    [Fact]
    public void MouseDownInsideBounds_DoesNotDismissAndPassesClickThrough()
    {
        var backend = new FakeHookBackend();
        int dismissed = 0;
        using var guard = new BatteryPopoverDismissGuard(backend);

        guard.Activate(new BatteryScreenRect(100, 100, 300, 200), new IntPtr(100), () => dismissed++);

        bool consumed = backend.MouseDownCallback!(150, 150);

        Assert.False(consumed);
        Assert.Equal(0, dismissed);
    }

    [Fact]
    public void EscapeKeyDown_InvokesDismissAndConsumesSingleShot_OtherKeysPassThrough()
    {
        var backend = new FakeHookBackend();
        int dismissed = 0;
        using var guard = new BatteryPopoverDismissGuard(backend);

        guard.Activate(new BatteryScreenRect(100, 100, 300, 200), new IntPtr(100), () => dismissed++);

        Assert.False(backend.KeyDownCallback!(0x41)); // 'A'
        Assert.Equal(0, dismissed);

        Assert.True(backend.KeyDownCallback!(0x1B)); // VK_ESCAPE
        Assert.Equal(1, dismissed);

        // Second Esc passes through (single-shot)
        Assert.False(backend.KeyDownCallback!(0x1B));
        Assert.Equal(1, dismissed);
    }

    [Fact]
    public void HookInstallPartialFailure_UnhooksPartialAndFallsBackWithoutActivating()
    {
        var backend = new FakeHookBackend { FailKeyboardInstall = true };
        using var guard = new BatteryPopoverDismissGuard(backend);

        guard.Activate(new BatteryScreenRect(100, 100, 300, 200), new IntPtr(100), () => { });

        Assert.True(guard.IsActive);
        Assert.False(guard.IsUsingHooks);
        Assert.False(backend.MouseInstalled);
        Assert.False(backend.KeyboardInstalled);
        Assert.Equal(1, backend.MouseUnhookCount);
    }

    [Fact]
    public void DeactivateAndDispose_AreIdempotent()
    {
        var backend = new FakeHookBackend();
        var guard = new BatteryPopoverDismissGuard(backend);

        guard.Activate(new BatteryScreenRect(100, 100, 300, 200), new IntPtr(100), () => { });
        guard.Deactivate();
        guard.Deactivate();
        guard.Dispose();
        guard.Dispose();

        Assert.False(guard.IsActive);
        Assert.Equal(1, backend.MouseUnhookCount);
        Assert.Equal(1, backend.KeyboardUnhookCount);
    }

    [Fact]
    public void MouseDownInEmptyCornerOutsideLShapedRegion_DismissesPopover()
    {
        var backend = new FakeHookBackend();
        int dismissed = 0;
        using var guard = new BatteryPopoverDismissGuard(backend);
        var region = new BatteryKeepOpenScreenRegion(
            ShellRect: new BatteryScreenRect(40, 0, 620, 264),
            PopoverRect: new BatteryScreenRect(252, 62, 392, 328),
            BridgeRect: new BatteryScreenRect(252, 50, 392, 12));

        guard.Activate(region, new IntPtr(100), () => dismissed++);

        // Inside popover / bridge / shell -> stay open
        Assert.False(backend.MouseDownCallback!(300, 300));
        Assert.False(backend.MouseDownCallback!(590, 56));
        Assert.False(backend.MouseDownCallback!(60, 100));
        Assert.Equal(0, dismissed);

        // Empty corner below left half of shell -> dismiss without swallowing click
        Assert.False(backend.MouseDownCallback!(100, 300));
        Assert.Equal(1, dismissed);
    }
}
