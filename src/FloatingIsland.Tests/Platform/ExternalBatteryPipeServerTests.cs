using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using FloatingIsland.Core.SystemFlyouts;
using FloatingIsland.Platform.SystemFlyouts;
using Xunit;

namespace FloatingIsland.Tests.Platform;

public sealed class ExternalBatteryPipeServerTests
{
    private static async Task<string> SendLineAsync(string pipeName, string line)
    {
        await using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(3000);
        using var writer = new StreamWriter(client, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(client, Encoding.UTF8, false, leaveOpen: true);
        await writer.WriteLineAsync(line);
        return await reader.ReadLineAsync() ?? string.Empty;
    }

    [Fact]
    public async Task UpsertAndRemove_ReturnOkAckAndRaiseEvents()
    {
        var pipeName = "FloatingIsland.Battery.Test." + Guid.NewGuid().ToString("N");
        var upsertTcs = new TaskCompletionSource<IReadOnlyList<ExternalBatteryReading>>();
        var removeTcs = new TaskCompletionSource<string>();

        using var server = new ExternalBatteryPipeServer(pipeName);
        server.ReadingsReceived += r => upsertTcs.TrySetResult(r);
        server.KeyRemoved += k => removeTcs.TrySetResult(k);
        server.Start();

        var ack1 = await SendLineAsync(pipeName, """{"key":"phone","name":"Phone","percent":88,"charging":true}""");
        using (var doc = JsonDocument.Parse(ack1))
            Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());

        var readings = await upsertTcs.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Single(readings);
        Assert.Equal("ext:phone", readings[0].Key);
        Assert.Equal(88, readings[0].Percent);

        var ack2 = await SendLineAsync(pipeName, """{"schemaVersion":1,"action":"remove","key":"phone"}""");
        using (var doc = JsonDocument.Parse(ack2))
            Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());

        Assert.Equal("ext:phone", await removeTcs.Task.WaitAsync(TimeSpan.FromSeconds(3)));
    }

    [Fact]
    public async Task MalformedSystemSpoofAndOversizeLine_ReturnErrorAck()
    {
        var pipeName = "FloatingIsland.Battery.Test." + Guid.NewGuid().ToString("N");
        using var server = new ExternalBatteryPipeServer(pipeName);
        server.Start();

        var ackBad = await SendLineAsync(pipeName, "{bad");
        using (var doc = JsonDocument.Parse(ackBad))
            Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());

        var ackSpoof = await SendLineAsync(pipeName, """{"key":"system:laptop","name":"Fake","percent":1}""");
        using (var doc = JsonDocument.Parse(ackSpoof))
            Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());

        string huge = new string('x', ExternalBatteryProtocol.MaxPipeLineBytes + 256);
        var ackHuge = await SendLineAsync(pipeName, huge);
        using (var doc = JsonDocument.Parse(ackHuge))
            Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());

        server.Stop();
        server.Stop();
        server.Dispose();
    }
}
