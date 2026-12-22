using System.IO;
using FloatingIsland.Core.Updates;
using Microsoft.Win32;

namespace FloatingIsland.Platform.Updates;

public static class InstallTypeDetector
{
    public const string InnoAppId = "{7B4E6D2F-9A3C-4E18-B2C5-1D8F4A6E9C02}";
    public const string UninstallSubKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + InnoAppId + "_is1";

    public static UpdateInstallLocationInfo DetectCurrentInstall(string? baseDirOverride = null, string? exePathOverride = null)
    {
        string appDir = NormalizeDir(baseDirOverride ?? AppContext.BaseDirectory);
        string appExe = Path.GetFullPath(exePathOverride ?? Environment.ProcessPath ?? Path.Combine(appDir, "FloatingIsland.exe"));

        if (MatchesInnoUninstallRegistry(RegistryHive.CurrentUser, RegistryView.Registry64, appDir) ||
            MatchesInnoUninstallRegistry(RegistryHive.CurrentUser, RegistryView.Registry32, appDir))
        {
            bool needsAdmin = IsProtectedProgramFilesPath(appDir);
            return new UpdateInstallLocationInfo(
                needsAdmin ? UpdateInstallKind.InnoPerMachine : UpdateInstallKind.InnoPerUser,
                appDir,
                appExe,
                RequiresElevation: needsAdmin);
        }

        if (MatchesInnoUninstallRegistry(RegistryHive.LocalMachine, RegistryView.Registry64, appDir) ||
            MatchesInnoUninstallRegistry(RegistryHive.LocalMachine, RegistryView.Registry32, appDir))
        {
            return new UpdateInstallLocationInfo(
                UpdateInstallKind.InnoPerMachine,
                appDir,
                appExe,
                RequiresElevation: true);
        }

        return new UpdateInstallLocationInfo(
            UpdateInstallKind.Portable,
            appDir,
            appExe,
            RequiresElevation: false);
    }

    internal static bool MatchesInnoInstallLocation(string? registryInstallLocation, string currentAppDir)
    {
        if (string.IsNullOrWhiteSpace(registryInstallLocation) || string.IsNullOrWhiteSpace(currentAppDir))
            return false;

        return string.Equals(
            NormalizeDir(registryInstallLocation),
            NormalizeDir(currentAppDir),
            StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsProtectedProgramFilesPath(string dir)
    {
        string norm = NormalizeDir(dir) + Path.DirectorySeparatorChar;
        string? pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string? pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

        if (!string.IsNullOrWhiteSpace(pf) && norm.StartsWith(NormalizeDir(pf) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return true;
        if (!string.IsNullOrWhiteSpace(pf86) && norm.StartsWith(NormalizeDir(pf86) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return true;

        return false;
    }

    private static bool MatchesInnoUninstallRegistry(RegistryHive hive, RegistryView view, string currentAppDir)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var key = baseKey.OpenSubKey(UninstallSubKeyPath, writable: false);
            if (key is null)
                return false;

            string? installLoc = key.GetValue("InstallLocation") as string;
            return MatchesInnoInstallLocation(installLoc, currentAppDir);
        }
        catch
        {
            return false;
        }
    }

    internal static string NormalizeDir(string path)
    {
        string full = Path.GetFullPath(path.Trim().Trim('"'));
        string? root = Path.GetPathRoot(full);
        if (!string.IsNullOrEmpty(root) && string.Equals(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            return root;
        return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }
}
