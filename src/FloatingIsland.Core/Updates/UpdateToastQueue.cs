namespace FloatingIsland.Core.Updates;

public sealed class UpdateToastQueue
{
    private readonly TimeSpan _maxQueueWait;
    private string? _pendingVersion;
    private DateTimeOffset _enqueuedAtUtc;

    public UpdateToastQueue(TimeSpan? maxQueueWait = null)
    {
        _maxQueueWait = maxQueueWait ?? TimeSpan.FromMinutes(10);
    }

    public string? PendingVersion => _pendingVersion;
    public bool HasPending => !string.IsNullOrWhiteSpace(_pendingVersion);

    public void Enqueue(string version, DateTimeOffset nowUtc)
    {
        _pendingVersion = version;
        _enqueuedAtUtc = nowUtc;
    }

    public void Clear()
    {
        _pendingVersion = null;
        _enqueuedAtUtc = DateTimeOffset.MinValue;
    }

    public bool TryDequeueIfReady(
        bool isGameMode,
        bool isExclusiveFullscreen,
        bool isPanelExpanded,
        bool isRecording,
        bool hasIncomingApproval,
        bool isDragOverDropZone,
        bool hasActiveToast,
        DateTimeOffset nowUtc,
        out string version)
    {
        version = string.Empty;
        if (string.IsNullOrWhiteSpace(_pendingVersion))
            return false;

        if (nowUtc - _enqueuedAtUtc > _maxQueueWait)
        {
            Clear();
            return false;
        }

        bool isBusy = isGameMode
                      || isExclusiveFullscreen
                      || isPanelExpanded
                      || isRecording
                      || hasIncomingApproval
                      || isDragOverDropZone
                      || hasActiveToast;

        if (isBusy)
            return false;

        version = _pendingVersion;
        Clear();
        return true;
    }
}
