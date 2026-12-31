using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FloatingIsland.App.Services;
using FloatingIsland.Core.Clipboard;
using FloatingIsland.Core.LocalSend;

namespace FloatingIsland.App.ViewModels;

public sealed partial class ClipboardFilterPillViewModel : ObservableObject
{
    public string Key { get; }
    public string Label { get; }
    public bool IsCustomFolder { get; }
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private int _count;

    public ClipboardFilterPillViewModel(string key, string label, bool isCustomFolder, int count = 0)
    {
        Key = key;
        Label = label;
        IsCustomFolder = isCustomFolder;
        _count = count;
    }
}

public sealed partial class ClipboardItemViewModel : ObservableObject
{
    public ClipboardEntry Entry { get; }
    public string Id => Entry.Id;
    public ClipboardContentType ContentType => Entry.ContentType;
    public bool IsText => Entry.ContentType == ClipboardContentType.Text;
    public bool IsImage => Entry.ContentType == ClipboardContentType.Image;
    public bool IsFiles => Entry.ContentType == ClipboardContentType.Files;
    public bool IsPinned => Entry.IsPinned;
    public string? FolderName => Entry.FolderName;
    public bool HasFolder => !string.IsNullOrWhiteSpace(Entry.FolderName);
    public string SourceAppLabel => string.IsNullOrWhiteSpace(Entry.SourceAppName) ? "System" : Entry.SourceAppName;
    public string PreviewText { get; }
    public string MaskedPreviewText => Entry.ContentType switch
    {
        ClipboardContentType.Image => "Image hidden",
        ClipboardContentType.Files => Entry.FilePaths.Count == 1 ? "File hidden" : $"{Entry.FilePaths.Count} files hidden",
        _ => "••••••••••••"
    };
    public ImageSource? Thumbnail { get; }

    [ObservableProperty] private string _relativeTimeText = string.Empty;

    public ClipboardItemViewModel(ClipboardEntry entry, ImageSource? thumbnail)
    {
        Entry = entry;
        Thumbnail = thumbnail;
        PreviewText = BuildPreviewText(entry);
        UpdateRelativeTime();
    }

    public void UpdateRelativeTime()
    {
        var elapsed = DateTimeOffset.UtcNow - Entry.CreatedAt;
        if (elapsed.TotalSeconds < 45)
            RelativeTimeText = "now";
        else if (elapsed.TotalMinutes < 60)
            RelativeTimeText = $"{Math.Max(1, (int)elapsed.TotalMinutes)}m";
        else if (elapsed.TotalHours < 24)
            RelativeTimeText = $"{Math.Max(1, (int)elapsed.TotalHours)}h";
        else
            RelativeTimeText = Entry.CreatedAt.ToLocalTime().ToString("dd/MM");
    }

    private static string BuildPreviewText(ClipboardEntry entry)
    {
        return entry.ContentType switch
        {
            ClipboardContentType.Text => NormalizePreview(entry.TextContent),
            ClipboardContentType.Image => "Image (PNG)",
            ClipboardContentType.Files => entry.FilePaths.Count == 1
                ? Path.GetFileName(entry.FilePaths[0])
                : $"{entry.FilePaths.Count} files · {Path.GetFileName(entry.FilePaths[0])}",
            _ => string.Empty
        };
    }

    private static string NormalizePreview(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;
        var flat = text.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Trim();
        return flat.Length > 160 ? flat[..160] + "…" : flat;
    }
}

public sealed partial class ClipboardTabViewModel : ObservableObject
{
    private readonly ClipboardHistoryStore _store;
    private readonly LocalSendTabViewModel _localSendTab;
    private readonly Dictionary<string, ImageSource?> _thumbCache = new(StringComparer.Ordinal);
    private readonly DispatcherTimer _bannerTimer;
    private bool _isTabActive;
    private bool _itemsDirty = true;

    public bool IsTabActive => _isTabActive;

    [ObservableProperty] private string _activeFilterKey = ClipboardHistoryStore.FilterAll;
    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private bool _isPaused;
    [ObservableProperty] private bool _isPrivacyMasked;
    [ObservableProperty] private bool _isAddingFolder;
    [ObservableProperty] private string _newFolderName = string.Empty;
    [ObservableProperty] private string _statusBannerText = string.Empty;
    [ObservableProperty] private bool _hasItems;

    public ObservableCollection<ClipboardFilterPillViewModel> Filters { get; } = new();
    public ObservableCollection<ClipboardItemViewModel> Items { get; } = new();
    public ObservableCollection<LocalSendPeer> Peers => _localSendTab.Peers;
    public IReadOnlyList<string> CustomFolders => _store.GetFolders();

    public ClipboardTabViewModel(ClipboardHistoryStore store, LocalSendTabViewModel localSendTab)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _localSendTab = localSendTab ?? throw new ArgumentNullException(nameof(localSendTab));
        _isPaused = _store.IsPaused;

        _bannerTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2200) };
        _bannerTimer.Tick += (_, _) =>
        {
            _bannerTimer.Stop();
            StatusBannerText = string.Empty;
        };

        _store.ItemsChanged += OnStoreChanged;
        _store.FoldersChanged += OnFoldersChanged;

        RebuildFilters();
    }

    public void SetTabActive(bool isActive)
    {
        if (_isTabActive == isActive)
            return;
        _isTabActive = isActive;
        if (_isTabActive)
        {
            if (_itemsDirty)
                RefreshItems();
            else
                RefreshRelativeTimes();
        }
    }

    partial void OnSearchQueryChanged(string value)
    {
        if (_isTabActive)
            RefreshItems();
        else
            _itemsDirty = true;
    }

    private void OnStoreChanged()
    {
        var disp = Application.Current?.Dispatcher;
        void Apply()
        {
            IsPaused = _store.IsPaused;
            if (_isTabActive)
            {
                RefreshItems();
            }
            else
            {
                _itemsDirty = true;
                UpdateFilterCounts();
            }
        }
        if (disp is not null)
            disp.BeginInvoke(Apply);
        else
            Apply();
    }

    private void OnFoldersChanged()
    {
        var disp = Application.Current?.Dispatcher;
        void Apply()
        {
            RebuildFilters();
            if (_isTabActive)
                RefreshItems();
            else
                _itemsDirty = true;
        }
        if (disp is not null)
            disp.BeginInvoke(Apply);
        else
            Apply();
    }

    public void RefreshRelativeTimes()
    {
        foreach (var item in Items)
            item.UpdateRelativeTime();
    }

    public void RebuildFilters()
    {
        var folders = _store.GetFolders();
        if (!string.Equals(ActiveFilterKey, ClipboardHistoryStore.FilterAll, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(ActiveFilterKey, ClipboardHistoryStore.FilterPinned, StringComparison.OrdinalIgnoreCase) &&
            !folders.Any(f => string.Equals(f, ActiveFilterKey, StringComparison.OrdinalIgnoreCase)))
        {
            ActiveFilterKey = ClipboardHistoryStore.FilterAll;
        }

        Filters.Clear();
        Filters.Add(new ClipboardFilterPillViewModel(ClipboardHistoryStore.FilterAll, "All", false, _store.Query(ClipboardHistoryStore.FilterAll, null).Count)
        {
            IsSelected = string.Equals(ActiveFilterKey, ClipboardHistoryStore.FilterAll, StringComparison.OrdinalIgnoreCase)
        });
        Filters.Add(new ClipboardFilterPillViewModel(ClipboardHistoryStore.FilterPinned, "Pinned", false, _store.Query(ClipboardHistoryStore.FilterPinned, null).Count)
        {
            IsSelected = string.Equals(ActiveFilterKey, ClipboardHistoryStore.FilterPinned, StringComparison.OrdinalIgnoreCase)
        });
        foreach (var f in folders)
        {
            Filters.Add(new ClipboardFilterPillViewModel(f, f, true, _store.Query(f, null).Count)
            {
                IsSelected = string.Equals(ActiveFilterKey, f, StringComparison.OrdinalIgnoreCase)
            });
        }
    }

    private void UpdateFilterCounts()
    {
        foreach (var pill in Filters)
            pill.Count = _store.Query(pill.Key, null).Count;
    }

    public void RefreshItems()
    {
        _itemsDirty = false;
        UpdateFilterCounts();
        var entries = _store.Query(ActiveFilterKey, SearchQuery);
        var activeIds = new HashSet<string>(entries.Select(e => e.Id), StringComparer.Ordinal);
        foreach (var stale in _thumbCache.Keys.Where(k => !activeIds.Contains(k)).ToList())
            _thumbCache.Remove(stale);

        Items.Clear();
        foreach (var entry in entries)
        {
            ImageSource? thumb = null;
            if (entry.ContentType == ClipboardContentType.Image)
            {
                if (!_thumbCache.TryGetValue(entry.Id, out thumb))
                {
                    var bytes = _store.GetThumbnailBytes(entry);
                    thumb = WpfClipboardMonitor.DecodeFrozenBitmap(bytes, decodeWidth: 120);
                    _thumbCache[entry.Id] = thumb;
                }
            }
            Items.Add(new ClipboardItemViewModel(entry, thumb));
        }

        HasItems = Items.Count > 0;
    }

    public DataObject? PrepareDragDataObject(ClipboardItemViewModel item)
    {
        if (item.IsText && !string.IsNullOrEmpty(item.Entry.TextContent))
        {
            var data = new DataObject();
            data.SetData(DataFormats.UnicodeText, item.Entry.TextContent);
            return data;
        }

        if (item.IsFiles && item.Entry.FilePaths.Count > 0)
        {
            var existing = item.Entry.FilePaths.Where(p => File.Exists(p) || Directory.Exists(p)).ToArray();
            if (existing.Length > 0)
                return new DataObject(DataFormats.FileDrop, existing);
        }

        if (item.IsImage)
        {
            var pngBytes = _store.GetImageBytes(item.Entry);
            if (pngBytes is { Length: > 0 })
            {
                var tempDir = Path.Combine(Path.GetTempPath(), "FloatingIsland");
                Directory.CreateDirectory(tempDir);
                var tempFile = Path.Combine(tempDir, $"clip_{item.Id}.png");
                File.WriteAllBytes(tempFile, pngBytes);
                return new DataObject(DataFormats.FileDrop, new[] { tempFile });
            }
        }

        return null;
    }

    public async Task SendItemToPeerAsync(ClipboardItemViewModel item, LocalSendPeer? targetPeer)
    {
        if (item.IsText && !string.IsNullOrEmpty(item.Entry.TextContent))
        {
            ShowBanner(await _localSendTab.QuickSendTextAsync(item.Entry.TextContent, targetPeer));
            return;
        }

        if (item.IsFiles && item.Entry.FilePaths.Count > 0)
        {
            var existing = item.Entry.FilePaths.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
            if (existing.Count == 0)
            {
                ShowBanner("File no longer exists.");
                return;
            }
            ShowBanner(await _localSendTab.QuickSendFilesAsync(existing, targetPeer));
            return;
        }

        if (item.IsImage)
        {
            var pngBytes = _store.GetImageBytes(item.Entry);
            if (pngBytes is { Length: > 0 })
            {
                var tempDir = Path.Combine(Path.GetTempPath(), "FloatingIsland");
                Directory.CreateDirectory(tempDir);
                var tempFile = Path.Combine(tempDir, $"clip_{item.Id}.png");
                try
                {
                    await File.WriteAllBytesAsync(tempFile, pngBytes);
                }
                catch (Exception ex)
                {
                    ShowBanner($"Error: {ex.Message}");
                    return;
                }
                ShowBanner(await _localSendTab.QuickSendFilesAsync(new[] { tempFile }, targetPeer));
            }
        }
    }

    [RelayCommand]
    private void SelectFilter(ClipboardFilterPillViewModel? pill)
    {
        if (pill is null)
            return;
        ActiveFilterKey = pill.Key;
        foreach (var f in Filters)
            f.IsSelected = string.Equals(f.Key, ActiveFilterKey, StringComparison.OrdinalIgnoreCase);
        RefreshItems();
    }

    [RelayCommand]
    private void ToggleAddFolder()
    {
        IsAddingFolder = !IsAddingFolder;
        if (!IsAddingFolder)
            NewFolderName = string.Empty;
    }

    [RelayCommand]
    private void ConfirmAddFolder()
    {
        if (_store.CreateFolder(NewFolderName))
        {
            ShowBanner($"Created \"{NewFolderName.Trim()}\"");
            NewFolderName = string.Empty;
            IsAddingFolder = false;
        }
    }

    [RelayCommand]
    private void DeleteFolder(string? folderName)
    {
        if (!string.IsNullOrWhiteSpace(folderName) && _store.DeleteFolder(folderName))
            ShowBanner($"Deleted \"{folderName}\"");
    }

    [RelayCommand]
    private void TogglePause()
    {
        _store.IsPaused = !_store.IsPaused;
        IsPaused = _store.IsPaused;
        ShowBanner(IsPaused ? "Paused" : "Resumed");
    }

    [RelayCommand]
    private void TogglePrivacyMask()
    {
        IsPrivacyMasked = !IsPrivacyMasked;
    }

    [RelayCommand]
    private void ClearUnpinned()
    {
        _store.ClearUnpinned();
        ShowBanner("Cleared unpinned");
    }

    [RelayCommand]
    private void CopyItem(ClipboardItemViewModel? item)
    {
        if (item is null)
            return;

        bool ok = false;
        if (item.IsText && item.Entry.TextContent is not null)
            ok = WpfClipboardMonitor.TrySetClipboardText(item.Entry.TextContent, _store);
        else if (item.IsImage)
        {
            var bytes = _store.GetImageBytes(item.Entry);
            if (bytes is not null)
                ok = WpfClipboardMonitor.TrySetClipboardImage(bytes, _store);
        }
        else if (item.IsFiles)
            ok = WpfClipboardMonitor.TrySetClipboardFiles(item.Entry.FilePaths, _store);

        ShowBanner(ok ? "Copied" : "Copy failed");
    }

    [RelayCommand]
    private void TogglePin(ClipboardItemViewModel? item)
    {
        if (item is not null)
            _store.TogglePin(item.Id);
    }

    public void MoveItemToFolder(ClipboardItemViewModel item, string? folderName)
    {
        _store.SetFolder(item.Id, folderName);
        ShowBanner(string.IsNullOrWhiteSpace(folderName) ? "Removed from folder" : $"Moved to \"{folderName}\"");
    }

    [RelayCommand]
    private void DeleteItem(ClipboardItemViewModel? item)
    {
        if (item is not null)
            _store.RemoveEntry(item.Id);
    }

    [RelayCommand]
    private async Task SendItemToLocalSendAsync(ClipboardItemViewModel? item)
    {
        if (item is null)
            return;
        await SendItemToPeerAsync(item, null);
    }

    public void ShowBanner(string message)
    {
        StatusBannerText = message;
        _bannerTimer.Stop();
        _bannerTimer.Start();
    }

    public static void CleanupTempClipboardFiles()
    {
        try
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "FloatingIsland");
            if (!Directory.Exists(tempDir))
                return;

            foreach (var file in Directory.EnumerateFiles(tempDir, "clip_*.png"))
            {
                try { File.Delete(file); } catch { }
            }

            if (!Directory.EnumerateFileSystemEntries(tempDir).Any())
                Directory.Delete(tempDir, recursive: false);
        }
        catch
        {
            // Best-effort cleanup
        }
    }
}
