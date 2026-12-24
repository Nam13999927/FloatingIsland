using System.IO.Compression;
using FloatingIsland.Core.LocalSend;

namespace FloatingIsland.Tests.LocalSend;

public sealed class SafeFilePolicyTests : IDisposable
{
    private readonly string _tempDir;

    public SafeFilePolicyTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"fi-safe-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Theory]
    [InlineData("setup.exe", true)]
    [InlineData("patch.msi", true)]
    [InlineData("script.ps1", true)]
    [InlineData("legacy.com", true)]
    [InlineData("keys.reg", true)]
    [InlineData("run.wsf", true)]
    [InlineData("disk.iso", true)]
    [InlineData("boot.img", true)]
    [InlineData("link.url", true)]
    [InlineData("macro.docm", true)]
    [InlineData("sheet.xlsm", true)]
    [InlineData("page.html", true)]
    [InlineData("vector.svg", true)]
    [InlineData("archive.rar", true)]
    [InlineData("archive.7z", true)]
    [InlineData("photo.png", false)]
    [InlineData("report.pdf", false)]
    [InlineData("notes.txt", false)]
    [InlineData("payload.exe ", true)]
    [InlineData("payload.exe.", true)]
    [InlineData("payload.exe. ", true)]
    public void IsDangerousExtension_ClassifiesExpectedExtensions(string fileName, bool expected)
    {
        Assert.Equal(expected, SafeFilePolicy.IsDangerousExtension(fileName));
    }

    [Fact]
    public void IsDangerousFile_FlagsNestedZipTrailingCharsTraversalAndEncryptedZip()
    {
        // Nested zip inside zip
        var innerZip = Path.Combine(_tempDir, "inner.zip");
        using (var archive = ZipFile.Open(innerZip, ZipArchiveMode.Create))
        {
            archive.CreateEntry("notes.txt");
        }
        var outerZip = Path.Combine(_tempDir, "outer.zip");
        using (var archive = ZipFile.Open(outerZip, ZipArchiveMode.Create))
        {
            archive.CreateEntryFromFile(innerZip, "inner.zip");
        }
        Assert.True(SafeFilePolicy.IsDangerousFile(outerZip));

        // Trailing space / dot entry name inside zip
        var trailingZip = Path.Combine(_tempDir, "trailing.zip");
        using (var archive = ZipFile.Open(trailingZip, ZipArchiveMode.Create))
        {
            archive.CreateEntry("payload.exe ");
        }
        Assert.True(SafeFilePolicy.IsDangerousFile(trailingZip));

        var trailingDotZip = Path.Combine(_tempDir, "trailing-dot.zip");
        using (var archive = ZipFile.Open(trailingDotZip, ZipArchiveMode.Create))
        {
            archive.CreateEntry("payload.exe.");
        }
        Assert.True(SafeFilePolicy.IsDangerousFile(trailingDotZip));

        // Path traversal entry inside zip
        var traversalZip = Path.Combine(_tempDir, "traversal.zip");
        using (var archive = ZipFile.Open(traversalZip, ZipArchiveMode.Create))
        {
            archive.CreateEntry("../evil.txt");
        }
        Assert.True(SafeFilePolicy.IsDangerousFile(traversalZip));

        // Rooted entry inside zip
        var rootedZip = Path.Combine(_tempDir, "rooted.zip");
        using (var archive = ZipFile.Open(rootedZip, ZipArchiveMode.Create))
        {
            archive.CreateEntry("/etc/passwd");
        }
        Assert.True(SafeFilePolicy.IsDangerousFile(rootedZip));

        // Encrypted zip (set GP bit 0 on local + central directory header)
        var encZip = Path.Combine(_tempDir, "encrypted.zip");
        using (var archive = ZipFile.Open(encZip, ZipArchiveMode.Create))
        {
            var e = archive.CreateEntry("secret.txt");
            using var w = new StreamWriter(e.Open());
            w.Write("abc");
        }
        var bytes = File.ReadAllBytes(encZip);
        // Local file header general purpose bit flag at offset 6
        bytes[6] |= 0x01;
        // Central directory header signature PK\x01\x02 -> GP bit flag at +8
        for (int i = 0; i < bytes.Length - 10; i++)
        {
            if (bytes[i] == 0x50 && bytes[i + 1] == 0x4B && bytes[i + 2] == 0x01 && bytes[i + 3] == 0x02)
            {
                bytes[i + 8] |= 0x01;
                break;
            }
        }
        File.WriteAllBytes(encZip, bytes);
        Assert.True(SafeFilePolicy.IsDangerousFile(encZip));
    }

    [Fact]
    public void IsDangerousFile_InspectsZipCentralDirectoryWithoutExtracting()
    {
        var cleanZip = Path.Combine(_tempDir, "clean.zip");
        using (var archive = ZipFile.Open(cleanZip, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("notes.txt");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("safe text");
        }
        Assert.False(SafeFilePolicy.IsDangerousFile(cleanZip));

        var badZip = Path.Combine(_tempDir, "bad.zip");
        using (var archive = ZipFile.Open(badZip, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("nested/payload.exe");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("fake exe");
        }
        Assert.True(SafeFilePolicy.IsDangerousFile(badZip));

        var corruptZip = Path.Combine(_tempDir, "corrupt.zip");
        File.WriteAllText(corruptZip, "not a zip file");
        Assert.True(SafeFilePolicy.IsDangerousFile(corruptZip));
    }

    [Fact]
    public void IsDangerousFile_FlagsZipExceedingEntryCap()
    {
        var hugeZip = Path.Combine(_tempDir, "huge.zip");
        using (var archive = ZipFile.Open(hugeZip, ZipArchiveMode.Create))
        {
            for (int i = 0; i < SafeFilePolicy.MaxZipEntriesToInspect + 1; i++)
                archive.CreateEntry($"file_{i}.txt");
        }
        Assert.True(SafeFilePolicy.IsDangerousFile(hugeZip));
    }

    [Fact]
    public void TryWriteMarkOfTheWeb_WritesZoneId3AdsOnNtfs()
    {
        var sample = Path.Combine(_tempDir, "received.txt");
        File.WriteAllText(sample, "hello");

        bool wrote = SafeFilePolicy.TryWriteMarkOfTheWeb(sample);
        if (wrote)
        {
            var ads = File.ReadAllText(sample + ":Zone.Identifier");
            Assert.Contains("[ZoneTransfer]", ads);
            Assert.Contains("ZoneId=3", ads);
        }
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }
}
