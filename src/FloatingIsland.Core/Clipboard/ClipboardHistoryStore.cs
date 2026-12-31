using System.Text.Json;
using FloatingIsland.Core.Config;

namespace FloatingIsland.Core.Clipboard;

public sealed class ClipboardHistoryStore
{
    public const string FilterAll = "All";
    public const string FilterPinned = "Pinned";
    public const long DefaultRamOnlyMaxBytes = 16L * 1024L * 1024L;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly AppSettings _settings;
    private readonly string _storageRootDir;
    private readonly string _historyJsonPath;
    private readonly string _imagesDir;
    private readonly object _gate = new();

    private readonly List<ClipboardEntry> _entries = new();
    private readonly List<string> _folders = new();
    private readonly Dictionary<string, DateTimeOffset> _suppressedHashes = new(StringComparer.Ordinal);
    private DateTimeOffset _suppressImageUntilUtc = DateTimeOffset.MinValue;

    private bool _lastPersistSetting;

    public bool IsPaused
    {
        get
        {
            lock (_gate)
                return _settings.ClipboardCapturePaused;
        }
        set
        {
            lock (_gate)
                _settings.ClipboardCapturePaused = value;
        }
    }

    public event Action? ItemsChanged;
    public event Action? FoldersChanged;

    public ClipboardHistoryStore(AppSettings settings, string? storageRootDir = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _storageRootDir = storageRootDir ?? Path.Combine(SettingsStore.GetDefaultAppDataDir(), "clipboard");
        _historyJsonPath = Path.Combine(_storageRootDir, "history.json");
        _imagesDir = Path.Combine(_storageRootDir, "images");
        _lastPersistSetting = _settings.ClipboardPersistToDisk;

        if (_settings.ClipboardPersistToDisk)
            LoadFromDiskLocked();
    }

    public void SuppressNextHash(string contentHash, TimeSpan? ttl = null)
    {
        if (string.IsNullOrWhiteSpace(contentHash))
            return;

        var expires = DateTimeOffset.UtcNow + (ttl ?? TimeSpan.FromSeconds(3));
        lock (_gate)
        {
            PruneExpiredSuppressionsLocked();
            _suppressedHashes[contentHash] = expires;
        }
    }

    public void SuppressNextImage(TimeSpan? ttl = null)
    {
        var expires = DateTimeOffset.UtcNow + (ttl ?? TimeSpan.FromSeconds(2));
        lock (_gate)
        {
            _suppressImageUntilUtc = expires;
        }
    }

    public ClipboardEntry? AddText(string text, string sourceApp, bool bypassPause = false, bool bypassSuppression = false)
    {
        if (string.IsNullOrEmpty(text))
            return null;

        var hash = ClipboardContentHasher.HashText(text);
        return AddCore(
            hash,
            () => new ClipboardEntry
            {
                ContentType = ClipboardContentType.Text,
                TextContent = text,
                SourceAppName = sourceApp ?? string.Empty,
                CreatedAt = DateTimeOffset.UtcNow,
                ContentHash = hash
            },
            sourceApp ?? string.Empty,
            bypassPause,
            bypassSuppression);
    }

    public ClipboardEntry? AddImage(byte[] pngBytes, byte[]? thumbnailBytes, string sourceApp, bool bypassPause = false)
    {
        if (pngBytes is null || pngBytes.Length == 0)
            return null;

        lock (_gate)
        {
            if (DateTimeOffset.UtcNow <= _suppressImageUntilUtc)
            {
                _suppressImageUntilUtc = DateTimeOffset.MinValue;
                return null;
            }
        }

        bool persistNow;
        lock (_gate)
            persistNow = _settings.ClipboardPersistToDisk;

        var hash = ClipboardContentHasher.HashImage(pngBytes);
        return AddCore(
            hash,
            () => new ClipboardEntry
            {
                ContentType = ClipboardContentType.Image,
                ImagePngBytes = persistNow ? pngBytes : (byte[])pngBytes.Clone(),
                ThumbnailPngBytes = thumbnailBytes is { Length: > 0 }
                    ? (persistNow ? thumbnailBytes : (byte[])thumbnailBytes.Clone())
                    : null,
                SourceAppName = sourceApp ?? string.Empty,
                CreatedAt = DateTimeOffset.UtcNow,
                ContentHash = hash
            },
            sourceApp ?? string.Empty,
            bypassPause,
            bypassSuppression: false);
    }

    public ClipboardEntry? AddFiles(IReadOnlyList<string> paths, string sourceApp, bool bypassPause = false)
    {
        if (paths is null || paths.Count == 0)
            return null;

        var cleaned = paths
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (cleaned.Count == 0)
            return null;

        var hash = ClipboardContentHasher.HashFiles(cleaned);
        return AddCore(
            hash,
            () => new ClipboardEntry
            {
                ContentType = ClipboardContentType.Files,
                FilePaths = cleaned,
                SourceAppName = sourceApp ?? string.Empty,
                CreatedAt = DateTimeOffset.UtcNow,
                ContentHash = hash
            },
            sourceApp ?? string.Empty,
            bypassPause,
            bypassSuppression: false);
    }

    private ClipboardEntry? AddCore(
        string hash,
        Func<ClipboardEntry> factory,
        string sourceApp,
        bool bypassPause,
        bool bypassSuppression)
    {
        bool changed = false;
        ClipboardEntry? result = null;

        lock (_gate)
        {
            if (!bypassPause && _settings.ClipboardCapturePaused)
                return null;

            PruneExpiredSuppressionsLocked();
            if (!bypassSuppression && _suppressedHashes.Remove(hash))
                return null;

            int existingIdx = _entries.FindIndex(e => string.Equals(e.ContentHash, hash, StringComparison.Ordinal));
            if (existingIdx >= 0)
            {
                var existing = _entries[existingIdx];
                existing.CreatedAt = DateTimeOffset.UtcNow;
                if (!string.IsNullOrWhiteSpace(sourceApp))
                    existing.SourceAppName = sourceApp;
                _entries.RemoveAt(existingIdx);
                _entries.Insert(0, existing);
                result = existing;
                changed = true;
            }
            else
            {
                var entry = factory();
                _entries.Insert(0, entry);
                result = entry;
                changed = true;
            }

            EnforceRetentionLocked();
            if (result is not null && !_entries.Contains(result))
            {
                result = null;
                changed = false;
            }
            if (_settings.ClipboardPersistToDisk)
                SaveToDiskLocked();
        }

        if (changed)
            ItemsChanged?.Invoke();

        return result is null ? null : CloneEntry(result);
    }

    public void ApplySettings()
    {
        bool itemsChanged = false;
        lock (_gate)
        {
            bool nowPersist = _settings.ClipboardPersistToDisk;
            if (nowPersist)
            {
                if (!_lastPersistSetting && _entries.Count == 0)
                    LoadFromDiskLocked();

                EnforceRetentionLocked();
                SaveToDiskLocked();
            }
            else if (_lastPersistSetting)
            {
                foreach (var entry in _entries)
                {
                    if (entry.ContentType != ClipboardContentType.Image)
                        continue;

                    if (entry.ImagePngBytes is null && !string.IsNullOrWhiteSpace(entry.ImageRelativePath))
                    {
                        var full = Path.Combine(_storageRootDir, entry.ImageRelativePath);
                        if (File.Exists(full))
                        {
                            try { entry.ImagePngBytes = File.ReadAllBytes(full); } catch { }
                        }
                    }

                    if (entry.ThumbnailPngBytes is null && !string.IsNullOrWhiteSpace(entry.ThumbnailRelativePath))
                    {
                        var full = Path.Combine(_storageRootDir, entry.ThumbnailRelativePath);
                        if (File.Exists(full))
                        {
                            try { entry.ThumbnailPngBytes = File.ReadAllBytes(full); } catch { }
                        }
                    }
                }

                DeleteDiskStorageLocked();
                foreach (var entry in _entries)
                {
                    entry.ImageRelativePath = null;
                    entry.ThumbnailRelativePath = null;
                }

                EnforceRetentionLocked();
            }
            else
            {
                EnforceRetentionLocked();
            }

            _lastPersistSetting = nowPersist;
            itemsChanged = true;
        }

        if (itemsChanged)
            ItemsChanged?.Invoke();
    }

    public void TogglePin(string id)
    {
        bool changed = false;
        lock (_gate)
        {
            var entry = _entries.FirstOrDefault(e => e.Id == id);
            if (entry is not null)
            {
                entry.IsPinned = !entry.IsPinned;
                if (_settings.ClipboardPersistToDisk)
                    SaveToDiskLocked();
                changed = true;
            }
        }
        if (changed)
            ItemsChanged?.Invoke();
    }

    public void SetFolder(string id, string? folderName)
    {
        bool itemsChanged = false;
        bool foldersChanged = false;
        var normalized = string.IsNullOrWhiteSpace(folderName) ? null : folderName.Trim();
        if (normalized is not null &&
            (string.Equals(normalized, FilterAll, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(normalized, FilterPinned, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        lock (_gate)
        {
            var entry = _entries.FirstOrDefault(e => e.Id == id);
            if (entry is not null)
            {
                if (normalized is not null && !_folders.Any(f => string.Equals(f, normalized, StringComparison.OrdinalIgnoreCase)))
                {
                    _folders.Add(normalized);
                    foldersChanged = true;
                }

                entry.FolderName = normalized;
                if (_settings.ClipboardPersistToDisk)
                    SaveToDiskLocked();
                itemsChanged = true;
            }
        }

        if (foldersChanged)
            FoldersChanged?.Invoke();
        if (itemsChanged)
            ItemsChanged?.Invoke();
    }

    public bool CreateFolder(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;

        var trimmed = name.Trim();
        if (string.Equals(trimmed, FilterAll, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, FilterPinned, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        bool created = false;
        lock (_gate)
        {
            if (!_folders.Any(f => string.Equals(f, trimmed, StringComparison.OrdinalIgnoreCase)))
            {
                _folders.Add(trimmed);
                if (_settings.ClipboardPersistToDisk)
                    SaveToDiskLocked();
                created = true;
            }
        }

        if (created)
            FoldersChanged?.Invoke();
        return created;
    }

    public bool DeleteFolder(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;

        bool removed = false;
        bool itemsChanged = false;
        lock (_gate)
        {
            int idx = _folders.FindIndex(f => string.Equals(f, name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                var target = _folders[idx];
                _folders.RemoveAt(idx);
                foreach (var entry in _entries)
                {
                    if (string.Equals(entry.FolderName, target, StringComparison.OrdinalIgnoreCase))
                    {
                        entry.FolderName = null;
                        itemsChanged = true;
                    }
                }
                if (_settings.ClipboardPersistToDisk)
                    SaveToDiskLocked();
                removed = true;
            }
        }

        if (removed)
            FoldersChanged?.Invoke();
        if (itemsChanged)
            ItemsChanged?.Invoke();
        return removed;
    }

    public void RemoveEntry(string id)
    {
        bool changed = false;
        lock (_gate)
        {
            int idx = _entries.FindIndex(e => e.Id == id);
            if (idx >= 0)
            {
                var entry = _entries[idx];
                _entries.RemoveAt(idx);
                DeleteEntryFilesLocked(entry);
                if (_settings.ClipboardPersistToDisk)
                    SaveToDiskLocked();
                changed = true;
            }
        }
        if (changed)
            ItemsChanged?.Invoke();
    }

    public void ClearUnpinned()
    {
        bool changed = false;
        lock (_gate)
        {
            var toRemove = _entries.Where(e => !e.IsPinned).ToList();
            if (toRemove.Count > 0)
            {
                foreach (var entry in toRemove)
                {
                    _entries.Remove(entry);
                    DeleteEntryFilesLocked(entry);
                }
                if (_settings.ClipboardPersistToDisk)
                    SaveToDiskLocked();
                changed = true;
            }
        }
        if (changed)
            ItemsChanged?.Invoke();
    }

    public void ClearAll()
    {
        lock (_gate)
        {
            _entries.Clear();
            if (_settings.ClipboardPersistToDisk && _folders.Count > 0)
            {
                try
                {
                    if (Directory.Exists(_imagesDir))
                        Directory.Delete(_imagesDir, recursive: true);
                }
                catch
                {
                    // Best-effort cleanup
                }
                SaveToDiskLocked();
            }
            else
            {
                DeleteDiskStorageLocked();
            }
        }
        ItemsChanged?.Invoke();
    }

    public IReadOnlyList<string> GetFolders()
    {
        lock (_gate)
            return _folders.ToList();
    }

    public IReadOnlyList<ClipboardEntry> Query(string filterTab, string? searchText = null)
    {
        lock (_gate)
        {
            IEnumerable<ClipboardEntry> q = _entries;

            if (string.Equals(filterTab, FilterPinned, StringComparison.OrdinalIgnoreCase))
            {
                q = q.Where(e => e.IsPinned);
            }
            else if (!string.IsNullOrWhiteSpace(filterTab) &&
                     !string.Equals(filterTab, FilterAll, StringComparison.OrdinalIgnoreCase))
            {
                q = q.Where(e => string.Equals(e.FolderName, filterTab, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrWhiteSpace(searchText))
            {
                var needle = searchText.Trim();
                q = q.Where(e =>
                    (e.TextContent?.Contains(needle, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    e.SourceAppName.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
                    e.FilePaths.Any(p => p.Contains(needle, StringComparison.OrdinalIgnoreCase)));
            }

            return q.Select(CloneEntry).ToList();
        }
    }

    private static ClipboardEntry CloneEntry(ClipboardEntry e) => new()
    {
        Id = e.Id,
        ContentType = e.ContentType,
        TextContent = e.TextContent,
        FilePaths = e.FilePaths.ToList(),
        ImagePngBytes = e.ImagePngBytes,
        ThumbnailPngBytes = e.ThumbnailPngBytes,
        ImageRelativePath = e.ImageRelativePath,
        ThumbnailRelativePath = e.ThumbnailRelativePath,
        ContentHash = e.ContentHash,
        SourceAppName = e.SourceAppName,
        CreatedAt = e.CreatedAt,
        IsPinned = e.IsPinned,
        FolderName = e.FolderName
    };

    public byte[]? GetImageBytes(ClipboardEntry entry)
    {
        byte[]? mem;
        string? relPath;
        lock (_gate)
        {
            var current = _entries.FirstOrDefault(e => e.Id == entry.Id) ?? entry;
            mem = current.ImagePngBytes;
            relPath = current.ImageRelativePath;
        }

        if (mem is { Length: > 0 })
            return mem;

        if (!string.IsNullOrWhiteSpace(relPath))
        {
            var full = Path.Combine(_storageRootDir, relPath);
            if (File.Exists(full))
            {
                try { return File.ReadAllBytes(full); } catch { }
            }
        }
        return null;
    }

    public byte[]? GetThumbnailBytes(ClipboardEntry entry)
    {
        byte[]? mem;
        string? relPath;
        lock (_gate)
        {
            var current = _entries.FirstOrDefault(e => e.Id == entry.Id) ?? entry;
            mem = current.ThumbnailPngBytes;
            relPath = current.ThumbnailRelativePath;
        }

        if (mem is { Length: > 0 })
            return mem;

        if (!string.IsNullOrWhiteSpace(relPath))
        {
            var full = Path.Combine(_storageRootDir, relPath);
            if (File.Exists(full))
            {
                try { return File.ReadAllBytes(full); } catch { }
            }
        }
        return GetImageBytes(entry);
    }

    private void PruneExpiredSuppressionsLocked()
    {
        if (_suppressedHashes.Count == 0)
            return;

        var now = DateTimeOffset.UtcNow;
        var expired = _suppressedHashes.Where(kv => kv.Value <= now).Select(kv => kv.Key).ToList();
        foreach (var k in expired)
            _suppressedHashes.Remove(k);
    }

    private void EnforceRetentionLocked()
    {
        int maxItems = Math.Max(1, _settings.ClipboardMaxItems);
        while (_entries.Count > maxItems)
        {
            int victimIdx = -1;
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                if (!_entries[i].IsPinned)
                {
                    victimIdx = i;
                    break;
                }
            }

            if (victimIdx < 0)
                break;

            var victim = _entries[victimIdx];
            _entries.RemoveAt(victimIdx);
            DeleteEntryFilesLocked(victim);
        }

        long maxConfiguredBytes = Math.Max(1, _settings.ClipboardMaxDiskSizeMb) * 1024L * 1024L;
        long maxBytes = _settings.ClipboardPersistToDisk
            ? maxConfiguredBytes
            : Math.Min(maxConfiguredBytes, DefaultRamOnlyMaxBytes);
        long totalBytes = _entries.Sum(EstimateEntryBytesLocked);
        while (totalBytes > maxBytes)
        {
            int victimIdx = -1;
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                if (!_entries[i].IsPinned)
                {
                    victimIdx = i;
                    break;
                }
            }

            if (victimIdx < 0)
                break;

            var victim = _entries[victimIdx];
            totalBytes -= EstimateEntryBytesLocked(victim);
            _entries.RemoveAt(victimIdx);
            DeleteEntryFilesLocked(victim);
        }
    }

    private long EstimateEntryBytesLocked(ClipboardEntry entry)
    {
        long bytes = (entry.TextContent?.Length ?? 0) * 2L;
        if (entry.ImagePngBytes is not null)
            bytes += entry.ImagePngBytes.Length;
        else if (!string.IsNullOrWhiteSpace(entry.ImageRelativePath))
        {
            var full = Path.Combine(_storageRootDir, entry.ImageRelativePath);
            if (File.Exists(full))
            {
                try { bytes += new FileInfo(full).Length; } catch { }
            }
        }

        if (entry.ThumbnailPngBytes is not null)
            bytes += entry.ThumbnailPngBytes.Length;
        else if (!string.IsNullOrWhiteSpace(entry.ThumbnailRelativePath))
        {
            var full = Path.Combine(_storageRootDir, entry.ThumbnailRelativePath);
            if (File.Exists(full))
            {
                try { bytes += new FileInfo(full).Length; } catch { }
            }
        }

        return bytes;
    }

    private void LoadFromDiskLocked()
    {
        if (!File.Exists(_historyJsonPath))
            return;

        try
        {
            var json = File.ReadAllText(_historyJsonPath);
            var payload = JsonSerializer.Deserialize<PersistedClipboardData>(json, JsonOptions);
            if (payload is null)
                return;

            _folders.Clear();
            foreach (var f in payload.Folders)
            {
                if (!string.IsNullOrWhiteSpace(f) &&
                    !_folders.Any(x => string.Equals(x, f, StringComparison.OrdinalIgnoreCase)))
                {
                    _folders.Add(f);
                }
            }

            _entries.Clear();
            foreach (var e in payload.Entries)
                _entries.Add(e);
        }
        catch
        {
            // Ignore corrupted history file gracefully
        }
    }

    private void SaveToDiskLocked()
    {
        try
        {
            Directory.CreateDirectory(_storageRootDir);

            bool hasImages = _entries.Any(e => e.ContentType == ClipboardContentType.Image);
            if (hasImages)
                Directory.CreateDirectory(_imagesDir);

            foreach (var entry in _entries)
            {
                if (entry.ContentType != ClipboardContentType.Image)
                    continue;

                if (entry.ImagePngBytes is { Length: > 0 })
                {
                    try
                    {
                        var rel = Path.Combine("images", $"{entry.Id}.png");
                        var full = Path.Combine(_storageRootDir, rel);
                        if (!File.Exists(full))
                            File.WriteAllBytes(full, entry.ImagePngBytes);
                        if (File.Exists(full))
                        {
                            entry.ImageRelativePath = rel;
                            entry.ImagePngBytes = null;
                        }
                    }
                    catch
                    {
                        // Keep in-memory bytes so history.json still persists
                    }
                }

                if (entry.ThumbnailPngBytes is { Length: > 0 })
                {
                    try
                    {
                        var rel = Path.Combine("images", $"{entry.Id}_thumb.png");
                        var full = Path.Combine(_storageRootDir, rel);
                        if (!File.Exists(full))
                            File.WriteAllBytes(full, entry.ThumbnailPngBytes);
                        if (File.Exists(full))
                        {
                            entry.ThumbnailRelativePath = rel;
                            entry.ThumbnailPngBytes = null;
                        }
                    }
                    catch
                    {
                        // Keep in-memory bytes so history.json still persists
                    }
                }
            }

            var data = new PersistedClipboardData
            {
                Folders = _folders.ToList(),
                Entries = _entries.ToList()
            };

            var tmpPath = $"{_historyJsonPath}.{Guid.NewGuid():N}.tmp";
            try
            {
                var json = JsonSerializer.Serialize(data, JsonOptions);
                File.WriteAllText(tmpPath, json);
                File.Move(tmpPath, _historyJsonPath, overwrite: true);
            }
            catch
            {
                try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                throw;
            }
        }
        catch
        {
            // Best-effort persistence
        }
    }

    private void DeleteEntryFilesLocked(ClipboardEntry entry)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(entry.ImageRelativePath))
            {
                var full = Path.Combine(_storageRootDir, entry.ImageRelativePath);
                if (File.Exists(full))
                    File.Delete(full);
            }
            if (!string.IsNullOrWhiteSpace(entry.ThumbnailRelativePath))
            {
                var full = Path.Combine(_storageRootDir, entry.ThumbnailRelativePath);
                if (File.Exists(full))
                    File.Delete(full);
            }
        }
        catch
        {
            // Best-effort cleanup
        }
    }

    private void DeleteDiskStorageLocked()
    {
        try
        {
            if (Directory.Exists(_storageRootDir))
                Directory.Delete(_storageRootDir, recursive: true);
        }
        catch
        {
            // Best-effort cleanup
        }
    }

    private sealed class PersistedClipboardData
    {
        public List<string> Folders { get; set; } = new();
        public List<ClipboardEntry> Entries { get; set; } = new();
    }
}
