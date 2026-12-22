using FloatingIsland.Core.Config;
using FloatingIsland.Platform.Capture;
using FloatingIsland.Platform.SystemFlyouts;
using FloatingIsland.Platform.Windowing;

namespace FloatingIsland.Tests.Platform;

public sealed class Stage3ReviewFixTests
{
    [Fact]
    public void ForceOpaqueAlpha_SetsEveryFourthByteTo255()
    {
        byte[] pixels = { 10, 20, 30, 0, 40, 50, 60, 128 };
        ScreenCaptureService.ForceOpaqueAlpha(pixels);

        Assert.Equal(new byte[] { 10, 20, 30, 255, 40, 50, 60, 255 }, pixels);
    }

    [Fact]
    public void GlobalHotkeyService_RegisterWithInjectedDelegate_RestoresPreviousOnConflict()
    {
        var calls = new List<(bool Register, int Id, uint Mods, uint Vk)>();
        bool failSecondNew = true;

        using var service = new GlobalHotkeyService(
            registerFunc: (h, id, mods, vk) =>
            {
                calls.Add((true, id, mods, vk));
                if (failSecondNew && vk == (uint)'R')
                {
                    failSecondNew = false;
                    return false;
                }
                return true;
            },
            unregisterFunc: (h, id) =>
            {
                calls.Add((false, id, 0, 0));
                return true;
            });

        service.Attach((IntPtr)0x1234);
        Assert.True(service.TryRegister(1, "Ctrl+Shift+S", out _));
        Assert.False(service.TryRegister(1, "Ctrl+Shift+R", out var conflictErr));
        Assert.False(string.IsNullOrWhiteSpace(conflictErr));

        // Previous Ctrl+Shift+S ('S' = 0x53) must be restored after conflict
        Assert.Equal((true, 1, (uint)(HotkeyModifiers.Control | HotkeyModifiers.Shift), (uint)'S'), calls[^1]);
    }

    [Fact]
    public void BluetoothBatteryService_CanonicalSelection_UsesDeterministicLowestIdPerName()
    {
        var list = new[]
        {
            ("z-id", "AirPods Pro", 80),
            ("a-id", "AirPods Pro", 80),
            ("m-id", "MX Master 3S", 50)
        };

        var selected = BluetoothBatteryService.DeduplicateByCanonicalName(list);
        Assert.Equal(2, selected.Count);
        Assert.Equal("a-id", selected.First(d => d.Name == "AirPods Pro").Id);
    }
}
