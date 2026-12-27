using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using FloatingIsland.Core.SystemFlyouts;

namespace FloatingIsland.Platform.SystemFlyouts;

public sealed class ExternalBatteryPipeServer : IDisposable
{
    public const string DefaultPipeName = "FloatingIsland.Battery";
    private const int MaxServerInstances = 4;
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(2);

    private readonly object _gate = new();
    private readonly SecurityIdentifier _userSid;
    private CancellationTokenSource? _cts;
    private Task? _listenTask;
    private bool _disposed;

    public string PipeName { get; }

    public event Action<IReadOnlyList<ExternalBatteryReading>>? ReadingsReceived;
    public event Action<string>? KeyRemoved;

    public ExternalBatteryPipeServer(string pipeName = DefaultPipeName)
    {
        PipeName = string.IsNullOrWhiteSpace(pipeName) ? DefaultPipeName : pipeName;
        using var identity = WindowsIdentity.GetCurrent();
        _userSid = identity.User ?? throw new InvalidOperationException("Cannot resolve current Windows user SID for battery Named Pipe.");
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || (_listenTask is not null && !_listenTask.IsCompleted))
                return;

            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _listenTask = Task.Run(() => AcceptLoopAsync(ct), ct);
        }
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        Task? listenTask;
        lock (_gate)
        {
            cts = _cts;
            _cts = null;
            listenTask = _listenTask;
            _listenTask = null;
        }

        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
        }

        if (listenTask is not null)
        {
            try { listenTask.Wait(TimeSpan.FromSeconds(1)); } catch { }
        }

        if (cts is not null)
        {
            try { cts.Dispose(); } catch { }
        }
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = CreateSecuredServerStream();
                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                var connected = server;
                server = null;
                _ = Task.Run(() => HandleClientAsync(connected, ct), CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                if (ct.IsCancellationRequested)
                    break;
                try { await Task.Delay(100, ct).ConfigureAwait(false); } catch { break; }
            }
            finally
            {
                if (server is not null)
                {
                    try { server.Dispose(); } catch { }
                }
            }
        }
    }

    private NamedPipeServerStream CreateSecuredServerStream()
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(_userSid, PipeAccessRights.FullControl, AccessControlType.Allow));

        return NamedPipeServerStreamAcl.Create(
            PipeName,
            PipeDirection.InOut,
            MaxServerInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            inBufferSize: ExternalBatteryProtocol.MaxPipeLineBytes + 1024,
            outBufferSize: 4096,
            pipeSecurity: security);
    }

    private async Task HandleClientAsync(NamedPipeServerStream stream, CancellationToken serverCt)
    {
        await using (stream.ConfigureAwait(false))
        {
            try
            {
                using var readCts = CancellationTokenSource.CreateLinkedTokenSource(serverCt);
                readCts.CancelAfter(ReadTimeout);

                var (line, tooLong) = await ReadBoundedLineAsync(stream, ExternalBatteryProtocol.MaxPipeLineBytes, readCts.Token)
                    .ConfigureAwait(false);

                string ack;
                if (tooLong)
                {
                    ack = MakeAck(false, $"Dòng JSON vượt quá {ExternalBatteryProtocol.MaxPipeLineBytes / 1024} KB.");
                }
                else if (string.IsNullOrWhiteSpace(line))
                {
                    ack = MakeAck(false, "Dòng JSON trống.");
                }
                else if (!ExternalBatteryProtocol.TryParsePayload(line, DateTimeOffset.UtcNow, out var parsed))
                {
                    ack = MakeAck(false, parsed.Error ?? "Payload không hợp lệ.");
                }
                else if (parsed.Kind == ExternalBatteryCommandKind.Remove && parsed.RemoveKey is not null)
                {
                    KeyRemoved?.Invoke(parsed.RemoveKey);
                    ack = MakeAck(true, null);
                }
                else
                {
                    ReadingsReceived?.Invoke(parsed.Readings);
                    ack = MakeAck(true, null);
                }

                var ackBytes = Encoding.UTF8.GetBytes(ack + "\n");
                await stream.WriteAsync(ackBytes, readCts.Token).ConfigureAwait(false);
                await stream.FlushAsync(readCts.Token).ConfigureAwait(false);
            }
            catch
            {
                // Client disconnected or timed out.
            }
        }
    }

    private static async Task<(string Line, bool TooLong)> ReadBoundedLineAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        using var ms = new MemoryStream(Math.Min(maxBytes, 4096));
        var one = new byte[1];
        bool tooLong = false;

        while (true)
        {
            int n = await stream.ReadAsync(one.AsMemory(0, 1), ct).ConfigureAwait(false);
            if (n == 0)
                break;

            byte b = one[0];
            if (b == (byte)'\n')
                break;
            if (b == (byte)'\r')
                continue;

            if (ms.Length >= maxBytes)
            {
                tooLong = true;
                // Drain remaining bytes until newline/EOF so client still reads ack.
                continue;
            }

            ms.WriteByte(b);
        }

        return (tooLong ? string.Empty : Encoding.UTF8.GetString(ms.ToArray()), tooLong);
    }

    private static string MakeAck(bool ok, string? error) =>
        ok
            ? "{\"ok\":true}"
            : JsonSerializer.Serialize(new { ok = false, error });

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
        }
        Stop();
    }
}
