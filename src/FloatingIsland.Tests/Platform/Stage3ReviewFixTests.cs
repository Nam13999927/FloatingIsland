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
        Assert.Equal("Ctrl+Shift+S", service.GetRegisteredHotkeyText(1));

        // Re-registering the exact same hotkey should early-return without unregister/register churn
        int callCountBeforeSame = calls.Count;
        Assert.True(service.TryRegister(1, "Ctrl+Shift+S", out _));
        Assert.Equal(callCountBeforeSame, calls.Count);

        // Invalid hotkey syntax must preserve existing registration
        Assert.False(service.TryRegister(1, "InvalidOnlyKey", out var syntaxErr));
        Assert.False(string.IsNullOrWhiteSpace(syntaxErr));
        Assert.Equal("Ctrl+Shift+S", service.GetRegisteredHotkeyText(1));

        Assert.False(service.TryRegister(1, "Ctrl+Shift+R", out var conflictErr));
        Assert.False(string.IsNullOrWhiteSpace(conflictErr));

        // Previous Ctrl+Shift+S ('S' = 0x53) must be restored after conflict and still dispatch WM_HOTKEY
        Assert.Equal((true, 1, (uint)(HotkeyModifiers.Control | HotkeyModifiers.Shift), (uint)'S'), calls[^1]);
        Assert.Equal("Ctrl+Shift+S", service.GetRegisteredHotkeyText(1));

        int? firedId = null;
        service.HotkeyPressed += id => firedId = id;
        bool handled = service.ProcessWndProcMessage(0x0312, (IntPtr)1);
        Assert.True(handled);
        Assert.Equal(1, firedId);
    }

    [Fact]
    public void MicPrivacyService_PollOnce_DiscardsResultWhenPollingPausedMidPoll()
    {
        MicPrivacyService? service = null;
        int stateChangedAfterPause = 0;

        service = new MicPrivacyService(
            readActiveApps: () =>
            {
                service!.SetPollingActive(false);
                // Reset after SetPollingActive(false)'s own notification; PollOnce must not fire afterward
                stateChangedAfterPause = 0;
                return new List<string> { "Discord" };
            },
            readDefaultMuted: () => false);
        service.StateChanged += () => stateChangedAfterPause++;

        service.PollOnce();

        Assert.False(service.IsMicInUse);
        Assert.Equal(string.Empty, service.ActiveAppsSummary);
        Assert.Equal(0, stateChangedAfterPause);
        service.Dispose();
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
