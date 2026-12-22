namespace FloatingIsland.Core.Updates;

public enum UpdateInstallKind
{
    InnoPerUser,
    InnoPerMachine,
    Portable
}

public sealed record UpdateInstallLocationInfo(
    UpdateInstallKind Kind,
    string AppDir,
    string AppExePath,
    bool RequiresElevation);

public enum UpdateStatusState
{
    Idle,
    Checking,
    UpToDate,
    Available,
    Downloading,
    Verifying,
    WaitingForUac,
    WaitingForHelper,
    Error
}

public sealed record UpdateReleaseInfo(
    string Version,
    SemVer ParsedVersion,
    string TagName,
    string HtmlUrl,
    string Body,
    string? SetupAssetName,
    string? SetupAssetUrl,
    string? ZipAssetName,
    string? ZipAssetUrl,
    string? ChecksumsAssetUrl);

public enum UpdateCheckOutcome
{
    UpToDate,
    UpdateAvailable,
    FailedSilently
}

public sealed record UpdateCheckResult(
    UpdateCheckOutcome Outcome,
    UpdateReleaseInfo? Release,
    DateTimeOffset CheckedAtUtc);

public sealed record VerifiedDownloadResult(
    bool Success,
    bool Cancelled,
    string? FilePath,
    string? VerifiedSha256,
    string? ErrorMessage);
