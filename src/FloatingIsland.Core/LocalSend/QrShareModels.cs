namespace FloatingIsland.Core.LocalSend;

public enum QrShareMode
{
    DirectUrl,
    DirectText,
    LocalFiles,
    LocalLongText
}

public sealed record QrMatrixData(int Size, bool[] Modules)
{
    public bool GetModule(int x, int y) => Modules[y * Size + x];
}

public sealed record QrShareSessionInfo(
    QrShareMode Mode,
    string Title,
    string Subtitle,
    string PayloadUrlOrText,
    bool IsTokenizedHttp,
    DateTimeOffset? ExpiresAtUtc,
    int FileCount,
    long TotalBytes,
    int DownloadCount,
    int SessionId = 0);

public sealed record QrShareStartResult(
    bool Success,
    QrShareSessionInfo? Session,
    QrMatrixData? QrMatrix,
    string? ErrorMessage);
