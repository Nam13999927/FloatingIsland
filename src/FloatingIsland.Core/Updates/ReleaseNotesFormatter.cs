using System.Net;
using System.Text.RegularExpressions;

namespace FloatingIsland.Core.Updates;

public sealed record ReleaseNoteLine(string Text, bool IsHeading, bool IsBullet);

public static partial class ReleaseNotesFormatter
{
    public static IReadOnlyList<ReleaseNoteLine> Format(string? markdownBody, int maxLines = 40)
    {
        var lines = new List<ReleaseNoteLine>();
        if (string.IsNullOrWhiteSpace(markdownBody))
            return lines;

        string normalized = markdownBody.Replace("\r\n", "\n").Replace('\r', '\n');
        // Strip <script> and <style> blocks completely, then strip remaining raw HTML tags (never render HTML).
        normalized = ScriptOrStyleBlockRegex().Replace(normalized, string.Empty);
        normalized = HtmlTagRegex().Replace(normalized, string.Empty);
        normalized = WebUtility.HtmlDecode(normalized);

        foreach (string rawLine in normalized.Split('\n'))
        {
            if (lines.Count >= maxLines)
                break;

            string trimmed = rawLine.Trim();
            if (trimmed.Length == 0)
                continue;

            bool isHeading = false;
            bool isBullet = false;

            if (trimmed.StartsWith('#'))
            {
                isHeading = true;
                trimmed = trimmed.TrimStart('#').Trim();
            }
            else if (trimmed.StartsWith("- ", StringComparison.Ordinal) ||
                     trimmed.StartsWith("* ", StringComparison.Ordinal) ||
                     trimmed.StartsWith("• ", StringComparison.Ordinal))
            {
                isBullet = true;
                trimmed = trimmed[2..].Trim();
            }

            // Simplify inline markdown (**bold**, `code`, [text](url)) to clean plain text
            trimmed = MarkdownLinkRegex().Replace(trimmed, "$1");
            trimmed = trimmed.Replace("**", string.Empty).Replace("__", string.Empty).Replace("`", string.Empty);
            trimmed = trimmed.Trim();

            if (trimmed.Length == 0)
                continue;

            lines.Add(new ReleaseNoteLine(isBullet ? $"• {trimmed}" : trimmed, isHeading, isBullet));
        }

        return lines;
    }

    [GeneratedRegex(@"<(script|style)\b[^>]*>[\s\S]*?</\1>", RegexOptions.IgnoreCase)]
    private static partial Regex ScriptOrStyleBlockRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"\[([^\]]+)\]\([^)]+\)")]
    private static partial Regex MarkdownLinkRegex();
}
