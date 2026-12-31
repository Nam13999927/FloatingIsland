using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Xunit;

namespace FloatingIsland.Tests.Platform;

public sealed class BatteryHelperCustomDriverSmokeTests
{
    private static string GetHelperPath()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "FloatingIsland.BatteryHelper", "bin", "Release", "FloatingIsland.BatteryHelper.exe"));
        Assert.True(File.Exists(path), $"Helper binary not found at {path}");
        return path;
    }

    private static (int ExitCode, string Stdout) RunHelper(string args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = GetHelperPath(),
            Arguments = args,
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        using var proc = Process.Start(psi)!;
        proc.StandardInput.Close();
        var stdout = proc.StandardOutput.ReadToEnd();
        Assert.True(proc.WaitForExit(15000), "Helper timed out");
        return (proc.ExitCode, stdout.Trim());
    }

    [Fact]
    public void TestDriver_MalformedAndDeeplyNestedAndInvalidMask_ReturnStructuredError()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fi-custom-smoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var bad = Path.Combine(dir, "bad.json");
            File.WriteAllText(bad, "{ not valid json");
            var (code1, out1) = RunHelper($"--test-driver \"{bad}\"");
            Assert.Equal(0, code1);
            using (var doc = JsonDocument.Parse(out1))
            {
                Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
                Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("error").GetString()));
            }

            var deep = Path.Combine(dir, "deep.json");
            File.WriteAllText(deep, new string('[', 20) + "0" + new string(']', 20));
            var (code2, out2) = RunHelper($"--test-driver \"{deep}\"");
            Assert.Equal(0, code2);
            using (var doc = JsonDocument.Parse(out2))
            {
                Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
            }

            var badMask = Path.Combine(dir, "badmask.json");
            File.WriteAllText(badMask, """
                {"schemaVersion":1,"id":"bm","name":"BM","kind":"mouse","match":{"vid":"0x1234","pids":["0x5678"]},
                 "mode":"hid_query","query":{"transport":"output_input","requestHex":"00 01","response":{"percentByte":1,"percentMask":300}}}
                """);
            var (code3, out3) = RunHelper($"--test-driver \"{badMask}\"");
            Assert.Equal(0, code3);
            using (var doc = JsonDocument.Parse(out3))
            {
                Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
            }
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void TestDriver_UnconnectedVidPid_ReturnsOkFalseWithZeroMatches()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fi-custom-smoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "unconnected.json");
            File.WriteAllText(file, """
                {"schemaVersion":1,"id":"demo","name":"Demo","kind":"mouse",
                 "match":{"vid":"0x1234","pids":["0x5678"]},"mode":"family","family":"compx"}
                """);
            var (code, output) = RunHelper($"--test-driver \"{file}\"");
            Assert.Equal(0, code);
            using var doc = JsonDocument.Parse(output);
            Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
            Assert.Equal(0, doc.RootElement.GetProperty("matchedCollections").GetInt32());
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void OnceWithCustomDriversDir_EmitsValidV1Ndjson()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fi-custom-smoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var (code, output) = RunHelper($"--once --custom-drivers-dir \"{dir}\"");
            Assert.Equal(0, code);
            using var doc = JsonDocument.Parse(output);
            Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt32());
            Assert.Equal(JsonValueKind.Array, doc.RootElement.GetProperty("devices").ValueKind);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void SelfTest_VerifiesLayoutNarrowing_SiblingBootloader_UnscaledReject_AndUtf16Bounds()
    {
        var (code, output) = RunHelper("--self-test");
        Assert.Equal(0, code);
        using var doc = JsonDocument.Parse(output);
        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean(), output);
    }

    [Fact]
    public void TestDriver_OverflowingPercentScale_IsRejectedCleanlyWithoutCrash()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fi-custom-smoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "overflow_scale.json");
            File.WriteAllText(file, """
                {"schemaVersion":1,"id":"ov","name":"OV","kind":"mouse","match":{"vid":"0x1234","pids":["0x5678"]},
                 "mode":"hid_query","query":{"transport":"output_input","requestHex":"00 01","response":{"percentByte":1,"percentScale":{"minRaw":0,"maxRaw":4294967296}}}}
                """);
            var (code, output) = RunHelper($"--test-driver \"{file}\"");
            Assert.Equal(0, code);
            using var doc = JsonDocument.Parse(output);
            Assert.False(doc.RootElement.GetProperty("ok").GetBoolean(), output);
            Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("error").GetString()));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
