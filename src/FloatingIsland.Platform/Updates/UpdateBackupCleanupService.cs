using System.IO;
using System.Text.Json;
using FloatingIsland.Core.Updates;

namespace FloatingIsland.Platform.Updates;

public sealed record PendingBackupCleanupInfo(
    string BackupPath,
    string ExpectedVersion,
    string SessionId,
    string CreatedUtc);

public static class UpdateBackupCleanupService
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
            if (info is null || string.IsNullOrWhiteSpace(info.BackupPath))
                return false;

            if (!SemVer.TryParse(info.ExpectedVersion, out var expected))
                return false;

            // Never delete the backup until the NEW version has actually started cleanly!
            if (runningVersion < expected)
                return false;

            string fullBackup = Path.GetFullPath(info.BackupPath);
            string folderName = Path.GetFileName(fullBackup.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            // Safety guard: only ever delete folders created by our updater backup naming scheme.
            if (!folderName.Contains("_backup_v", StringComparison.OrdinalIgnoreCase))
                return false;

            if (Directory.Exists(fullBackup))
            {
                foreach (string file in Directory.GetFiles(fullBackup, "*", SearchOption.AllDirectories))
                {
                    try { File.SetAttributes(file, FileAttributes.Normal); } catch { }
                }
                Directory.Delete(fullBackup, recursive: true);
            }

            File.Delete(path);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
