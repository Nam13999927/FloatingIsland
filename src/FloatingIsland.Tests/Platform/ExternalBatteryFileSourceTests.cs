using FloatingIsland.Core.SystemFlyouts;
using FloatingIsland.Platform.SystemFlyouts;
using Xunit;

namespace FloatingIsland.Tests.Platform;

public sealed class ExternalBatteryFileSourceTests
{
    private static string MakeTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fi-ext-file-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public async Task Start_LoadsInitialFile_AndUsesLastWriteTimeUtcWhenUpdatedAtOmitted()
    {
        var dir = MakeTempDir();
        try
        {
            var file = Path.Combine(dir, "stale.json");
            var oldTime = new DateTime(2026, 12, 26, 10, 0, 0, DateTimeKind.Utc);
            File.WriteAllText(file, """{"key":"old-phone","name":"Old Phone","percent":42}""");
            File.SetLastWriteTimeUtc(file, oldTime);

            var tcs = new TaskCompletionSource<(string Path, IReadOnlyList<ExternalBatteryReading> Readings)>();
            using var source = new ExternalBatteryFileSource(dir);
            source.FileReadingsUpdated += (p, r) => tcs.TrySetResult((p, r));
            source.Start();

            var result = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(Path.GetFullPath(file), result.Path);
            Assert.Single(result.Readings);
            Assert.Equal("ext:old-phone", result.Readings[0].Key);
            Assert.Equal(oldTime, result.Readings[0].UpdatedAtUtc.UtcDateTime, TimeSpan.FromSeconds(1));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public async Task LiveCreateModifyDelete_AndTransientWriteLockRetry_WorkReliably()
    {
        var dir = MakeTempDir();
        try
        {
            var updatedTcs = new TaskCompletionSource<int>();
            var removedTcs = new TaskCompletionSource<string>();
            using var source = new ExternalBatteryFileSource(dir);
            source.FileReadingsUpdated += (_, r) =>
            {
                if (r.Count == 1 && r[0].Percent == 77)
                    updatedTcs.TrySetResult(r[0].Percent);
            };
            source.FileRemoved += p => removedTcs.TrySetResult(p);
            source.Start();

            var file = Path.Combine(dir, "mouse.json");
            // Hold exclusive lock across the 150ms debounce (~200ms) so the IOException retry loop is exercised.
            await using (var fs = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var bytes = System.Text.Encoding.UTF8.GetBytes("""{"key":"m1","name":"Mouse","percent":77}""");
                await fs.WriteAsync(bytes);
                await fs.FlushAsync();
                await Task.Delay(200);
            }

            Assert.Equal(77, await updatedTcs.Task.WaitAsync(TimeSpan.FromSeconds(3)));

            File.Delete(file);
            var removedPath = await removedTcs.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(Path.GetFullPath(file), removedPath);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public async Task OversizedAndInvalidFiles_AreIgnored_AndStopStopsEvents()
    {
        var dir = MakeTempDir();
        try
        {
            int count = 0;
            using var source = new ExternalBatteryFileSource(dir);
            source.FileReadingsUpdated += (_, _) => Interlocked.Increment(ref count);
            source.Start();

            File.WriteAllText(Path.Combine(dir, "bad.json"), "{broken");
            File.WriteAllText(Path.Combine(dir, "huge.json"), new string('a', ExternalBatteryProtocol.MaxFileBytes + 10));
            await Task.Delay(400);
            Assert.Equal(0, Volatile.Read(ref count));

            source.Stop();
            File.WriteAllText(Path.Combine(dir, "afterstop.json"), """{"key":"x","name":"X","percent":50}""");
            await Task.Delay(400);
            Assert.Equal(0, Volatile.Read(ref count));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
