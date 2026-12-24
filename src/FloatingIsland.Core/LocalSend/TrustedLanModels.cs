namespace FloatingIsland.Core.LocalSend;

public enum NetworkTrustLevel
{
    Private,
    Public,
    Unknown
}

public enum DeviceTrustTier
{
    Unknown,
    Trusted,
    MyDevice
}

public enum IncomingTrustDecision
{
    AutoAcceptMyDevice,
    Prompt,
    BlockUnknown
}

public sealed record NetworkProfileSnapshot(NetworkTrustLevel TrustLevel, string? NetworkName);

public interface INetworkProfileService : IDisposable
{
    NetworkProfileSnapshot Current { get; }
    event Action<NetworkProfileSnapshot>? ProfileChanged;
    void Refresh();
}

public sealed record TrustedDeviceEntry(
    string Fingerprint,
    string Alias,
    DateTimeOffset TrustedAtUtc,
    DeviceTrustTier Tier = DeviceTrustTier.Trusted);

public static class FingerprintFormatter
{
    public static string Normalize(string? fingerprint)
    {
        if (string.IsNullOrWhiteSpace(fingerprint))
            return string.Empty;

        var chars = new char[fingerprint.Length];
        int len = 0;
        foreach (char c in fingerprint)
        {
            if (c is ':' or ' ' or '\t' or '\r' or '\n' or '-')
                continue;
            chars[len++] = char.ToUpperInvariant(c);
        }
        return len == 0 ? string.Empty : new string(chars, 0, len);
    }

    public static string ShortDisplay(string? fingerprint)
    {
        var normalized = Normalize(fingerprint);
        if (normalized.Length < 8)
            return normalized;
        return $"{normalized[..4]}…{normalized[^4..]}";
    }
}
