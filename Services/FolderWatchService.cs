namespace NordicAirPlayer.Services;

public sealed class FolderWatchService : IDisposable
{
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly HashSet<string> _pendingFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _lock = new();
    private Timer? _debounceTimer;

    public event Action<IReadOnlyList<string>>? FilesDetected;

    public void UpdateWatchedFolders(IEnumerable<string> folders)
    {
        ClearWatchers();

        foreach (var folder in folders.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                continue;

            try
            {
                var watcher = new FileSystemWatcher(folder)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.CreationTime | NotifyFilters.LastWrite,
                    EnableRaisingEvents = true
                };
                watcher.Created += OnFileChanged;
                watcher.Renamed += OnFileChanged;
                _watchers.Add(watcher);
            }
            catch
            {
                // Ignore restricted directories on Linux/macOS/Windows.
            }
        }
    }

    public static IReadOnlyList<string> ScanFolders(IEnumerable<string> folders)
    {
        var found = new List<string>();
        foreach (var folder in folders)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                continue;

            try
            {
                var options = new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    IgnoreInaccessible = true
                };
                foreach (var file in Directory.EnumerateFiles(folder, "*.*", options))
                {
                    if (MetadataAndCoverService.IsSupportedAudioFile(file))
                        found.Add(file);
                }
            }
            catch
            {
                // Skip unreadable folders.
            }
        }
        return found;
    }

    private void OnFileChanged(object sender, FileSystemEventArgs e)
    {
        if (!MetadataAndCoverService.IsSupportedAudioFile(e.FullPath))
            return;

        lock (_lock)
        {
            _pendingFiles.Add(e.FullPath);
            _debounceTimer?.Dispose();
            _debounceTimer = new Timer(FlushPending, null, 700, Timeout.Infinite);
        }
    }

    private void FlushPending(object? state)
    {
        List<string> snapshot;
        lock (_lock)
        {
            snapshot = _pendingFiles.Where(File.Exists).ToList();
            _pendingFiles.Clear();
        }

        if (snapshot.Count > 0)
            FilesDetected?.Invoke(snapshot);
    }

    private void ClearWatchers()
    {
        foreach (var w in _watchers)
        {
            w.EnableRaisingEvents = false;
            w.Dispose();
        }
        _watchers.Clear();
    }

    public void Dispose()
    {
        ClearWatchers();
        _debounceTimer?.Dispose();
    }
}
