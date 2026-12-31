using System.Text;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.SystemFlyouts;

namespace FloatingIsland.Platform.SystemFlyouts;

public sealed class ExternalBatteryFileSource : IDisposable
{
    public const int MaxFiles = 64;
    private static readonly TimeSpan DebounceDelay = TimeSpan.FromMilliseconds(150);

    private readonly object _gate = new();
    private readonly Dictionary<string, CancellationTokenSource> _pending = new(StringComparer.OrdinalIgnoreCase);
    private FileSystemWatcher? _watcher;
    private bool _running;
    private bool _disposed;

    public string DirectoryPath { get; }

    public event Action<string, IReadOnlyList<ExternalBatteryReading>>? FileReadingsUpdated;
    public event Action<string>? FileRemoved;

    public ExternalBatteryFileSource(string? directoryPath = null)
    {
        DirectoryPath = Path.GetFullPath(directoryPath ?? GetDefaultDirectory());
    }

    public static string GetDefaultDirectory() =>
        Path.Combine(SettingsStore.GetDefaultAppDataDir(), "battery-external");

    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _running)
                return;

            Directory.CreateDirectory(DirectoryPath);
            _running = true;

            _watcher = new FileSystemWatcher(DirectoryPath, "*.json")
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
            };
            _watcher.Created += OnFileChanged;
            _watcher.Changed += OnFileChanged;
            _watcher.Deleted += OnFileDeleted;
            _watcher.Renamed += OnFileRenamed;
            _watcher.EnableRaisingEvents = true;
        }

        ScanExistingFiles();
    }

    public void Stop()
    {
        FileSystemWatcher? watcher;
        List<CancellationTokenSource> toCancel;
        lock (_gate)
        {
            _running = false;
            watcher = _watcher;
            _watcher = null;
            toCancel = _pending.Values.ToList();
            _pending.Clear();
        }

        if (watcher is not null)
        {
            try
            {
                watcher.EnableRaisingEvents = false;
                watcher.Created -= OnFileChanged;
                watcher.Changed -= OnFileChanged;
                watcher.Deleted -= OnFileDeleted;
                watcher.Renamed -= OnFileRenamed;
                watcher.Dispose();
            }
            catch { }
        }

        foreach (var cts in toCancel)
        {
            try { cts.Cancel(); } catch { }
        }
    }

    private void ScanExistingFiles()
    {
        string[] files;
        try
        {
            files = Directory.GetFiles(DirectoryPath, "*.json")
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .Take(MaxFiles)
                .ToArray();
        }
        catch
        {
            return;
        }

        foreach (var file in files)
        {
            if (!IsRunning()) return;
            ProcessFile(Path.GetFullPath(file));
        }
    }

    private bool IsRunning()
    {
        lock (_gate) return _running && !_disposed;
    }

    private void OnFileChanged(object sender, FileSystemEventArgs e)
    {
        if (!IsRunning() || string.IsNullOrWhiteSpace(e.FullPath))
            return;
        ScheduleRead(Path.GetFullPath(e.FullPath));
    }

    private void OnFileDeleted(object sender, FileSystemEventArgs e)
    {
        if (!IsRunning() || string.IsNullOrWhiteSpace(e.FullPath))
            return;
        var full = Path.GetFullPath(e.FullPath);
        CancelPending(full);
        FileRemoved?.Invoke(full);
    }

    private void OnFileRenamed(object sender, RenamedEventArgs e)
    {
        if (!IsRunning())
            return;

        if (!string.IsNullOrWhiteSpace(e.OldFullPath))
        {
            var oldFull = Path.GetFullPath(e.OldFullPath);
            CancelPending(oldFull);
            FileRemoved?.Invoke(oldFull);
        }

        if (!string.IsNullOrWhiteSpace(e.FullPath) && e.FullPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            ScheduleRead(Path.GetFullPath(e.FullPath));
        }
    }

    private void CancelPending(string fullPath)
    {
        CancellationTokenSource? cts;
        lock (_gate)
        {
            if (!_pending.Remove(fullPath, out cts))
                return;
        }
        try { cts.Cancel(); } catch { }
    }

    private void ScheduleRead(string fullPath)
    {
        CancellationTokenSource cts;
        lock (_gate)
        {
            if (!_running || _disposed)
                return;
            if (_pending.TryGetValue(fullPath, out var existing))
            {
                try { existing.Cancel(); } catch { }
            }
            cts = new CancellationTokenSource();
            _pending[fullPath] = cts;
        }

        var token = cts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(DebounceDelay, token).ConfigureAwait(false);
                if (token.IsCancellationRequested || !IsRunning())
                    return;
                await ProcessFileWithRetryAsync(fullPath, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            finally
            {
                lock (_gate)
                {
                    if (_pending.TryGetValue(fullPath, out var cur) && ReferenceEquals(cur, cts))
                        _pending.Remove(fullPath);
                }
                try { cts.Dispose(); } catch { }
            }
        });
    }

    private async Task ProcessFileWithRetryAsync(string fullPath, CancellationToken ct)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (ct.IsCancellationRequested || !IsRunning())
                return;

            try
            {
                ProcessFileCore(fullPath);
                return;
            }
            catch (IOException) when (attempt < 2)
            {
                await Task.Delay(50, ct).ConfigureAwait(false);
            }
            catch
            {
                return;
            }
        }
    }

    private void ProcessFile(string fullPath)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                ProcessFileCore(fullPath);
                return;
            }
            catch (IOException) when (attempt < 2)
            {
                Thread.Sleep(50);
            }
            catch
            {
                return;
            }
        }
    }

    private void ProcessFileCore(string fullPath)
    {
        var info = new FileInfo(fullPath);
        if (!info.Exists || info.Length <= 0 || info.Length > ExternalBatteryProtocol.MaxFileBytes)
            return;

        string json;
        using (var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var sr = new StreamReader(fs, Encoding.UTF8))
        {
            json = sr.ReadToEnd();
        }

        var fallbackUtc = new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero);
        if (!ExternalBatteryProtocol.TryParsePayload(json, fallbackUtc, out var parsed) ||
            parsed.Kind != ExternalBatteryCommandKind.Upsert ||
            parsed.Readings.Count == 0)
        {
            return;
        }

        if (!IsRunning())
            return;

        FileReadingsUpdated?.Invoke(fullPath, parsed.Readings);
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
    }
}
