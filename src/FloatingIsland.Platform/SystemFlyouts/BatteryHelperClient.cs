using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace FloatingIsland.Platform.SystemFlyouts;

public sealed class BatteryHelperClient : IDisposable
{
    private const string HelperExeName = "FloatingIsland.BatteryHelper.exe";
    private const int MaxConsecutiveRapidCrashes = 5;
    private static readonly TimeSpan RapidCrashWindow = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan[] BackoffSchedule =
    [
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(30)
    ];
    private static readonly TimeSpan RefreshDebounce = TimeSpan.FromSeconds(3);

    private readonly object _gate = new();
    private readonly SemaphoreSlim _stdinLock = new(1, 1);
    private readonly string _helperPath;
    private IntPtr _jobHandle;
    private Process? _process;
    private StreamWriter? _stdin;
    private CancellationTokenSource? _cts;
    private Task? _supervisorTask;
    private DateTimeOffset _lastRefreshSentUtc = DateTimeOffset.MinValue;
    private bool _disposed;

    public string HelperPath => _helperPath;
    public bool HelperExists => File.Exists(_helperPath);
    public bool IsRunning { get; private set; }
    public string HelperStatus { get; private set; } = "Chưa khởi động";

    public event Action<BatteryHelperSnapshot>? SnapshotReceived;
    public event Action<string>? StatusChanged;
    public event Action? HelperStoppedWithError;

    public BatteryHelperClient(string? helperPath = null)
    {
        _helperPath = helperPath ?? ResolveDefaultHelperPath();
        _jobHandle = CreateKillOnCloseJobObject();
    }

    public static string ResolveDefaultHelperPath()
    {
        var besideExe = Path.Combine(AppContext.BaseDirectory, HelperExeName);
        if (File.Exists(besideExe))
            return besideExe;

        // Dev fallback when running from bin/Debug without copying helper yet.
        var repoRelative = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "FloatingIsland.BatteryHelper", "bin", "Release", HelperExeName));
        if (File.Exists(repoRelative))
            return repoRelative;

        return besideExe;
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || (_supervisorTask is not null && !_supervisorTask.IsCompleted))
                return;

            if (!HelperExists)
            {
                SetStatus("Thiếu FloatingIsland.BatteryHelper.exe — đang dùng dự phòng Bluetooth");
                HelperStoppedWithError?.Invoke();
                return;
            }

            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _supervisorTask = Task.Run(() => SuperviseLoopAsync(ct), ct);
        }
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        Task? supTask;
        StreamWriter? stdin;
        lock (_gate)
        {
            cts = _cts;
            _cts = null;
            supTask = _supervisorTask;
            stdin = _stdin;
            _stdin = null;
            IsRunning = false;
        }

        if (stdin is not null)
        {
            bool acquired = false;
            try
            {
                acquired = _stdinLock.Wait(200);
            }
            catch (ObjectDisposedException)
            {
                acquired = false;
            }

            if (acquired)
            {
                try
                {
                    stdin.WriteLine("quit");
                    stdin.Flush();
                }
                catch { }
                finally
                {
                    try { _stdinLock.Release(); } catch (ObjectDisposedException) { }
                }
            }
        }

        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
        }

        // Let SuperviseLoopAsync's finally block be the sole owner that kills/disposes proc.
        if (supTask is not null)
        {
            try { supTask.Wait(TimeSpan.FromSeconds(2)); } catch { }
        }

        lock (_gate)
        {
            if (ReferenceEquals(_supervisorTask, supTask))
                _supervisorTask = null;
        }

        if (cts is not null)
        {
            try { cts.Dispose(); } catch { }
        }
    }

    public async Task RequestRefreshAsync(bool force = false)
    {
        StreamWriter? stdin;
        lock (_gate)
        {
            if (_disposed || _stdin is null)
                return;
            var now = DateTimeOffset.UtcNow;
            if (!force && (now - _lastRefreshSentUtc) < RefreshDebounce)
                return;
            _lastRefreshSentUtc = now;
            stdin = _stdin;
        }

        bool acquired = false;
        try
        {
            acquired = await _stdinLock.WaitAsync(500).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            return;
        }
        if (!acquired)
            return;
        try
        {
            await stdin.WriteLineAsync("refresh").ConfigureAwait(false);
            await stdin.FlushAsync().ConfigureAwait(false);
        }
        catch
        {
            // Supervisor loop will restart helper if pipe broke.
        }
        finally
        {
            try { _stdinLock.Release(); } catch (ObjectDisposedException) { }
        }
    }

    public async Task<string> DumpHidDiagnosticsAsync(CancellationToken ct = default)
    {
        if (!HelperExists)
            return "Không tìm thấy FloatingIsland.BatteryHelper.exe.";

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));

        var psi = new ProcessStartInfo
        {
            FileName = _helperPath,
            Arguments = "--dump-hid",
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        Process? proc = null;
        try
        {
            proc = Process.Start(psi);
            if (proc is null)
                return "Không thể khởi chạy FloatingIsland.BatteryHelper.exe.";

            if (_jobHandle != IntPtr.Zero)
            {
                try { AssignProcessToJobObject(_jobHandle, proc.Handle); } catch { }
            }

            var stdoutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(stdout))
                return stdout;
            return string.IsNullOrWhiteSpace(stderr) ? $"Không có dữ liệu chẩn đoán (exit {proc.ExitCode})." : stderr;
        }
        catch (OperationCanceledException)
        {
            try { proc?.Kill(entireProcessTree: true); } catch { }
            return "Quá thời gian chờ khi quét thiết bị HID (10 giây).";
        }
        catch (Exception ex)
        {
            try { proc?.Kill(entireProcessTree: true); } catch { }
            return $"Lỗi chẩn đoán HID: {ex.Message}";
        }
        finally
        {
            try { proc?.Dispose(); } catch { }
        }
    }

    private async Task SuperviseLoopAsync(CancellationToken ct)
    {
        int rapidCrashCount = 0;

        while (!ct.IsCancellationRequested)
        {
            var startTime = DateTimeOffset.UtcNow;
            Process? proc = null;

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = _helperPath,
                    Arguments = "--stream",
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardInputEncoding = new UTF8Encoding(false),
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };

                proc = Process.Start(psi);
                if (proc is null)
                {
                    SetStatus("Không thể khởi chạy helper đọc pin.");
                    rapidCrashCount++;
                }
                else
                {
                    if (_jobHandle != IntPtr.Zero)
                    {
                        try { AssignProcessToJobObject(_jobHandle, proc.Handle); } catch { }
                    }

                    lock (_gate)
                    {
                        if (ct.IsCancellationRequested || _disposed)
                        {
                            try { proc.Kill(entireProcessTree: true); } catch { }
                            proc.Dispose();
                            return;
                        }
                        _process = proc;
                        _stdin = proc.StandardInput;
                        IsRunning = true;
                    }

                    SetStatus("Đang chạy");

                    // Drain stderr quietly so buffer never deadlocks.
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            while (!ct.IsCancellationRequested && await proc.StandardError.ReadLineAsync(ct).ConfigureAwait(false) is not null) { }
                        }
                        catch { }
                    }, ct);

                    while (!ct.IsCancellationRequested)
                    {
                        var line = await proc.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false);
                        if (line is null)
                            break;
                        if (BatteryHelperProtocol.TryParseSnapshotLine(line, out var snapshot) && snapshot is not null)
                        {
                            SnapshotReceived?.Invoke(snapshot);
                        }
                    }

                    await proc.WaitForExitAsync(ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // Handled below via backoff.
            }
            finally
            {
                lock (_gate)
                {
                    if (ReferenceEquals(_process, proc))
                    {
                        _process = null;
                        _stdin = null;
                        IsRunning = false;
                    }
                }
                if (proc is not null)
                {
                    try
                    {
                        if (!proc.HasExited && !proc.WaitForExit(500) && !proc.HasExited)
                            proc.Kill(entireProcessTree: true);
                    }
                    catch { }
                    try { proc.Dispose(); } catch { }
                }
            }

            if (ct.IsCancellationRequested)
                break;

            var uptime = DateTimeOffset.UtcNow - startTime;
            if (uptime < RapidCrashWindow)
                rapidCrashCount++;
            else
                rapidCrashCount = 0;

            if (rapidCrashCount >= MaxConsecutiveRapidCrashes)
            {
                SetStatus($"Helper đọc pin đã dừng sau {MaxConsecutiveRapidCrashes} lần lỗi liên tiếp.");
                HelperStoppedWithError?.Invoke();
                break;
            }

            var delay = BackoffSchedule[Math.Clamp(rapidCrashCount - 1, 0, BackoffSchedule.Length - 1)];
            SetStatus($"Helper đang khởi động lại ({(int)delay.TotalSeconds}s)…");
            try
            {
                await Task.Delay(delay, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private void SetStatus(string status)
    {
        if (string.Equals(HelperStatus, status, StringComparison.Ordinal))
            return;
        HelperStatus = status;
        StatusChanged?.Invoke(status);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
        }

        Stop();

        if (_jobHandle != IntPtr.Zero)
        {
            CloseHandle(_jobHandle);
            _jobHandle = IntPtr.Zero;
        }

        try { _stdinLock.Dispose(); } catch { }
    }

    #region Job Object Interop

    private const int JobObjectExtendedLimitInformation = 9;
    private const uint JobObjectLimitKillOnJobClose = 0x2000;

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
        public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectBasicLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectExtendedLimitInfo
    {
        public JobObjectBasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string? lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(IntPtr hJob, int infoType, ref JobObjectExtendedLimitInfo info, uint infoLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    private static IntPtr CreateKillOnCloseJobObject()
    {
        try
        {
            var job = CreateJobObject(IntPtr.Zero, null);
            if (job == IntPtr.Zero)
                return IntPtr.Zero;

            var info = new JobObjectExtendedLimitInfo
            {
                BasicLimitInformation = new JobObjectBasicLimitInformation
                {
                    LimitFlags = JobObjectLimitKillOnJobClose
                }
            };

            uint size = (uint)Marshal.SizeOf<JobObjectExtendedLimitInfo>();
            if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, ref info, size))
            {
                CloseHandle(job);
                return IntPtr.Zero;
            }
            return job;
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    #endregion
}
