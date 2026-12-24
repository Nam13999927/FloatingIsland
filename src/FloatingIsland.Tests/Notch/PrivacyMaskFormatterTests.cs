using FloatingIsland.Core.Notch;

namespace FloatingIsland.Tests.Notch;

public sealed class PrivacyMaskFormatterTests
{
    [Fact]
    public void FormatClipboardTextToast_RespectsMaskFlag()
    {
        Assert.Equal(new FormattedToast("Copied", "Text"), PrivacyMaskFormatter.FormatClipboardTextToast(42, maskByDefault: true));
        Assert.Equal(new FormattedToast("Copied", "Text · 42 chars"), PrivacyMaskFormatter.FormatClipboardTextToast(42, maskByDefault: false));
    }

    [Fact]
    public void FormatClipboardImageToast_RespectsMaskFlag()
    {
        Assert.Equal(new FormattedToast("Copied", "Image"), PrivacyMaskFormatter.FormatClipboardImageToast(1920, 1080, maskByDefault: true));
        Assert.Equal(new FormattedToast("Copied", "Image · 1920 × 1080"), PrivacyMaskFormatter.FormatClipboardImageToast(1920, 1080, maskByDefault: false));
    }

    [Fact]
    public void FormatClipboardFilesToast_RespectsMaskFlag()
    {
        Assert.Equal(new FormattedToast("Copied", "1 file"), PrivacyMaskFormatter.FormatClipboardFilesToast(1, "secret.pdf", maskByDefault: true));
        Assert.Equal(new FormattedToast("Copied", "3 files"), PrivacyMaskFormatter.FormatClipboardFilesToast(3, "secret.pdf", maskByDefault: true));
        Assert.Equal(new FormattedToast("Copied", "secret.pdf"), PrivacyMaskFormatter.FormatClipboardFilesToast(1, "secret.pdf", maskByDefault: false));
        Assert.Equal(new FormattedToast("Copied", "3 files"), PrivacyMaskFormatter.FormatClipboardFilesToast(3, "secret.pdf", maskByDefault: false));
    }

    [Fact]
    public void FormatIncomingTextSummary_RespectsMaskFlag()
    {
        var masked = PrivacyMaskFormatter.FormatIncomingTextSummary("iPhone", "my-secret-password", isMasked: true);
        Assert.Equal(new FormattedIncomingSummary("Incoming text", "iPhone · LAN", "Preview hidden"), masked);

        var unmasked = PrivacyMaskFormatter.FormatIncomingTextSummary("iPhone", "my-secret-password", isMasked: false);
        Assert.Equal(new FormattedIncomingSummary("iPhone sent text", "LocalSend v2 (LAN)", "my-secret-password"), unmasked);
    }

    [Fact]
    public void FormatIncomingFilesSummary_RespectsMaskFlag()
    {
        Assert.Equal(
            new FormattedIncomingSummary("1 file incoming", "iPhone · 2 MB", string.Empty),
            PrivacyMaskFormatter.FormatIncomingFilesSummary("iPhone", 1, "secret.pdf", "2 MB", isMasked: true));
        Assert.Equal(
            new FormattedIncomingSummary("3 files incoming", "iPhone · 2 MB", string.Empty),
            PrivacyMaskFormatter.FormatIncomingFilesSummary("iPhone", 3, "secret.pdf", "2 MB", isMasked: true));
        Assert.Equal(
            new FormattedIncomingSummary("secret.pdf", "iPhone · 2 MB", string.Empty),
            PrivacyMaskFormatter.FormatIncomingFilesSummary("iPhone", 1, "secret.pdf", "2 MB", isMasked: false));
        Assert.Equal(
            new FormattedIncomingSummary("3 files from iPhone", "iPhone · 2 MB", string.Empty),
            PrivacyMaskFormatter.FormatIncomingFilesSummary("iPhone", 3, "secret.pdf", "2 MB", isMasked: false));
    }

    [Fact]
    public void FormatIncomingFilesSummary_MultiFileNames_ShowsUpToThreeWhenUnmasked()
    {
        var twoFiles = new[] { "a.pdf", "b.png" };
        var fiveFiles = new[] { "a.pdf", "b.png", "c.txt", "d.zip", "e.csv" };

        Assert.Equal(
            new FormattedIncomingSummary("2 files incoming", "iPhone · 4 MB", string.Empty),
            PrivacyMaskFormatter.FormatIncomingFilesSummary("iPhone", 2, "a.pdf", "4 MB", isMasked: true, fileNames: twoFiles));

        Assert.Equal(
            new FormattedIncomingSummary("2 files from iPhone", "iPhone · 4 MB", "a.pdf, b.png"),
            PrivacyMaskFormatter.FormatIncomingFilesSummary("iPhone", 2, "a.pdf", "4 MB", isMasked: false, fileNames: twoFiles));

        Assert.Equal(
            new FormattedIncomingSummary("5 files from iPhone", "iPhone · 10 MB", "a.pdf, b.png, c.txt, +2 more"),
            PrivacyMaskFormatter.FormatIncomingFilesSummary("iPhone", 5, "a.pdf", "10 MB", isMasked: false, fileNames: fiveFiles));
    }

    [Fact]
    public void FormatOutgoingSentToast_RespectsMaskFlag()
    {
        Assert.Equal(new FormattedToast("Sent", "1 file → Mac"), PrivacyMaskFormatter.FormatOutgoingSentToast("Mac", 1, "report.xlsx", maskByDefault: true));
        Assert.Equal(new FormattedToast("Sent", "2 files → Mac"), PrivacyMaskFormatter.FormatOutgoingSentToast("Mac", 2, "report.xlsx", maskByDefault: true));
        Assert.Equal(new FormattedToast("Sent", "report.xlsx → Mac"), PrivacyMaskFormatter.FormatOutgoingSentToast("Mac", 1, "report.xlsx", maskByDefault: false));
    }
}
