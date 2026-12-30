using FloatingIsland.Core.Config;
using FloatingIsland.Core.Notch;
using FloatingIsland.Platform.Windowing;

namespace FloatingIsland.Tests.Platform;

public sealed class HoldToHideKeyboardGuardTests
{
    private sealed class FakeHookBackend : IHoldToHideHookBackend
    {
        public int InstallCount { get; private set; }
        public int UninstallCount { get; private set; }
        public bool Installed { get; private set; }
        public HashSet<int> PressedKeys { get; } = new();
        private Func<int, bool, bool, bool, bool>? _callback;

        public bool InstallKeyboardHook(Func<int, bool, bool, bool, bool> onKeyEvent)
        {
            InstallCount++;
            Installed = true;
            _callback = onKeyEvent;
            return true;
        }

        public void UninstallKeyboardHook()
        {
            if (Installed)
                UninstallCount++;
            Installed = false;
            _callback = null;
        }

        public bool IsKeyDown(int vkCode) => PressedKeys.Contains(vkCode);

        public bool SendKey(int vkCode, bool isKeyDown, bool isKeyUp, bool isInjected = false)
        {
            if (isKeyDown) PressedKeys.Add(vkCode);
            if (isKeyUp) PressedKeys.Remove(vkCode);
            return _callback?.Invoke(vkCode, isKeyDown, isKeyUp, isInjected) ?? false;
        }
    }

    [Fact]
    public void ArmAndDisarm_InstallOnceAndRespectActiveHold()
    {
        var backend = new FakeHookBackend();
        using var guard = new HoldToHideKeyboardGuard(backend);
        var events = new List<bool>();
        guard.HoldStateChanged += events.Add;

        guard.Arm();
        guard.Arm();
        Assert.True(guard.IsArmed);
        Assert.Equal(1, backend.InstallCount);

        // Press Z -> activates hold and swallows
        Assert.True(backend.SendKey(HoldToHidePolicy.VkZ, isKeyDown: true, isKeyUp: false));
        Assert.True(guard.IsHoldActive);
        Assert.Equal(new[] { true }, events);

        // Soft disarm while hold active keeps hook installed
        guard.Disarm();
        Assert.True(guard.IsArmed);
        Assert.True(backend.Installed);
        Assert.Equal(0, backend.UninstallCount);

        // Repeat Z -> still swallowed, no duplicate event
        Assert.True(backend.SendKey(HoldToHidePolicy.VkZ, isKeyDown: true, isKeyUp: false));
        Assert.Equal(new[] { true }, events);

        // Release Z -> swallows and emits false
        Assert.True(backend.SendKey(HoldToHidePolicy.VkZ, isKeyDown: false, isKeyUp: true));
        Assert.False(guard.IsHoldActive);
        Assert.Equal(new[] { true, false }, events);

        // Now soft disarm uninstalls hook cleanly
        guard.Disarm();
        Assert.False(guard.IsArmed);
        Assert.False(backend.Installed);
        Assert.Equal(1, backend.UninstallCount);
    }

    [Fact]
    public void DisarmForce_ReleasesHoldAndUninstallsHook()
    {
        var backend = new FakeHookBackend();
        using var guard = new HoldToHideKeyboardGuard(backend);
        var events = new List<bool>();
        guard.HoldStateChanged += events.Add;

        guard.Arm();
        backend.SendKey(HoldToHidePolicy.VkZ, isKeyDown: true, isKeyUp: false);

        guard.Disarm(forceReleaseIfActive: true);
        Assert.False(guard.IsArmed);
        Assert.False(guard.IsHoldActive);
        Assert.Equal(1, backend.UninstallCount);
        Assert.Equal(new[] { true, false }, events);
    }

    [Fact]
    public void ReconcilePhysicalKeyState_ReleasesStuckHoldWhenKeyIsUp()
    {
        var backend = new FakeHookBackend();
        using var guard = new HoldToHideKeyboardGuard(backend);
        var events = new List<bool>();
        guard.HoldStateChanged += events.Add;

        guard.Arm();
        backend.SendKey(HoldToHidePolicy.VkZ, isKeyDown: true, isKeyUp: false);
        Assert.True(guard.IsHoldActive);

        // Key physically released without WM_KEYUP (e.g. UAC secure desktop)
        backend.PressedKeys.Clear();
        guard.ReconcilePhysicalKeyState();

        Assert.False(guard.IsHoldActive);
        Assert.Equal(new[] { true, false }, events);
    }

    [Fact]
    public void Configure_WhileActive_ReleasesHoldBeforeSwitchingKey()
    {
        var backend = new FakeHookBackend();
        using var guard = new HoldToHideKeyboardGuard(backend);
        var events = new List<bool>();
        guard.HoldStateChanged += events.Add;

        guard.Arm();
        backend.SendKey(HoldToHidePolicy.VkZ, isKeyDown: true, isKeyUp: false);
        Assert.True(guard.IsHoldActive);

        guard.Configure(HoldToHideKey.LeftAlt);
        Assert.False(guard.IsHoldActive);
        Assert.Equal(HoldToHideKey.LeftAlt, guard.ConfiguredKey);
        Assert.Equal(new[] { true, false }, events);
    }

    [Fact]
    public void CtrlZ_DoesNotActivateOrSwallow()
    {
        var backend = new FakeHookBackend();
        using var guard = new HoldToHideKeyboardGuard(backend);
        var events = new List<bool>();
        guard.HoldStateChanged += events.Add;

        guard.Arm();
        backend.PressedKeys.Add(0x11); // VK_CONTROL
        Assert.False(backend.SendKey(HoldToHidePolicy.VkZ, isKeyDown: true, isKeyUp: false));
        Assert.False(backend.SendKey(HoldToHidePolicy.VkZ, isKeyDown: false, isKeyUp: true));
        Assert.False(guard.IsHoldActive);
        Assert.Empty(events);
    }
}
