using NordicAirPlayer.Models;
using System.Text.Json;

namespace NordicAirPlayer.Services;

public sealed class PersistenceService : IDisposable
{
    private readonly Lock _lock = new();
    private readonly Lock _timerLock = new();

    private Timer? _settingsTimer;
    private Timer? _libraryTimer;
    private Timer? _playlistsTimer;

    private AppSettings? _pendingSettings;
    private List<TrackItem>? _pendingLibrary;
    private List<PlaylistModel>? _pendingPlaylists;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public PersistenceService()
    {
        AppPaths.EnsureCreated();
    }

    public AppSettings LoadSettings() => LoadOrDefault(AppPaths.SettingsFile, () => new AppSettings());
    public void SaveSettings(AppSettings settings) => SaveAtomic(AppPaths.SettingsFile, settings);

    public List<TrackItem> LoadLibrary() => LoadOrDefault(AppPaths.LibraryFile, () => new List<TrackItem>());
    public void SaveLibrary(IEnumerable<TrackItem> tracks) => SaveAtomic(AppPaths.LibraryFile, tracks.ToList());

    public List<PlaylistModel> LoadPlaylists() => LoadOrDefault(AppPaths.PlaylistsFile, () => new List<PlaylistModel>());
    public void SavePlaylists(IEnumerable<PlaylistModel> playlists) => SaveAtomic(AppPaths.PlaylistsFile, playlists.ToList());

    public List<HistoryEntry> LoadHistory() => LoadOrDefault(AppPaths.HistoryFile, () => new List<HistoryEntry>());
    public void SaveHistory(IEnumerable<HistoryEntry> history)
    {
        var snapshot = history.ToList();
        _ = Task.Run(() => SaveAtomic(AppPaths.HistoryFile, snapshot));
    }

    public void ScheduleSaveSettings(AppSettings settings)
    {
        lock (_timerLock)
        {
            _pendingSettings = settings;
            _settingsTimer ??= new Timer(_ => FlushSettings(), null, Timeout.Infinite, Timeout.Infinite);
            _settingsTimer.Change(450, Timeout.Infinite);
        }
    }

    public void ScheduleSaveLibrary(IEnumerable<TrackItem> tracks)
    {
        var snapshot = tracks.ToList();
        lock (_timerLock)
        {
            _pendingLibrary = snapshot;
            _libraryTimer ??= new Timer(_ => FlushLibrary(), null, Timeout.Infinite, Timeout.Infinite);
            _libraryTimer.Change(450, Timeout.Infinite);
        }
    }

    public void ScheduleSavePlaylists(IEnumerable<PlaylistModel> playlists)
    {
        var snapshot = playlists.ToList();
        lock (_timerLock)
        {
            _pendingPlaylists = snapshot;
            _playlistsTimer ??= new Timer(_ => FlushPlaylists(), null, Timeout.Infinite, Timeout.Infinite);
            _playlistsTimer.Change(350, Timeout.Infinite);
        }
    }

    public void FlushPending(AppSettings? settings = null, IEnumerable<TrackItem>? tracks = null, IEnumerable<PlaylistModel>? playlists = null)
    {
        lock (_timerLock)
        {
            if (settings is not null) _pendingSettings = settings;
            if (tracks is not null) _pendingLibrary = tracks.ToList();
            if (playlists is not null) _pendingPlaylists = playlists.ToList();
        }

        FlushSettings();
        FlushLibrary();
        FlushPlaylists();
    }

    private void FlushSettings()
    {
        AppSettings? s;
        lock (_timerLock)
        {
            s = _pendingSettings;
            _pendingSettings = null;
        }
        if (s is not null) SaveAtomic(AppPaths.SettingsFile, s);
    }

    private void FlushLibrary()
    {
        List<TrackItem>? lib;
        lock (_timerLock)
        {
            lib = _pendingLibrary;
            _pendingLibrary = null;
        }
        if (lib is not null) SaveAtomic(AppPaths.LibraryFile, lib);
    }

    private void FlushPlaylists()
    {
        List<PlaylistModel>? pl;
        lock (_timerLock)
        {
            pl = _pendingPlaylists;
            _pendingPlaylists = null;
        }
        if (pl is not null) SaveAtomic(AppPaths.PlaylistsFile, pl);
    }

    private T LoadOrDefault<T>(string path, Func<T> factory)
    {
        lock (_lock)
        {
            if (!File.Exists(path))
                return factory();
            try
            {
                var json = File.ReadAllText(path);
                return JsonSerializer.Deserialize<T>(json, JsonOptions) ?? factory();
            }
            catch
            {
                return factory();
            }
        }
    }

    private void SaveAtomic<T>(string path, T value)
    {
        lock (_lock)
        {
            AppPaths.EnsureCreated();
            var tempPath = path + ".tmp";
            var json = JsonSerializer.Serialize(value, JsonOptions);
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, path, overwrite: true);
        }
    }

    public void Dispose()
    {
        _settingsTimer?.Dispose();
        _libraryTimer?.Dispose();
        _playlistsTimer?.Dispose();
    }
}
