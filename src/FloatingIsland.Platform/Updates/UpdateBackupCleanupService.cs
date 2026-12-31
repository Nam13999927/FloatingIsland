using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using FloatingIsland.Core.Updates;

namespace FloatingIsland.Platform.Updates;

public sealed record PendingBackupCleanupInfo(
    string BackupPath,
    string ExpectedVersion,
    string SessionId,
    string CreatedUtc,
    bool RequiresElevation = false);

public static partial class UpdateBackupCleanupService
{
    public const string MarkerFileName = "pending-backup-cleanup.json";

    public static bool TryCleanupPendingBackup(SemVer runningVersion, string? markerFilePath = null)
    {
        string path = string.IsNullOrWhiteSpace(markerFilePath)
            ? Path.Combine(GitHubUpdateService.GetTempUpdateDirectory(), MarkerFileName)
            : markerFilePath;

        if (!File.Exists(path))
            return false;

        try
        {
            string json = File.ReadAllText(path);
            var info = JsonSerializer.Deserialize<PendingBackupCleanupInfo>(json);
            if (info is null || string.IsNullOrWhiteSpace(info.BackupPath) || string.IsNullOrWhiteSpace(info.SessionId))
                return false;

            if (!SemVer.TryParse(info.ExpectedVersion, out var expected))
                return false;

            // Never delete the backup until the NEW version has actually started cleanly!
            if (runningVersion < expected)
                return false;

            string fullBackup = Path.GetFullPath(info.BackupPath);
            if (!IsSafeBackupPath(fullBackup, info.SessionId))
                return false;

            // For elevated per-machine updates, backups live under %ProgramData%\FloatingIslandUpdater\backups\
            // and are purged automatically by the next elevated updater run. Drop the marker so we don't retry forever.
            if (info.RequiresElevation)
            {
                try
                {
                    if (Directory.Exists(fullBackup))
                        DeleteDirectorySafe(fullBackup);
                }
                catch (UnauthorizedAccessException)
                {
                    TryDeleteFile(path);
                    return false;
                }
                TryDeleteFile(path);
                return true;
            }

            if (Directory.Exists(fullBackup))
            {
                try
                {
                    DeleteDirectorySafe(fullBackup);
                }
                catch (UnauthorizedAccessException)
                {
                    TryDeleteFile(path);
                    return false;
                }
            }

            TryDeleteFile(path);
            return true;
        }
        catch
        {
            return false;
        }
    }

    internal static bool IsSafeBackupPath(string fullBackupPath, string sessionId)
    {
        if (string.IsNullOrWhiteSpace(fullBackupPath) || string.IsNullOrWhiteSpace(sessionId))
            return false;

        string trimmed = fullBackupPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string? root = Path.GetPathRoot(fullBackupPath);
        if (!string.IsNullOrEmpty(root) && string.Equals(trimmed, root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            return false;

        string folderName = Path.GetFileName(trimmed);
        if (!BackupFolderRegex().IsMatch(folderName))
            return false;

        if (!folderName.EndsWith("_" + sessionId, StringComparison.OrdinalIgnoreCase))
            return false;

        if (Directory.Exists(fullBackupPath))
        {
            var attrs = File.GetAttributes(fullBackupPath);
            if ((attrs & FileAttributes.ReparsePoint) != 0)
                return false;
        }

        return true;
    }

    private static void DeleteDirectorySafe(string fullBackup)
    {
        var enumOpts = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            IgnoreInaccessible = false
        };
        foreach (string file in Directory.EnumerateFiles(fullBackup, "*", enumOpts))
        {
            try { File.SetAttributes(file, FileAttributes.Normal); } catch { }
        }
        Directory.Delete(fullBackup, recursive: true);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch { }
    }

    [GeneratedRegex(@"^[A-Za-z0-9._-]+_backup_v[0-9]+\.[0-9]+\.[0-9]+_[A-Za-z0-9-]+$")]
    private static partial Regex BackupFolderRegex();
}
