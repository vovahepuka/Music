using System.Collections.ObjectModel;
using System.Text.Json;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Music.Android.Services;
using NordicAirPlayer.Models;
using NordicAirPlayer.Services;

namespace Music.Android.ViewModels;

public partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly AndroidAudioPlayerService _player = new();
    private readonly DispatcherTimer _timer;
    private readonly Random _random = new();
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    private AppSettings _settings = new();
    private List<TrackItem> _activeQueue = [];

    public ObservableCollection<TrackItem> Tracks { get; } = [];
    public ObservableCollection<PlaylistModel> Playlists { get; } = [];
    public ObservableCollection<TrackItem> SelectedPlaylistTracks { get; } = [];

    // Navigation: "Playlists" | "Tracks" | "Player" | "Telegram"
    [ObservableProperty] private string _activeTab = "Tracks";
    public bool IsTabPlaylists => ActiveTab == "Playlists";
    public bool IsTabTracks => ActiveTab == "Tracks";
    public bool IsTabPlayer => ActiveTab == "Player";
    public bool IsTabTelegram => ActiveTab == "Telegram";

    // Playback state
    [ObservableProperty] private TrackItem? _currentTrack;
    [ObservableProperty] private PlaylistModel? _selectedPlaylist;
    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private bool _isShuffle;
    [ObservableProperty] private RepeatMode _repeatMode = RepeatMode.All;
    [ObservableProperty] private double _positionSeconds;
    [ObservableProperty] private double _durationSeconds = 1;
    [ObservableProperty] private double _volumePercent = 80;
    [ObservableProperty] private bool _isSeeking;

    public string CurrentTitle => CurrentTrack?.Title ?? "Ничего не играет";
    public string CurrentArtist => CurrentTrack?.Artist ?? "Выбери трек или скачай из Telegram";
    public string PlayButtonText => IsPlaying ? "Пауза" : "Играть";
    public string RepeatLabel => RepeatMode switch
    {
        RepeatMode.One => "Повтор: 1",
        RepeatMode.All => "Повтор: все",
        _ => "Повтор: выкл"
    };
    public string ElapsedText => FormatTime(PositionSeconds);
    public string TotalText => FormatTime(DurationSeconds);
    public bool HasSelectedPlaylist => SelectedPlaylist is not null;

    // Telegram sync state
    [ObservableProperty] private string _telegramBotToken = string.Empty;
    [ObservableProperty] private string _telegramChannelId = string.Empty;
    [ObservableProperty] private string _telegramStatusText = "Введи токен бота от @BotFather и нажми «Проверить / найти канал».";
    [ObservableProperty] private bool _isSyncBusy;

    public MainViewModel()
    {
        try
        {
            AppPaths.EnsureCreated();
            LoadState();
            ScanCachedTracks();
        }
        catch (Exception ex)
        {
            _telegramStatusText = $"Ошибка запуска: {ex.Message}";
        }

        _player.TrackEnded += () => Dispatcher.UIThread.Post(() => AdvanceTrack(autoEnd: true));

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) =>
        {
            if (CurrentTrack is null || IsSeeking) return;
            IsPlaying = _player.IsPlaying;
            PositionSeconds = _player.CurrentSeconds;
            DurationSeconds = Math.Max(0.1, _player.DurationSeconds);
        };
        _timer.Start();
    }

    partial void OnActiveTabChanged(string value)
    {
        OnPropertyChanged(nameof(IsTabPlaylists));
        OnPropertyChanged(nameof(IsTabTracks));
        OnPropertyChanged(nameof(IsTabPlayer));
        OnPropertyChanged(nameof(IsTabTelegram));
    }

    partial void OnCurrentTrackChanged(TrackItem? value)
    {
        OnPropertyChanged(nameof(CurrentTitle));
        OnPropertyChanged(nameof(CurrentArtist));
    }

    partial void OnIsPlayingChanged(bool value) => OnPropertyChanged(nameof(PlayButtonText));
    partial void OnRepeatModeChanged(RepeatMode value) => OnPropertyChanged(nameof(RepeatLabel));
    partial void OnPositionSecondsChanged(double value) => OnPropertyChanged(nameof(ElapsedText));
    partial void OnDurationSecondsChanged(double value) => OnPropertyChanged(nameof(TotalText));

    partial void OnVolumePercentChanged(double value)
    {
        _player.SetVolume((float)(Math.Clamp(value, 0, 100) / 100.0));
        _settings.Volume = Math.Clamp(value / 100.0, 0, 1);
        SaveSettings();
    }

    partial void OnTelegramBotTokenChanged(string value)
    {
        _settings.TelegramBotToken = value?.Trim() ?? string.Empty;
        SaveSettings();
    }

    partial void OnTelegramChannelIdChanged(string value)
    {
        _settings.TelegramChannelId = value?.Trim() ?? string.Empty;
        SaveSettings();
    }

    partial void OnSelectedPlaylistChanged(PlaylistModel? value)
    {
        OnPropertyChanged(nameof(HasSelectedPlaylist));
        RefreshSelectedPlaylistTracks();
    }

    [RelayCommand]
    private void SelectTab(string tab) => ActiveTab = tab;

    [RelayCommand]
    private void PlayTrack(TrackItem? track)
    {
        if (track is null || !File.Exists(track.FilePath)) return;
        _activeQueue = Tracks.ToList();
        StartTrack(track);
        ActiveTab = "Player";
    }

    [RelayCommand]
    private void PlayPlaylistTrack(TrackItem? track)
    {
        if (track is null || !File.Exists(track.FilePath)) return;
        _activeQueue = SelectedPlaylistTracks.ToList();
        StartTrack(track);
        ActiveTab = "Player";
    }

    [RelayCommand]
    private void OpenPlaylist(PlaylistModel? playlist)
    {
        SelectedPlaylist = playlist;
    }

    [RelayCommand]
    private void PlaySelectedPlaylist()
    {
        if (SelectedPlaylistTracks.Count == 0) return;
        IsShuffle = false;
        _activeQueue = SelectedPlaylistTracks.ToList();
        StartTrack(SelectedPlaylistTracks[0]);
        ActiveTab = "Player";
    }

    private void StartTrack(TrackItem track)
    {
        CurrentTrack = track;
        _player.PlayFile(track.FilePath);
        DurationSeconds = Math.Max(0.1, _player.DurationSeconds);
        PositionSeconds = 0;
        IsPlaying = true;
    }

    [RelayCommand]
    private void TogglePlayPause()
    {
        if (CurrentTrack is null)
        {
            if (Tracks.Count > 0) PlayTrack(Tracks[0]);
            return;
        }
        if (IsPlaying)
        {
            _player.Pause();
            IsPlaying = false;
        }
        else
        {
            _player.Resume();
            IsPlaying = true;
        }
    }

    [RelayCommand]
    private void NextTrack() => AdvanceTrack(autoEnd: false);

    [RelayCommand]
    private void PreviousTrack()
    {
        if (CurrentTrack is null || _activeQueue.Count == 0) return;
        if (PositionSeconds > 3.5)
        {
            _player.SeekTo(0);
            PositionSeconds = 0;
            return;
        }
        int idx = _activeQueue.FindIndex(t => string.Equals(t.FilePath, CurrentTrack.FilePath, StringComparison.OrdinalIgnoreCase));
        int prev = idx <= 0 ? _activeQueue.Count - 1 : idx - 1;
        StartTrack(_activeQueue[prev]);
    }

    [RelayCommand]
    private void ToggleShuffle() => IsShuffle = !IsShuffle;

    [RelayCommand]
    private void CycleRepeat()
    {
        RepeatMode = RepeatMode switch
        {
            RepeatMode.Off => RepeatMode.All,
            RepeatMode.All => RepeatMode.One,
            _ => RepeatMode.Off
        };
    }

    public void SeekTo(double seconds)
    {
        _player.SeekTo(seconds);
        PositionSeconds = seconds;
    }

    private void AdvanceTrack(bool autoEnd)
    {
        if (_activeQueue.Count == 0)
            _activeQueue = Tracks.ToList();
        if (_activeQueue.Count == 0) return;

        if (autoEnd && RepeatMode == RepeatMode.One && CurrentTrack is not null)
        {
            StartTrack(CurrentTrack);
            return;
        }

        if (IsShuffle && _activeQueue.Count > 1)
        {
            var candidates = _activeQueue.Where(t => !ReferenceEquals(t, CurrentTrack)).ToList();
            StartTrack(candidates[_random.Next(candidates.Count)]);
            return;
        }

        int idx = CurrentTrack is not null
            ? _activeQueue.FindIndex(t => string.Equals(t.FilePath, CurrentTrack.FilePath, StringComparison.OrdinalIgnoreCase))
            : -1;
        int next = idx + 1;
        if (next >= _activeQueue.Count)
        {
            if (autoEnd && RepeatMode == RepeatMode.Off)
            {
                _player.Stop();
                IsPlaying = false;
                return;
            }
            next = 0;
        }
        StartTrack(_activeQueue[next]);
    }

    [RelayCommand]
    private async Task TestTelegramAsync()
    {
        if (IsSyncBusy) return;
        IsSyncBusy = true;
        TelegramStatusText = "Проверка подключения...";
        try
        {
            var res = await TelegramSyncService.TestConnectionAsync(TelegramBotToken, TelegramChannelId);
            TelegramStatusText = res.Message;
            if (res.Ok && !string.IsNullOrWhiteSpace(res.DetectedChannelId) && string.IsNullOrWhiteSpace(TelegramChannelId))
                TelegramChannelId = res.DetectedChannelId;
        }
        finally { IsSyncBusy = false; }
    }

    [RelayCommand]
    private async Task SyncTelegramAsync()
    {
        if (IsSyncBusy) return;
        IsSyncBusy = true;
        TelegramStatusText = "Синхронизация с Telegram...";
        try
        {
            var res = await TelegramSyncService.SyncFromChannelAsync(
                TelegramBotToken,
                TelegramChannelId,
                _settings.TelegramLastUpdateId,
                s => Dispatcher.UIThread.Post(() => TelegramStatusText = s));

            ScanCachedTracks();
            if (res.SyncedPlaylists is not null)
                ApplySyncedPlaylists(res.SyncedPlaylists);

            if (res.Ok && res.NewLastUpdateId > _settings.TelegramLastUpdateId)
            {
                _settings.TelegramLastUpdateId = res.NewLastUpdateId;
                SaveSettings();
            }

            TelegramStatusText = res.Message;
        }
        finally { IsSyncBusy = false; }
    }

    private void ScanCachedTracks()
    {
        AppPaths.EnsureCreated();
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".mp3", ".flac", ".wav", ".ogg", ".m4a", ".opus", ".aac" };

        Tracks.Clear();
        var files = Directory.EnumerateFiles(AppPaths.TelegramCacheDir)
            .Where(f => allowed.Contains(Path.GetExtension(f)))
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase);

        int i = 1;
        foreach (var file in files)
        {
            var item = new TrackItem
            {
                FilePath = file,
                DisplayIndex = i++,
                Title = Path.GetFileNameWithoutExtension(file),
                Artist = "Telegram"
            };
            try
            {
                using var tag = TagLib.File.Create(file);
                if (!string.IsNullOrWhiteSpace(tag.Tag.Title)) item.Title = tag.Tag.Title;
                if (tag.Tag.Performers.Length > 0 && !string.IsNullOrWhiteSpace(tag.Tag.Performers[0]))
                    item.Artist = tag.Tag.Performers[0];
                item.DurationSeconds = tag.Properties.Duration.TotalSeconds;
            }
            catch { }
            Tracks.Add(item);
        }

        RefreshSelectedPlaylistTracks();
    }

    private void ApplySyncedPlaylists(TelegramPlaylistBundle bundle)
    {
        var byFileName = Tracks
            .GroupBy(t => Path.GetFileName(t.FilePath), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().FilePath, StringComparer.OrdinalIgnoreCase);

        foreach (var entry in bundle.Playlists)
        {
            var existing = Playlists.FirstOrDefault(p => string.Equals(p.Name, entry.Name, StringComparison.OrdinalIgnoreCase));
            var paths = entry.TrackFileNames
                .Where(byFileName.ContainsKey)
                .Select(n => byFileName[n])
                .ToList();

            if (existing is null)
                Playlists.Add(new PlaylistModel { Name = entry.Name, TrackPaths = paths });
            else if (paths.Count > 0)
                existing.TrackPaths = paths;
        }

        SavePlaylists();
        if (SelectedPlaylist is null && Playlists.Count > 0)
            SelectedPlaylist = Playlists[0];
        RefreshSelectedPlaylistTracks();
    }

    private void RefreshSelectedPlaylistTracks()
    {
        SelectedPlaylistTracks.Clear();
        if (SelectedPlaylist is null) return;
        var map = Tracks.ToDictionary(t => t.FilePath, StringComparer.OrdinalIgnoreCase);
        int idx = 1;
        foreach (var p in SelectedPlaylist.TrackPaths)
        {
            if (map.TryGetValue(p, out var t))
            {
                t.DisplayIndex = idx++;
                SelectedPlaylistTracks.Add(t);
            }
        }
    }

    private void LoadState()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
                _settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppPaths.SettingsFile), _jsonOptions) ?? new();
        }
        catch { _settings = new(); }

        _telegramBotToken = _settings.TelegramBotToken ?? string.Empty;
        _telegramChannelId = _settings.TelegramChannelId ?? string.Empty;
        _volumePercent = Math.Clamp(_settings.Volume * 100.0, 0, 100);
        _player.SetVolume((float)_settings.Volume);

        try
        {
            if (File.Exists(AppPaths.PlaylistsFile))
            {
                var pls = JsonSerializer.Deserialize<List<PlaylistModel>>(File.ReadAllText(AppPaths.PlaylistsFile), _jsonOptions) ?? [];
                foreach (var pl in pls) Playlists.Add(pl);
                if (Playlists.Count > 0) SelectedPlaylist = Playlists[0];
            }
        }
        catch { }
    }

    private void SaveSettings()
    {
        try
        {
            AppPaths.EnsureCreated();
            File.WriteAllText(AppPaths.SettingsFile, JsonSerializer.Serialize(_settings, _jsonOptions));
        }
        catch { }
    }

    private void SavePlaylists()
    {
        try
        {
            AppPaths.EnsureCreated();
            File.WriteAllText(AppPaths.PlaylistsFile, JsonSerializer.Serialize(Playlists.ToList(), _jsonOptions));
        }
        catch { }
    }

    private static string FormatTime(double seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return ts.TotalHours >= 1 ? ts.ToString(@"h\:mm\:ss") : ts.ToString(@"m\:ss");
    }

    public void Dispose()
    {
        _timer.Stop();
        _player.Dispose();
    }
}
