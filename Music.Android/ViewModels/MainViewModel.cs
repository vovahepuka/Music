using System.Collections.ObjectModel;
using System.Text.Json;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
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
    private List<TrackItem> _allTracks = [];
    private List<TrackItem> _activeQueue = [];
    private PlaylistModel? _activePlaylist;
    private HashSet<string> _favoriteNames = new(StringComparer.OrdinalIgnoreCase);

    private static string FavoritesFile => Path.Combine(AppPaths.DataRoot, "favorites.json");

    public ObservableCollection<TrackItem> Tracks { get; } = [];
    public ObservableCollection<PlaylistModel> Playlists { get; } = [];
    public ObservableCollection<TrackItem> SelectedPlaylistTracks { get; } = [];

    // Navigation: "Tracks" | "Playlists" | "Player" | "Telegram"
    [ObservableProperty] private string _activeTab = "Tracks";
    public bool IsTabPlaylists => ActiveTab == "Playlists";
    public bool IsTabTracks => ActiveTab == "Tracks";
    public bool IsTabPlayer => ActiveTab == "Player";
    public bool IsTabTelegram => ActiveTab == "Telegram";
    public bool ShowMiniPlayer => CurrentTrack is not null && !IsTabPlayer;

    // Theme
    [ObservableProperty] private bool _isDarkTheme;

    // Library filtering
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private bool _showFavoritesOnly;
    [ObservableProperty] private string _newPlaylistName = string.Empty;

    // Playback state
    [ObservableProperty] private TrackItem? _currentTrack;
    [ObservableProperty] private Bitmap? _currentCoverBitmap;
    [ObservableProperty] private PlaylistModel? _selectedPlaylist;
    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private bool _isShuffle;
    [ObservableProperty] private RepeatMode _repeatMode = RepeatMode.All;
    [ObservableProperty] private double _positionSeconds;
    [ObservableProperty] private double _durationSeconds = 1;
    [ObservableProperty] private double _volumePercent = 85;
    [ObservableProperty] private bool _isSeeking;

    public bool HasCurrentTrack => CurrentTrack is not null;
    public bool HasCoverBitmap => CurrentCoverBitmap is not null;
    public string CurrentTitle => CurrentTrack?.Title ?? "Не выбрано";
    public string CurrentArtist => CurrentTrack?.Artist ?? "Выбери трек";
    public bool IsCurrentFavorite => CurrentTrack is not null && CurrentTrack.IsFavorite;
    public bool IsRepeatActive => RepeatMode != RepeatMode.Off;
    public string RepeatBadge => RepeatMode == RepeatMode.One ? "1" : string.Empty;
    public string ElapsedText => FormatTime(PositionSeconds);
    public string TotalText => FormatTime(DurationSeconds);
    public string TrackCountText => $"{Tracks.Count} треков";
    public bool HasSelectedPlaylist => SelectedPlaylist is not null;
    public string SelectedPlaylistStats => SelectedPlaylist is null
        ? string.Empty
        : $"{SelectedPlaylistTracks.Count} треков";

    // Audio DSP & Extra Controls (LUFS, Silence Trim, Speed, Sleep Timer, Lyrics)
    [ObservableProperty] private bool _autoLufsEnabled = true;
    [ObservableProperty] private bool _silenceTrimmingEnabled = true;
    [ObservableProperty] private double _playbackSpeed = 1.0;
    [ObservableProperty] private bool _showLyrics;
    [ObservableProperty] private string _lyricsStatusText = "Нажми «Текст», чтобы загрузить из LRCLIB";
    [ObservableProperty] private string _sleepTimerText = "Сон: выкл";
    public ObservableCollection<LyricLine> LyricLines { get; } = [];
    private DateTime? _sleepEndsUtc;
    private int _sleepMinutesIndex;
    private static readonly int[] SleepPresets = [0, 15, 30, 60];
    private static readonly double[] SpeedPresets = [0.75, 1.0, 1.25, 1.5, 2.0];
    private int _speedIndex = 1;
    public string SpeedText => $"{PlaybackSpeed:0.##}×";
    public string CurrentLufsBadge => CurrentTrack is null ? "-14.0 LUFS" : $"{CurrentTrack.IntegratedLufs:0.0} LUFS";

    // Telegram sync state
    [ObservableProperty] private string _telegramBotToken = string.Empty;
    [ObservableProperty] private string _telegramChannelId = string.Empty;
    [ObservableProperty] private string _telegramStatusText = "Введи токен бота от @BotFather и нажми «Проверить».";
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
            if (_sleepEndsUtc.HasValue)
            {
                var rem = _sleepEndsUtc.Value - DateTime.UtcNow;
                if (rem <= TimeSpan.Zero)
                {
                    _sleepEndsUtc = null;
                    _sleepMinutesIndex = 0;
                    SleepTimerText = "Сон: выкл";
                    _player.Pause();
                    IsPlaying = false;
                }
                else
                {
                    SleepTimerText = $"Сон: {(int)rem.TotalMinutes:00}:{rem.Seconds:00}";
                }
            }

            if (CurrentTrack is null || IsSeeking) return;
            IsPlaying = _player.IsPlaying;
            PositionSeconds = _player.CurrentSeconds;
            DurationSeconds = Math.Max(0.1, _player.DurationSeconds);

            // Auto-skip trailing silence if SilenceTrimmingEnabled and PC sent TrimEndSeconds
            if (SilenceTrimmingEnabled && IsPlaying && CurrentTrack.TrimEndSeconds > 5.0
                && PositionSeconds >= Math.Min(CurrentTrack.TrimEndSeconds, DurationSeconds) - 0.15)
            {
                AdvanceTrack(autoEnd: true);
                return;
            }

            // Update active lyric line (respecting per-track offset synced from PC!)
            if (ShowLyrics && LyricLines.Count > 0)
            {
                double effectivePos = PositionSeconds - CurrentTrack.LyricOffsetSeconds;
                int activeIdx = -1;
                for (int i = 0; i < LyricLines.Count; i++)
                {
                    if (LyricLines[i].TimeSeconds <= effectivePos) activeIdx = i;
                    else break;
                }
                for (int i = 0; i < LyricLines.Count; i++)
                    LyricLines[i].IsActive = i == activeIdx;
            }
        };
        _timer.Start();
    }

    partial void OnActiveTabChanged(string value)
    {
        OnPropertyChanged(nameof(IsTabPlaylists));
        OnPropertyChanged(nameof(IsTabTracks));
        OnPropertyChanged(nameof(IsTabPlayer));
        OnPropertyChanged(nameof(IsTabTelegram));
        OnPropertyChanged(nameof(ShowMiniPlayer));
    }

    partial void OnIsDarkThemeChanged(bool value)
    {
        _settings.Theme = value ? "Dark" : "Light";
        SaveSettings();
        if (Avalonia.Application.Current is not null)
            Avalonia.Application.Current.RequestedThemeVariant = value ? ThemeVariant.Dark : ThemeVariant.Light;
    }

    partial void OnSearchTextChanged(string value) => ApplyTrackFilter();
    partial void OnShowFavoritesOnlyChanged(bool value) => ApplyTrackFilter();

    partial void OnCurrentTrackChanged(TrackItem? value)
    {
        OnPropertyChanged(nameof(HasCurrentTrack));
        OnPropertyChanged(nameof(ShowMiniPlayer));
        OnPropertyChanged(nameof(CurrentTitle));
        OnPropertyChanged(nameof(CurrentArtist));
        OnPropertyChanged(nameof(IsCurrentFavorite));
        OnPropertyChanged(nameof(CurrentLufsBadge));
        LoadCoverBitmap(value?.CoverPath);
        if (ShowLyrics && value is not null)
            _ = FetchLyricsAsync();
    }

    partial void OnAutoLufsEnabledChanged(bool value)
    {
        _settings.AutoLufsEnabled = value;
        SaveSettings();
        _player.SetLufsGain(ComputeLufsGain(CurrentTrack));
    }

    partial void OnSilenceTrimmingEnabledChanged(bool value)
    {
        _settings.SilenceTrimmingEnabled = value;
        SaveSettings();
    }

    partial void OnPlaybackSpeedChanged(double value)
    {
        OnPropertyChanged(nameof(SpeedText));
        _player.SetSpeed((float)value);
    }

    private float ComputeLufsGain(TrackItem? track)
    {
        if (!AutoLufsEnabled || track is null) return 1.0f;
        double diffDb = Math.Clamp(-14.0 - track.IntegratedLufs, -12.0, 9.0);
        return (float)Math.Pow(10.0, diffDb / 20.0);
    }

    [RelayCommand]
    private void CycleSpeed()
    {
        _speedIndex = (_speedIndex + 1) % SpeedPresets.Length;
        PlaybackSpeed = SpeedPresets[_speedIndex];
    }

    [RelayCommand]
    private void CycleSleepTimer()
    {
        _sleepMinutesIndex = (_sleepMinutesIndex + 1) % SleepPresets.Length;
        int min = SleepPresets[_sleepMinutesIndex];
        if (min <= 0)
        {
            _sleepEndsUtc = null;
            SleepTimerText = "Сон: выкл";
        }
        else
        {
            _sleepEndsUtc = DateTime.UtcNow.AddMinutes(min);
            SleepTimerText = $"Сон: {min}:00";
        }
    }

    [RelayCommand]
    private async Task ToggleLyricsAsync()
    {
        ShowLyrics = !ShowLyrics;
        if (ShowLyrics && CurrentTrack is not null)
            await FetchLyricsAsync();
    }

    private async Task FetchLyricsAsync()
    {
        if (CurrentTrack is null) return;
        LyricLines.Clear();
        LyricsStatusText = "Поиск текста в LRCLIB...";
        string? local = LyricsService.FindSidecarLrcPath(CurrentTrack.FilePath);
        if (local is not null)
        {
            foreach (var l in LyricsService.ParseLrcFile(local))
                LyricLines.Add(l);
            LyricsStatusText = LyricLines.Count > 0 ? "Кэш .lrc" : "Текст не найден";
            return;
        }
        var (lines, source) = await LyricsService.FetchFromLrclibAsync(
            CurrentTrack.Artist, CurrentTrack.Title, CurrentTrack.DurationSeconds, CurrentTrack.FilePath);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            LyricLines.Clear();
            foreach (var l in lines) LyricLines.Add(l);
            LyricsStatusText = source;
        });
    }

    partial void OnCurrentCoverBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasCoverBitmap));
    partial void OnRepeatModeChanged(RepeatMode value)
    {
        OnPropertyChanged(nameof(IsRepeatActive));
        OnPropertyChanged(nameof(RepeatBadge));
    }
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
    private void ToggleTheme() => IsDarkTheme = !IsDarkTheme;

    [RelayCommand]
    private void ToggleFavoritesFilter() => ShowFavoritesOnly = !ShowFavoritesOnly;

    [RelayCommand]
    private void ToggleFavorite(TrackItem? track)
    {
        track ??= CurrentTrack;
        if (track is null) return;

        track.IsFavorite = !track.IsFavorite;
        string key = Path.GetFileName(track.FilePath);
        if (track.IsFavorite) _favoriteNames.Add(key);
        else _favoriteNames.Remove(key);

        SaveFavorites();
        OnPropertyChanged(nameof(IsCurrentFavorite));
        if (ShowFavoritesOnly) ApplyTrackFilter();
    }

    [RelayCommand]
    private void PlayTrack(TrackItem? track)
    {
        if (track is null || !File.Exists(track.FilePath)) return;
        _activePlaylist = null;
        _activeQueue = Tracks.ToList();
        StartTrack(track);
    }

    [RelayCommand]
    private void PlayPlaylistTrack(TrackItem? track)
    {
        if (track is null || !File.Exists(track.FilePath)) return;
        _activePlaylist = SelectedPlaylist;
        _activeQueue = SelectedPlaylistTracks.ToList();
        StartTrack(track);
    }

    [RelayCommand]
    private void OpenPlaylist(PlaylistModel? playlist) => SelectedPlaylist = playlist;

    [RelayCommand]
    private void PlaySelectedPlaylist()
    {
        if (SelectedPlaylistTracks.Count == 0) return;
        IsShuffle = false;
        _activePlaylist = SelectedPlaylist;
        _activeQueue = SelectedPlaylistTracks.ToList();
        StartTrack(SelectedPlaylistTracks[0]);
        ActiveTab = "Player";
    }

    [RelayCommand]
    private void CreatePlaylist()
    {
        string name = string.IsNullOrWhiteSpace(NewPlaylistName)
            ? $"Плейлист {Playlists.Count + 1}"
            : NewPlaylistName.Trim();

        var pl = new PlaylistModel { Name = name };
        Playlists.Add(pl);
        SelectedPlaylist = pl;
        NewPlaylistName = string.Empty;
        SavePlaylists();
    }

    [RelayCommand]
    private void DeleteSelectedPlaylist()
    {
        if (SelectedPlaylist is null) return;
        if (ReferenceEquals(SelectedPlaylist, _activePlaylist))
            _activePlaylist = null;
        Playlists.Remove(SelectedPlaylist);
        SelectedPlaylist = Playlists.FirstOrDefault();
        SavePlaylists();
    }

    [RelayCommand]
    private void MoveTrackUp(TrackItem? track) => MovePlaylistTrack(track, -1);

    [RelayCommand]
    private void MoveTrackDown(TrackItem? track) => MovePlaylistTrack(track, +1);

    private void MovePlaylistTrack(TrackItem? track, int delta)
    {
        if (track is null || SelectedPlaylist is null) return;
        int idx = SelectedPlaylist.TrackPaths.FindIndex(p => string.Equals(p, track.FilePath, StringComparison.OrdinalIgnoreCase));
        int target = idx + delta;
        if (idx < 0 || target < 0 || target >= SelectedPlaylist.TrackPaths.Count) return;

        (SelectedPlaylist.TrackPaths[idx], SelectedPlaylist.TrackPaths[target]) =
            (SelectedPlaylist.TrackPaths[target], SelectedPlaylist.TrackPaths[idx]);

        RefreshSelectedPlaylistTracks();
        SavePlaylists();
    }

    [RelayCommand]
    private void RemoveFromPlaylist(TrackItem? track)
    {
        if (track is null || SelectedPlaylist is null) return;
        SelectedPlaylist.TrackPaths.RemoveAll(p => string.Equals(p, track.FilePath, StringComparison.OrdinalIgnoreCase));
        RefreshSelectedPlaylistTracks();
        SavePlaylists();
    }

    [RelayCommand]
    private void AddCurrentToSelectedPlaylist()
    {
        if (CurrentTrack is null || SelectedPlaylist is null) return;
        if (!SelectedPlaylist.TrackPaths.Contains(CurrentTrack.FilePath, StringComparer.OrdinalIgnoreCase))
        {
            SelectedPlaylist.TrackPaths.Add(CurrentTrack.FilePath);
            RefreshSelectedPlaylistTracks();
            SavePlaylists();
        }
    }

    private void StartTrack(TrackItem track)
    {
        foreach (var t in _allTracks)
            t.IsCurrent = ReferenceEquals(t, track);

        CurrentTrack = track;
        double startSec = SilenceTrimmingEnabled && track.TrimStartSeconds > 0.05 ? track.TrimStartSeconds : 0;
        _player.PlayFile(track.FilePath, startSec, ComputeLufsGain(track));
        DurationSeconds = Math.Max(0.1, _player.DurationSeconds);
        PositionSeconds = startSec;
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
            // Apply PC-computed LUFS & silence trim metadata from library_catalog.json
            if (res.CatalogTracks is { Count: > 0 })
            {
                foreach (var t in _allTracks)
                {
                    string fn = Path.GetFileName(t.FilePath);
                    var cat = res.CatalogTracks.FirstOrDefault(c =>
                        string.Equals(c.FileName, fn, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(CleanDisplayTitle(c.Title), CleanDisplayTitle(t.Title), StringComparison.OrdinalIgnoreCase));
                    if (cat is not null)
                    {
                        t.IntegratedLufs = cat.IntegratedLufs;
                        t.TrimStartSeconds = cat.TrimStartSeconds;
                        t.TrimEndSeconds = cat.TrimEndSeconds;
                        t.LyricOffsetSeconds = cat.LyricOffsetSeconds;
                    }
                }
                OnPropertyChanged(nameof(CurrentLufsBadge));
                _player.SetLufsGain(ComputeLufsGain(CurrentTrack));
            }
            if (res.TrackCoversByFileName is { Count: > 0 })
            {
                foreach (var t in _allTracks)
                {
                    string fn = Path.GetFileName(t.FilePath);
                    if (res.TrackCoversByFileName.TryGetValue(fn, out var covPath) && File.Exists(covPath))
                        t.CoverPath = covPath;
                }
                if (CurrentTrack is not null)
                {
                    string curFn = Path.GetFileName(CurrentTrack.FilePath);
                    if (res.TrackCoversByFileName.TryGetValue(curFn, out var curCov) && File.Exists(curCov))
                    {
                        CurrentTrack.CoverPath = curCov;
                        LoadCoverBitmap(curCov);
                    }
                }
            }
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

    [RelayCommand]
    private async Task UploadPlaylistsToTelegramAsync()
    {
        if (IsSyncBusy) return;
        IsSyncBusy = true;
        TelegramStatusText = "Выгрузка плейлистов в Telegram...";
        try
        {
            var (_, msg) = await TelegramSyncService.UploadCatalogAndPinAsync(TelegramBotToken, TelegramChannelId, Playlists);
            TelegramStatusText = msg;
        }
        finally { IsSyncBusy = false; }
    }

    private void ScanCachedTracks()
    {
        AppPaths.EnsureCreated();
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".mp3", ".flac", ".wav", ".ogg", ".m4a", ".opus", ".aac" };

        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _allTracks = [];

        var files = Directory.EnumerateFiles(AppPaths.TelegramCacheDir)
            .Where(f => allowed.Contains(Path.GetExtension(f)))
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase);

        foreach (var file in files)
        {
            var item = new TrackItem
            {
                FilePath = file,
                Title = CleanDisplayTitle(Path.GetFileNameWithoutExtension(file)),
                Artist = "Неизвестный исполнитель",
                IsFavorite = _favoriteNames.Contains(Path.GetFileName(file))
            };

            try
            {
                using var tag = TagLib.File.Create(file);
                if (!string.IsNullOrWhiteSpace(tag.Tag.Title))
                    item.Title = CleanDisplayTitle(tag.Tag.Title);
                if (tag.Tag.Performers.Length > 0 && !string.IsNullOrWhiteSpace(tag.Tag.Performers[0]))
                    item.Artist = tag.Tag.Performers[0].Trim();
                item.DurationSeconds = tag.Properties.Duration.TotalSeconds;

                if (tag.Tag.Pictures.Length > 0)
                {
                    var pic = tag.Tag.Pictures[0];
                    if (pic.Data?.Data is { Length: > 0 } data)
                    {
                        string coverPath = Path.Combine(AppPaths.CoversDir, $"{Path.GetFileNameWithoutExtension(file)}.jpg");
                        if (!File.Exists(coverPath))
                            File.WriteAllBytes(coverPath, data);
                        item.CoverPath = coverPath;
                    }
                }
            }
            catch { }

            // Deduplicate identical Title+Artist files downloaded twice under slightly different names
            string dedupKey = $"{item.Artist}|{item.Title}";
            if (!seenKeys.Add(dedupKey))
                continue;

            _allTracks.Add(item);
        }

        ApplyTrackFilter();
        RefreshSelectedPlaylistTracks();
    }

    private void ApplyTrackFilter()
    {
        string q = SearchText?.Trim() ?? string.Empty;
        IEnumerable<TrackItem> list = _allTracks;

        if (ShowFavoritesOnly)
            list = list.Where(t => t.IsFavorite);
        if (!string.IsNullOrEmpty(q))
            list = list.Where(t =>
                t.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                t.Artist.Contains(q, StringComparison.OrdinalIgnoreCase));

        Tracks.Clear();
        int i = 1;
        foreach (var t in list)
        {
            t.DisplayIndex = i++;
            Tracks.Add(t);
        }
        OnPropertyChanged(nameof(TrackCountText));
    }

    private void ApplySyncedPlaylists(TelegramPlaylistBundle bundle)
    {
        var byFileName = _allTracks
            .GroupBy(t => Path.GetFileName(t.FilePath), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().FilePath, StringComparer.OrdinalIgnoreCase);

        // Also match by cleaned title if filenames differed slightly
        var byTitle = _allTracks
            .GroupBy(t => t.Title, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().FilePath, StringComparer.OrdinalIgnoreCase);

        foreach (var entry in bundle.Playlists)
        {
            string cleanName = CleanPlaylistName(entry.Name);
            var existing = Playlists.FirstOrDefault(p => string.Equals(p.Name, cleanName, StringComparison.OrdinalIgnoreCase));
            var paths = new List<string>();
            foreach (var rawName in entry.TrackFileNames)
            {
                if (byFileName.TryGetValue(rawName, out var exact))
                    paths.Add(exact);
                else if (byTitle.TryGetValue(CleanDisplayTitle(Path.GetFileNameWithoutExtension(rawName)), out var fuzzy))
                    paths.Add(fuzzy);
            }

            string? syncedCover = null;
            if (bundle.PlaylistCovers is not null && bundle.PlaylistCovers.TryGetValue(entry.Name, out var pc) && File.Exists(pc))
                syncedCover = pc;

            if (existing is null)
                Playlists.Add(new PlaylistModel { Name = cleanName, TrackPaths = paths, CustomCoverPath = syncedCover });
            else
            {
                if (paths.Count > 0)
                    existing.TrackPaths = paths;
                if (syncedCover is not null)
                    existing.CustomCoverPath = syncedCover;
            }
        }

        SavePlaylists();
        if (SelectedPlaylist is null && Playlists.Count > 0)
            SelectedPlaylist = Playlists[0];
        RefreshSelectedPlaylistTracks();
    }

    private void RefreshSelectedPlaylistTracks()
    {
        SelectedPlaylistTracks.Clear();
        if (SelectedPlaylist is null)
        {
            OnPropertyChanged(nameof(SelectedPlaylistStats));
            return;
        }

        var map = _allTracks.ToDictionary(t => t.FilePath, StringComparer.OrdinalIgnoreCase);
        int idx = 1;
        foreach (var p in SelectedPlaylist.TrackPaths)
        {
            if (map.TryGetValue(p, out var t))
            {
                t.DisplayIndex = idx++;
                SelectedPlaylistTracks.Add(t);
            }
        }

        if (_activePlaylist is not null && ReferenceEquals(SelectedPlaylist, _activePlaylist))
            _activeQueue = SelectedPlaylistTracks.ToList();

        OnPropertyChanged(nameof(SelectedPlaylistStats));
    }

    private void LoadCoverBitmap(string? path)
    {
        try
        {
            CurrentCoverBitmap?.Dispose();
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
                CurrentCoverBitmap = new Bitmap(path);
            else
                CurrentCoverBitmap = null;
        }
        catch
        {
            CurrentCoverBitmap = null;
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
        _isDarkTheme = string.Equals(_settings.Theme, "Dark", StringComparison.OrdinalIgnoreCase);
        if (Avalonia.Application.Current is not null)
            Avalonia.Application.Current.RequestedThemeVariant = _isDarkTheme ? ThemeVariant.Dark : ThemeVariant.Light;
        _player.SetVolume((float)_settings.Volume);

        try
        {
            if (File.Exists(FavoritesFile))
            {
                var list = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(FavoritesFile), _jsonOptions) ?? [];
                _favoriteNames = new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch { }

        try
        {
            if (File.Exists(AppPaths.PlaylistsFile))
            {
                var pls = JsonSerializer.Deserialize<List<PlaylistModel>>(File.ReadAllText(AppPaths.PlaylistsFile), _jsonOptions) ?? [];
                foreach (var pl in pls)
                {
                    pl.Name = CleanPlaylistName(pl.Name);
                    Playlists.Add(pl);
                }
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

    private void SaveFavorites()
    {
        try
        {
            AppPaths.EnsureCreated();
            File.WriteAllText(FavoritesFile, JsonSerializer.Serialize(_favoriteNames.ToList(), _jsonOptions));
        }
        catch { }
    }

    private static string CleanPlaylistName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "Плейлист";
        // Strip emoji/symbol glyphs that render as striped boxes in Inter on Android
        var chars = raw.Where(c => !char.IsSurrogate(c) && !char.IsSymbol(c) && c != '\uFE0F' && c != '\u26A1' && c != '\u2764').ToArray();
        string cleaned = new string(chars).Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? raw.Trim() : cleaned;
    }

    private static string CleanDisplayTitle(string raw)
    {
        string s = raw.Trim();
        foreach (var noise in new[] { "(TuneMir.com)", "[audiovk.com]", "(zvukoff.ru)", "(mp3party.net)" })
            s = s.Replace(noise, string.Empty, StringComparison.OrdinalIgnoreCase);
        return s.Trim();
    }

    private static string FormatTime(double seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return ts.TotalHours >= 1 ? ts.ToString(@"h\:mm\:ss") : ts.ToString(@"m\:ss");
    }

    public void Dispose()
    {
        _timer.Stop();
        CurrentCoverBitmap?.Dispose();
        _player.Dispose();
    }
}
