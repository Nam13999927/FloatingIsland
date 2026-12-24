using System.Text.Json.Serialization;

namespace FloatingIsland.Core.LocalSend;

public sealed record LocalSendDeviceInfo(
    [property: JsonPropertyName("alias")] string Alias,
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("deviceModel")] string? DeviceModel,
    [property: JsonPropertyName("deviceType")] string? DeviceType,
    [property: JsonPropertyName("fingerprint")] string Fingerprint,
    [property: JsonPropertyName("port")] int Port,
    [property: JsonPropertyName("protocol")] string Protocol,
    [property: JsonPropertyName("download")] bool Download,
    [property: JsonPropertyName("announce")] bool? Announce = null);

public sealed record LocalSendPeer(
    string IpAddress,
    int Port,
    string Protocol,
    string Alias,
    string Version,
    string? DeviceModel,
    string? DeviceType,
    string Fingerprint,
    DateTimeOffset LastSeen);

public sealed record LocalSendFileMetadata(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("fileName")] string FileName,
    [property: JsonPropertyName("size")] long Size,
    [property: JsonPropertyName("fileType")] string FileType,
    [property: JsonPropertyName("sha256")] string? Sha256 = null,
    [property: JsonPropertyName("preview")] string? Preview = null);

public sealed record PrepareUploadRequest(
    [property: JsonPropertyName("info")] LocalSendDeviceInfo Info,
    [property: JsonPropertyName("files")] Dictionary<string, LocalSendFileMetadata> Files);

public sealed record PrepareUploadResponse(
    [property: JsonPropertyName("sessionId")] string SessionId,
    [property: JsonPropertyName("files")] Dictionary<string, string> Files);

public sealed record IncomingTransferRequest(
    string SessionId,
    LocalSendDeviceInfo Sender,
    IReadOnlyList<LocalSendFileMetadata> Files,
    long TotalSize,
    bool IsTextOnly,
    string? TextPreview,
    CancellationToken CancellationToken,
    DeviceTrustTier EffectiveTier = DeviceTrustTier.Unknown,
    bool IsTlsVerified = false,
    bool IsTlsMismatch = false,
    NetworkTrustLevel NetworkTrust = NetworkTrustLevel.Private,
    bool IsAliasFingerprintConflict = false);

public enum TransferDirection
{
    Incoming,
    Outgoing
}

public enum TransferStatus
{
    Pending,
    Transferring,
    Completed,
    Cancelled,
    Rejected,
    Failed
}

public sealed record TransferProgress(
    string SessionId,
    TransferDirection Direction,
    string PeerAlias,
    string FileName,
    int FilesCount,
    long BytesTransferred,
    long TotalBytes,
    double Percentage,
    TransferStatus Status,
    IReadOnlyList<string>? SavedFilePaths = null,
    string? ReceivedText = null,
    string? ErrorMessage = null,
    DeviceTrustTier SenderTier = DeviceTrustTier.Unknown,
    bool IsAutoAccepted = false,
    string? SenderFingerprint = null,
    bool HasDangerousFile = false);

public enum LocalSendServerStatus
{
    Stopped,
    Running,
    PortInUse,
    Error
}
