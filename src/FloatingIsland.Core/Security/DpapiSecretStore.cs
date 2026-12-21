using System.Security.Cryptography;
using System.Text;

namespace FloatingIsland.Core.Security;

public sealed class DpapiSecretStore
{
    private static readonly byte[] Entropy = "FloatingIsland.DPAPI.v1"u8.ToArray();

    public byte[] Protect(byte[] plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        return ProtectedData.Protect(plaintext, Entropy, DataProtectionScope.CurrentUser);
    }

    public byte[] Unprotect(byte[] protectedBytes)
    {
        ArgumentNullException.ThrowIfNull(protectedBytes);
        return ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser);
    }

    public string ProtectString(string plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        var bytes = Encoding.UTF8.GetBytes(plaintext);
        return Convert.ToBase64String(Protect(bytes));
    }

    public string UnprotectString(string base64Ciphertext)
    {
        ArgumentNullException.ThrowIfNull(base64Ciphertext);
        var cipher = Convert.FromBase64String(base64Ciphertext);
        return Encoding.UTF8.GetString(Unprotect(cipher));
    }
}
