using System.Net.Http.Json;
using System.Text.RegularExpressions;
using FloatingIsland.Core.Agents;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Security;

namespace FloatingIsland.Core.Telegram;

public sealed class TelegramNotifier : IDisposable
{
    private static readonly Regex BotTokenRegex = new(@"^\d+:[A-Za-z0-9_-]+$", RegexOptions.Compiled);

    private readonly AppSettings _settings;
    private readonly DpapiSecretStore _secretStore;
    private readonly HttpClient _httpClient;
    private readonly Func<DateTimeOffset> _clock;
    private readonly object _gate = new();
    private readonly Dictionary<string, DateTimeOffset> _lastSentByKey = new(StringComparer.OrdinalIgnoreCase);

    public TelegramNotifier(
        AppSettings settings,
        DpapiSecretStore secretStore,
        HttpMessageHandler? httpHandler = null,
        Func<DateTimeOffset>? clock = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _secretStore = secretStore ?? throw new ArgumentNullException(nameof(secretStore));
        _httpClient = httpHandler is null ? new HttpClient() : new HttpClient(httpHandler, disposeHandler: false);
        _httpClient.Timeout = TimeSpan.FromSeconds(8);
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public bool HasSavedToken => !string.IsNullOrWhiteSpace(_settings.TelegramBotTokenProtected);

    public async Task<bool> NotifySessionTransitionAsync(
        AgentSessionInfo session,
        AgentSessionStatus? previousStatus,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (!_settings.TelegramEnabled)
            return false;

        if (previousStatus == session.Status)
            return false;

        if (session.Status == AgentSessionStatus.WaitingApproval)
            return false;

        if (session.Status == AgentSessionStatus.Working && !_settings.TelegramNotifyOnWorking)
            return false;

        if (session.Status == AgentSessionStatus.Done &&
            (!_settings.TelegramNotifyOnDone ||
             string.Equals(session.LastEventName, "stale_timeout", StringComparison.OrdinalIgnoreCase)))
            return false;

        var chatId = _settings.TelegramChatId?.Trim();
        if (string.IsNullOrWhiteSpace(chatId))
            return false;

        var token = TryUnprotectToken();
        if (string.IsNullOrWhiteSpace(token) || !BotTokenRegex.IsMatch(token))
            return false;

        var key = $"{session.Agent}:{session.SessionId}:{session.Status}";
        var now = _clock();
        var debounce = TimeSpan.FromSeconds(Math.Max(0, _settings.TelegramDebounceSeconds));

        lock (_gate)
        {
            if (_lastSentByKey.Count > 64)
            {
                var cutoff = now - (debounce > TimeSpan.FromMinutes(10) ? debounce : TimeSpan.FromMinutes(10));
                var expired = _lastSentByKey.Where(kv => kv.Value < cutoff).Select(kv => kv.Key).ToList();
                foreach (var k in expired)
                    _lastSentByKey.Remove(k);
            }

            if (debounce > TimeSpan.Zero &&
                _lastSentByKey.TryGetValue(key, out var lastSent) &&
                now - lastSent < debounce)
            {
                return false;
            }
            _lastSentByKey[key] = now;
        }

        var message = FormatNotificationMessage(session);
        var (ok, _) = await SendMessageInternalAsync(token, chatId, message, ct).ConfigureAwait(false);
        if (!ok)
        {
            lock (_gate)
            {
                if (_lastSentByKey.TryGetValue(key, out var recorded) && recorded == now)
                    _lastSentByKey.Remove(key);
            }
        }
        return ok;
    }

    public async Task<(bool Success, string Message)> SendTestMessageAsync(
        string botToken,
        string chatId,
        CancellationToken ct = default)
    {
        var trimmedToken = botToken?.Trim() ?? string.Empty;
        var trimmedChatId = chatId?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(trimmedToken))
            return (false, "Chưa nhập Telegram Bot Token.");

        if (!BotTokenRegex.IsMatch(trimmedToken))
            return (false, "Telegram Bot Token không đúng định dạng.");

        if (string.IsNullOrWhiteSpace(trimmedChatId))
            return (false, "Chưa nhập Telegram Chat ID.");

        const string text = "🔔 FloatingIsland kết nối Telegram Bot thành công!";
        var (ok, error) = await SendMessageInternalAsync(trimmedToken, trimmedChatId, text, ct).ConfigureAwait(false);
        return ok
            ? (true, "Đã gửi tin nhắn thử thành công tới Telegram!")
            : (false, $"Gửi thất bại: {error}");
    }

    public string? TryUnprotectToken()
    {
        var protectedToken = _settings.TelegramBotTokenProtected;
        if (string.IsNullOrWhiteSpace(protectedToken))
            return null;

        try
        {
            return _secretStore.UnprotectString(protectedToken);
        }
        catch
        {
            return null;
        }
    }

    public static string FormatNotificationMessage(AgentSessionInfo session)
    {
        var agentLabel = session.Agent switch
        {
            AgentKind.Codex => "Codex",
            AgentKind.ClaudeCode => "Claude Code",
            _ => "Antigravity"
        };
        string safeWorkspace;
        if (string.IsNullOrWhiteSpace(session.WorkspaceName))
        {
            safeWorkspace = agentLabel;
        }
        else
        {
            var raw = session.WorkspaceName.Trim();
            bool looksLikePath = raw.Contains('\\') || raw.Contains(':') || raw.StartsWith('/');
            safeWorkspace = looksLikePath
                ? Path.GetFileName(raw.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                : raw;
            if (string.IsNullOrWhiteSpace(safeWorkspace))
                safeWorkspace = agentLabel;
        }

        if (session.Status == AgentSessionStatus.Done)
        {
            var durationText = FormatDuration(session.Duration);
            return durationText.Length > 0
                ? $"✅ [{agentLabel}] Done · {safeWorkspace} ({durationText})"
                : $"✅ [{agentLabel}] Done · {safeWorkspace}";
        }

        return $"⏳ [{agentLabel}] Working · {safeWorkspace}";
    }

    private async Task<(bool Success, string Error)> SendMessageInternalAsync(
        string token,
        string chatId,
        string text,
        CancellationToken ct)
    {
        var url = $"https://api.telegram.org/bot{token}/sendMessage";
        try
        {
            using var response = await _httpClient.PostAsJsonAsync(
                url,
                new { chat_id = chatId, text },
                ct).ConfigureAwait(false);

            if (response.IsSuccessStatusCode)
                return (true, string.Empty);

            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var clean = RedactToken(body, token);
            if (clean.Length > 180)
                clean = clean[..180] + "...";
            return (false, $"HTTP {(int)response.StatusCode} {clean}".Trim());
        }
        catch (Exception ex)
        {
            return (false, RedactToken(ex.Message, token));
        }
    }

    internal static string RedactToken(string input, string token)
    {
        if (string.IsNullOrEmpty(input))
            return input;

        var result = input;
        if (!string.IsNullOrEmpty(token))
        {
            var escapedToken = Uri.EscapeDataString(token);
            result = result
                .Replace($"bot{token}", "bot[REDACTED]", StringComparison.OrdinalIgnoreCase)
                .Replace(token, "[REDACTED]", StringComparison.OrdinalIgnoreCase)
                .Replace($"bot{escapedToken}", "bot[REDACTED]", StringComparison.OrdinalIgnoreCase)
                .Replace(escapedToken, "[REDACTED]", StringComparison.OrdinalIgnoreCase);
        }

        return Regex.Replace(result, @"bot[^\s/""'<>]+", "bot[REDACTED]", RegexOptions.IgnoreCase);
    }

    private static string FormatDuration(TimeSpan duration)
    {
        if (duration.TotalSeconds < 1)
            return string.Empty;
        if (duration.TotalMinutes < 1)
            return $"{(int)Math.Round(duration.TotalSeconds)}s";
        if (duration.TotalHours < 1)
            return $"{(int)duration.TotalMinutes}m {duration.Seconds}s";
        return $"{(int)duration.TotalHours}h {duration.Minutes}m";
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }
}
