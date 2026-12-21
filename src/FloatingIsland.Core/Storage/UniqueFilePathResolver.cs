namespace FloatingIsland.Core.Storage;

public static class UniqueFilePathResolver
{
    private static readonly char[] InvalidFileChars = Path.GetInvalidFileNameChars();

    public static string ResolveSafeFilePath(string downloadRootDir, string incomingRelativePath)
    {
        if (string.IsNullOrWhiteSpace(downloadRootDir))
            throw new InvalidOperationException("Download root directory cannot be empty.");

        if (string.IsNullOrWhiteSpace(incomingRelativePath))
            throw new InvalidOperationException("Incoming file path cannot be empty.");

        var normalizedInput = incomingRelativePath.Trim();
        if (Path.IsPathRooted(normalizedInput) ||
            normalizedInput.StartsWith('/') ||
            normalizedInput.StartsWith('\\') ||
            (normalizedInput.Length >= 2 && char.IsLetter(normalizedInput[0]) && normalizedInput[1] == ':'))
        {
            throw new InvalidOperationException($"Rooted paths are not allowed: {incomingRelativePath}");
        }

        var rawSegments = normalizedInput.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
        if (rawSegments.Length == 0)
            throw new InvalidOperationException("Incoming file path contains no valid segments.");

        var safeSegments = new List<string>(rawSegments.Length);
        foreach (var raw in rawSegments)
        {
            if (raw == "." || raw == "..")
                throw new InvalidOperationException($"Path traversal segment '{raw}' is not allowed.");

            var sanitized = SanitizeSegment(raw);
            if (string.IsNullOrWhiteSpace(sanitized) || sanitized == "." || sanitized == "..")
                throw new InvalidOperationException($"Invalid path segment '{raw}'.");

            safeSegments.Add(sanitized);
        }

        var rootFull = Path.GetFullPath(downloadRootDir)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var rootPrefix = rootFull + Path.DirectorySeparatorChar;

        var combined = Path.GetFullPath(Path.Combine(new[] { rootFull }.Concat(safeSegments).ToArray()));
        if (!combined.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Resolved path escapes download directory: {combined}");

        return MakeUniquePath(combined);
    }

    private static string SanitizeSegment(string segment)
    {
        var chars = segment.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (Array.IndexOf(InvalidFileChars, chars[i]) >= 0)
                chars[i] = '_';
        }
        return new string(chars).TrimEnd(' ', '.');
    }

    private static string MakeUniquePath(string candidatePath)
    {
        if (!File.Exists(candidatePath))
            return candidatePath;

        var dir = Path.GetDirectoryName(candidatePath)!;
        var stem = Path.GetFileNameWithoutExtension(candidatePath);
        var ext = Path.GetExtension(candidatePath);

        int index = 1;
        while (true)
        {
            var next = Path.Combine(dir, $"{stem} ({index}){ext}");
            if (!File.Exists(next))
                return next;
            index++;
        }
    }
}
