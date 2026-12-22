namespace FloatingIsland.Core.Updates;

public readonly record struct SemVer(int Major, int Minor, int Patch, string? PreRelease = null) : IComparable<SemVer>
{
    public bool IsPreRelease => !string.IsNullOrEmpty(PreRelease);

    public string ToNormalizedString() =>
        IsPreRelease ? $"{Major}.{Minor}.{Patch}-{PreRelease}" : $"{Major}.{Minor}.{Patch}";

    public override string ToString() => ToNormalizedString();

    public static bool TryParse(string? raw, out SemVer version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        string s = raw.Trim();
        if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            s = s[1..];

        // Strip build metadata (+commit)
        int plusIdx = s.IndexOf('+');
        if (plusIdx >= 0)
            s = s[..plusIdx];

        string? preRelease = null;
        int dashIdx = s.IndexOf('-');
        if (dashIdx >= 0)
        {
            preRelease = s[(dashIdx + 1)..];
            if (string.IsNullOrWhiteSpace(preRelease))
                return false;
            s = s[..dashIdx];
        }

        string[] parts = s.Split('.');
        if (parts.Length < 2 || parts.Length > 4)
            return false;

        if (!int.TryParse(parts[0], out int major) || major < 0)
            return false;
        if (!int.TryParse(parts[1], out int minor) || minor < 0)
            return false;

        int patch = 0;
        if (parts.Length >= 3)
        {
            if (!int.TryParse(parts[2], out patch) || patch < 0)
                return false;
        }

        if (parts.Length == 4 && (!int.TryParse(parts[3], out int rev) || rev < 0))
            return false;

        version = new SemVer(major, minor, patch, preRelease);
        return true;
    }

    public int CompareTo(SemVer other)
    {
        int c = Major.CompareTo(other.Major);
        if (c != 0) return c;
        c = Minor.CompareTo(other.Minor);
        if (c != 0) return c;
        c = Patch.CompareTo(other.Patch);
        if (c != 0) return c;

        // Release > pre-release for same major.minor.patch
        if (!IsPreRelease && other.IsPreRelease) return 1;
        if (IsPreRelease && !other.IsPreRelease) return -1;
        return string.Compare(PreRelease, other.PreRelease, StringComparison.OrdinalIgnoreCase);
    }

    public static bool operator >(SemVer left, SemVer right) => left.CompareTo(right) > 0;
    public static bool operator <(SemVer left, SemVer right) => left.CompareTo(right) < 0;
    public static bool operator >=(SemVer left, SemVer right) => left.CompareTo(right) >= 0;
    public static bool operator <=(SemVer left, SemVer right) => left.CompareTo(right) <= 0;
}
