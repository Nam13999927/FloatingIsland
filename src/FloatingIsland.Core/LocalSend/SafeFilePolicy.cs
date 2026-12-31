using System.IO.Compression;
using System.Text;

namespace FloatingIsland.Core.LocalSend;

public static class SafeFilePolicy
{
    public const int MaxZipEntriesToInspect = 2000;
    private const string MarkOfTheWebPayload = "[ZoneTransfer]\r\nZoneId=3\r\n";

    private static readonly HashSet<string> DangerousExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".msix", ".msixbundle", ".appx", ".appref-ms",
        ".bat", ".cmd", ".ps1", ".psm1", ".psd1",
        ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh",
        ".scr", ".com", ".pif", ".lnk", ".hta", ".reg", ".chm", ".scf",
        ".cpl", ".jar", ".dll", ".iso", ".img", ".vhd", ".vhdx", ".url",
        ".settingcontent-ms", ".library-ms", ".searchConnector-ms", ".diagcab",
        ".docm", ".xlsm", ".pptm", ".html", ".htm", ".svg"
    };

    private static readonly HashSet<string> OpaqueArchiveExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".rar", ".7z", ".tar", ".cab"
    };

    private static string CleanTrailingChars(string pathOrName) =>
        pathOrName.TrimEnd(' ', '.', '/', '\\');

    public static bool IsDangerousExtension(string? pathOrName)
    {
        if (string.IsNullOrWhiteSpace(pathOrName))
            return false;

        var cleaned = CleanTrailingChars(pathOrName);
        if (cleaned.Length == 0)
            return false;

        var ext = Path.GetExtension(cleaned);
        if (string.IsNullOrEmpty(ext))
            return false;

        return DangerousExtensions.Contains(ext) || OpaqueArchiveExtensions.Contains(ext);
    }

    public static bool IsDangerousFile(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return false;

        if (IsDangerousExtension(filePath))
            return true;

        if (string.Equals(Path.GetExtension(CleanTrailingChars(filePath)), ".zip", StringComparison.OrdinalIgnoreCase))
            return IsDangerousZip(filePath);

        return false;
    }

    public static bool ContainsDangerousFile(IEnumerable<string>? savedFilePaths)
    {
        if (savedFilePaths is null)
            return false;

        foreach (var path in savedFilePaths)
        {
            if (!string.IsNullOrWhiteSpace(path) && IsDangerousFile(path))
                return true;
        }
        return false;
    }

    public static bool TryWriteMarkOfTheWeb(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return false;

        try
        {
            var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            File.WriteAllText(filePath + ":Zone.Identifier", MarkOfTheWebPayload, utf8NoBom);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsDangerousZip(string zipPath)
    {
        try
        {
            using var archive = ZipFile.OpenRead(zipPath);
            if (archive.Entries.Count > MaxZipEntriesToInspect)
                return true;

            foreach (var entry in archive.Entries)
            {
                if (entry.IsEncrypted)
                    return true;
                var entryName = entry.FullName;
                if (entryName.StartsWith('/') || entryName.StartsWith('\\') || entryName.Contains(':'))
                    return true;
                if (entryName.Split('/', '\\').Any(segment => segment == ".."))
                    return true;
                if (IsDangerousExtension(entryName))
                    return true;
                if (string.Equals(Path.GetExtension(CleanTrailingChars(entryName)), ".zip", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
        catch
        {
            return true;
        }
    }
}
