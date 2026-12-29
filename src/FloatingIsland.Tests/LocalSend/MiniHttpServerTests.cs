using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using FloatingIsland.Core.LocalSend;

namespace FloatingIsland.Tests.LocalSend;

public sealed class MiniHttpServerTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private static X509Certificate2 CreateSelfSignedCert(string commonName)
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest($"CN={commonName}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        using var ephemeral = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        // Export/re-import with Exportable PFX so Windows Schannel can use the private key
        return new X509Certificate2(ephemeral.Export(X509ContentType.Pfx), (string?)null, X509KeyStorageFlags.Exportable);
    }

    private static HttpClient CreateUnsafeHttpClient(X509Certificate2? clientCert = null)
    {
        var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, _, _, _) => true
        };
        if (clientCert is not null)
            handler.ClientCertificates.Add(clientCert);
        return new HttpClient(handler);
    }

    [Fact]
    public async Task GetAndHead_RespectsContentLengthAndOmitsBodyOnHead()
    {
        const string payload = "hello-floating-island";
        await using var server = new MiniHttpServer(async ctx =>
        {
            ctx.ResponseHeaders["X-Test-Method"] = ctx.Method;
            await ctx.WriteTextAsync(payload, "text/plain; charset=utf-8");
        });
        await server.StartAsync(0);

        using var client = new HttpClient();
        var getResp = await client.GetAsync($"http://127.0.0.1:{server.BoundPort}/hello");
        Assert.Equal(HttpStatusCode.OK, getResp.StatusCode);
        Assert.Equal(Encoding.UTF8.GetByteCount(payload), getResp.Content.Headers.ContentLength);
        Assert.Equal(payload, await getResp.Content.ReadAsStringAsync());
        Assert.Equal("GET", getResp.Headers.GetValues("X-Test-Method").Single());

        using var headReq = new HttpRequestMessage(HttpMethod.Head, $"http://127.0.0.1:{server.BoundPort}/hello");
        var headResp = await client.SendAsync(headReq);
        Assert.Equal(HttpStatusCode.OK, headResp.StatusCode);
        Assert.Equal(Encoding.UTF8.GetByteCount(payload), headResp.Content.Headers.ContentLength);
        Assert.Empty(await headResp.Content.ReadAsByteArrayAsync());
        Assert.Equal("HEAD", headResp.Headers.GetValues("X-Test-Method").Single());
    }

    [Fact]
    public async Task QueryString_UrlDecodesKeysAndValues()
    {
        Dictionary<string, string>? captured = null;
        await using var server = new MiniHttpServer(async ctx =>
        {
            captured = new Dictionary<string, string>(ctx.Query, StringComparer.Ordinal);
            await ctx.WriteJsonAsync(new { ok = true }, JsonOptions);
        });
        await server.StartAsync(0);

        using var client = new HttpClient();
        var resp = await client.GetAsync($"http://127.0.0.1:{server.BoundPort}/api?sessionId=abc%20123&name=Xin+Ch%C3%A0o&empty=");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.NotNull(captured);
        Assert.Equal("abc 123", captured!["sessionId"]);
        Assert.Equal("Xin Chào", captured["name"]);
        Assert.Equal(string.Empty, captured["empty"]);
    }

    [Fact]
    public async Task UnsupportedMethod_Returns405()
    {
        await using var server = new MiniHttpServer(ctx => ctx.WriteStatusAsync(200));
        await server.StartAsync(0);

        using var client = new HttpClient();
        using var req = new HttpRequestMessage(HttpMethod.Delete, $"http://127.0.0.1:{server.BoundPort}/api");
        var resp = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, resp.StatusCode);
    }

    [Fact]
    public async Task HeaderExceeding32Kb_Returns431()
    {
        await using var server = new MiniHttpServer(ctx => ctx.WriteStatusAsync(200));
        await server.StartAsync(0);

        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, server.BoundPort);
        using var stream = tcp.GetStream();

        string hugeValue = new('a', MiniHttpServer.MaxHeaderBytes + 512);
        byte[] raw = Encoding.ASCII.GetBytes($"GET / HTTP/1.1\r\nHost: 127.0.0.1\r\nX-Huge: {hugeValue}\r\n\r\n");
        await stream.WriteAsync(raw);
        await stream.FlushAsync();

        using var reader = new StreamReader(stream, Encoding.ASCII);
        string? statusLine = await reader.ReadLineAsync();
        Assert.NotNull(statusLine);
        Assert.Contains("431", statusLine);
    }

    [Fact]
    public async Task ChunkedUploadWithExpect100Continue_StreamsExactPayload()
    {
        byte[] expected = RandomNumberGenerator.GetBytes(128 * 1024 + 37);
        byte[]? received = null;

        await using var server = new MiniHttpServer(async ctx =>
        {
            using var ms = new MemoryStream();
            await ctx.RequestBody.CopyToAsync(ms, ctx.RequestAborted);
            received = ms.ToArray();
            await ctx.WriteStatusAsync(200);
        });
        await server.StartAsync(0);

        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, server.BoundPort);
        tcp.ReceiveTimeout = 5000;
        using var stream = tcp.GetStream();

        string header = "POST /upload HTTP/1.1\r\n" +
                        "Host: 127.0.0.1\r\n" +
                        "Transfer-Encoding: chunked\r\n" +
                        "Expect: 100-continue\r\n" +
                        "Connection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(header));
        await stream.FlushAsync();

        // Must receive 100 Continue BEFORE sending chunk data
        var respBuf = new byte[256];
        int n = await stream.ReadAsync(respBuf);
        string interim = Encoding.ASCII.GetString(respBuf, 0, n);
        Assert.Contains("100 Continue", interim);

        // Send in 16KB chunks + trailing chunk with extension & trailer
        int offset = 0;
        while (offset < expected.Length)
        {
            int len = Math.Min(16384, expected.Length - offset);
            string sizeLine = $"{len:X};ext=1\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(sizeLine));
            await stream.WriteAsync(expected.AsMemory(offset, len));
            await stream.WriteAsync(Encoding.ASCII.GetBytes("\r\n"));
            offset += len;
        }
        await stream.WriteAsync(Encoding.ASCII.GetBytes("0\r\nX-Trailer: done\r\n\r\n"));
        await stream.FlushAsync();

        using var reader = new StreamReader(stream, Encoding.ASCII);
        string? finalStatus = await reader.ReadLineAsync();
        Assert.NotNull(finalStatus);
        Assert.Contains("200", finalStatus);
        Assert.Equal(expected, received);
    }

    [Fact]
    public async Task TlsServer_AcceptsClientWithoutClientCertificate()
    {
        using var serverCert = CreateSelfSignedCert("fi-server");
        bool clientCertWasNull = false;

        await using var server = new MiniHttpServer(async ctx =>
        {
            clientCertWasNull = ctx.ClientCertificate is null;
            await ctx.WriteTextAsync("tls-ok");
        }, tlsCertificate: serverCert);
        await server.StartAsync(0);

        using var client = CreateUnsafeHttpClient(clientCert: null);
        var resp = await client.GetAsync($"https://127.0.0.1:{server.BoundPort}/info");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.True(clientCertWasNull);
        Assert.Equal("tls-ok", await resp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task TlsServer_ExposesClientCertificateWhenProvided()
    {
        using var serverCert = CreateSelfSignedCert("fi-server");
        using var clientCert = CreateSelfSignedCert("fi-client");
        string? observedThumbprint = null;

        await using var server = new MiniHttpServer(async ctx =>
        {
            observedThumbprint = ctx.ClientCertificate?.Thumbprint;
            await ctx.WriteTextAsync("mutual-ok");
        }, tlsCertificate: serverCert);
        await server.StartAsync(0);

        using var client = CreateUnsafeHttpClient(clientCert);
        var resp = await client.GetAsync($"https://127.0.0.1:{server.BoundPort}/info");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal(clientCert.Thumbprint, observedThumbprint);
    }

    [Fact]
    public async Task SecurityHeadersAndCustomHeaders_AreWrittenVerbatim()
    {
        await using var server = new MiniHttpServer(async ctx =>
        {
            ctx.ResponseHeaders["X-Content-Type-Options"] = "nosniff";
            ctx.ResponseHeaders["Cache-Control"] = "no-store";
            ctx.ResponseHeaders["Accept-Ranges"] = "none";
            await ctx.WriteBytesAsync(Encoding.UTF8.GetBytes("data"), "application/octet-stream");
        });
        await server.StartAsync(0);

        using var client = new HttpClient();
        var resp = await client.GetAsync($"http://127.0.0.1:{server.BoundPort}/dl");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("nosniff", resp.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("no-store", resp.Headers.CacheControl?.ToString());
        Assert.Equal("none", resp.Headers.GetValues("Accept-Ranges").Single());
    }

    [Fact]
    public async Task StopAsync_ReleasesPortAndCancelsInFlightRequest()
    {
        var requestStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var abortedObserved = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var server = new MiniHttpServer(async ctx =>
        {
            requestStarted.TrySetResult(true);
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(10), ctx.RequestAborted);
            }
            catch (OperationCanceledException)
            {
                abortedObserved.TrySetResult(true);
                throw;
            }
        });
        await server.StartAsync(0);
        int port = server.BoundPort;
        Assert.True(port > 0);

        using var client = new HttpClient();
        var inFlight = client.GetAsync($"http://127.0.0.1:{port}/slow");
        await requestStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));

        await server.StopAsync();
        Assert.False(server.IsRunning);
        Assert.True(await abortedObserved.Task.WaitAsync(TimeSpan.FromSeconds(3)));

        // Port must be reusable immediately after StopAsync
        await using var rebound = new MiniHttpServer(ctx => ctx.WriteTextAsync("rebound"));
        await rebound.StartAsync(port);
        Assert.Equal(port, rebound.BoundPort);

        try { await inFlight; } catch { }
    }

    [Fact]
    public async Task TruncatedContentLengthBody_ThrowsIoException()
    {
        Exception? bodyError = null;
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var server = new MiniHttpServer(async ctx =>
        {
            try
            {
                using var ms = new MemoryStream();
                await ctx.RequestBody.CopyToAsync(ms, ctx.RequestAborted);
            }
            catch (Exception ex)
            {
                bodyError = ex;
            }
            finally
            {
                done.TrySetResult(true);
            }
        });
        await server.StartAsync(0);

        using (var tcp = new TcpClient())
        {
            await tcp.ConnectAsync(IPAddress.Loopback, server.BoundPort);
            using var stream = tcp.GetStream();
            byte[] partial = Encoding.ASCII.GetBytes("POST /u HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Length: 100\r\nConnection: close\r\n\r\nhello");
            await stream.WriteAsync(partial);
            await stream.FlushAsync();
        }

        Assert.True(await done.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.IsType<IOException>(bodyError);
    }

    [Fact]
    public async Task TruncatedChunkedBody_ThrowsIoException()
    {
        Exception? bodyError = null;
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var server = new MiniHttpServer(async ctx =>
        {
            try
            {
                using var ms = new MemoryStream();
                await ctx.RequestBody.CopyToAsync(ms, ctx.RequestAborted);
            }
            catch (Exception ex)
            {
                bodyError = ex;
            }
            finally
            {
                done.TrySetResult(true);
            }
        });
        await server.StartAsync(0);

        using (var tcp = new TcpClient())
        {
            await tcp.ConnectAsync(IPAddress.Loopback, server.BoundPort);
            using var stream = tcp.GetStream();
            byte[] partial = Encoding.ASCII.GetBytes("POST /u HTTP/1.1\r\nHost: 127.0.0.1\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n10\r\nabcd");
            await stream.WriteAsync(partial);
            await stream.FlushAsync();
        }

        Assert.True(await done.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.IsType<IOException>(bodyError);
    }

    private static async Task<string> SendRawRequestAsync(int port, string rawRequest)
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, port);
        using var stream = tcp.GetStream();
        byte[] payload = Encoding.ASCII.GetBytes(rawRequest);
        await stream.WriteAsync(payload);
        await stream.FlushAsync();

        using var ms = new MemoryStream();
        byte[] buf = new byte[4096];
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        int read;
        while ((read = await stream.ReadAsync(buf, cts.Token)) > 0)
        {
            ms.Write(buf, 0, read);
        }
        return Encoding.ASCII.GetString(ms.ToArray());
    }

    [Fact]
    public async Task Status204_OmitsContentLengthHeader()
    {
        await using var server = new MiniHttpServer(ctx => ctx.WriteStatusAsync(204));
        await server.StartAsync(0);

        string response = await SendRawRequestAsync(
            server.BoundPort,
            "POST /v2/upload HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");

        Assert.StartsWith("HTTP/1.1 204 No Content\r\n", response);
        Assert.DoesNotContain("content-length", response, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Content-Length: abc\r\n")]
    [InlineData("Content-Length: -5\r\n")]
    [InlineData("Content-Length: 5\r\nContent-Length: 5\r\n")]
    public async Task MalformedOrDuplicateContentLength_Returns400(string contentLengthHeader)
    {
        bool handlerCalled = false;
        await using var server = new MiniHttpServer(ctx =>
        {
            handlerCalled = true;
            return ctx.WriteStatusAsync(200);
        });
        await server.StartAsync(0);

        string response = await SendRawRequestAsync(
            server.BoundPort,
            $"POST /u HTTP/1.1\r\nHost: 127.0.0.1\r\n{contentLengthHeader}Connection: close\r\n\r\nhello");

        Assert.False(handlerCalled);
        Assert.StartsWith("HTTP/1.1 400 Bad Request\r\n", response);
    }

    [Fact]
    public async Task MalformedPercentEncodingInQuery_Returns400()
    {
        bool handlerCalled = false;
        await using var server = new MiniHttpServer(ctx =>
        {
            handlerCalled = true;
            return ctx.WriteStatusAsync(200);
        });
        await server.StartAsync(0);

        string response = await SendRawRequestAsync(
            server.BoundPort,
            "GET /test?a=%ZZ HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n");

        Assert.False(handlerCalled);
        Assert.StartsWith("HTTP/1.1 400 Bad Request\r\n", response);
    }

    [Fact]
    public async Task ChunkedRequest_InvalidChunkTerminator_ThrowsIoException()
    {
        Exception? bodyError = null;
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var server = new MiniHttpServer(async ctx =>
        {
            try
            {
                using var ms = new MemoryStream();
                await ctx.RequestBody.CopyToAsync(ms, ctx.RequestAborted);
            }
            catch (Exception ex) { bodyError = ex; }
            finally { done.TrySetResult(true); }
        });
        await server.StartAsync(0);

        _ = await SendRawRequestAsync(
            server.BoundPort,
            "POST /u HTTP/1.1\r\nHost: 127.0.0.1\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n4\r\nabcdBAD\r\n0\r\n\r\n");

        Assert.True(await done.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.IsType<IOException>(bodyError);
    }

    [Fact]
    public async Task ChunkedRequest_TruncatedTrailers_ThrowsIoException()
    {
        Exception? bodyError = null;
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var server = new MiniHttpServer(async ctx =>
        {
            try
            {
                using var ms = new MemoryStream();
                await ctx.RequestBody.CopyToAsync(ms, ctx.RequestAborted);
            }
            catch (Exception ex) { bodyError = ex; }
            finally { done.TrySetResult(true); }
        });
        await server.StartAsync(0);

        using (var tcp = new TcpClient())
        {
            await tcp.ConnectAsync(IPAddress.Loopback, server.BoundPort);
            using var stream = tcp.GetStream();
            byte[] partial = Encoding.ASCII.GetBytes("POST /u HTTP/1.1\r\nHost: 127.0.0.1\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n0\r\nX-Trailer: val");
            await stream.WriteAsync(partial);
            await stream.FlushAsync();
        }

        Assert.True(await done.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.IsType<IOException>(bodyError);
    }

    [Fact]
    public async Task ChunkedRequest_ExcessiveTrailers_ThrowsIoException()
    {
        Exception? bodyError = null;
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var server = new MiniHttpServer(async ctx =>
        {
            try
            {
                using var ms = new MemoryStream();
                await ctx.RequestBody.CopyToAsync(ms, ctx.RequestAborted);
            }
            catch (Exception ex) { bodyError = ex; }
            finally { done.TrySetResult(true); }
        });
        await server.StartAsync(0);

        var trailers = new StringBuilder();
        for (int i = 0; i < 70; i++)
            trailers.Append($"X-T{i}: val\r\n");

        _ = await SendRawRequestAsync(
            server.BoundPort,
            $"POST /u HTTP/1.1\r\nHost: 127.0.0.1\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n0\r\n{trailers}\r\n");

        Assert.True(await done.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.IsType<IOException>(bodyError);
    }

    [Fact]
    public async Task ResponseHeaderWithCrLf_ThrowsArgumentException()
    {
        Exception? handlerError = null;
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var server = new MiniHttpServer(async ctx =>
        {
            ctx.ResponseHeaders["X-Test"] = "ok\r\nInjected: yes";
            try
            {
                await ctx.WriteStatusAsync(200);
            }
            catch (Exception ex)
            {
                handlerError = ex;
                throw;
            }
            finally
            {
                done.TrySetResult(true);
            }
        });
        await server.StartAsync(0);

        string response = await SendRawRequestAsync(
            server.BoundPort,
            "GET /test HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n");

        Assert.True(await done.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.IsType<ArgumentException>(handlerError);
        Assert.StartsWith("HTTP/1.1 500 Internal Server Error\r\n", response);
        Assert.DoesNotContain("Injected:", response, StringComparison.OrdinalIgnoreCase);
    }
}
