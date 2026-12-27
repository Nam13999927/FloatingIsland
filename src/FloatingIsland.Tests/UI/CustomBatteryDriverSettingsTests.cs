using FloatingIsland.App.ViewModels;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.LocalSend;
using FloatingIsland.Core.Security;
using FloatingIsland.Platform.SystemFlyouts;
using Xunit;

namespace FloatingIsland.Tests.UI;

public sealed class CustomBatteryDriverSettingsTests
{
    private static (SettingsViewModel Vm, CustomBatteryDriverStore Store, string Dir) CreateVm()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fi-ui-drv-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var settings = new AppSettings();
        var storePath = Path.Combine(dir, "settings.json");
        var settingsStore = new SettingsStore(storePath);
        var secretStore = new DpapiSecretStore();
        var certInfo = new LocalSendCertificateProvider(Path.Combine(dir, "cert.dpapi"), secretStore).GetOrCreateCertificate();
        var peers = new PeerRegistry(certInfo.Sha256Fingerprint);
        var trusted = new TrustedDeviceStore(settings, () => { });
        var server = new LocalSendServer(settings, certInfo, peers, trusted);
        var discovery = new LocalSendDiscoveryService(peers, server.BuildSelfInfo, certInfo.Certificate);
        var driverStore = new CustomBatteryDriverStore(Path.Combine(dir, "drivers"));
        var vm = new SettingsViewModel(settings, settingsStore, server, discovery, peers);
        vm.AttachCustomBatteryDriverStore(driverStore);
        return (vm, driverStore, dir);
    }

    [Fact]
    public void ImportToggleDeleteAndSample_UpdateCollectionAndPersistToDisk()
    {
        var (vm, driverStore, dir) = CreateVm();
        try
        {
            Assert.True(vm.HasNoCustomBatteryDrivers);
            Assert.Empty(vm.CustomBatteryDrivers);

            // Invalid file reports Vietnamese error and does not add
            var bad = Path.Combine(dir, "bad.json");
            File.WriteAllText(bad, "{bad json");
            Assert.False(vm.ImportCustomDriverFromPath(bad));
            Assert.False(string.IsNullOrWhiteSpace(vm.CustomDriverStatusText));
            Assert.True(vm.HasNoCustomBatteryDrivers);

            // Valid import populates list
            var good = Path.Combine(dir, "good.json");
            File.WriteAllText(good, """
                {"schemaVersion":1,"id":"test-mouse","name":"Test Mouse","kind":"mouse",
                 "match":{"vid":"0x3554","pids":["0xF51A"]},"mode":"family","family":"compx"}
                """);
            Assert.True(vm.ImportCustomDriverFromPath(good));
            Assert.False(vm.HasNoCustomBatteryDrivers);
            var item = Assert.Single(vm.CustomBatteryDrivers);
            Assert.Equal("test-mouse", item.Id);
            Assert.True(item.Enabled);

            // Toggle enabled=false persists to disk
            item.Enabled = false;
            Assert.False(driverStore.ListDrivers()[0].Definition.Enabled);

            // Delete removes from disk and collection
            item.DeleteCommand.Execute(null);
            Assert.Empty(vm.CustomBatteryDrivers);
            Assert.True(vm.HasNoCustomBatteryDrivers);

            // Create sample file adds disabled sample driver
            vm.CreateSampleCustomDriverCommand.Execute(null);
            var sample = Assert.Single(vm.CustomBatteryDrivers);
            Assert.False(sample.Enabled);
        }
        finally
        {
            try { vm.Dispose(); } catch { }
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
