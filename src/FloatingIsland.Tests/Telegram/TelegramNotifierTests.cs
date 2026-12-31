using System.Net;
using System.Text.Json;
using FloatingIsland.Core.Agents;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Security;
using FloatingIsland.Core.Telegram;

namespace FloatingIsland.Tests.Telegram;

public sealed class TelegramNotifierTests
{
    private sealed class StubHttpHandler : HttpMessageHandler
    {
        public List<(Uri Uri, string Body)> Requests { get; } = new();
        public HttpStatusCode StatusCode { get; set; } = HttpStatusCode.OK;
        public string ResponseBody { get; set; } = """{"ok":true}""";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is not null ? await request.Content.ReadAsStringAsync(cancellationToken) : string.Empty;
            Requests.Add((request.RequestUri!, body));
            return new HttpResponseMessage(StatusCode)
            {
                Content = new StringContent(ResponseBody)
            };
        }
    }

    [Fact]
    public async Task NotifySessionTransition_RespectsFlagsSendsExpectedPayloadAndDebounces()
    {
        var dpapi = new DpapiSecretStore();
        const string secretToken = "123456:ABCDEF_SECRET_TOKEN";
        var now = DateTimeOffset.UtcNow;

        var settings = new AppSettings
        {
            TelegramEnabled = true,
            TelegramBotTokenProtected = dpapi.ProtectString(secretToken),
            TelegramChatId = "987654321",
            TelegramNotifyOnDone = true,
            TelegramNotifyOnWorking = false,
            TelegramDebounceSeconds = 5
        };

        var handler = new StubHttpHandler();
        using var notifier = new TelegramNotifier(settings, dpapi, handler, () => now);

        var session = new AgentSessionInfo
        {
            SessionId = "s1",
            Agent = AgentKind.Antigravity,
            WorkspaceName = "FloatingIsland",
            Status = AgentSessionStatus.Working
        };

        // Working disabled -> no request
        Assert.False(await notifier.NotifySessionTransitionAsync(session, null));
        Assert.Empty(handler.Requests);

        // Done enabled -> sends 1 request
        session.Status = AgentSessionStatus.Done;
        session.Duration = TimeSpan.FromSeconds(84);
        Assert.True(await notifier.NotifySessionTransitionAsync(session, AgentSessionStatus.Working));
        Assert.Single(handler.Requests);
        Assert.Equal($"https://api.telegram.org/bot{secretToken}/sendMessage", handler.Requests[0].Uri.ToString());

        using var doc = JsonDocument.Parse(handler.Requests[0].Body);
        Assert.Equal("987654321", doc.RootElement.GetProperty("chat_id").GetString());
        var text = doc.RootElement.GetProperty("text").GetString()!;
        Assert.Contains("Antigravity", text);
        Assert.Contains("Done", text);
        Assert.Contains("FloatingIsland", text);
        Assert.Contains("1m 24s", text);

        // Rapid repeat within 5s debounce window -> skipped
        now = now.AddSeconds(2);
        Assert.False(await notifier.NotifySessionTransitionAsync(session, AgentSessionStatus.Working));
        Assert.Single(handler.Requests);

        // After debounce window -> sent again
        now = now.AddSeconds(6);
        Assert.True(await notifier.NotifySessionTransitionAsync(session, AgentSessionStatus.Working));
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task NotifySessionTransition_DisabledOrSameStatus_DoesNotSend()
    {
        var dpapi = new DpapiSecretStore();
        var settings = new AppSettings
        {
            TelegramEnabled = false,
            TelegramBotTokenProtected = dpapi.ProtectString("tok"),
            TelegramChatId = "111"
        };

        var handler = new StubHttpHandler();
        using var notifier = new TelegramNotifier(settings, dpapi, handler);

        var session = new AgentSessionInfo { SessionId = "s1", Agent = AgentKind.Codex, Status = AgentSessionStatus.Done };
        Assert.False(await notifier.NotifySessionTransitionAsync(session, AgentSessionStatus.Working));

        settings.TelegramEnabled = true;
        Assert.False(await notifier.NotifySessionTransitionAsync(session, AgentSessionStatus.Done));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task SendTestMessage_RedactsTokenOnError()
    {
        const string secretToken = "999888:TOP_SECRET_VALUE";
        var handler = new StubHttpHandler
        {
            StatusCode = HttpStatusCode.Unauthorized,
            ResponseBody = $"Invalid token bot{secretToken} in request"
        };

        using var notifier = new TelegramNotifier(new AppSettings(), new DpapiSecretStore(), handler);
        var (ok, message) = await notifier.SendTestMessageAsync(secretToken, "123");

        Assert.False(ok);
        Assert.DoesNotContain(secretToken, message);
        Assert.Contains("[REDACTED]", message);
    }

    [Fact]
    public void FormatNotificationMessage_PreservesSlashInTitleAndExtractsPathName()
    {
        var titleSession = new AgentSessionInfo
        {
            Agent = AgentKind.Codex,
            WorkspaceName = "Fix CI/CD",
            Status = AgentSessionStatus.Done,
            Duration = TimeSpan.FromSeconds(12)
        };
        var pathSession = new AgentSessionInfo
        {
            Agent = AgentKind.Antigravity,
            WorkspaceName = @"G:\Repos\FloatingIsland",
            Status = AgentSessionStatus.Done
        };
        var claudeSession = new AgentSessionInfo
        {
            Agent = AgentKind.ClaudeCode,
            WorkspaceName = "ClaudeRepo",
            Status = AgentSessionStatus.Done,
            Duration = TimeSpan.FromSeconds(8)
        };

        Assert.Contains("Fix CI/CD", TelegramNotifier.FormatNotificationMessage(titleSession));
        Assert.Contains("FloatingIsland", TelegramNotifier.FormatNotificationMessage(pathSession));
        Assert.DoesNotContain(@"G:\Repos", TelegramNotifier.FormatNotificationMessage(pathSession));
        Assert.Contains("[Claude Code]", TelegramNotifier.FormatNotificationMessage(claudeSession));
        Assert.Contains("ClaudeRepo", TelegramNotifier.FormatNotificationMessage(claudeSession));
    }

    [Fact]
    public async Task SendTestMessage_RedactsUrlEncodedAndGenericBotTokens()
    {
        const string validToken = "999888:TOP_SECRET-VAL";
        var encodedValid = Uri.EscapeDataString(validToken);
        var handler = new StubHttpHandler
        {
            StatusCode = HttpStatusCode.BadGateway,
            ResponseBody = $"Proxy error for https://api.telegram.org/bot{encodedValid}/sendMessage"
        };

        using var notifier = new TelegramNotifier(new AppSettings(), new DpapiSecretStore(), handler);
        var (ok, message) = await notifier.SendTestMessageAsync(validToken, "123");

        Assert.False(ok);
        Assert.DoesNotContain(validToken, message);
        Assert.DoesNotContain(encodedValid, message);
        Assert.Contains("bot[REDACTED]", message);

        // Verify URL-encoded special characters are also redacted cleanly by RedactToken
        const string specialToken = "999888:TOP/SECRET+VAL";
        var encodedSpecial = Uri.EscapeDataString(specialToken);
        var redacted = TelegramNotifier.RedactToken(
            $"Proxy error for https://api.telegram.org/bot{encodedSpecial}/sendMessage",
            specialToken);
        Assert.DoesNotContain(specialToken, redacted);
        Assert.DoesNotContain(encodedSpecial, redacted);
        Assert.Contains("bot[REDACTED]", redacted);
    }

    [Fact]
    public async Task NotifySessionTransitionAsync_SkipsWaitingApprovalEvenWhenWorkingEnabled()
    {
        var dpapi = new DpapiSecretStore();
        var settings = new AppSettings
        {
            TelegramEnabled = true,
            TelegramBotTokenProtected = dpapi.ProtectString("tok"),
            TelegramChatId = "111",
            TelegramNotifyOnWorking = true,
            TelegramNotifyOnDone = true
        };

        var handler = new StubHttpHandler();
        using var notifier = new TelegramNotifier(settings, dpapi, handler);

        var session = new AgentSessionInfo
        {
            SessionId = "s-wait",
            Agent = AgentKind.ClaudeCode,
            WorkspaceName = "FloatingIsland",
            Status = AgentSessionStatus.WaitingApproval
        };

        Assert.False(await notifier.NotifySessionTransitionAsync(session, AgentSessionStatus.Working));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task NotifySessionTransition_StaleTimeout_DoesNotSendTelegramDone()
    {
        var dpapi = new DpapiSecretStore();
        var settings = new AppSettings
        {
            TelegramEnabled = true,
            TelegramBotTokenProtected = dpapi.ProtectString("123456:ABCDEF_SECRET_TOKEN"),
            TelegramChatId = "987654321",
            TelegramNotifyOnDone = true
        };
        var handler = new StubHttpHandler();
        using var notifier = new TelegramNotifier(settings, dpapi, handler);

        var session = new AgentSessionInfo
        {
            SessionId = "stale-1",
            Agent = AgentKind.Antigravity,
            WorkspaceName = "FloatingIsland",
            Status = AgentSessionStatus.Done,
            LastEventName = "stale_timeout"
        };

        var sent = await notifier.NotifySessionTransitionAsync(session, AgentSessionStatus.Working);
        Assert.False(sent);
        Assert.Empty(handler.Requests);
    }
}
