using FloatingIsland.App.ViewModels;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.LocalSend;
using FloatingIsland.Core.Security;
using FloatingIsland.Core.SystemFlyouts;
using FloatingIsland.Platform.SystemFlyouts;
using Xunit;

namespace FloatingIsland.Tests.UI;

public sealed class BatteryDeviceRuleItemViewModelTests
{
    private static RawBatteryDeviceReading MakeRaw(string key, string name, BatteryDeviceKind kind, int pct, bool isCharging = false) =>
        new(
            Key: key,
            Name: name,
            Kind: kind,
            Via: kind == BatteryDeviceKind.Laptop ? "System" : "Razer receiver",
            Percent: pct,
            IsLive: true,
            IsDimmed: false,
            IsCharging: isCharging,
            IsChargeKnown: true,
            IsFull: false,
            IsAsleep: false,
            IsConnected: true,
            Detail: string.Empty,
            LevelText: string.Empty,
            State: "current",
            Reason: "none",
            LastReadingAtUtc: DateTimeOffset.UtcNow,
            ReadingAgeSeconds: 0,
            Batteries: Array.Empty<BatteryComponentReading>());

    private static (SettingsViewModel Vm, BatteryMonitorService Service, AppSettings Settings, string Dir) CreateVmWithBattery(AppSettings settings)
    {
        var dir = Path.Combine(Path.GetTempPath(), "fi-ui-bat-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var storePath = Path.Combine(dir, "settings.json");
        var settingsStore = new SettingsStore(storePath);
        var secretStore = new DpapiSecretStore();
        var certInfo = new LocalSendCertificateProvider(Path.Combine(dir, "cert.dpapi"), secretStore).GetOrCreateCertificate();
        var peers = new PeerRegistry(certInfo.Sha256Fingerprint);
        var trusted = new TrustedDeviceStore(settings, () => { });
        var server = new LocalSendServer(settings, certInfo, peers, trusted);
        var discovery = new LocalSendDiscoveryService(peers, server.BuildSelfInfo, certInfo.Certificate);
        var service = new BatteryMonitorService(settings, "Z:\\nonexistent\\helper.exe", externalPipeName: "FI.Bat.UiTest." + Guid.NewGuid().ToString("N"));
        var vm = new SettingsViewModel(settings, settingsStore, server, discovery, peers, batteryMonitorService: service);
        return (vm, service, settings, dir);
    }

    [Fact]
    public void CriticalOptions_OnlyIncludeValuesStrictlyBelowEffectiveWarning_AndCustomLowAppearsInList()
    {
        var item10 = new BatteryDeviceRuleItemViewModel(
            "m1", "Mouse", BatteryDeviceKind.Mouse, "2.4 GHz", true, 50,
            alertsEnabled: true, lowThreshold: 12, criticalThreshold: 20, defaultLow: 20,
            onChanged: () => { }, onRemove: _ => { });

        // Non-multiple-of-5 custom Low (12%) must be present and selected
        Assert.Contains("12%", item10.LowOptions);
        Assert.Equal("12%", item10.SelectedLowOption);

        // CriticalOptions must exclude values >= 12%
        Assert.DoesNotContain("12%", item10.CriticalOptions);
        Assert.DoesNotContain("15%", item10.CriticalOptions);
        Assert.DoesNotContain("20%", item10.CriticalOptions);
        Assert.Contains("10%", item10.CriticalOptions);
        Assert.Contains("5%", item10.CriticalOptions);
        Assert.NotEqual("20%", item10.SelectedCriticalOption);
    }

    [Fact]
    public void UpdateStatus_UpdatesPercentTextWithoutRecreatingItem()
    {
        var item = new BatteryDeviceRuleItemViewModel(
            "m1", "Mouse", BatteryDeviceKind.Mouse, "2.4 GHz", true, 84,
            alertsEnabled: true, lowThreshold: null, criticalThreshold: null, defaultLow: 20,
            onChanged: () => { }, onRemove: _ => { });

        item.UpdateRuntimeState(isOnline: true, currentPercent: 82);
        Assert.Equal("82%", item.StatusText);
        Assert.True(item.IsOnline);
        Assert.True(item.CanRemove);
    }

    [Fact]
    public void CanRemove_IsFalseOnlyForOnlineBuiltInLaptop()
    {
        var laptop = new BatteryDeviceRuleItemViewModel(
            "system:laptop", "Laptop", BatteryDeviceKind.Laptop, "System", true, 80,
            alertsEnabled: true, lowThreshold: null, criticalThreshold: null, defaultLow: 20,
            onChanged: () => { }, onRemove: _ => { });

        Assert.False(laptop.CanRemove);

        laptop.UpdateRuntimeState(isOnline: false, currentPercent: null);
        Assert.True(laptop.CanRemove);
    }

    [Fact]
    public void ToggleAlertsEnabled_UpdatesStatusTextWithHiddenSuffix()
    {
        var item = new BatteryDeviceRuleItemViewModel(
            "m1", "Mouse", BatteryDeviceKind.Mouse, "2.4 GHz", true, 77,
            alertsEnabled: true, lowThreshold: null, criticalThreshold: null, defaultLow: 20,
            onChanged: () => { }, onRemove: _ => { });

        Assert.Equal("77%", item.StatusText);

        item.AlertsEnabled = false;
        Assert.Equal("77% · Đã ẩn", item.StatusText);

        item.AlertsEnabled = true;
        Assert.Equal("77%", item.StatusText);
    }

    [Fact]
    public void LoweringWarningBelowCustomCritical_ClampsCriticalAndKeepsOptionInList()
    {
        var item = new BatteryDeviceRuleItemViewModel(
            "m1", "Mouse", BatteryDeviceKind.Mouse, "2.4 GHz", true, 50,
            alertsEnabled: true, lowThreshold: 20, criticalThreshold: 15, defaultLow: 20,
            onChanged: () => { }, onRemove: _ => { });

        item.SelectedLowOption = "10%";

        Assert.Equal(10, item.LowThresholdPercent);
        Assert.Equal(9, item.CriticalThresholdPercent);
        Assert.Equal("9%", item.SelectedCriticalOption);
        Assert.Contains("9%", item.CriticalOptions);
    }

    [Fact]
    public void IconResourceKey_ResolvesByDeviceKind_AndStatusTextShowsCharging()
    {
        var laptop = new BatteryDeviceRuleItemViewModel(
            "system:laptop", "Laptop", BatteryDeviceKind.Laptop, "System", true, 80,
            alertsEnabled: true, lowThreshold: null, criticalThreshold: null, defaultLow: 20,
            onChanged: () => { }, onRemove: _ => { }, isCharging: true);

        Assert.Equal("IconLaptop", laptop.IconResourceKey);
        Assert.Equal("80% · Đang sạc", laptop.StatusText);

        laptop.UpdateRuntimeState(isOnline: true, currentPercent: 78, isCharging: false);
        Assert.Equal("78%", laptop.StatusText);

        laptop.UpdateRuntimeState(isOnline: false, currentPercent: null, isCharging: true);
        Assert.Equal("Ngoại tuyến", laptop.StatusText);
    }

    [Fact]
    public void TogglingOnline24GhzDeviceOff_HidesFromServiceDevices_KeepsOnlineInSettings_AndReenablesCleanly()
    {
        var settings = new AppSettings { EnableBatteryMonitor = true, BatteryShowLaptop = false };
        var (vm, service, _, dir) = CreateVmWithBattery(settings);
        try
        {
            service.ApplyTestReadings(new[] { MakeRaw("razer:007D", "Razer DeathAdder V2 Pro", BatteryDeviceKind.Mouse, 77) }, isHelperSnapshot: true);
            Assert.Single(service.Devices);

            // Force synchronous rebuild in headless test by changing threshold via service-backed VM.
            var (vm2, _, _, _) = (CreateVmWithExistingService(settings, service, dir));
            try
            {
                var rule = Assert.Single(vm2.BatteryDeviceRules);
                Assert.True(rule.IsOnline);
                Assert.True(rule.AlertsEnabled);
                Assert.True(rule.CanRemove);

                rule.AlertsEnabled = false;
                Assert.Empty(service.Devices);
                Assert.Single(service.KnownDevices);
                Assert.True(rule.IsOnline);
                Assert.False(rule.AlertsEnabled);
                Assert.Equal("77% · Đã ẩn", rule.StatusText);

                rule.AlertsEnabled = true;
                Assert.Single(service.Devices);
                Assert.Equal("77%", rule.StatusText);
            }
            finally
            {
                vm2.Dispose();
            }
        }
        finally
        {
            vm.Dispose();
            service.Dispose();
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void RemoveOnline24GhzDevice_RemovesFromIslandAndSettings_SurvivesPoll_AndRestores()
    {
        var settings = new AppSettings { EnableBatteryMonitor = true, BatteryShowLaptop = false };
        var dir = Path.Combine(Path.GetTempPath(), "fi-ui-bat-rm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var service = new BatteryMonitorService(settings, "Z:\\nonexistent\\helper.exe", externalPipeName: "FI.Bat.UiTest." + Guid.NewGuid().ToString("N"));
        service.ApplyTestReadings(new[] { MakeRaw("razer:007D", "Razer DeathAdder V2 Pro", BatteryDeviceKind.Mouse, 79) }, isHelperSnapshot: true);

        var (vm, _, _, _) = CreateVmWithExistingService(settings, service, dir);
        try
        {
            var rule = Assert.Single(vm.BatteryDeviceRules);
            Assert.True(rule.CanRemove);

            rule.RemoveCommand.Execute(null);
            Assert.Empty(service.Devices);
            Assert.Empty(vm.BatteryDeviceRules);
            Assert.Equal(1, vm.RemovedBatteryDeviceCount);
            Assert.True(vm.HasRemovedBatteryDevices);

            // Subsequent poll must not resurrect removed device.
            service.ApplyTestReadings(new[] { MakeRaw("razer:007D", "Razer DeathAdder V2 Pro", BatteryDeviceKind.Mouse, 76) }, isHelperSnapshot: true);
            Assert.Empty(service.Devices);

            // Restore brings it back to both island and Settings.
            vm.RestoreRemovedBatteryDevicesCommand.Execute(null);
            Assert.Single(service.Devices);
            Assert.Single(vm.BatteryDeviceRules);
            Assert.Equal(0, vm.RemovedBatteryDeviceCount);
            Assert.False(vm.HasRemovedBatteryDevices);
        }
        finally
        {
            vm.Dispose();
            service.Dispose();
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void RemovePureOfflinePreference_DeletesWithoutIncrementingRemovedCount()
    {
        var settings = new AppSettings
        {
            EnableBatteryMonitor = true,
            BatteryShowLaptop = false,
            BatteryDevicePreferences = new List<BatteryDevicePreference>
            {
                new() { Key = "offline:mouse", LastKnownName = "Old Mouse", Kind = BatteryDeviceKind.Mouse, Via = "2.4 GHz", AlertsEnabled = true }
            }
        };
        var (vm, service, _, dir) = CreateVmWithBattery(settings);
        try
        {
            var rule = Assert.Single(vm.BatteryDeviceRules);
            Assert.False(rule.IsOnline);
            Assert.True(rule.CanRemove);

            rule.RemoveCommand.Execute(null);
            Assert.Empty(vm.BatteryDeviceRules);
            Assert.DoesNotContain(settings.BatteryDevicePreferences, p => p.Key == "offline:mouse");
            Assert.Equal(0, vm.RemovedBatteryDeviceCount);
            Assert.False(vm.HasRemovedBatteryDevices);
        }
        finally
        {
            vm.Dispose();
            service.Dispose();
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private static (SettingsViewModel Vm, BatteryMonitorService Service, AppSettings Settings, string Dir) CreateVmWithExistingService(
        AppSettings settings, BatteryMonitorService service, string dir)
    {
        var storePath = Path.Combine(dir, "settings.json");
        var settingsStore = new SettingsStore(storePath);
        var secretStore = new DpapiSecretStore();
        var certInfo = new LocalSendCertificateProvider(Path.Combine(dir, "cert.dpapi"), secretStore).GetOrCreateCertificate();
        var peers = new PeerRegistry(certInfo.Sha256Fingerprint);
        var trusted = new TrustedDeviceStore(settings, () => { });
        var server = new LocalSendServer(settings, certInfo, peers, trusted);
        var discovery = new LocalSendDiscoveryService(peers, server.BuildSelfInfo, certInfo.Certificate);
        var vm = new SettingsViewModel(settings, settingsStore, server, discovery, peers, batteryMonitorService: service);
        return (vm, service, settings, dir);
    }
}
