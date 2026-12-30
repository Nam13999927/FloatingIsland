using FloatingIsland.App.ViewModels;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.LocalSend;
using FloatingIsland.Core.Security;

namespace FloatingIsland.Tests.UI;

public sealed class HoldToHideSettingsViewModelTests
{
    [Fact]
    public void SettingsViewModel_LoadsAndPersistsHoldToHideSettings()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fi-ui-h2h-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        SettingsViewModel? vm = null;
        try
        {
            var settings = new AppSettings
            {
                HoldToHideEnabled = false,
                HoldToHideKey = HoldToHideKey.LeftAlt
            };
            var storePath = Path.Combine(dir, "settings.json");
            var store = new SettingsStore(storePath);
            var secretStore = new DpapiSecretStore();
            var certInfo = new LocalSendCertificateProvider(Path.Combine(dir, "cert.dpapi"), secretStore).GetOrCreateCertificate();
            var peers = new PeerRegistry(certInfo.Sha256Fingerprint);
            var trusted = new TrustedDeviceStore(settings, () => { });
            var server = new LocalSendServer(settings, certInfo, peers, trusted);
            var discovery = new LocalSendDiscoveryService(peers, server.BuildSelfInfo, certInfo.Certificate);

            vm = new SettingsViewModel(settings, store, server, discovery, peers);

            Assert.False(vm.HoldToHideEnabled);
            Assert.Equal(HoldToHideKey.LeftAlt, vm.SelectedHoldToHideKey);
            Assert.Contains(vm.HoldToHideKeyOptions, o => o.Key == HoldToHideKey.Z);
            Assert.Contains(vm.HoldToHideKeyOptions, o => o.Key == HoldToHideKey.CapsLock);

            vm.HoldToHideEnabled = true;
            vm.SelectedHoldToHideKey = HoldToHideKey.CapsLock;

            Assert.True(settings.HoldToHideEnabled);
            Assert.Equal(HoldToHideKey.CapsLock, settings.HoldToHideKey);

            // Dispose flushes the debounced _visualSaveTimer to disk
            vm.Dispose();
            vm = null;

            var reloaded = store.Load();
            Assert.True(reloaded.HoldToHideEnabled);
            Assert.Equal(HoldToHideKey.CapsLock, reloaded.HoldToHideKey);
        }
        finally
        {
            try { vm?.Dispose(); } catch { }
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
