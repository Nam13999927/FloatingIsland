using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace FloatingIsland.Core.Security;

public sealed record LocalSendCertificateInfo(X509Certificate2 Certificate, string Sha256Fingerprint);

public sealed class LocalSendCertificateProvider
{
    private readonly string _certFilePath;
    private readonly DpapiSecretStore _secretStore;

    public LocalSendCertificateProvider(string certFilePath, DpapiSecretStore secretStore)
    {
        _certFilePath = certFilePath;
        _secretStore = secretStore;
    }

    public LocalSendCertificateInfo GetOrCreateCertificate()
    {
        if (File.Exists(_certFilePath))
        {
            try
            {
                var protectedBytes = File.ReadAllBytes(_certFilePath);
                var pfxBytes = _secretStore.Unprotect(protectedBytes);
                var existing = new X509Certificate2(
                    pfxBytes,
                    string.Empty,
                    X509KeyStorageFlags.Exportable | X509KeyStorageFlags.UserKeySet);

                if (existing.HasPrivateKey &&
                    existing.NotAfter > DateTimeOffset.UtcNow.AddDays(1) &&
                    HasClientAuthEku(existing))
                {
                    return new LocalSendCertificateInfo(existing, ComputeSha256Fingerprint(existing));
                }
                existing.Dispose();
            }
            catch
            {
                // Regenerate if unreadable or corrupted
            }
        }

        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(
            "CN=FloatingIsland LocalSend",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);

        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
            true));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection
            {
                new("1.3.6.1.5.5.7.3.1"), // Server Authentication
                new("1.3.6.1.5.5.7.3.2"), // Client Authentication (mTLS)
            },
            critical: false));

        var now = DateTimeOffset.UtcNow;
        using var created = req.CreateSelfSigned(now.AddDays(-1), now.AddYears(10));
        var exportedPfx = created.Export(X509ContentType.Pfx, string.Empty);

        var dir = Path.GetDirectoryName(_certFilePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var encrypted = _secretStore.Protect(exportedPfx);
        var tempPath = _certFilePath + ".tmp";
        File.WriteAllBytes(tempPath, encrypted);
        File.Move(tempPath, _certFilePath, overwrite: true);

        var reloaded = new X509Certificate2(
            exportedPfx,
            string.Empty,
            X509KeyStorageFlags.Exportable | X509KeyStorageFlags.UserKeySet);

        return new LocalSendCertificateInfo(reloaded, ComputeSha256Fingerprint(reloaded));
    }

    public static string ComputeSha256Fingerprint(X509Certificate2 cert) =>
        Convert.ToHexString(SHA256.HashData(cert.RawData)).ToLowerInvariant();

    private static bool HasClientAuthEku(X509Certificate2 cert)
    {
        foreach (var ext in cert.Extensions.OfType<X509EnhancedKeyUsageExtension>())
        {
            foreach (var oid in ext.EnhancedKeyUsages)
            {
                if (string.Equals(oid.Value, "1.3.6.1.5.5.7.3.2", StringComparison.Ordinal))
                    return true;
            }
        }
        return false;
    }
}
