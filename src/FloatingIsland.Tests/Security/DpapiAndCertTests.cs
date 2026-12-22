using System.Security.Cryptography.X509Certificates;
using FloatingIsland.Core.Security;

namespace FloatingIsland.Tests.Security;

public sealed class DpapiAndCertTests : IDisposable
{
    private readonly string _tempDir;

    public DpapiAndCertTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"fi-sec-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void DpapiSecretStore_RoundTripsStringAndDiffersFromPlaintext()
    {
        var store = new DpapiSecretStore();
        const string secret = "bot123456:ABC-DEF-secret-token";

        var cipher = store.ProtectString(secret);
        Assert.NotEqual(secret, cipher);

        var decrypted = store.UnprotectString(cipher);
        Assert.Equal(secret, decrypted);
    }

    [Fact]
    public void LocalSendCertificateProvider_GeneratesAndReloadsIdenticalFingerprint()
    {
        var certPath = Path.Combine(_tempDir, "localsend-cert.dpapi");
        var provider = new LocalSendCertificateProvider(certPath, new DpapiSecretStore());

        var first = provider.GetOrCreateCertificate();
        Assert.True(File.Exists(certPath));
        Assert.Equal(64, first.Sha256Fingerprint.Length);
        Assert.True(first.Certificate.HasPrivateKey);

        var second = provider.GetOrCreateCertificate();
        Assert.Equal(first.Sha256Fingerprint, second.Sha256Fingerprint);
        Assert.True(second.Certificate.HasPrivateKey);

        var ekuOids = first.Certificate.Extensions
            .OfType<X509EnhancedKeyUsageExtension>()
            .SelectMany(ext => ext.EnhancedKeyUsages.Cast<System.Security.Cryptography.Oid>())
            .Select(oid => oid.Value)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("1.3.6.1.5.5.7.3.1", ekuOids); // Server Authentication
        Assert.Contains("1.3.6.1.5.5.7.3.2", ekuOids); // Client Authentication (mTLS)
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }
}
