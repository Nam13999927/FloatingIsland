namespace FloatingIsland.Core.Notch;

public readonly record struct FormattedToast(string Title, string Subtitle);

public readonly record struct FormattedIncomingSummary(string Title, string Subtitle, string PreviewText);

public static class PrivacyMaskFormatter
{
    public static FormattedToast FormatClipboardTextToast(int charCount, bool maskByDefault) =>
        maskByDefault
            ? new FormattedToast("Copied", "Text")
            : new FormattedToast("Copied", $"Text · {Math.Max(0, charCount)} chars");

    public static FormattedToast FormatClipboardImageToast(int width, int height, bool maskByDefault) =>
        maskByDefault
            ? new FormattedToast("Copied", "Image")
            : new FormattedToast("Copied", $"Image · {Math.Max(0, width)} × {Math.Max(0, height)}");

    public static FormattedToast FormatClipboardFilesToast(int fileCount, string? singleFileName, bool maskByDefault)
    {
        int count = Math.Max(0, fileCount);
        if (maskByDefault)
            return new FormattedToast("Copied", count == 1 ? "1 file" : $"{count} files");

        string subtitle = count == 1 && !string.IsNullOrWhiteSpace(singleFileName)
            ? singleFileName!
            : $"{count} files";
        return new FormattedToast("Copied", subtitle);
    }

    public static FormattedIncomingSummary FormatIncomingTextSummary(string senderAlias, string rawPreview, bool isMasked)
    {
        string sender = string.IsNullOrWhiteSpace(senderAlias) ? "Peer" : senderAlias;
        return isMasked
            ? new FormattedIncomingSummary("Incoming text", $"{sender} · LAN", "Preview hidden")
            : new FormattedIncomingSummary($"{sender} sent text", "LocalSend v2 (LAN)", rawPreview ?? string.Empty);
    }

    public static FormattedIncomingSummary FormatIncomingFilesSummary(
        string senderAlias,
        int fileCount,
        string? singleFileName,
        string formattedSize,
        bool isMasked,
        IReadOnlyList<string>? fileNames = null)
    {
        string sender = string.IsNullOrWhiteSpace(senderAlias) ? "Peer" : senderAlias;
        int count = Math.Max(0, fileCount);
        string subtitle = string.IsNullOrWhiteSpace(formattedSize) ? sender : $"{sender} · {formattedSize}";

        if (isMasked)
        {
            string title = count == 1 ? "1 file incoming" : $"{count} files incoming";
            return new FormattedIncomingSummary(title, subtitle, string.Empty);
        }

        string rawTitle = count == 1 && !string.IsNullOrWhiteSpace(singleFileName)
            ? singleFileName!
            : $"{count} files from {sender}";
        string previewText = string.Empty;
        if (count > 1 && fileNames is { Count: > 0 })
        {
            var names = fileNames
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(n => n.Trim())
                .ToList();
            if (names.Count > 0)
            {
                previewText = string.Join(", ", names.Take(3));
                if (names.Count > 3)
                    previewText = $"{previewText}, +{names.Count - 3} more";
            }
        }
        return new FormattedIncomingSummary(rawTitle, subtitle, previewText);
    }

    public static FormattedToast FormatOutgoingSentToast(
        string peerAlias,
        int fileCount,
        string? singleFileName,
        bool maskByDefault)
    {
        string peer = string.IsNullOrWhiteSpace(peerAlias) ? "Peer" : peerAlias;
        int count = Math.Max(0, fileCount);
        string label = !maskByDefault && count == 1 && !string.IsNullOrWhiteSpace(singleFileName)
            ? singleFileName!
            : count == 1 ? "1 file" : $"{count} files";
        return new FormattedToast("Sent", $"{label} → {peer}");
    }
}
