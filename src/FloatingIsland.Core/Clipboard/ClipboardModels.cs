using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace FloatingIsland.Core.Clipboard;

public enum ClipboardContentType
{
    Text,
    Image,
    Files
}

public sealed class ClipboardEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public ClipboardContentType ContentType { get; set; }
    public string? TextContent { get; set; }

    [JsonIgnore]
    public byte[]? ImagePngBytes { get; set; }

    [JsonIgnore]
    public byte[]? ThumbnailPngBytes { get; set; }

    public string? ImageRelativePath { get; set; }
    public string? ThumbnailRelativePath { get; set; }
    public List<string> FilePaths { get; set; } = new();
    public string SourceAppName { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public bool IsPinned { get; set; }
    public string? FolderName { get; set; }
    public string ContentHash { get; set; } = string.Empty;
}

public static class ClipboardContentHasher
{
    public static string HashText(string text)
    {
        var bytes = Encoding.UTF8.GetBytes("T:" + text);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    public static string HashImage(byte[] pngBytes)
    {
        var hash = SHA256.HashData(pngBytes);
        return "I:" + Convert.ToHexString(hash);
    }

    public static string HashFiles(IEnumerable<string> paths)
    {
        var normalized = string.Join(
            "\n",
            paths
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => p.Trim())
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase));
        var bytes = Encoding.UTF8.GetBytes("F:" + normalized);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }
}
