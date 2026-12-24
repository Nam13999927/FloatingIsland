using FloatingIsland.Core.Config;
using FloatingIsland.Core.LocalSend;
using FloatingIsland.Core.Security;

namespace FloatingIsland.Tests.LocalSend;

public sealed class TrustedLanPolicyTests
{
    [Fact]
    public void FingerprintFormatter_NormalizesAndFormatsShortDisplay()
    {
        var normalized = FingerprintFormatter.Normalize(" 7f:3a 00:bb 11:22 9c:12 ");
        Assert.Equal("7F3A00BB11229C12", normalized);
        Assert.Equal("7F3A…9C12", FingerprintFormatter.ShortDisplay("7f:3a:00:bb:11:22:9c:12"));
        Assert.Equal("ABCD", FingerprintFormatter.ShortDisplay("ab:cd"));
        Assert.Equal(string.Empty, FingerprintFormatter.ShortDisplay(null));
    }

    [Fact]
    public void TrustedDeviceStore_MigratesLegacyFingerprintsAndSyncsOnTierChange()
    {
        var settings = new AppSettings
        {
            TrustedFingerprints = new List<string> { "aa:bb:cc:dd:11:22:33:44" }
        };
        int persistCount = 0;
        var store = new TrustedDeviceStore(settings, () => persistCount++);

        Assert.Equal(DeviceTrustTier.Trusted, store.GetTier("aabbccdd11223344"));
        Assert.Single(store.GetByTier(DeviceTrustTier.Trusted));
        Assert.Equal("Trusted device", store.GetByTier(DeviceTrustTier.Trusted)[0].Alias);

        store.SetTier("aa:bb:cc:dd:11:22:33:44", "Nam iPhone", DeviceTrustTier.MyDevice);
        Assert.Equal(DeviceTrustTier.MyDevice, store.GetTier("AABBCCDD11223344"));
        Assert.Empty(store.GetByTier(DeviceTrustTier.Trusted));
        Assert.Single(store.GetByTier(DeviceTrustTier.MyDevice));
        Assert.Contains("AABBCCDD11223344", settings.TrustedFingerprints, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(1, persistCount);

        store.SetTier("AABBCCDD11223344", "Nam iPhone", DeviceTrustTier.Unknown);
        Assert.Equal(DeviceTrustTier.Unknown, store.GetTier("AABBCCDD11223344"));
        Assert.Empty(store.GetAll());
        Assert.Empty(settings.TrustedFingerprints);
        Assert.Equal(2, persistCount);
    }

    [Theory]
    [InlineData(NetworkTrustLevel.Private, true, true, true, IncomingTrustDecision.AutoAcceptMyDevice)]
    [InlineData(NetworkTrustLevel.Public, true, true, true, IncomingTrustDecision.AutoAcceptMyDevice)]
    [InlineData(NetworkTrustLevel.Public, true, false, true, IncomingTrustDecision.Prompt)]
    [InlineData(NetworkTrustLevel.Private, false, true, false, IncomingTrustDecision.Prompt)]
    [InlineData(NetworkTrustLevel.Public, true, true, false, IncomingTrustDecision.BlockUnknown)]
    public void Evaluate_MyDevice_RequiresVerifiedTlsEvenOnPrivateWifi(
        NetworkTrustLevel network,
        bool onlyTrustedOnPrivate,
        bool autoAcceptMyDevices,
        bool isTlsVerified,
        IncomingTrustDecision expectedDecision)
    {
        var result = LocalSendTrustPolicy.Evaluate(
            network,
            onlyTrustedOnPrivate,
            autoAcceptMyDevices,
            DeviceTrustTier.MyDevice,
            isTlsVerified,
            isTemporaryAllowNewActive: false);

        Assert.Equal(expectedDecision, result.Decision);
        Assert.Equal(isTlsVerified ? DeviceTrustTier.MyDevice : DeviceTrustTier.Unknown, result.EffectiveTier);
        Assert.Equal(!isTlsVerified, result.DowngradedForUnverifiedTls);
    }

    [Theory]
    [InlineData(NetworkTrustLevel.Private, true, true, IncomingTrustDecision.Prompt)]
    [InlineData(NetworkTrustLevel.Public, true, true, IncomingTrustDecision.Prompt)]
    [InlineData(NetworkTrustLevel.Public, true, false, IncomingTrustDecision.BlockUnknown)]
    [InlineData(NetworkTrustLevel.Private, false, false, IncomingTrustDecision.Prompt)]
    public void Evaluate_Trusted_NeverAutoAcceptsAndDowngradesWithoutTls(
        NetworkTrustLevel network,
        bool onlyTrustedOnPrivate,
        bool isTlsVerified,
        IncomingTrustDecision expectedDecision)
    {
        var result = LocalSendTrustPolicy.Evaluate(
            network,
            onlyTrustedOnPrivate,
            autoAcceptMyDevices: true,
            DeviceTrustTier.Trusted,
            isTlsVerified,
            isTemporaryAllowNewActive: false);

        Assert.Equal(expectedDecision, result.Decision);
        Assert.Equal(isTlsVerified ? DeviceTrustTier.Trusted : DeviceTrustTier.Unknown, result.EffectiveTier);
    }

    [Fact]
    public void Evaluate_Unknown_RespectsPublicWifiOnlyTrustedAndTempAllow()
    {
        // Unknown network falls back to Private
        Assert.Equal(
            IncomingTrustDecision.Prompt,
            LocalSendTrustPolicy.Evaluate(NetworkTrustLevel.Unknown, false, true, DeviceTrustTier.Unknown, false, false).Decision);

        // Private + OnlyAcceptTrusted blocks unknown
        Assert.Equal(
            IncomingTrustDecision.BlockUnknown,
            LocalSendTrustPolicy.Evaluate(NetworkTrustLevel.Private, true, true, DeviceTrustTier.Unknown, true, false).Decision);

        // Public + TempAllow permits prompt
        Assert.Equal(
            IncomingTrustDecision.Prompt,
            LocalSendTrustPolicy.Evaluate(NetworkTrustLevel.Public, true, true, DeviceTrustTier.Unknown, false, true).Decision);
    }

    [Fact]
    public void MatchesCertificateFingerprint_RejectsEmptyAndDelimiterOnly_AcceptsHyphenated()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"fi-fp-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var certInfo = new LocalSendCertificateProvider(
                Path.Combine(tempDir, "cert.dpapi"),
                new DpapiSecretStore()).GetOrCreateCertificate();
            using var cert = certInfo.Certificate;

            Assert.False(LocalSendClient.MatchesCertificateFingerprint(cert, null));
            Assert.False(LocalSendClient.MatchesCertificateFingerprint(cert, ""));
            Assert.False(LocalSendClient.MatchesCertificateFingerprint(cert, "   "));
            Assert.False(LocalSendClient.MatchesCertificateFingerprint(cert, ":::"));
            Assert.False(LocalSendClient.MatchesCertificateFingerprint(cert, "---"));

            var derHex = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(cert.RawData));
            var hyphenated = string.Join("-", Enumerable.Range(0, derHex.Length / 2).Select(i => derHex.Substring(i * 2, 2)));
            Assert.True(LocalSendClient.MatchesCertificateFingerprint(cert, hyphenated));
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void FindAliasConflict_DetectsSameAliasDifferentFingerprint()
    {
        var settings = new AppSettings();
        var store = new TrustedDeviceStore(settings);
        store.SetTier("AABBCCDD11223344", "Nam Phone", DeviceTrustTier.MyDevice);

        Assert.NotNull(store.FindAliasConflict("nam phone", "9988776655443322"));
        Assert.Null(store.FindAliasConflict("Nam Phone", "aa:bb:cc:dd:11:22:33:44"));
        Assert.Null(store.FindAliasConflict("Other Phone", "9988776655443322"));
        Assert.Null(store.FindAliasConflict("Trusted device", "9988776655443322"));
    }
}
