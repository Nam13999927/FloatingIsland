using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace FloatingIsland.Updater;

internal static class DeElevatedLauncher
{
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const uint TOKEN_DUPLICATE = 0x0002;
    private const uint TOKEN_QUERY = 0x0008;
    private const uint TOKEN_ASSIGN_PRIMARY = 0x0001;
    private const uint TOKEN_ADJUST_DEFAULT = 0x0080;
    private const uint TOKEN_ADJUST_SESSIONID = 0x0100;
    private const uint MAXIMUM_ALLOWED = 0x02000000;
    private const int SecurityImpersonation = 2;
    private const int TokenPrimary = 1;
    private const uint LOGON_WITH_PROFILE = 0x00000001;
    private const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public int dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public int dwProcessId;
        public int dwThreadId;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool DuplicateTokenEx(
        IntPtr hExistingToken,
        uint dwDesiredAccess,
        IntPtr lpTokenAttributes,
        int ImpersonationLevel,
        int TokenType,
        out IntPtr phNewToken);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessWithTokenW(
        IntPtr hToken,
        uint dwLogonFlags,
        string? lpApplicationName,
        StringBuilder? lpCommandLine,
        uint dwCreationFlags,
        IntPtr lpEnvironment,
        string? lpCurrentDirectory,
        ref STARTUPINFO lpStartupInfo,
        out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("userenv.dll", SetLastError = true)]
    private static extern bool CreateEnvironmentBlock(out IntPtr lpEnvironment, IntPtr hToken, bool bInherit);

    [DllImport("userenv.dll", SetLastError = true)]
    private static extern bool DestroyEnvironmentBlock(IntPtr lpEnvironment);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    public static bool IsProcessElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public static bool LaunchAsUser(string exePath, string workingDir, Action<string> log)
    {
        bool elevated = IsProcessElevated();
        log($"LaunchAsUser target='{exePath}' helperElevated={elevated}");

        if (!elevated)
        {
            return LaunchNormal(exePath, workingDir, log);
        }

        if (TryLaunchViaShellToken(exePath, workingDir, log))
            return true;

        if (TryLaunchViaShellCom(exePath, workingDir, log))
            return true;

        log("WARNING: De-elevation methods failed; refusing to silently launch elevated unless fallback needed.");
        return false;
    }

    private static bool LaunchNormal(string exePath, string workingDir, Action<string> log)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                WorkingDirectory = workingDir,
                UseShellExecute = true
            };
            using var proc = Process.Start(psi);
            log($"Launched normal process pid={proc?.Id ?? -1}");
            return proc is not null;
        }
        catch (Exception ex)
        {
            log($"ERROR: LaunchNormal failed: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    private static bool TryLaunchViaShellToken(string exePath, string workingDir, Action<string> log)
    {
        IntPtr shellProc = IntPtr.Zero;
        IntPtr shellToken = IntPtr.Zero;
        IntPtr primaryToken = IntPtr.Zero;
        IntPtr envBlock = IntPtr.Zero;

        try
        {
            IntPtr shellWnd = GetShellWindow();
            if (shellWnd == IntPtr.Zero)
            {
                log("De-elevate: GetShellWindow returned null.");
                return false;
            }

            GetWindowThreadProcessId(shellWnd, out uint shellPid);
            if (shellPid == 0)
            {
                log("De-elevate: Shell PID is 0.");
                return false;
            }

            shellProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, shellPid);
            if (shellProc == IntPtr.Zero)
            {
                log($"De-elevate: OpenProcess(explorer pid={shellPid}) failed err={Marshal.GetLastWin32Error()}");
                return false;
            }

            if (!OpenProcessToken(shellProc, TOKEN_DUPLICATE | TOKEN_QUERY, out shellToken))
            {
                log($"De-elevate: OpenProcessToken failed err={Marshal.GetLastWin32Error()}");
                return false;
            }

            uint dupAccess = TOKEN_QUERY | TOKEN_ASSIGN_PRIMARY | TOKEN_DUPLICATE | TOKEN_ADJUST_DEFAULT | TOKEN_ADJUST_SESSIONID;
            if (!DuplicateTokenEx(shellToken, dupAccess, IntPtr.Zero, SecurityImpersonation, TokenPrimary, out primaryToken))
            {
                if (!DuplicateTokenEx(shellToken, MAXIMUM_ALLOWED, IntPtr.Zero, SecurityImpersonation, TokenPrimary, out primaryToken))
                {
                    log($"De-elevate: DuplicateTokenEx failed err={Marshal.GetLastWin32Error()}");
                    return false;
                }
            }

            uint creationFlags = 0;
            if (CreateEnvironmentBlock(out envBlock, primaryToken, false))
            {
                creationFlags |= CREATE_UNICODE_ENVIRONMENT;
            }
            else
            {
                envBlock = IntPtr.Zero;
                log($"De-elevate: CreateEnvironmentBlock failed err={Marshal.GetLastWin32Error()}; continuing with null environment.");
            }

            var si = new STARTUPINFO
            {
                cb = Marshal.SizeOf<STARTUPINFO>(),
                lpDesktop = @"winsta0\default"
            };
            var cmdLine = new StringBuilder($"\"{exePath}\"");
            bool ok = CreateProcessWithTokenW(
                primaryToken,
                LOGON_WITH_PROFILE,
                exePath,
                cmdLine,
                creationFlags,
                envBlock,
                workingDir,
                ref si,
                out var pi);

            if (!ok)
            {
                log($"De-elevate: CreateProcessWithTokenW failed err={Marshal.GetLastWin32Error()}");
                return false;
            }

            log($"De-elevate SUCCESS via CreateProcessWithTokenW pid={pi.dwProcessId} (Explorer token pid={shellPid})");
            if (pi.hThread != IntPtr.Zero) CloseHandle(pi.hThread);
            if (pi.hProcess != IntPtr.Zero) CloseHandle(pi.hProcess);
            return true;
        }
        catch (Exception ex)
        {
            log($"De-elevate exception (token): {ex.GetType().Name}: {ex.Message}");
            return false;
        }
        finally
        {
            if (envBlock != IntPtr.Zero) DestroyEnvironmentBlock(envBlock);
            if (primaryToken != IntPtr.Zero) CloseHandle(primaryToken);
            if (shellToken != IntPtr.Zero) CloseHandle(shellToken);
            if (shellProc != IntPtr.Zero) CloseHandle(shellProc);
        }
    }

    private static bool TryLaunchViaShellCom(string exePath, string workingDir, Action<string> log)
    {
        object? shellObj = null;
        object? windowsObj = null;
        object? desktopObj = null;
        object? docObj = null;
        object? shellAppObj = null;
        try
        {
            Type? shellWindowsType = Type.GetTypeFromProgID("Shell.Application");
            if (shellWindowsType is null)
                return false;

            shellObj = Activator.CreateInstance(shellWindowsType);
            if (shellObj is null)
                return false;
            dynamic shell = shellObj;
            windowsObj = shell.Windows();
            dynamic windows = windowsObj;
            // Find Desktop IShellDispatch2
            desktopObj = windows.FindWindowSW(0, Type.Missing, 8 /* SWC_DESKTOP */, out int _, 1 /* SWFO_NEEDDISPATCH */);
            if (desktopObj is null)
            {
                log("De-elevate COM: desktop window dispatch not found.");
                return false;
            }

            dynamic desktop = desktopObj;
            docObj = desktop.Document;
            dynamic doc = docObj;
            shellAppObj = doc.Application;
            dynamic shellApp = shellAppObj;
            shellApp.ShellExecute(exePath, string.Empty, workingDir, "open", 1);
            log("De-elevate SUCCESS via IShellDispatch2.ShellExecute.");
            return true;
        }
        catch (Exception ex)
        {
            log($"De-elevate exception (COM): {ex.GetType().Name}: {ex.Message}");
            return false;
        }
        finally
        {
            ReleaseComObjectSafe(shellAppObj);
            ReleaseComObjectSafe(docObj);
            ReleaseComObjectSafe(desktopObj);
            ReleaseComObjectSafe(windowsObj);
            ReleaseComObjectSafe(shellObj);
        }
    }

    private static void ReleaseComObjectSafe(object? obj)
    {
        if (obj is not null && Marshal.IsComObject(obj))
        {
            try { Marshal.ReleaseComObject(obj); } catch { }
        }
    }
}
