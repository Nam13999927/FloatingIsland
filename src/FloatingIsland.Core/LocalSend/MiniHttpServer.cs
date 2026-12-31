using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace FloatingIsland.Core.LocalSend;

public sealed class MiniHttpContext
{
    private const int StreamBufferSize = 64 * 1024;
    private readonly Stream _responseStream;
    private bool _headersSent;

    public string Method { get; }
    public string Path { get; }
    public string RawTarget { get; }
    public IReadOnlyDictionary<string, string> Query { get; }
    public IReadOnlyDictionary<string, string> RequestHeaders { get; }
    public Stream RequestBody { get; }
    public IPAddress? RemoteIpAddress { get; }
    public X509Certificate2? ClientCertificate { get; }
    public CancellationToken RequestAborted { get; }

    public int StatusCode { get; set; } = 200;
    public string? ContentType { get; set; }
    public long? ContentLength { get; set; }
    public Dictionary<string, string> ResponseHeaders { get; } = new(StringComparer.OrdinalIgnoreCase);
    public bool IsHead => string.Equals(Method, "HEAD", StringComparison.OrdinalIgnoreCase);

    internal bool HeadersSent => _headersSent;

    internal MiniHttpContext(
        string method,
        string path,
        string rawTarget,
        IReadOnlyDictionary<string, string> query,
        IReadOnlyDictionary<string, string> requestHeaders,
        Stream requestBody,
        Stream responseStream,
        IPAddress? remoteIpAddress,
        X509Certificate2? clientCertificate,
        CancellationToken requestAborted)
    {
        Method = method;
        Path = path;
        RawTarget = rawTarget;
        Query = query;
        RequestHeaders = requestHeaders;
        RequestBody = requestBody;
        _responseStream = responseStream;
        RemoteIpAddress = remoteIpAddress;
        ClientCertificate = clientCertificate;
        RequestAborted = requestAborted;
    }

    internal static bool IsBodylessStatus(int statusCode) =>
        statusCode == 204 || (statusCode >= 100 && statusCode < 200);

    public async Task WriteStatusAsync(int statusCode, string? textBody = null, CancellationToken ct = default)
    {
        if (!string.IsNullOrEmpty(textBody))
        {
            await WriteTextAsync(textBody, "text/plain; charset=utf-8", statusCode, ct).ConfigureAwait(false);
            return;
        }

        StatusCode = statusCode;
        if (IsBodylessStatus(statusCode))
            ContentLength = null;
        else
            ContentLength ??= IsHead ? ContentLength : 0;
        using var linked = LinkToken(ct);
        await SendHeadersAsync(linked.Token).ConfigureAwait(false);
        await _responseStream.FlushAsync(linked.Token).ConfigureAwait(false);
    }

    public Task WriteTextAsync(
        string body,
        string contentType = "text/plain; charset=utf-8",
        int statusCode = 200,
        CancellationToken ct = default)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(body ?? string.Empty);
        return WriteBytesAsync(bytes, contentType, statusCode, ct);
    }

    public Task WriteJsonAsync<T>(
        T value,
        JsonSerializerOptions options,
        int statusCode = 200,
        CancellationToken ct = default)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(value, options);
        return WriteBytesAsync(bytes, "application/json; charset=utf-8", statusCode, ct);
    }

    public async Task WriteBytesAsync(
        ReadOnlyMemory<byte> bytes,
        string contentType,
        int statusCode = 200,
        CancellationToken ct = default)
    {
        StatusCode = statusCode;
        ContentType = contentType;
        ContentLength = bytes.Length;

        using var linked = LinkToken(ct);
        await SendHeadersAsync(linked.Token).ConfigureAwait(false);
        if (!IsHead && bytes.Length > 0)
            await _responseStream.WriteAsync(bytes, linked.Token).ConfigureAwait(false);
        await _responseStream.FlushAsync(linked.Token).ConfigureAwait(false);
    }

    public async Task StreamFromAsync(
        Stream source,
        string contentType,
        long? contentLength = null,
        int statusCode = 200,
        CancellationToken ct = default)
    {
        StatusCode = statusCode;
        ContentType = contentType;
        if (contentLength.HasValue)
            ContentLength = contentLength.Value;

        using var linked = LinkToken(ct);
        await SendHeadersAsync(linked.Token).ConfigureAwait(false);
        if (IsHead)
        {
            await _responseStream.FlushAsync(linked.Token).ConfigureAwait(false);
            return;
        }

        byte[] buffer = ArrayPool<byte>.Shared.Rent(StreamBufferSize);
        try
        {
            int read;
            while ((read = await source.ReadAsync(buffer.AsMemory(0, StreamBufferSize), linked.Token).ConfigureAwait(false)) > 0)
            {
                await _responseStream.WriteAsync(buffer.AsMemory(0, read), linked.Token).ConfigureAwait(false);
            }
            await _responseStream.FlushAsync(linked.Token).ConfigureAwait(false);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    internal async Task SendHeadersAsync(CancellationToken ct)
    {
        if (_headersSent)
            return;

        bool bodyless = IsBodylessStatus(StatusCode);
        var sb = new StringBuilder(256);
        sb.Append("HTTP/1.1 ").Append(StatusCode).Append(' ').Append(GetReasonPhrase(StatusCode)).Append("\r\n");

        if (!string.IsNullOrEmpty(ContentType) && !ResponseHeaders.ContainsKey("Content-Type"))
        {
            ValidateHeaderValue(ContentType, nameof(ContentType));
            sb.Append("Content-Type: ").Append(ContentType).Append("\r\n");
        }

        if (!bodyless && ContentLength.HasValue && !ResponseHeaders.ContainsKey("Content-Length"))
            sb.Append("Content-Length: ").Append(ContentLength.Value.ToString(CultureInfo.InvariantCulture)).Append("\r\n");

        foreach (var kvp in ResponseHeaders)
        {
            if (string.Equals(kvp.Key, "Connection", StringComparison.OrdinalIgnoreCase))
                continue;
            if (bodyless && string.Equals(kvp.Key, "Content-Length", StringComparison.OrdinalIgnoreCase))
                continue;
            ValidateHeaderValue(kvp.Key, nameof(ResponseHeaders));
            ValidateHeaderValue(kvp.Value, nameof(ResponseHeaders));
            sb.Append(kvp.Key).Append(": ").Append(kvp.Value).Append("\r\n");
        }

        sb.Append("Connection: close\r\n\r\n");
        byte[] headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
        _headersSent = true;
        await _responseStream.WriteAsync(headerBytes, ct).ConfigureAwait(false);
    }

    private static void ValidateHeaderValue(string s, string paramName)
    {
        if (s.AsSpan().IndexOfAny('\r', '\n') >= 0)
            throw new ArgumentException("Header name or value cannot contain CR or LF characters.", paramName);
    }

    private CancellationTokenSource LinkToken(CancellationToken ct) =>
        ct.CanBeCanceled && ct != RequestAborted
            ? CancellationTokenSource.CreateLinkedTokenSource(RequestAborted, ct)
            : CancellationTokenSource.CreateLinkedTokenSource(RequestAborted);

    private static string GetReasonPhrase(int statusCode) => statusCode switch
    {
        100 => "Continue",
        200 => "OK",
        204 => "No Content",
        400 => "Bad Request",
        403 => "Forbidden",
        404 => "Not Found",
        405 => "Method Not Allowed",
        410 => "Gone",
        413 => "Payload Too Large",
        431 => "Request Header Fields Too Large",
        499 => "Client Closed Request",
        500 => "Internal Server Error",
        _ => "Status"
    };
}

public sealed class MiniHttpServer : IAsyncDisposable
{
    public const int MaxHeaderBytes = 32 * 1024;
    public const int MaxConcurrentConnections = 64;
    private static readonly TimeSpan DefaultHeaderTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan DefaultIdleIoTimeout = TimeSpan.FromSeconds(30);
    private static readonly byte[] ContinueResponse = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");

    private readonly Func<MiniHttpContext, Task> _handler;
    private readonly X509Certificate2? _tlsCertificate;
    private readonly TimeSpan _headerTimeout;
    private readonly TimeSpan _idleIoTimeout;
    private readonly SemaphoreSlim _connectionSlots = new(MaxConcurrentConnections, MaxConcurrentConnections);
    private readonly ConcurrentDictionary<int, Task> _activeConnections = new();

    private TcpListener? _listener;
    private CancellationTokenSource? _serverCts;
    private Task? _acceptLoopTask;
    private int _nextConnId;

    public int BoundPort { get; private set; }
    public bool IsRunning => _listener is not null && _serverCts is not null && !_serverCts.IsCancellationRequested;

    public MiniHttpServer(
        Func<MiniHttpContext, Task> handler,
        X509Certificate2? tlsCertificate = null,
        TimeSpan? headerTimeout = null,
        TimeSpan? idleIoTimeout = null)
    {
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
        _tlsCertificate = tlsCertificate;
        _headerTimeout = headerTimeout ?? DefaultHeaderTimeout;
        _idleIoTimeout = idleIoTimeout ?? DefaultIdleIoTimeout;
    }

    public Task StartAsync(int port, CancellationToken ct = default)
    {
        if (IsRunning)
            throw new InvalidOperationException("MiniHttpServer is already running.");

        ct.ThrowIfCancellationRequested();

        TcpListener listener;
        try
        {
            listener = new TcpListener(IPAddress.IPv6Any, port);
            listener.Server.DualMode = true;
            listener.Server.ExclusiveAddressUse = true;
            listener.Start();
        }
        catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AddressFamilyNotSupported or SocketError.ProtocolNotSupported or SocketError.OperationNotSupported)
        {
            listener = new TcpListener(IPAddress.Any, port);
            listener.Server.ExclusiveAddressUse = true;
            listener.Start();
        }

        _listener = listener;
        BoundPort = ((IPEndPoint)listener.LocalEndpoint).Port;
        _serverCts = new CancellationTokenSource();
        var serverToken = _serverCts.Token;
        _acceptLoopTask = Task.Run(() => AcceptLoopAsync(listener, serverToken), CancellationToken.None);
        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        var cts = Interlocked.Exchange(ref _serverCts, null);
        var listener = Interlocked.Exchange(ref _listener, null);
        var acceptTask = Interlocked.Exchange(ref _acceptLoopTask, null);
        BoundPort = 0;

        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
        }

        if (listener is not null)
        {
            try { listener.Stop(); } catch { }
        }

        if (acceptTask is not null)
        {
            try { await acceptTask.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch { }
        }

        var inFlight = _activeConnections.Values.ToArray();
        if (inFlight.Length > 0)
        {
            try { await Task.WhenAll(inFlight).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch { }
        }

        cts?.Dispose();
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken serverToken)
    {
        while (!serverToken.IsCancellationRequested)
        {
            TcpClient? client = null;
            try
            {
                client = await listener.AcceptTcpClientAsync(serverToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException) when (serverToken.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                continue;
            }

            if (!_connectionSlots.Wait(0, CancellationToken.None))
            {
                try { client.Close(); } catch { }
                continue;
            }

            int connId = Interlocked.Increment(ref _nextConnId);
            var connTask = HandleConnectionAsync(client, serverToken);
            _activeConnections[connId] = connTask;
            _ = connTask.ContinueWith(
                static (_, state) =>
                {
                    if (state is ValueTuple<ConcurrentDictionary<int, Task>, int, SemaphoreSlim> s)
                    {
                        s.Item1.TryRemove(s.Item2, out Task? _);
                        s.Item3.Release();
                    }
                },
                (_activeConnections, connId, _connectionSlots),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    private async Task HandleConnectionAsync(TcpClient client, CancellationToken serverToken)
    {
        X509Certificate2? ownedClientCert = null;
        Stream? activeStream = null;
        using var connCts = CancellationTokenSource.CreateLinkedTokenSource(serverToken);

        try
        {
            client.NoDelay = true;
            var remoteIp = (client.Client.RemoteEndPoint as IPEndPoint)?.Address;
            if (remoteIp is not null && remoteIp.IsIPv4MappedToIPv6)
                remoteIp = remoteIp.MapToIPv4();

            Stream transport = client.GetStream();
            activeStream = transport;

            if (_tlsCertificate is not null)
            {
                var sslStream = new SslStream(transport, leaveInnerStreamOpen: false);
                activeStream = sslStream;

                using var hsCts = CancellationTokenSource.CreateLinkedTokenSource(connCts.Token);
                hsCts.CancelAfter(_headerTimeout);

                await sslStream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = _tlsCertificate,
                    ClientCertificateRequired = true,
                    RemoteCertificateValidationCallback = (_, _, _, _) => true,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    CertificateRevocationCheckMode = X509RevocationMode.NoCheck
                }, hsCts.Token).ConfigureAwait(false);

                if (sslStream.RemoteCertificate is not null)
                {
                    ownedClientCert = new X509Certificate2(sslStream.RemoteCertificate);
                }
            }

            var headerRead = await ReadHeadersAsync(activeStream, connCts.Token).ConfigureAwait(false);
            if (headerRead.Status == HeaderReadStatus.EmptyOrClosed)
                return;

            if (headerRead.Status == HeaderReadStatus.TooLarge)
            {
                await WriteSimpleErrorAsync(activeStream, 431, "Request Header Fields Too Large", connCts.Token).ConfigureAwait(false);
                return;
            }

            if (headerRead.Status == HeaderReadStatus.Invalid)
            {
                await WriteSimpleErrorAsync(activeStream, 400, "Bad Request", connCts.Token).ConfigureAwait(false);
                return;
            }

            string method = headerRead.Method;
            if (!IsSupportedMethod(method))
            {
                await WriteSimpleErrorAsync(activeStream, 405, "Method Not Allowed", connCts.Token).ConfigureAwait(false);
                return;
            }

            if (!TrySplitTarget(headerRead.RawTarget, out string path, out var query))
            {
                await WriteSimpleErrorAsync(activeStream, 400, "Bad Request", connCts.Token).ConfigureAwait(false);
                return;
            }

            var headers = headerRead.Headers;
            bool needsContinue = headers.TryGetValue("Expect", out var expectValue) &&
                                 expectValue.Contains("100-continue", StringComparison.OrdinalIgnoreCase);
            Func<CancellationToken, Task>? onFirstRead = null;
            if (needsContinue)
            {
                int sentContinue = 0;
                onFirstRead = async ct =>
                {
                    if (Interlocked.CompareExchange(ref sentContinue, 1, 0) == 0)
                    {
                        await activeStream.WriteAsync(ContinueResponse, ct).ConfigureAwait(false);
                        await activeStream.FlushAsync(ct).ConfigureAwait(false);
                    }
                };
            }

            var timeoutStream = new IdleTimeoutStream(activeStream, _idleIoTimeout);
            Stream bufferedStream = headerRead.BodyPrefix.Length > 0
                ? new PrefixedReadStream(headerRead.BodyPrefix, timeoutStream)
                : timeoutStream;

            Stream requestBody;
            if (headers.TryGetValue("Transfer-Encoding", out var te) &&
                te.Contains("chunked", StringComparison.OrdinalIgnoreCase))
            {
                requestBody = new ChunkedReadStream(bufferedStream);
            }
            else if (headers.TryGetValue("Content-Length", out var clRaw))
            {
                if (!long.TryParse(clRaw.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long contentLength))
                {
                    await WriteSimpleErrorAsync(activeStream, 400, "Bad Request", connCts.Token).ConfigureAwait(false);
                    return;
                }
                requestBody = new BoundedReadStream(bufferedStream, contentLength);
            }
            else
            {
                requestBody = Stream.Null;
            }

            if (onFirstRead is not null && requestBody != Stream.Null)
                requestBody = new LazyContinueReadStream(requestBody, onFirstRead);

            var ctx = new MiniHttpContext(
                method,
                path,
                headerRead.RawTarget,
                query,
                headers,
                requestBody,
                timeoutStream,
                remoteIp,
                ownedClientCert,
                connCts.Token);

            try
            {
                await _handler(ctx).ConfigureAwait(false);
                if (!ctx.HeadersSent)
                {
                    if (!MiniHttpContext.IsBodylessStatus(ctx.StatusCode))
                        ctx.ContentLength ??= 0;
                    await ctx.SendHeadersAsync(connCts.Token).ConfigureAwait(false);
                    await activeStream.FlushAsync(connCts.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // Server stopped or client aborted
            }
            catch
            {
                if (!ctx.HeadersSent)
                {
                    try
                    {
                        await WriteSimpleErrorAsync(activeStream, 500, "Internal Server Error", CancellationToken.None).ConfigureAwait(false);
                    }
                    catch { }
                }
            }

            if (activeStream is SslStream sslShutdown)
            {
                try { await sslShutdown.ShutdownAsync().ConfigureAwait(false); } catch { }
            }
            try { client.Client.Shutdown(SocketShutdown.Send); } catch { }
        }
        catch
        {
            // Ignore dropped/malformed client connections and TLS handshake failures
        }
        finally
        {
            ownedClientCert?.Dispose();
            if (activeStream is not null)
            {
                try { await activeStream.DisposeAsync().ConfigureAwait(false); } catch { }
            }
            try { client.Dispose(); } catch { }
        }
    }

    private enum HeaderReadStatus
    {
        Ok,
        EmptyOrClosed,
        TooLarge,
        Invalid
    }

    private readonly struct HeaderReadResult
    {
        public HeaderReadStatus Status { get; init; }
        public string Method { get; init; }
        public string RawTarget { get; init; }
        public Dictionary<string, string> Headers { get; init; }
        public ReadOnlyMemory<byte> BodyPrefix { get; init; }
    }

    private async Task<HeaderReadResult> ReadHeadersAsync(Stream stream, CancellationToken serverToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(serverToken);
        timeoutCts.CancelAfter(_headerTimeout);

        byte[] buffer = new byte[4096];
        int filled = 0;
        int headerEnd = -1;

        while (true)
        {
            if (filled == buffer.Length)
            {
                if (buffer.Length >= MaxHeaderBytes)
                    return new HeaderReadResult { Status = HeaderReadStatus.TooLarge };
                int newSize = Math.Min(MaxHeaderBytes, buffer.Length * 2);
                Array.Resize(ref buffer, newSize);
            }

            int read;
            try
            {
                read = await stream.ReadAsync(buffer.AsMemory(filled, buffer.Length - filled), timeoutCts.Token).ConfigureAwait(false);
            }
            catch
            {
                return new HeaderReadResult { Status = HeaderReadStatus.EmptyOrClosed };
            }

            if (read == 0)
                return new HeaderReadResult { Status = HeaderReadStatus.EmptyOrClosed };

            int searchStart = Math.Max(0, filled - 3);
            filled += read;

            headerEnd = IndexOfHeaderTerminator(buffer.AsSpan(0, filled), searchStart);
            if (headerEnd >= 0)
                break;

            if (filled >= MaxHeaderBytes)
                return new HeaderReadResult { Status = HeaderReadStatus.TooLarge };
        }

        string headerText = Encoding.ASCII.GetString(buffer, 0, headerEnd);
        int bodyStart = headerEnd + 4;
        ReadOnlyMemory<byte> prefix = bodyStart < filled
            ? buffer.AsMemory(bodyStart, filled - bodyStart).ToArray()
            : ReadOnlyMemory<byte>.Empty;

        string[] lines = headerText.Split("\r\n");
        if (lines.Length == 0 || string.IsNullOrWhiteSpace(lines[0]))
            return new HeaderReadResult { Status = HeaderReadStatus.Invalid };

        string[] requestLine = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (requestLine.Length < 2)
            return new HeaderReadResult { Status = HeaderReadStatus.Invalid };

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < lines.Length; i++)
        {
            string line = lines[i];
            int colon = line.IndexOf(':');
            if (colon <= 0)
                continue;
            string name = line[..colon].Trim();
            string value = line[(colon + 1)..].Trim();
            if (headers.TryGetValue(name, out var existing))
                headers[name] = existing + ", " + value;
            else
                headers[name] = value;
        }

        return new HeaderReadResult
        {
            Status = HeaderReadStatus.Ok,
            Method = requestLine[0].ToUpperInvariant(),
            RawTarget = requestLine[1],
            Headers = headers,
            BodyPrefix = prefix
        };
    }

    private static int IndexOfHeaderTerminator(ReadOnlySpan<byte> span, int startIndex)
    {
        for (int i = startIndex; i <= span.Length - 4; i++)
        {
            if (span[i] == '\r' && span[i + 1] == '\n' && span[i + 2] == '\r' && span[i + 3] == '\n')
                return i;
        }
        return -1;
    }

    private static bool IsSupportedMethod(string method) =>
        string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(method, "HEAD", StringComparison.OrdinalIgnoreCase);

    private static bool TrySplitTarget(string rawTarget, out string path, out Dictionary<string, string> query)
    {
        query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int qIdx = rawTarget.IndexOf('?');
        string rawPath = qIdx >= 0 ? rawTarget[..qIdx] : rawTarget;
        path = rawPath.StartsWith('/') ? rawPath : "/" + rawPath;

        if (qIdx < 0 || qIdx == rawTarget.Length - 1)
            return true;

        string qs = rawTarget[(qIdx + 1)..];
        try
        {
            foreach (string pair in qs.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = pair.IndexOf('=');
                string rawKey = eq >= 0 ? pair[..eq] : pair;
                string rawVal = eq >= 0 ? pair[(eq + 1)..] : string.Empty;
                string key = DecodeQueryComponent(rawKey);
                string val = DecodeQueryComponent(rawVal);
                if (!string.IsNullOrEmpty(key))
                    query[key] = val;
            }
            return true;
        }
        catch (UriFormatException)
        {
            query.Clear();
            return false;
        }
    }

    private static string DecodeQueryComponent(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '%')
            {
                if (i + 2 >= s.Length || !char.IsAsciiHexDigit(s[i + 1]) || !char.IsAsciiHexDigit(s[i + 2]))
                    throw new UriFormatException("Invalid percent-encoding in query component.");
                i += 2;
            }
        }
        return Uri.UnescapeDataString(s.Replace('+', ' '));
    }

    private static async Task WriteSimpleErrorAsync(Stream stream, int statusCode, string reason, CancellationToken ct)
    {
        byte[] body = Encoding.UTF8.GetBytes(reason);
        string head = $"HTTP/1.1 {statusCode} {reason}\r\n" +
                      "Content-Type: text/plain; charset=utf-8\r\n" +
                      $"Content-Length: {body.Length}\r\n" +
                      "Connection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), ct).ConfigureAwait(false);
        await stream.WriteAsync(body, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private sealed class PrefixedReadStream : Stream
    {
        private ReadOnlyMemory<byte> _prefix;
        private int _offset;
        private readonly Stream _inner;

        public PrefixedReadStream(ReadOnlyMemory<byte> prefix, Stream inner)
        {
            _prefix = prefix;
            _inner = inner;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count), CancellationToken.None).AsTask().GetAwaiter().GetResult();

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int remaining = _prefix.Length - _offset;
            if (remaining > 0)
            {
                int copy = Math.Min(remaining, buffer.Length);
                _prefix.Slice(_offset, copy).CopyTo(buffer);
                _offset += copy;
                return ValueTask.FromResult(copy);
            }
            return _inner.ReadAsync(buffer, cancellationToken);
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class BoundedReadStream : Stream
    {
        private readonly Stream _inner;
        private long _remaining;

        public BoundedReadStream(Stream inner, long contentLength)
        {
            _inner = inner;
            _remaining = contentLength;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count), CancellationToken.None).AsTask().GetAwaiter().GetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_remaining <= 0 || buffer.Length == 0)
                return 0;
            int toRead = (int)Math.Min(_remaining, buffer.Length);
            int read = await _inner.ReadAsync(buffer[..toRead], cancellationToken).ConfigureAwait(false);
            if (read == 0)
                throw new IOException("Unexpected end of request body.");
            _remaining -= read;
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class ChunkedReadStream : Stream
    {
        private const int MaxTrailerLines = 64;
        private const int MaxTrailerBytes = 32 * 1024;
        private readonly Stream _inner;
        private readonly byte[] _singleByte = new byte[1];
        private long _chunkRemaining;
        private bool _eof;
        private bool _needChunkTrailerCrlf;

        public ChunkedReadStream(Stream inner)
        {
            _inner = inner;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count), CancellationToken.None).AsTask().GetAwaiter().GetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_eof || buffer.Length == 0)
                return 0;

            while (_chunkRemaining == 0)
            {
                if (_needChunkTrailerCrlf)
                {
                    string? crlf = await ReadLineAsync(cancellationToken).ConfigureAwait(false);
                    if (crlf is null || crlf.Length != 0)
                        throw new IOException("Invalid chunk terminator.");
                    _needChunkTrailerCrlf = false;
                }

                string? sizeLine = await ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (sizeLine is null)
                    throw new IOException("Unexpected end of chunked request body.");

                int semi = sizeLine.IndexOf(';');
                if (semi >= 0)
                    sizeLine = sizeLine[..semi];
                sizeLine = sizeLine.Trim();

                if (!long.TryParse(sizeLine, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long chunkSize) || chunkSize < 0)
                    throw new IOException($"Invalid chunk size: '{sizeLine}'");

                if (chunkSize == 0)
                {
                    // Drain optional trailer headers until empty line
                    int trailerLines = 0;
                    int trailerBytes = 0;
                    while (true)
                    {
                        string? trailer = await ReadLineAsync(cancellationToken).ConfigureAwait(false);
                        if (trailer is null)
                            throw new IOException("Unexpected end of chunked request trailers.");
                        if (trailer.Length == 0)
                            break;
                        trailerLines++;
                        trailerBytes += trailer.Length + 2;
                        if (trailerLines > MaxTrailerLines || trailerBytes > MaxTrailerBytes)
                            throw new IOException("Chunked request trailers exceeded limit.");
                    }
                    _eof = true;
                    return 0;
                }

                _chunkRemaining = chunkSize;
                _needChunkTrailerCrlf = true;
            }

            int toRead = (int)Math.Min(_chunkRemaining, buffer.Length);
            int read = await _inner.ReadAsync(buffer[..toRead], cancellationToken).ConfigureAwait(false);
            if (read == 0)
                throw new IOException("Unexpected end of chunked request body.");
            _chunkRemaining -= read;
            return read;
        }

        private async Task<string?> ReadLineAsync(CancellationToken ct)
        {
            var sb = new StringBuilder(32);
            while (true)
            {
                int n = await _inner.ReadAsync(_singleByte.AsMemory(0, 1), ct).ConfigureAwait(false);
                if (n == 0)
                {
                    if (sb.Length > 0)
                        throw new IOException("Unexpected end of chunked request line.");
                    return null;
                }

                char ch = (char)_singleByte[0];
                if (ch == '\n')
                {
                    if (sb.Length > 0 && sb[^1] == '\r')
                        sb.Length--;
                    return sb.ToString();
                }
                if (sb.Length > 8192)
                    throw new IOException("Chunk line too long.");
                sb.Append(ch);
            }
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class IdleTimeoutStream : Stream
    {
        private readonly Stream _inner;
        private readonly TimeSpan _timeout;

        public IdleTimeoutStream(Stream inner, TimeSpan timeout)
        {
            _inner = inner;
            _timeout = timeout;
        }

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => _inner.CanWrite;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => _inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => _inner.FlushAsync(cancellationToken);
        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count), CancellationToken.None).AsTask().GetAwaiter().GetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(_timeout);
            return await _inner.ReadAsync(buffer, cts.Token).ConfigureAwait(false);
        }

        public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(_timeout);
            await _inner.WriteAsync(buffer, cts.Token).ConfigureAwait(false);
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    private sealed class LazyContinueReadStream : Stream
    {
        private readonly Stream _inner;
        private readonly Func<CancellationToken, Task> _onFirstRead;
        private int _triggered;

        public LazyContinueReadStream(Stream inner, Func<CancellationToken, Task> onFirstRead)
        {
            _inner = inner;
            _onFirstRead = onFirstRead;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count), CancellationToken.None).AsTask().GetAwaiter().GetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Interlocked.CompareExchange(ref _triggered, 1, 0) == 0)
                await _onFirstRead(cancellationToken).ConfigureAwait(false);
            return await _inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
