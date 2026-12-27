using FloatingIsland.Core.SystemFlyouts;
using FloatingIsland.Platform.SystemFlyouts;
using Xunit;

namespace FloatingIsland.Tests.Platform;

public sealed class CustomBatteryDriverStoreTests
{
    private static string MakeTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fi-drv-store-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void ImportOverwriteToggleDeleteAndSample_WorkEndToEnd()
    {
        var storeDir = MakeTempDir();
        var srcDir = MakeTempDir();
        try
        {
            var store = new CustomBatteryDriverStore(storeDir);

            // Invalid import rejected without writing
            var badPath = Path.Combine(srcDir, "bad.json");
            File.WriteAllText(badPath, """{"schemaVersion":2,"id":"x"}""");
            var badRes = store.ImportFromFile(badPath);
            Assert.False(badRes.Ok);
            Assert.Empty(store.ListDrivers());

            // Valid import writes <id>.json
            var srcPath = Path.Combine(srcDir, "my-mouse.json");
            File.WriteAllText(srcPath, """
                {"schemaVersion":1,"id":"my-mouse","name":"My Mouse","kind":"mouse",
                 "match":{"vid":"0x3554","pids":["0xF51A"]},"mode":"family","family":"compx"}
                """);
            var res1 = store.ImportFromFile(srcPath);
            Assert.True(res1.Ok, res1.Error);
            Assert.False(res1.OverwroteExisting);
            Assert.Single(store.ListDrivers());

            // Duplicate id overwrites
            var res2 = store.ImportFromFile(srcPath);
            Assert.True(res2.Ok);
            Assert.True(res2.OverwroteExisting);
            Assert.Single(store.ListDrivers());

            // Toggle enabled=false persists
            var targetPath = res2.Entry!.FilePath;
            Assert.True(store.SetEnabled(targetPath, false));
            Assert.False(store.ListDrivers()[0].Definition.Enabled);

            // Delete removes file
            Assert.True(store.Delete(targetPath));
            Assert.Empty(store.ListDrivers());

            // Sample file validates cleanly
            var samplePath = store.CreateSampleFile();
            Assert.True(File.Exists(samplePath));
            Assert.True(CustomBatteryDriverValidator.TryValidateJson(File.ReadAllText(samplePath), out var sampleDef, out _));
            Assert.False(sampleDef!.Enabled);
        }
        finally
        {
            try { Directory.Delete(storeDir, true); } catch { }
            try { Directory.Delete(srcDir, true); } catch { }
        }
    }
}
