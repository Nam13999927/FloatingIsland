namespace FloatingIsland.Core.Updates;

public static class Sha256SumsParser
{
    public static Dictionary<string, string> Parse(string content)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(content))
            return map;

        using var reader = new StringReader(content);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            string trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
                continue;

            // Formats: "<64-hex>  filename" or "<64-hex> *filename" or "<64-hex> filename"
            int wsIdx = trimmed.IndexOfAny([' ', '\t']);
            if (wsIdx != 64)
                continue;

            string hash = trimmed[..64].ToLowerInvariant();
            if (!IsHexString(hash))
                continue;

            string fileName = trimmed[wsIdx..].TrimStart(' ', '\t', '*');
            if (string.IsNullOrWhiteSpace(fileName))
                continue;

            // Strip optional leading "./"
            if (fileName.StartsWith("./", StringComparison.Ordinal))
                fileName = fileName[2..];

            map[fileName] = hash;
        }

        return map;
    }

    public static bool TryGetHashForAsset(string content, string assetFileName, out string sha256Hex)
    {
        sha256Hex = string.Empty;
        if (string.IsNullOrWhiteSpace(assetFileName))
            return false;

        var map = Parse(content);
        if (map.TryGetValue(assetFileName.Trim(), out string? found) && found.Length == 64)
        {
            sha256Hex = found;
            return true;
        }
        return false;
    }

    public static bool IsHexString(string value)
    {
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            bool isHex = (c >= '0' && c <= '9')
                         || (c >= 'a' && c <= 'f')
                         || (c >= 'A' && c <= 'F');
            if (!isHex)
                return false;
        }
        return true;
    }
}
