namespace FloatingIsland.Core.Notch;

public readonly record struct ToastPushOutcome(
    bool Accepted,
    bool Coalesced,
    bool Buffered,
    string DisplayTitle,
    string Subtitle,
    string IconKind,
    TimeSpan Duration);

public sealed class ToastCoalescer
{
    public static readonly TimeSpan DefaultMinDisplayDuration = TimeSpan.FromMilliseconds(600);
    public static readonly TimeSpan DefaultPendingExpiry = TimeSpan.FromSeconds(3);

    private readonly TimeSpan _minDisplayDuration;
    private readonly TimeSpan _pendingExpiry;

    private string _baseTitle = string.Empty;
    private string _displayTitle = string.Empty;
    private string _subtitle = string.Empty;
    private string _iconKind = "Copy";
    private int _count;
    private DateTimeOffset _shownAtUtc = DateTimeOffset.MinValue;
    private bool _isActive;

    private PendingToast? _pending;

    private sealed record PendingToast(
        string Title,
        string Subtitle,
        string IconKind,
        TimeSpan Duration,
        bool IsInterruptive,
        DateTimeOffset EnqueuedAtUtc);

    public bool IsActive => _isActive;
    public string BaseTitle => _baseTitle;
    public string DisplayTitle => _displayTitle;
    public string Subtitle => _subtitle;
    public string IconKind => _iconKind;
    public int Count => _count;
    public bool HasPending => _pending is not null;

    public ToastCoalescer(TimeSpan? minDisplayDuration = null, TimeSpan? pendingExpiry = null)
    {
        _minDisplayDuration = minDisplayDuration ?? DefaultMinDisplayDuration;
        _pendingExpiry = pendingExpiry ?? DefaultPendingExpiry;
    }

    public ToastPushOutcome Push(
        string title,
        string subtitle,
        string iconKind,
        TimeSpan duration,
        bool isInterruptive,
        bool isUserInteracting,
        DateTimeOffset now)
    {
        var safeTitle = title ?? string.Empty;
        var safeSubtitle = subtitle ?? string.Empty;
        var safeIcon = string.IsNullOrWhiteSpace(iconKind) ? "Copy" : iconKind;

        if (isUserInteracting && !isInterruptive)
        {
            BufferPending(safeTitle, safeSubtitle, safeIcon, duration, isInterruptive: false, now);
            return new ToastPushOutcome(false, false, true, safeTitle, safeSubtitle, safeIcon, duration);
        }

        if (_isActive &&
            string.Equals(_iconKind, safeIcon, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(_baseTitle, safeTitle, StringComparison.OrdinalIgnoreCase))
        {
            _count++;
            _displayTitle = $"{_baseTitle} (×{_count})";
            _subtitle = safeSubtitle;
            return new ToastPushOutcome(true, true, false, _displayTitle, _subtitle, _iconKind, duration);
        }

        if (_isActive && !isInterruptive && (now - _shownAtUtc) < _minDisplayDuration)
        {
            BufferPending(safeTitle, safeSubtitle, safeIcon, duration, isInterruptive: false, now);
            return new ToastPushOutcome(false, false, true, safeTitle, safeSubtitle, safeIcon, duration);
        }

        Activate(safeTitle, safeSubtitle, safeIcon, now);
        _pending = null;
        return new ToastPushOutcome(true, false, false, _displayTitle, _subtitle, _iconKind, duration);
    }

    public ToastPushOutcome? TryPromotePending(DateTimeOffset now, bool isUserInteracting)
    {
        if (_pending is null)
            return null;

        if ((now - _pending.EnqueuedAtUtc) > _pendingExpiry)
        {
            _pending = null;
            return null;
        }

        if (isUserInteracting && !_pending.IsInterruptive)
            return null;

        if (_isActive && !_pending.IsInterruptive && (now - _shownAtUtc) < _minDisplayDuration)
            return null;

        var p = _pending;
        _pending = null;

        if (_isActive &&
            string.Equals(_iconKind, p.IconKind, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(_baseTitle, p.Title, StringComparison.OrdinalIgnoreCase))
        {
            _count++;
            _displayTitle = $"{_baseTitle} (×{_count})";
            _subtitle = p.Subtitle;
            return new ToastPushOutcome(true, true, false, _displayTitle, _subtitle, _iconKind, p.Duration);
        }

        Activate(p.Title, p.Subtitle, p.IconKind, now);
        return new ToastPushOutcome(true, false, false, _displayTitle, _subtitle, _iconKind, p.Duration);
    }

    public void ClearActive()
    {
        _isActive = false;
        _baseTitle = string.Empty;
        _displayTitle = string.Empty;
        _subtitle = string.Empty;
        _count = 0;
        _shownAtUtc = DateTimeOffset.MinValue;
    }

    public void ClearAll()
    {
        ClearActive();
        _pending = null;
    }

    private void Activate(string title, string subtitle, string iconKind, DateTimeOffset now)
    {
        _baseTitle = title;
        _displayTitle = title;
        _subtitle = subtitle;
        _iconKind = iconKind;
        _count = 1;
        _shownAtUtc = now;
        _isActive = true;
    }

    private void BufferPending(
        string title,
        string subtitle,
        string iconKind,
        TimeSpan duration,
        bool isInterruptive,
        DateTimeOffset now)
    {
        _pending = new PendingToast(title, subtitle, iconKind, duration, isInterruptive, now);
    }
}
