using FloatingIsland.Platform.SystemFlyouts;
using FloatingIsland.Platform.Windowing;
using Microsoft.Win32;

namespace FloatingIsland.Tests.Platform;

public sealed class BackgroundPollingOptimizationTests
{
    [Fact]
    public void WindowStateDetector_IsIgnoredShellClassName_MatchesKnownShellClasses()
    {
        Assert.True(WindowStateDetector.IsIgnoredShellClassName("Shell_TrayWnd"));
        Assert.True(WindowStateDetector.IsIgnoredShellClassName("progman"));
        Assert.True(WindowStateDetector.IsIgnoredShellClassName("WorkerW"));
        Assert.True(WindowStateDetector.IsIgnoredShellClassName("Shell_SecondaryTrayWnd"));
        Assert.True(WindowStateDetector.IsIgnoredShellClassName("Windows.UI.Core.CoreWindow"));
        Assert.False(WindowStateDetector.IsIgnoredShellClassName("Chrome_WidgetWin_1"));
        Assert.False(WindowStateDetector.IsIgnoredShellClassName(ReadOnlySpan<char>.Empty));
    }

    [Fact]
    public void WindowStateDetector_UsesTwoSecondSafetyPoll()
    {
        Assert.Equal(2000, WindowStateDetector.SafetyPollIntervalMs);
    }

    [Fact]
    public void MicPrivacyService_ComputePollInterval_Uses5sWhenIdleAnd1_5sWhenActive()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), MicPrivacyService.ComputePollInterval(isMicInUse: false));
        Assert.Equal(TimeSpan.FromMilliseconds(1500), MicPrivacyService.ComputePollInterval(isMicInUse: true));
    }

    [Fact]
    public void CameraPrivacyService_ReactsToExternalSignalImmediately()
    {
        int calls = 0;
        var current = new List<string>();
        using var svc = new CameraPrivacyService(() =>
        {
            Interlocked.Increment(ref calls);
            return new List<string>(current);
        });

        current.Add("zoom");
        svc.NotifyRegistryChangedForTest();

        Assert.True(calls >= 1);
        Assert.True(svc.IsCameraInUse);
        Assert.Equal("zoom", svc.ActiveAppsSummary);
    }

    [Fact]
    public void RegistryKeyChangeMonitor_MissingKey_DoesNotThrowAndReportsNotWatching()
    {
        using var monitor = new RegistryKeyChangeMonitor(
            RegistryHive.CurrentUser,
            @"SOFTWARE\FloatingIsland_NonExistent_TestKey_12345678",
            () => { });

        Assert.False(monitor.IsWatching);
    }

    [Fact]
    public void RegistryKeyChangeMonitor_DisposeWhileSignaling_DoesNotThrowOrDeadlock()
    {
        string subKey = $@"SOFTWARE\FloatingIsland_Test_{Guid.NewGuid():N}";
        using var created = Registry.CurrentUser.CreateSubKey(subKey);
        try
        {
            var fired = new ManualResetEventSlim(false);
            using var monitor = new RegistryKeyChangeMonitor(RegistryHive.CurrentUser, subKey, () => fired.Set());
            Assert.True(monitor.IsWatching);
            created.SetValue("v", 1);
            Assert.True(fired.Wait(TimeSpan.FromSeconds(3)));
            monitor.Dispose();
            Assert.False(monitor.IsWatching);
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(subKey, throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void MicPrivacyService_PollAfterDispose_DoesNotCreateEnumeratorOrThrow()
    {
        using var svc = new MicPrivacyService();
        svc.Start();
        svc.Dispose();
        svc.PollOnce();
        Assert.False(svc.HasActiveEnumeratorForTest);
    }

    [Fact]
    public void MicPrivacyService_PollAfterStopWithoutDispose_DoesNotCreateEnumerator()
    {
        using var svc = new MicPrivacyService();
        svc.Start();
        svc.Stop();
        svc.PollOnce();
        Assert.False(svc.HasActiveEnumeratorForTest);
    }
}
