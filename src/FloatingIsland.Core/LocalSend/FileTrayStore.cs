namespace FloatingIsland.Core.LocalSend;

public sealed record FileTrayItem(
    string FullPath,
    string DisplayName,
    long SizeBytes,
    bool IsDirectory);

public sealed class FileTrayStore
{
    private readonly object _gate = new();
    private readonly List<FileTrayItem> _items = new();

    public event Action? ItemsChanged;

    public IReadOnlyList<FileTrayItem> Items
    {
        get
        {
            lock (_gate)
            {
                return _items.ToArray();
            }
        }
    }

    public void AddPaths(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        bool changed = false;

        lock (_gate)
        {
            foreach (var rawPath in paths)
            {
                if (string.IsNullOrWhiteSpace(rawPath))
                    continue;

                var fullPath = Path.GetFullPath(rawPath);
                if (!File.Exists(fullPath) && !Directory.Exists(fullPath))
                    continue;

                if (_items.Any(i => string.Equals(i.FullPath, fullPath, StringComparison.OrdinalIgnoreCase)))
                    continue;

                bool isDir = Directory.Exists(fullPath);
                long size = isDir ? 0 : new FileInfo(fullPath).Length;
                var name = Path.GetFileName(fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (string.IsNullOrEmpty(name))
                    name = fullPath;

                _items.Add(new FileTrayItem(fullPath, name, size, isDir));
                changed = true;
            }
        }

        if (changed)
            ItemsChanged?.Invoke();
    }

    public void RemovePath(string fullPath)
    {
        bool changed;
        lock (_gate)
        {
            changed = _items.RemoveAll(i => string.Equals(i.FullPath, fullPath, StringComparison.OrdinalIgnoreCase)) > 0;
        }

        if (changed)
            ItemsChanged?.Invoke();
    }

    public void Clear()
    {
        bool changed;
        lock (_gate)
        {
            changed = _items.Count > 0;
            _items.Clear();
        }

        if (changed)
            ItemsChanged?.Invoke();
    }
}
