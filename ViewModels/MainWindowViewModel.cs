using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NordicAirPlayer.Models;
using NordicAirPlayer.Services;
using NordicAirPlayer.Services.Audio;
using System.Collections.ObjectModel;
using System.Globalization;

namespace NordicAirPlayer.ViewModels;

public sealed partial class EqBandViewModel : ObservableObject
{
    public int Index { get; }
    public string FrequencyLabel { get; }

    [ObservableProperty]
    private double _gainDb;

    public string GainFormatted => $"{(GainDb >= 0 ? "+" : "")}{GainDb.ToString("F1", CultureInfo.InvariantCulture)} dB";

    private readonly Action<int, float> _onChanged;

    public EqBandViewModel(int index, string label, float initialGain, Action<int, float> onChanged)
    {
        Index = index;
        FrequencyLabel = label;
        _gainDb = initialGain;
        _onChanged = onChanged;
    }

    partial void OnGainDbChanged(double value)
    {
        OnPropertyChanged(nameof(GainFormatted));
        _onChanged(Index, (float)value);
    }
}

public sealed record SortOptionItem(LibrarySortField Field, string Label)
{
    public override string ToString() => Label;
}

public sealed partial class TrackPickerRow : ObservableObject
{
    public TrackItem Track { get; }

    [ObservableProperty]
    private bool _isInPlaylist;

    public TrackPickerRow(TrackItem track, bool isInPlaylist)
    {
        Track = track;
        _isInPlaylist = isInPlaylist;
    }
}

public sealed partial class PlaylistSidebarItem : ObservableObject
{
    public PlaylistModel Playlist { get; }

    [ObservableProperty]
    private string? _coverPath;

    [ObservableProperty]
    private int _trackCount;

    public PlaylistSidebarItem(PlaylistModel playlist, string? coverPath, int trackCount)
    {
        Playlist = playlist;
        _coverPath = coverPath;
        _trackCount = trackCount;
    }
}

public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private readonly PersistenceService _persistence = new();
    private readonly MetadataAndCoverService _metadataService = new();
    private readonly FolderWatchService _folderWatch = new();
    private readonly AudioAnalysisService _analysis = new();
    private readonly AudioPlayerService _player = new();
    private readonly Random _random = new();
    private readonly CancellationTokenSource _cts = new();

    public LocalizationService Loc => LocalizationService.Instance;
    public FftProcessor Fft => _player.Fft;

    public AppSettings Settings { get; }
    public ObservableCollection<TrackItem> AllTracks { get; } = [];
    public ObservableCollection<TrackItem> FilteredTracks { get; } = [];
    public ObservableCollection<AlbumGroup> Albums { get; } = [];
    public ObservableCollection<TrackItem> SelectedAlbumTracks { get; } = [];
    public ObservableCollection<PlaylistModel> Playlists { get; } = [];
    public ObservableCollection<PlaylistSidebarItem> PlaylistItems { get; } = [];
    public ObservableCollection<TrackItem> SelectedPlaylistTracks { get; } = [];
    public ObservableCollection<TrackItem> RecentlyAddedTracks { get; } = [];
    public ObservableCollection<HistoryEntry> HistoryEntries { get; } = [];
    public ObservableCollection<string> WatchedFolders { get; } = [];
    public ObservableCollection<EqBandViewModel> EqBands { get; } = [];
    public ObservableCollection<TrackItem> LufsChartTracks { get; } = [];
    public ObservableCollection<SortOptionItem> LocalizedSortOptions { get; } = [];
    public ObservableCollection<TrackPickerRow> TrackPickerCandidates { get; } = [];
    public ObservableCollection<LyricLine> LyricLines { get; } = [];
    public ObservableCollection<TrackItem> UpNextQueue { get; } = [];

    private List<TrackItem> _activeQueue = [];
    private int _lastActiveLyricIndex = -1;
    public event Action<int>? ActiveLyricIndexChanged;
    private PlaylistModel? _activePlaylist;
    private readonly List<TrackItem> _shuffleHistory = [];
    private bool _suppressEqPresetSwitch;
    private bool _suppressSortSync;
    private bool _isSeekingFromUi;
    private DateTime _seekGraceUntilUtc = DateTime.MinValue;
    private CancellationTokenSource? _toastCts;

    // Navigation & Filtering
    [ObservableProperty] private string _activeNav = "Albums";
    [ObservableProperty] private string _activeFilter = "All";
    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private AlbumGroup? _selectedAlbum;
    [ObservableProperty] private PlaylistModel? _selectedPlaylist;
    [ObservableProperty] private PlaylistSidebarItem? _selectedPlaylistItem;
    [ObservableProperty] private string _newPlaylistName = string.Empty;
    [ObservableProperty] private string _renamePlaylistText = string.Empty;
    [ObservableProperty] private bool _isRenamingPlaylist;

    // Track Picker Modal & Drag/Drop & Toast
    [ObservableProperty] private bool _isTrackPickerOpen;
    [ObservableProperty] private string _trackPickerSearch = string.Empty;
    [ObservableProperty] private bool _isDragOver;
    [ObservableProperty] private string _toastMessage = string.Empty;
    [ObservableProperty] private bool _isToastVisible;

    // Sorting
    [ObservableProperty] private LibrarySortField _sortField = LibrarySortField.DateAdded;
    [ObservableProperty] private SortOptionItem? _selectedSortOption;
    [ObservableProperty] private bool _sortDescending = true;

    // Transport State
    [ObservableProperty] private TrackItem? _currentTrack;
    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private double _positionSeconds;
    [ObservableProperty] private double _durationSeconds = 1;
    [ObservableProperty] private double _volumePercent = 72;
    [ObservableProperty] private bool _isMuted;
    [ObservableProperty] private RepeatMode _repeatMode = RepeatMode.All;
    [ObservableProperty] private bool _isShuffle;

    // DSP & Analysis State
    [ObservableProperty] private bool _silenceTrimmingEnabled = true;
    [ObservableProperty] private double _silenceThresholdDb = -42.0;
    [ObservableProperty] private bool _autoLufsEnabled = true;
    [ObservableProperty] private bool _microCrossfadeEnabled = true;
    [ObservableProperty] private string _activeEqPreset = "Flat";
    [ObservableProperty] private string _activeRoomProfile = "Flat Room";
    [ObservableProperty] private string _activeHeadphoneProfile = "None";
    [ObservableProperty] private double _crossfadeDurationSeconds = 0.25;
    [ObservableProperty] private VisualizerMode _visualizerMode = VisualizerMode.SpectrumBars;
    [ObservableProperty] private bool _showLyricsPanel;
    [ObservableProperty] private bool _showFullscreenLyrics;
    [ObservableProperty] private double _lyricOffsetSeconds;
    public string LyricOffsetText => LyricOffsetSeconds >= 0 ? $"+{LyricOffsetSeconds:0.0} с" : $"{LyricOffsetSeconds:0.0} с";
    [ObservableProperty] private bool _hasLyrics;
    [ObservableProperty] private string _lyricsStatusText = "Нет .lrc файла рядом с треком";

    // Sleep Timer
    private Timer? _sleepTimer;
    private DateTime? _sleepTimerEndsUtc;
    [ObservableProperty] private string _sleepTimerStatusText = "Выкл";
    [ObservableProperty] private bool _isSleepTimerActive;

    // GitHub Release Update Checker
    public string CurrentAppVersion => UpdateCheckService.CurrentVersion;
    [ObservableProperty] private string _updateStatusText = $"Установлена версия {UpdateCheckService.CurrentVersion}";
    [ObservableProperty] private bool _isCheckingUpdate;
    [ObservableProperty] private bool _hasUpdateAvailable;
    [ObservableProperty] private string _latestReleaseUrl = UpdateCheckService.ReleasesPageUrl;

    [RelayCommand]
    private async Task CheckForUpdatesAsync()
    {
        if (IsCheckingUpdate) return;
        IsCheckingUpdate = true;
        UpdateStatusText = IsRussian ? "Проверка обновлений на GitHub..." : "Checking GitHub releases...";
        try
        {
            var res = await UpdateCheckService.CheckLatestAsync();
            HasUpdateAvailable = res.HasUpdate;
            LatestReleaseUrl = res.ReleaseUrl;
            UpdateStatusText = res.Message;
            ShowToast(res.Message);
        }
        finally
        {
            IsCheckingUpdate = false;
        }
    }

    [RelayCommand]
    private void OpenLatestReleasePage()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = string.IsNullOrWhiteSpace(LatestReleaseUrl) ? UpdateCheckService.ReleasesPageUrl : LatestReleaseUrl,
                UseShellExecute = true
            });
        }
        catch { }
    }

    // Fullscreen Player Tab & Batch Cover Fetch
    [ObservableProperty] private bool _isFullscreenQueueTab;
    public bool IsFullscreenLyricsTab => !IsFullscreenQueueTab;
    partial void OnIsFullscreenQueueTabChanged(bool value) => OnPropertyChanged(nameof(IsFullscreenLyricsTab));
    [ObservableProperty] private bool _isFetchingAllCovers;

    [RelayCommand]
    private void SetFullscreenTab(string tab)
    {
        IsFullscreenQueueTab = string.Equals(tab, "Queue", StringComparison.OrdinalIgnoreCase);
        if (IsFullscreenQueueTab)
            RefreshUpNextQueue();
    }

    // Tag Editor Modal
    [ObservableProperty] private bool _isTagEditorOpen;
    [ObservableProperty] private string _editTagTitle = string.Empty;
    [ObservableProperty] private string _editTagArtist = string.Empty;
    [ObservableProperty] private string _editTagAlbum = string.Empty;
    private TrackItem? _editingTagTrack;

    public IReadOnlyList<EqPreset> HeadphoneProfiles => EqPreset.HeadphoneProfiles;

    // Appearance & Language
    [ObservableProperty] private bool _isDarkTheme;
    [ObservableProperty] private bool _isRussian = true;

    // Telegram Bot API Sync
    [ObservableProperty] private string _telegramBotToken = string.Empty;
    [ObservableProperty] private string _telegramChannelId = string.Empty;
    [ObservableProperty] private bool _telegramAutoSyncOnStartup;
    [ObservableProperty] private string _telegramStatusText = "Не настроено. Введи токен бота от @BotFather и ID канала.";
    [ObservableProperty] private bool _isTelegramSyncBusy;

    // Telegram MTProto (WTelegramClient) Full Sync
    private readonly TelegramMtprotoService _mtproto = new();
    public ObservableCollection<MtprotoChannelItem> MtprotoChannels { get; } = [];
    [ObservableProperty] private string _mtprotoApiId = string.Empty;
    [ObservableProperty] private string _mtprotoApiHash = string.Empty;
    [ObservableProperty] private string _mtprotoPhone = string.Empty;
    [ObservableProperty] private string _mtprotoVerificationInput = string.Empty;
    [ObservableProperty] private bool _mtprotoNeedsVerification;
    [ObservableProperty] private string _mtprotoVerificationPrompt = "Код из Telegram";
    [ObservableProperty] private bool _mtprotoIsLoggedIn;
    [ObservableProperty] private MtprotoChannelItem? _selectedMtprotoChannel;
    [ObservableProperty] private string _mtprotoStatusText = "Введи api_id, api_hash (с my.telegram.org) и номер телефона для полной синхронизации всей истории.";
    [ObservableProperty] private bool _isMtprotoBusy;

    // Computed Helpers
    public bool IsNavListenNow => ActiveNav == "ListenNow";
    public bool IsNavLibrary => ActiveNav == "Library";
    public bool IsNavAlbums => ActiveNav == "Albums";
    public bool IsNavPlaylists => ActiveNav == "Playlists";
    public bool IsNavAudioLab => ActiveNav == "AudioLab";
    public bool IsNavSettings => ActiveNav == "Settings";

    public bool HasDemoTracks => AllTracks.Any(t => t.FilePath.Contains("SampleMusic", StringComparison.OrdinalIgnoreCase));
    public bool HasSelectedPlaylist => SelectedPlaylist is not null;
    public bool IsSelectedPlaylistEmpty => SelectedPlaylist is not null && SelectedPlaylistTracks.Count == 0;

    public string? SelectedPlaylistCoverPath =>
        !string.IsNullOrWhiteSpace(SelectedPlaylist?.CustomCoverPath) && File.Exists(SelectedPlaylist.CustomCoverPath)
            ? SelectedPlaylist.CustomCoverPath
            : SelectedPlaylistTracks.FirstOrDefault(t => !string.IsNullOrEmpty(t.CoverPath))?.CoverPath
              ?? AllTracks.FirstOrDefault()?.CoverPath;

    public string SelectedPlaylistStatsText
    {
        get
        {
            if (SelectedPlaylist is null) return string.Empty;
            int count = SelectedPlaylistTracks.Count;
            double totalSec = SelectedPlaylistTracks.Sum(t => t.DurationSeconds);
            string avgLufs = count > 0
                ? $"{SelectedPlaylistTracks.Average(t => t.IntegratedLufs).ToString("F1", CultureInfo.InvariantCulture)} LUFS"
                : "-14.0 LUFS";
            return $"{count} {Loc["TracksCountSuffix"]} • {TrackItem.FormatTime(totalSec)} • {avgLufs}";
        }
    }

    public string ElapsedTimeText => TrackItem.FormatTime(PositionSeconds);
    public string TotalTimeText => TrackItem.FormatTime(DurationSeconds);
    public double CurrentProgressRatio => DurationSeconds > 0 ? Math.Clamp(PositionSeconds / DurationSeconds, 0, 1) : 0;

    public string AverageLufsText
    {
        get
        {
            var src = LufsChartTracks.Count > 0 ? LufsChartTracks : AllTracks;
            if (src.Count == 0) return "-14.0 LUFS";
            return $"{src.Average(t => t.IntegratedLufs).ToString("F1", CultureInfo.InvariantCulture)} LUFS";
        }
    }

    public string CurrentTrimmedSummary => CurrentTrack is null
        ? "0.0 s"
        : $"-{CurrentTrack.TrimmedSilenceSeconds.ToString("F1", CultureInfo.InvariantCulture)} s";

    public string RepeatLabel => RepeatMode switch
    {
        RepeatMode.One => "1",
        RepeatMode.All => "∞",
        _ => ""
    };

    public string SortDirectionIcon => SortDescending ? "↓" : "↑";
    public string LanguageBadge => IsRussian ? "RU" : "EN";

    public MainWindowViewModel()
    {
        Settings = _persistence.LoadSettings();
        _volumePercent = Math.Clamp(Settings.Volume * 100.0, 0, 100);
        _isMuted = Settings.IsMuted;
        _repeatMode = Settings.RepeatMode;
        _isShuffle = Settings.IsShuffle;
        _silenceTrimmingEnabled = Settings.SilenceTrimmingEnabled;
        _silenceThresholdDb = Settings.SilenceThresholdDb;
        _autoLufsEnabled = Settings.AutoLufsEnabled;
        _microCrossfadeEnabled = Settings.MicroCrossfadeEnabled;
        _crossfadeDurationSeconds = Math.Clamp(Settings.CrossfadeDurationSeconds, 0.05, 12.0);
        _lyricOffsetSeconds = Settings.LyricOffsetSeconds;
        _activeEqPreset = Settings.ActiveEqPreset;
        _activeRoomProfile = string.IsNullOrWhiteSpace(Settings.ActiveRoomProfile) ? "Flat Room" : Settings.ActiveRoomProfile;
        _activeHeadphoneProfile = string.IsNullOrWhiteSpace(Settings.ActiveHeadphoneProfile) ? "None" : Settings.ActiveHeadphoneProfile;
        _visualizerMode = Settings.VisualizerMode;
        _sortField = Settings.SortField;
        _sortDescending = Settings.SortDescending;
        _isDarkTheme = string.Equals(Settings.Theme, "Dark", StringComparison.OrdinalIgnoreCase);
        _isRussian = !string.Equals(Settings.Language, "EN", StringComparison.OrdinalIgnoreCase);
        _telegramBotToken = Settings.TelegramBotToken ?? string.Empty;
        _telegramChannelId = Settings.TelegramChannelId ?? string.Empty;
        _telegramAutoSyncOnStartup = Settings.TelegramAutoSyncOnStartup;
        if (!string.IsNullOrWhiteSpace(_telegramBotToken) && !string.IsNullOrWhiteSpace(_telegramChannelId))
            _telegramStatusText = $"Канал: {_telegramChannelId} (готово к синхронизации)";
        _mtprotoApiId = Settings.MtprotoApiId ?? string.Empty;
        _mtprotoApiHash = Settings.MtprotoApiHash ?? string.Empty;
        _mtprotoPhone = Settings.MtprotoPhone ?? string.Empty;

        Loc.SetLanguage(Settings.Language);
        ThemePaletteService.ApplyTheme(Settings.Theme);
        _player.UpdateSettings(Settings);

        for (int i = 0; i < 10; i++)
        {
            float g = i < Settings.EqGains.Length ? Settings.EqGains[i] : 0f;
            EqBands.Add(new EqBandViewModel(i, EqPreset.FrequencyLabels[i], g, OnEqBandChanged));
        }

        RebuildLocalizedSortOptions();
        LoadInitialData();
        DeduplicateLibraryAndPlaylists();

        _player.PositionUpdated += OnPlayerPositionUpdated;
        _player.PlayStateChanged += OnPlayerStateChanged;
        _player.TrackEnded += OnPlayerTrackEnded;
        _folderWatch.FilesDetected += OnWatchedFilesDetected;

        if (_telegramAutoSyncOnStartup && !string.IsNullOrWhiteSpace(_telegramBotToken) && !string.IsNullOrWhiteSpace(_telegramChannelId))
            _ = SyncTelegramFromChannelAsync();

        if (!string.IsNullOrWhiteSpace(_mtprotoApiId) && !string.IsNullOrWhiteSpace(_mtprotoApiHash) && File.Exists(AppPaths.TelegramSessionFile))
            _ = RestoreMtprotoSessionAsync();
    }

    private void RebuildLocalizedSortOptions()
    {
        _suppressSortSync = true;
        LocalizedSortOptions.Clear();
        LocalizedSortOptions.Add(new SortOptionItem(LibrarySortField.DateAdded, Loc["SortDateAdded"]));
        LocalizedSortOptions.Add(new SortOptionItem(LibrarySortField.Title, Loc["SortTitle"]));
        LocalizedSortOptions.Add(new SortOptionItem(LibrarySortField.Artist, Loc["SortArtist"]));
        LocalizedSortOptions.Add(new SortOptionItem(LibrarySortField.Album, Loc["SortAlbum"]));
        LocalizedSortOptions.Add(new SortOptionItem(LibrarySortField.Duration, Loc["SortDuration"]));
        LocalizedSortOptions.Add(new SortOptionItem(LibrarySortField.Loudness, Loc["SortLoudness"]));
        SelectedSortOption = LocalizedSortOptions.FirstOrDefault(o => o.Field == SortField) ?? LocalizedSortOptions[0];
        _suppressSortSync = false;
    }

    private void LoadInitialData()
    {
        var loadedTracks = _persistence.LoadLibrary();
        var loadedPlaylists = _persistence.LoadPlaylists();
        var loadedHistory = _persistence.LoadHistory();

        DemoLibrarySeeder.SeedIfEmpty(loadedTracks, loadedPlaylists);

        foreach (var t in loadedTracks)
        {
            if (!File.Exists(t.FilePath))
                continue;
            if (string.IsNullOrWhiteSpace(t.CoverPath) || !File.Exists(t.CoverPath))
                t.CoverPath = MetadataAndCoverService.EnsureCoverImage(t.FilePath, t.Album, t.Artist, null);
            AllTracks.Add(t);
        }

        foreach (var p in loadedPlaylists)
            Playlists.Add(p);

        foreach (var h in loadedHistory.OrderByDescending(x => x.PlayedAt).Take(100))
            HistoryEntries.Add(h);

        foreach (var folder in Settings.WatchedFolders.Where(Directory.Exists))
            WatchedFolders.Add(folder);

        if (Playlists.Count > 0)
            SelectedPlaylist = Playlists[0];

        RebuildViews();

        if (!string.IsNullOrWhiteSpace(Settings.LastTrackPath))
            CurrentTrack = AllTracks.FirstOrDefault(t => string.Equals(t.FilePath, Settings.LastTrackPath, StringComparison.OrdinalIgnoreCase));

        CurrentTrack ??= AllTracks.FirstOrDefault();
        if (CurrentTrack is not null)
        {
            DurationSeconds = CurrentTrack.DurationSeconds;
            _lyricOffsetSeconds = CurrentTrack.LyricOffsetSeconds;
            OnPropertyChanged(nameof(LyricOffsetSeconds));
            OnPropertyChanged(nameof(LyricOffsetText));
            LoadLyricsForTrack(CurrentTrack);
            CurrentTrack.IsCurrent = true;
        }

        _persistence.SaveLibrary(AllTracks);
        _persistence.SavePlaylists(Playlists);

        _folderWatch.UpdateWatchedFolders(WatchedFolders);
        _ = StartupBackgroundTasksAsync();
    }

    private async Task StartupBackgroundTasksAsync()
    {
        if (WatchedFolders.Count > 0)
        {
            var found = await Task.Run(() => FolderWatchService.ScanFolders(WatchedFolders), _cts.Token);
            if (found.Count > 0)
                await Dispatcher.UIThread.InvokeAsync(() => ImportFilePathsAsync(found));
        }

        var unanalyzed = AllTracks.Where(t => !t.IsAnalyzed || t.WaveformPeaks.Length == 0).ToList();
        await AnalyzeTracksAsync(unanalyzed);
    }

    private async Task AnalyzeTracksAsync(IReadOnlyList<TrackItem> tracks)
    {
        if (tracks.Count == 0)
            return;

        foreach (var track in tracks)
        {
            if (_cts.IsCancellationRequested)
                break;

            try
            {
                var res = await _analysis.AnalyzeTrackAsync(track.FilePath, SilenceThresholdDb, _cts.Token);
                if (res is null)
                    continue;

                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    track.IntegratedLufs = res.IntegratedLufs;
                    track.TrimStartSeconds = res.TrimStartSeconds;
                    track.TrimEndSeconds = res.TrimEndSeconds;
                    if (track.DurationSeconds <= 0)
                        track.DurationSeconds = res.DurationSeconds;
                    track.WaveformPeaks = res.WaveformPeaks;
                    track.EstimatedBpm = res.EstimatedBpm;
                    track.EnergyScore = res.EnergyScore;
                    track.IsAnalyzed = true;

                    if (ReferenceEquals(track, CurrentTrack))
                    {
                        DurationSeconds = track.DurationSeconds;
                        OnPropertyChanged(nameof(CurrentTrimmedSummary));
                    }
                    OnPropertyChanged(nameof(AverageLufsText));
                    OnPropertyChanged(nameof(SelectedPlaylistStatsText));
                });
            }
            catch
            {
                // Skip corrupt or unsupported files gracefully.
            }
        }

        _persistence.ScheduleSaveLibrary(AllTracks);
    }

    // Navigation & Filtering
    partial void OnActiveNavChanged(string value)
    {
        OnPropertyChanged(nameof(IsNavListenNow));
        OnPropertyChanged(nameof(IsNavLibrary));
        OnPropertyChanged(nameof(IsNavAlbums));
        OnPropertyChanged(nameof(IsNavPlaylists));
        OnPropertyChanged(nameof(IsNavAudioLab));
        OnPropertyChanged(nameof(IsNavSettings));

        if (value == "Library")
        {
            for (int i = 0; i < FilteredTracks.Count; i++)
                FilteredTracks[i].DisplayIndex = i + 1;
        }
        else if (value == "Playlists")
        {
            RefreshSelectedPlaylistTracks();
        }
        else if (value == "Albums" && SelectedAlbum is not null)
        {
            int idx = 1;
            foreach (var t in SelectedAlbumTracks)
                t.DisplayIndex = idx++;
        }

        RefreshLufsChart();
    }

    partial void OnActiveFilterChanged(string value) => RebuildViews();
    partial void OnSearchQueryChanged(string value) => RebuildViews();
    partial void OnTrackPickerSearchChanged(string value) => RefreshTrackPickerCandidates();

    partial void OnSelectedSortOptionChanged(SortOptionItem? value)
    {
        if (_suppressSortSync || value is null) return;
        SortField = value.Field;
    }

    partial void OnSortFieldChanged(LibrarySortField value)
    {
        Settings.SortField = value;
        _persistence.ScheduleSaveSettings(Settings);
        RebuildViews();
    }

    partial void OnSortDescendingChanged(bool value)
    {
        OnPropertyChanged(nameof(SortDirectionIcon));
        Settings.SortDescending = value;
        _persistence.ScheduleSaveSettings(Settings);
        RebuildViews();
    }

    partial void OnSelectedAlbumChanged(AlbumGroup? value)
    {
        foreach (var a in Albums)
            a.IsSelected = ReferenceEquals(a, value);

        SelectedAlbumTracks.Clear();
        if (value is not null)
        {
            int idx = 1;
            foreach (var t in value.Tracks.OrderBy(x => x.TrackNumber == 0 ? int.MaxValue : x.TrackNumber).ThenBy(x => x.Title))
            {
                t.DisplayIndex = idx++;
                SelectedAlbumTracks.Add(t);
            }
        }
        RefreshLufsChart();
    }

    partial void OnSelectedPlaylistItemChanged(PlaylistSidebarItem? value)
    {
        if (value is not null && !ReferenceEquals(SelectedPlaylist, value.Playlist))
            SelectedPlaylist = value.Playlist;
    }

    partial void OnSelectedPlaylistChanged(PlaylistModel? value)
    {
        IsRenamingPlaylist = false;
        SelectedPlaylistItem = PlaylistItems.FirstOrDefault(p => ReferenceEquals(p.Playlist, value));
        RefreshSelectedPlaylistTracks();
        if (value is not null)
            RenamePlaylistText = value.Name;
        OnPropertyChanged(nameof(HasSelectedPlaylist));
        RefreshLufsChart();
    }

    private void RebuildViews()
    {
        string q = SearchQuery.Trim();
        var baseTracks = AllTracks.AsEnumerable();

        if (ActiveFilter == "Favorites")
            baseTracks = baseTracks.Where(t => t.IsFavorite);
        else if (ActiveFilter == "Recent")
            baseTracks = baseTracks.OrderByDescending(t => t.DateAdded).Take(20);

        if (!string.IsNullOrEmpty(q))
        {
            baseTracks = baseTracks.Where(t =>
                t.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                t.Artist.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                t.Album.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        IOrderedEnumerable<TrackItem> sorted = SortField switch
        {
            LibrarySortField.Title => SortDescending ? baseTracks.OrderByDescending(t => t.Title) : baseTracks.OrderBy(t => t.Title),
            LibrarySortField.Artist => SortDescending ? baseTracks.OrderByDescending(t => t.Artist) : baseTracks.OrderBy(t => t.Artist),
            LibrarySortField.Album => SortDescending ? baseTracks.OrderByDescending(t => t.Album) : baseTracks.OrderBy(t => t.Album),
            LibrarySortField.Duration => SortDescending ? baseTracks.OrderByDescending(t => t.DurationSeconds) : baseTracks.OrderBy(t => t.DurationSeconds),
            LibrarySortField.Loudness => SortDescending ? baseTracks.OrderByDescending(t => t.IntegratedLufs) : baseTracks.OrderBy(t => t.IntegratedLufs),
            _ => SortDescending ? baseTracks.OrderByDescending(t => t.DateAdded) : baseTracks.OrderBy(t => t.DateAdded)
        };

        var filteredList = sorted.ToList();
        FilteredTracks.Clear();
        for (int i = 0; i < filteredList.Count; i++)
        {
            filteredList[i].DisplayIndex = i + 1;
            FilteredTracks.Add(filteredList[i]);
        }

        RecentlyAddedTracks.Clear();
        foreach (var t in AllTracks.OrderByDescending(t => t.DateAdded).Take(12))
            RecentlyAddedTracks.Add(t);

        string? prevAlbum = SelectedAlbum?.AlbumTitle;
        Albums.Clear();
        var grouped = filteredList
            .GroupBy(t => string.IsNullOrWhiteSpace(t.Album) ? "Singles" : t.Album,
                     (albumName, grp) =>
                     {
                         var list = grp.OrderBy(x => x.TrackNumber == 0 ? int.MaxValue : x.TrackNumber).ToList();
                         var ag = new AlbumGroup
                         {
                             AlbumTitle = albumName,
                             Artist = list[0].Artist,
                             CoverPath = list.FirstOrDefault(x => !string.IsNullOrEmpty(x.CoverPath))?.CoverPath,
                             LatestDateAdded = list.Max(x => x.DateAdded),
                             HasFavorites = list.Any(x => x.IsFavorite)
                         };
                         foreach (var tr in list) ag.Tracks.Add(tr);
                         return ag;
                     })
            .OrderByDescending(a => a.LatestDateAdded);

        foreach (var ag in grouped)
            Albums.Add(ag);

        SelectedAlbum = Albums.FirstOrDefault(a => a.AlbumTitle == prevAlbum) ?? Albums.FirstOrDefault();
        RefreshPlaylistSidebar();
        RefreshSelectedPlaylistTracks();
        RefreshLufsChart();
        OnPropertyChanged(nameof(HasDemoTracks));
    }

    private void RefreshPlaylistSidebar()
    {
        var lookup = AllTracks.ToDictionary(t => t.FilePath, StringComparer.OrdinalIgnoreCase);
        PlaylistItems.Clear();
        foreach (var pl in Playlists)
        {
            string? cover = null;
            int count = 0;
            foreach (var p in pl.TrackPaths)
            {
                if (lookup.TryGetValue(p, out var tr))
                {
                    count++;
                    cover ??= tr.CoverPath;
                }
            }
            string? customCover = !string.IsNullOrWhiteSpace(pl.CustomCoverPath) && File.Exists(pl.CustomCoverPath)
                ? pl.CustomCoverPath
                : null;
            PlaylistItems.Add(new PlaylistSidebarItem(pl, customCover ?? cover ?? AllTracks.FirstOrDefault()?.CoverPath, count));
        }
        SelectedPlaylistItem = PlaylistItems.FirstOrDefault(i => ReferenceEquals(i.Playlist, SelectedPlaylist));
    }

    private void RefreshSelectedPlaylistTracks()
    {
        SelectedPlaylistTracks.Clear();
        if (SelectedPlaylist is not null)
        {
            var lookup = AllTracks
                .GroupBy(t => t.FilePath, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            int idx = 1;
            foreach (var path in SelectedPlaylist.TrackPaths)
            {
                if (lookup.TryGetValue(path, out var track))
                {
                    track.DisplayIndex = idx++;
                    SelectedPlaylistTracks.Add(track);
                }
            }
        }

        if (_activePlaylist is not null && ReferenceEquals(SelectedPlaylist, _activePlaylist))
            _activeQueue = SelectedPlaylistTracks.ToList();

        RefreshUpNextQueue();
        OnPropertyChanged(nameof(IsSelectedPlaylistEmpty));
        OnPropertyChanged(nameof(SelectedPlaylistCoverPath));
        OnPropertyChanged(nameof(SelectedPlaylistStatsText));
        if (IsTrackPickerOpen)
            RefreshTrackPickerCandidates();
    }

    private void RefreshLufsChart()
    {
        LufsChartTracks.Clear();
        IEnumerable<TrackItem> source = ActiveNav switch
        {
            "Playlists" when SelectedPlaylistTracks.Count > 0 => SelectedPlaylistTracks,
            _ => FilteredTracks.Count > 0 ? FilteredTracks : AllTracks
        };

        foreach (var t in source.Take(20))
            LufsChartTracks.Add(t);

        OnPropertyChanged(nameof(AverageLufsText));
    }

    public void ShowToast(string message)
    {
        _toastCts?.Cancel();
        _toastCts = new CancellationTokenSource();
        var token = _toastCts.Token;

        ToastMessage = message;
        IsToastVisible = true;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(2600, token);
                await Dispatcher.UIThread.InvokeAsync(() => IsToastVisible = false);
            }
            catch (TaskCanceledException) { }
        }, token);
    }

    // Commands
    [RelayCommand]
    private void Navigate(string tab) => ActiveNav = tab;

    [RelayCommand]
    private void SetFilter(string filter) => ActiveFilter = filter;

    [RelayCommand]
    private void ToggleSortDirection() => SortDescending = !SortDescending;

    [RelayCommand]
    private void SelectAlbum(AlbumGroup album) => SelectedAlbum = album;

    [RelayCommand]
    private void PlayAlbum(AlbumGroup album)
    {
        SelectedAlbum = album;
        if (SelectedAlbumTracks.Count > 0)
            PlayTrackFromContext(SelectedAlbumTracks[0], SelectedAlbumTracks, sourcePlaylist: null, updateActivePlaylist: true);
    }

    [RelayCommand]
    private void PlayTrack(TrackItem? track)
    {
        if (track is null)
            return;

        PlaylistModel? sourcePlaylist = null;
        IEnumerable<TrackItem> queue = ActiveNav switch
        {
            "Playlists" when SelectedPlaylistTracks.Contains(track) =>
                (sourcePlaylist = SelectedPlaylist) is not null ? SelectedPlaylistTracks : SelectedPlaylistTracks,
            "Albums" when SelectedAlbumTracks.Contains(track) => SelectedAlbumTracks,
            _ => FilteredTracks.Count > 0 ? FilteredTracks : AllTracks
        };
        PlayTrackFromContext(track, queue, sourcePlaylist: sourcePlaylist, updateActivePlaylist: true);
    }

    [RelayCommand]
    private void PlayFromHistory(HistoryEntry entry)
    {
        var track = AllTracks.FirstOrDefault(t => string.Equals(t.FilePath, entry.TrackPath, StringComparison.OrdinalIgnoreCase));
        if (track is not null)
            PlayTrack(track);
    }

    public void PlayTrackFromContext(TrackItem track, IEnumerable<TrackItem> contextQueue, bool fromCrossfade = false, PlaylistModel? sourcePlaylist = null, bool updateActivePlaylist = false)
    {
        if (!File.Exists(track.FilePath))
            return;

        if (updateActivePlaylist)
            _activePlaylist = sourcePlaylist;
        else if (sourcePlaylist is not null)
            _activePlaylist = sourcePlaylist;

        _activeQueue = contextQueue.ToList();
        if (_activeQueue.Count == 0)
            _activeQueue = AllTracks.ToList();
        RefreshUpNextQueue();

        if (CurrentTrack is not null)
        {
            CurrentTrack.IsPlaying = false;
            CurrentTrack.IsCurrent = false;
        }

        CurrentTrack = track;
        CurrentTrack.IsCurrent = true;
        CurrentTrack.IsPlaying = true;
        DurationSeconds = Math.Max(0.1, track.DurationSeconds);
        PositionSeconds = SilenceTrimmingEnabled ? track.TrimStartSeconds : 0;

        OnPropertyChanged(nameof(ElapsedTimeText));
        OnPropertyChanged(nameof(TotalTimeText));
        OnPropertyChanged(nameof(CurrentProgressRatio));
        OnPropertyChanged(nameof(CurrentTrimmedSummary));

        _player.PlayTrack(track, fromCrossfade);
        LoadLyricsForTrack(track);

        Settings.LastTrackPath = track.FilePath;
        _persistence.ScheduleSaveSettings(Settings);

        RecordHistory(track);
    }

    private void RecordHistory(TrackItem track)
    {
        var entry = new HistoryEntry
        {
            TrackPath = track.FilePath,
            Title = track.Title,
            Artist = track.Artist,
            CoverPath = track.CoverPath,
            PlayedAt = DateTime.UtcNow
        };
        HistoryEntries.Insert(0, entry);
        while (HistoryEntries.Count > 100)
            HistoryEntries.RemoveAt(HistoryEntries.Count - 1);

        _persistence.SaveHistory(HistoryEntries);
    }

    [RelayCommand]
    private void TogglePlayPause()
    {
        if (CurrentTrack is null)
        {
            var first = FilteredTracks.FirstOrDefault() ?? AllTracks.FirstOrDefault();
            if (first is not null)
                PlayTrack(first);
            return;
        }

        if (IsPlaying)
        {
            _player.Pause();
        }
        else
        {
            if (_player.CurrentTimeSeconds <= 0.01 && PositionSeconds <= 0.01)
                _player.PlayTrack(CurrentTrack);
            else
                _player.Resume();
        }
    }

    [RelayCommand]
    private void StopPlayback()
    {
        _player.Stop();
        if (CurrentTrack is not null)
            CurrentTrack.IsPlaying = false;
    }

    [RelayCommand]
    private void NextTrack() => AdvanceTrack(fromAutoEnd: false);

    [RelayCommand]
    private void PreviousTrack()
    {
        if (CurrentTrack is null || _activeQueue.Count == 0)
            return;

        if (PositionSeconds > 3.5)
        {
            SeekTo(SilenceTrimmingEnabled ? CurrentTrack.TrimStartSeconds : 0);
            return;
        }

        if (IsShuffle && _shuffleHistory.Count > 0)
        {
            var prev = _shuffleHistory[^1];
            _shuffleHistory.RemoveAt(_shuffleHistory.Count - 1);
            PlayTrackFromContext(prev, _activeQueue);
            return;
        }

        int idx = _activeQueue.IndexOf(CurrentTrack);
        int prevIdx = idx <= 0 ? _activeQueue.Count - 1 : idx - 1;
        PlayTrackFromContext(_activeQueue[prevIdx], _activeQueue);
    }

    private void AdvanceTrack(bool fromAutoEnd)
    {
        if (_activeQueue.Count == 0)
            _activeQueue = AllTracks.ToList();
        if (_activeQueue.Count == 0)
            return;

        if (fromAutoEnd && RepeatMode == RepeatMode.One && CurrentTrack is not null)
        {
            PlayTrackFromContext(CurrentTrack, _activeQueue, fromCrossfade: MicroCrossfadeEnabled);
            return;
        }

        if (IsShuffle && _activeQueue.Count > 1)
        {
            if (CurrentTrack is not null)
                _shuffleHistory.Add(CurrentTrack);

            var candidates = _activeQueue.Where(t => !ReferenceEquals(t, CurrentTrack)).ToList();
            var pick = candidates[_random.Next(candidates.Count)];
            PlayTrackFromContext(pick, _activeQueue, fromCrossfade: fromAutoEnd && MicroCrossfadeEnabled);
            return;
        }

        int idx = CurrentTrack is not null ? _activeQueue.IndexOf(CurrentTrack) : -1;
        int nextIdx = idx + 1;
        if (nextIdx >= _activeQueue.Count)
        {
            if (fromAutoEnd && RepeatMode == RepeatMode.Off)
            {
                StopPlayback();
                return;
            }
            nextIdx = 0;
        }

        PlayTrackFromContext(_activeQueue[nextIdx], _activeQueue, fromCrossfade: fromAutoEnd && MicroCrossfadeEnabled);
    }

    public void BeginSeek() => _isSeekingFromUi = true;

    public void EndSeek(double seconds)
    {
        _isSeekingFromUi = false;
        SeekTo(seconds);
    }

    public void SeekTo(double seconds)
    {
        PositionSeconds = Math.Clamp(seconds, 0, Math.Max(0, DurationSeconds));
        _seekGraceUntilUtc = DateTime.UtcNow.AddMilliseconds(250);
        _player.Seek(PositionSeconds);
        OnPropertyChanged(nameof(ElapsedTimeText));
        OnPropertyChanged(nameof(CurrentProgressRatio));
    }

    public void SeekRelative(double deltaSeconds) => SeekTo(PositionSeconds + deltaSeconds);

    [RelayCommand]
    private void ToggleMute() => IsMuted = !IsMuted;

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

    [RelayCommand]
    private void ToggleFavorite(TrackItem? track)
    {
        if (track is null) return;
        track.IsFavorite = !track.IsFavorite;
        _persistence.ScheduleSaveLibrary(AllTracks);
        if (ActiveFilter == "Favorites")
            RebuildViews();
    }

    [RelayCommand]
    private void ToggleLanguage() => IsRussian = !IsRussian;

    [RelayCommand]
    private void ToggleTheme() => IsDarkTheme = !IsDarkTheme;

    [RelayCommand]
    private void SetTheme(string theme) => IsDarkTheme = string.Equals(theme, "Dark", StringComparison.OrdinalIgnoreCase);

    [RelayCommand]
    private void SetLanguage(string lang) => IsRussian = !string.Equals(lang, "EN", StringComparison.OrdinalIgnoreCase);

    [RelayCommand]
    private void ClearHistory()
    {
        HistoryEntries.Clear();
        _persistence.SaveHistory(HistoryEntries);
    }

    [RelayCommand]
    private void ClearDemoTracks()
    {
        var demos = AllTracks.Where(t => t.FilePath.Contains("SampleMusic", StringComparison.OrdinalIgnoreCase)).ToList();
        if (demos.Count == 0) return;

        if (CurrentTrack is not null && demos.Contains(CurrentTrack))
            StopPlayback();

        foreach (var d in demos)
            AllTracks.Remove(d);

        var demoPaths = demos.Select(d => d.FilePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var pl in Playlists)
            pl.TrackPaths.RemoveAll(p => demoPaths.Contains(p));

        if (CurrentTrack is not null && !AllTracks.Contains(CurrentTrack))
            CurrentTrack = AllTracks.FirstOrDefault();

        _persistence.ScheduleSaveLibrary(AllTracks);
        _persistence.ScheduleSavePlaylists(Playlists);
        RebuildViews();
        ShowToast(IsRussian ? "Демо-треки удалены" : "Demo tracks removed");
    }

    [RelayCommand]
    private async Task ImportUserMusicFolderAsync()
    {
        string myMusic = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
        if (string.IsNullOrWhiteSpace(myMusic) || !Directory.Exists(myMusic))
        {
            ShowToast(IsRussian ? "Папка «Музыка» не найдена" : "System Music folder not found");
            return;
        }

        var found = await Task.Run(() => FolderWatchService.ScanFolders([myMusic]));
        if (found.Count == 0)
        {
            ShowToast(IsRussian ? "В папке «Музыка» аудиофайлы не найдены" : "No audio files found in Music folder");
            return;
        }

        await AddWatchedFolderAsync(myMusic);
    }

    // Playlist Management
    [RelayCommand]
    private void CreatePlaylist()
    {
        string name;
        if (string.IsNullOrWhiteSpace(NewPlaylistName))
        {
            string prefix = IsRussian ? "Плейлист" : "Playlist";
            int n = 1;
            while (Playlists.Any(p => string.Equals(p.Name, $"{prefix} {n}", StringComparison.OrdinalIgnoreCase)))
                n++;
            name = $"{prefix} {n}";
        }
        else
        {
            name = NewPlaylistName.Trim();
        }

        var pl = new PlaylistModel { Name = name };
        Playlists.Add(pl);
        if (Settings.DeletedPlaylistNames.RemoveAll(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) > 0)
            _persistence.ScheduleSaveSettings(Settings);
        RefreshPlaylistSidebar();
        SelectedPlaylist = pl;
        NewPlaylistName = string.Empty;
        _persistence.SavePlaylists(Playlists);
        ShowToast(IsRussian ? $"Плейлист «{name}» создан" : $"Created playlist \"{name}\"");
    }

    [RelayCommand]
    private void CreatePlaylistWithTrack(TrackItem? track)
    {
        if (track is null) return;
        string name = $"{(IsRussian ? "Подборка" : "Mix")}: {track.Title}";
        var pl = new PlaylistModel { Name = name, TrackPaths = [track.FilePath] };
        Playlists.Add(pl);
        RefreshPlaylistSidebar();
        SelectedPlaylist = pl;
        _persistence.ScheduleSavePlaylists(Playlists);
        ShowToast(IsRussian ? $"Создан плейлист «{name}»" : $"Created \"{name}\"");
    }

    [RelayCommand]
    private void StartRenamePlaylist()
    {
        if (SelectedPlaylist is null) return;
        RenamePlaylistText = SelectedPlaylist.Name;
        IsRenamingPlaylist = true;
    }

    [RelayCommand]
    private void ConfirmRenamePlaylist()
    {
        if (SelectedPlaylist is not null && !string.IsNullOrWhiteSpace(RenamePlaylistText))
        {
            SelectedPlaylist.Name = RenamePlaylistText.Trim();
            RefreshPlaylistSidebar();
            _persistence.ScheduleSavePlaylists(Playlists);
        }
        IsRenamingPlaylist = false;
    }

    [RelayCommand]
    private void DeleteSelectedPlaylist()
    {
        if (SelectedPlaylist is null) return;
        string deletedName = SelectedPlaylist.Name;
        if (ReferenceEquals(SelectedPlaylist, _activePlaylist))
            _activePlaylist = null;
        int idx = Playlists.IndexOf(SelectedPlaylist);
        Playlists.Remove(SelectedPlaylist);
        if (!Settings.DeletedPlaylistNames.Contains(deletedName, StringComparer.OrdinalIgnoreCase))
        {
            Settings.DeletedPlaylistNames.Add(deletedName);
            _persistence.ScheduleSaveSettings(Settings);
        }
        RefreshPlaylistSidebar();
        SelectedPlaylist = Playlists.Count > 0 ? Playlists[Math.Clamp(idx, 0, Playlists.Count - 1)] : null;
        _persistence.ScheduleSavePlaylists(Playlists);

        // Also update pinned Telegram catalog in background so deleted playlist doesn't come back on other devices
        if (!string.IsNullOrWhiteSpace(TelegramBotToken) && !string.IsNullOrWhiteSpace(TelegramChannelId))
            _ = TelegramSyncService.UploadCatalogAndPinAsync(TelegramBotToken, TelegramChannelId, Playlists);

        ShowToast(IsRussian ? $"Плейлист «{deletedName}» удалён" : $"Deleted \"{deletedName}\"");
    }

    [RelayCommand]
    private void PlaySelectedPlaylist()
    {
        if (SelectedPlaylistTracks.Count > 0)
        {
            IsShuffle = false;
            PlayTrackFromContext(SelectedPlaylistTracks[0], SelectedPlaylistTracks, sourcePlaylist: SelectedPlaylist, updateActivePlaylist: true);
        }
    }

    [RelayCommand]
    private void ShufflePlaySelectedPlaylist()
    {
        if (SelectedPlaylistTracks.Count == 0) return;
        IsShuffle = true;
        var pick = SelectedPlaylistTracks[_random.Next(SelectedPlaylistTracks.Count)];
        PlayTrackFromContext(pick, SelectedPlaylistTracks, sourcePlaylist: SelectedPlaylist, updateActivePlaylist: true);
    }

    [RelayCommand]
    private void AddTrackToSelectedPlaylist(TrackItem? track)
    {
        if (track is null) return;
        if (SelectedPlaylist is null)
        {
            var pl = new PlaylistModel { Name = IsRussian ? "Мой плейлист" : "My Playlist" };
            Playlists.Add(pl);
            RefreshPlaylistSidebar();
            SelectedPlaylist = pl;
        }

        AddTrackToSpecificPlaylist(track, SelectedPlaylist);
    }

    public void AddTrackToSpecificPlaylist(TrackItem track, PlaylistModel playlist)
    {
        if (!playlist.TrackPaths.Contains(track.FilePath, StringComparer.OrdinalIgnoreCase))
        {
            playlist.TrackPaths.Add(track.FilePath);
            RefreshPlaylistSidebar();
            if (ReferenceEquals(playlist, SelectedPlaylist))
                RefreshSelectedPlaylistTracks();
            RefreshLufsChart();
            _persistence.ScheduleSavePlaylists(Playlists);
            ShowToast(IsRussian ? $"Добавлено в «{playlist.Name}»" : $"Added to \"{playlist.Name}\"");
        }
        else
        {
            ShowToast(IsRussian ? $"Уже в «{playlist.Name}»" : $"Already in \"{playlist.Name}\"");
        }
    }

    [RelayCommand]
    private void RemoveTrackFromPlaylist(TrackItem? track)
    {
        if (track is null || SelectedPlaylist is null) return;
        SelectedPlaylist.TrackPaths.RemoveAll(p => string.Equals(p, track.FilePath, StringComparison.OrdinalIgnoreCase));
        RefreshPlaylistSidebar();
        RefreshSelectedPlaylistTracks();
        RefreshLufsChart();
        _persistence.ScheduleSavePlaylists(Playlists);
    }

    public async Task SetTrackCoverFromFileAsync(TrackItem track, string imagePath, bool applyToWholeAlbum)
    {
        try
        {
            string? savedPath = await Task.Run(() => MetadataAndCoverService.ImportCustomCoverImage(imagePath));
            if (string.IsNullOrEmpty(savedPath))
            {
                ShowToast(Loc["CoverErrorToast"]);
                return;
            }

            if (applyToWholeAlbum && !string.IsNullOrWhiteSpace(track.Album))
            {
                foreach (var t in AllTracks.Where(x => string.Equals(x.Album, track.Album, StringComparison.OrdinalIgnoreCase)))
                    t.CoverPath = savedPath;
            }
            else
            {
                track.CoverPath = savedPath;
            }

            RebuildViews();
            OnPropertyChanged(nameof(CurrentTrack));
            _persistence.ScheduleSaveLibrary(AllTracks);
            ShowToast(Loc["CoverUpdatedToast"]);
        }
        catch
        {
            ShowToast(Loc["CoverErrorToast"]);
        }
    }

    public async Task SetSelectedPlaylistCoverFromFileAsync(string imagePath)
    {
        if (SelectedPlaylist is null) return;
        try
        {
            string? savedPath = await Task.Run(() => MetadataAndCoverService.ImportCustomCoverImage(imagePath));
            if (string.IsNullOrEmpty(savedPath))
            {
                ShowToast(Loc["CoverErrorToast"]);
                return;
            }

            SelectedPlaylist.CustomCoverPath = savedPath;
            RefreshPlaylistSidebar();
            OnPropertyChanged(nameof(SelectedPlaylistCoverPath));
            _persistence.ScheduleSavePlaylists(Playlists);
            ShowToast(Loc["CoverUpdatedToast"]);
        }
        catch
        {
            ShowToast(Loc["CoverErrorToast"]);
        }
    }

    [RelayCommand]
    private void MovePlaylistTrackUp(TrackItem? track) => MovePlaylistTrack(track, -1);

    [RelayCommand]
    private void MovePlaylistTrackDown(TrackItem? track) => MovePlaylistTrack(track, +1);

    private void MovePlaylistTrack(TrackItem? track, int delta)
    {
        if (track is null || SelectedPlaylist is null) return;
        int idx = SelectedPlaylist.TrackPaths.FindIndex(p => string.Equals(p, track.FilePath, StringComparison.OrdinalIgnoreCase));
        int target = idx + delta;
        if (idx < 0 || target < 0 || target >= SelectedPlaylist.TrackPaths.Count)
            return;

        (SelectedPlaylist.TrackPaths[idx], SelectedPlaylist.TrackPaths[target]) =
            (SelectedPlaylist.TrackPaths[target], SelectedPlaylist.TrackPaths[idx]);

        RefreshSelectedPlaylistTracks();
        RefreshLufsChart();
        _persistence.ScheduleSavePlaylists(Playlists);
    }

    // In-App Track Picker Modal for Playlists
    [RelayCommand]
    private void OpenTrackPicker()
    {
        if (SelectedPlaylist is null)
            CreatePlaylist();
        TrackPickerSearch = string.Empty;
        RefreshTrackPickerCandidates();
        IsTrackPickerOpen = true;
    }

    [RelayCommand]
    private void CloseTrackPicker() => IsTrackPickerOpen = false;

    [RelayCommand]
    private void ToggleTrackInSelectedPlaylist(TrackPickerRow? row)
    {
        if (row is null || SelectedPlaylist is null) return;
        if (row.IsInPlaylist)
        {
            SelectedPlaylist.TrackPaths.RemoveAll(p => string.Equals(p, row.Track.FilePath, StringComparison.OrdinalIgnoreCase));
            row.IsInPlaylist = false;
        }
        else
        {
            SelectedPlaylist.TrackPaths.Add(row.Track.FilePath);
            row.IsInPlaylist = true;
        }
        RefreshPlaylistSidebar();
        RefreshSelectedPlaylistTracks();
        RefreshLufsChart();
        _persistence.SavePlaylists(Playlists);
        if (!string.IsNullOrWhiteSpace(TelegramBotToken) && !string.IsNullOrWhiteSpace(TelegramChannelId))
            _ = TelegramSyncService.UploadCatalogAndPinAsync(TelegramBotToken, TelegramChannelId, Playlists);
    }

    [RelayCommand]
    private void AddAllFilteredToPlaylist()
    {
        if (SelectedPlaylist is null) return;
        int added = 0;
        foreach (var row in TrackPickerCandidates)
        {
            if (!row.IsInPlaylist)
            {
                SelectedPlaylist.TrackPaths.Add(row.Track.FilePath);
                row.IsInPlaylist = true;
                added++;
            }
        }
        RefreshPlaylistSidebar();
        RefreshSelectedPlaylistTracks();
        RefreshLufsChart();
        _persistence.SavePlaylists(Playlists);
        if (added > 0 && !string.IsNullOrWhiteSpace(TelegramBotToken) && !string.IsNullOrWhiteSpace(TelegramChannelId))
            _ = TelegramSyncService.UploadCatalogAndPinAsync(TelegramBotToken, TelegramChannelId, Playlists);
        if (added > 0)
            ShowToast(IsRussian ? $"Добавлено треков: {added}" : $"Added {added} tracks");
    }

    private void RefreshTrackPickerCandidates()
    {
        TrackPickerCandidates.Clear();
        var inSet = SelectedPlaylist?.TrackPaths.ToHashSet(StringComparer.OrdinalIgnoreCase)
            ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string q = TrackPickerSearch.Trim();
        var source = string.IsNullOrEmpty(q)
            ? AllTracks
            : AllTracks.Where(t =>
                t.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                t.Artist.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                t.Album.Contains(q, StringComparison.OrdinalIgnoreCase));

        foreach (var t in source)
            TrackPickerCandidates.Add(new TrackPickerRow(t, inSet.Contains(t.FilePath)));
    }

    [RelayCommand]
    private void RemoveTrackFromLibrary(TrackItem? track)
    {
        if (track is null) return;
        if (ReferenceEquals(track, CurrentTrack))
            StopPlayback();

        AllTracks.Remove(track);
        foreach (var pl in Playlists)
            pl.TrackPaths.RemoveAll(p => string.Equals(p, track.FilePath, StringComparison.OrdinalIgnoreCase));

        _persistence.ScheduleSaveLibrary(AllTracks);
        _persistence.ScheduleSavePlaylists(Playlists);
        RebuildViews();
    }

    // Equalizer & DSP
    [RelayCommand]
    private void ApplyEqPreset(string presetKey)
    {
        var preset = EqPreset.BuiltInPresets.FirstOrDefault(p => string.Equals(p.Key, presetKey, StringComparison.OrdinalIgnoreCase));
        if (preset is null)
            return;

        _suppressEqPresetSwitch = true;
        for (int i = 0; i < 10; i++)
            EqBands[i].GainDb = preset.Gains[i];
        _suppressEqPresetSwitch = false;

        ActiveEqPreset = preset.Key;
        SaveEqSettings();
    }

    [RelayCommand]
    private void ResetEq() => ApplyEqPreset("Flat");

    [RelayCommand]
    private void ApplyRoomProfile(string profileKey)
    {
        var profile = EqPreset.RoomProfiles.FirstOrDefault(p => string.Equals(p.Key, profileKey, StringComparison.OrdinalIgnoreCase));
        if (profile is null)
            return;
        ActiveRoomProfile = profile.Key;
        SaveEqSettings();
        ShowToast(IsRussian ? $"Профиль помещения: {profile.Key}" : $"Room profile: {profile.Key}");
    }

    [RelayCommand]
    private void AutoSmartEq()
    {
        var track = CurrentTrack ?? AllTracks.FirstOrDefault();
        if (track is null)
        {
            ApplyEqPreset("Flat");
            return;
        }

        string chosen = (track.EstimatedBpm, track.EnergyScore, track.IntegratedLufs) switch
        {
            ( >= 122, >= 0.58, _) => "Electronic",
            ( >= 112, >= 0.48, _) => "Rock",
            ( <= 95, <= 0.42, _) => "Lo-Fi",
            (_, _, <= -17.5) => "Acoustic",
            _ => "Pop"
        };

        ApplyEqPreset(chosen);
        ShowToast(IsRussian ? $"Умный EQ: выбран «{chosen}» ({track.EstimatedBpm:0} BPM)" : $"Smart EQ: {chosen} ({track.EstimatedBpm:0} BPM)");
    }

    [RelayCommand]
    private void GenerateMoodPlaylist(string mood)
    {
        if (AllTracks.Count == 0)
        {
            ShowToast(IsRussian ? "Сначала добавьте треки в библиотеку" : "Add tracks to library first");
            return;
        }

        List<TrackItem> picked;
        string name;
        switch (mood)
        {
            case "Energy":
                name = IsRussian ? "⚡ Энергичный микс" : "⚡ High Energy Mix";
                picked = AllTracks
                    .OrderByDescending(t => t.EnergyScore * 0.65 + Math.Clamp((t.EstimatedBpm - 70) / 100.0, 0, 1) * 0.35)
                    .Take(Math.Min(15, AllTracks.Count))
                    .ToList();
                break;
            case "Chill":
                name = IsRussian ? "🌙 Чилл и фокус" : "🌙 Chill & Focus";
                picked = AllTracks
                    .OrderBy(t => t.EnergyScore * 0.65 + Math.Clamp((t.EstimatedBpm - 70) / 100.0, 0, 1) * 0.35)
                    .Take(Math.Min(15, AllTracks.Count))
                    .ToList();
                break;
            default:
                name = IsRussian ? "🎧 Баланс -14 LUFS" : "🎧 Balanced -14 LUFS";
                picked = AllTracks
                    .OrderBy(t => Math.Abs(t.IntegratedLufs - Settings.TargetLufs))
                    .Take(Math.Min(15, AllTracks.Count))
                    .ToList();
                break;
        }

        var existing = Playlists.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
            Playlists.Remove(existing);

        var pl = new PlaylistModel
        {
            Name = name,
            TrackPaths = picked.Select(t => t.FilePath).ToList()
        };
        Playlists.Add(pl);
        RefreshPlaylistSidebar();
        SelectedPlaylist = pl;
        ActiveNav = "Playlists";
        _persistence.ScheduleSavePlaylists(Playlists);
        ShowToast(IsRussian ? $"Собран плейлист «{name}» ({picked.Count} трек.)" : $"Generated \"{name}\" ({picked.Count} tracks)");
    }

    [RelayCommand]
    private void ToggleLyricsPanel() => ShowLyricsPanel = !ShowLyricsPanel;

    [RelayCommand]
    private void ToggleFullscreenLyrics()
    {
        ShowFullscreenLyrics = !ShowFullscreenLyrics;
        if (ShowFullscreenLyrics && CurrentTrack is not null && LyricLines.Count == 0)
            LoadLyricsForTrack(CurrentTrack);
    }

    [RelayCommand]
    private async Task FetchLyricsOnlineAsync()
    {
        if (CurrentTrack is null) return;
        LyricsStatusText = IsRussian ? "Поиск текста в LRCLIB..." : "Searching LRCLIB...";
        var (lines, source) = await LyricsService.FetchFromLrclibAsync(
            CurrentTrack.Artist, CurrentTrack.Title, CurrentTrack.DurationSeconds, CurrentTrack.FilePath);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            LyricLines.Clear();
            foreach (var l in lines)
                LyricLines.Add(l);
            HasLyrics = LyricLines.Count > 0;
            LyricsStatusText = HasLyrics ? source : (IsRussian ? "Текст не найден" : "Lyrics not found");
            UpdateActiveLyricLine(PositionSeconds);
        });
    }

    partial void OnCrossfadeDurationSecondsChanged(double value)
    {
        Settings.CrossfadeDurationSeconds = Math.Clamp(value, 0.05, 12.0);
        _persistence.ScheduleSaveSettings(Settings);
        _player.UpdateSettings(Settings);
    }

    [RelayCommand]
    private void ApplyHeadphoneProfile(string profileKey)
    {
        var profile = EqPreset.HeadphoneProfiles.FirstOrDefault(p => p.Key == profileKey);
        if (profile is null) return;
        ActiveHeadphoneProfile = profile.Key;
        Settings.ActiveHeadphoneProfile = profile.Key;

        var basePreset = EqPreset.BuiltInPresets.FirstOrDefault(p => p.Key == ActiveEqPreset) ?? EqPreset.BuiltInPresets[0];
        var roomPreset = EqPreset.RoomProfiles.FirstOrDefault(p => p.Key == ActiveRoomProfile) ?? EqPreset.RoomProfiles[0];

        _suppressEqPresetSwitch = true;
        for (int i = 0; i < 10; i++)
            EqBands[i].GainDb = Math.Clamp(basePreset.Gains[i] + roomPreset.Gains[i] + profile.Gains[i], -12f, 12f);
        _suppressEqPresetSwitch = false;

        SaveEqSettings();
        ShowToast(IsRussian ? $"AutoEQ: {profile.Key}" : $"AutoEQ: {profile.Key}");
    }

    [RelayCommand]
    private void SetSleepTimer(string minutesStr)
    {
        _sleepTimer?.Dispose();
        _sleepTimer = null;

        if (!int.TryParse(minutesStr, out int minutes) || minutes <= 0)
        {
            _sleepTimerEndsUtc = null;
            IsSleepTimerActive = false;
            SleepTimerStatusText = IsRussian ? "Выкл" : "Off";
            ShowToast(IsRussian ? "Таймер сна выключен" : "Sleep timer off");
            return;
        }

        _sleepTimerEndsUtc = DateTime.UtcNow.AddMinutes(minutes);
        IsSleepTimerActive = true;
        SleepTimerStatusText = $"{minutes}:00";
        ShowToast(IsRussian ? $"Таймер сна: {minutes} мин" : $"Sleep timer: {minutes} min");

        _sleepTimer = new Timer(_ =>
        {
            var remaining = _sleepTimerEndsUtc.HasValue ? _sleepTimerEndsUtc.Value - DateTime.UtcNow : TimeSpan.Zero;
            if (remaining <= TimeSpan.Zero)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    _sleepTimer?.Dispose();
                    _sleepTimer = null;
                    _sleepTimerEndsUtc = null;
                    IsSleepTimerActive = false;
                    SleepTimerStatusText = IsRussian ? "Выкл" : "Off";
                    if (IsPlaying) _player.Pause();
                    ShowToast(IsRussian ? "Таймер сна: воспроизведение на паузе" : "Sleep timer: paused");
                });
            }
            else
            {
                Dispatcher.UIThread.Post(() =>
                    SleepTimerStatusText = $"{(int)remaining.TotalMinutes:00}:{remaining.Seconds:00}");
            }
        }, null, 1000, 1000);
    }

    [RelayCommand]
    private void OpenTagEditor(TrackItem? track)
    {
        track ??= CurrentTrack;
        if (track is null) return;
        _editingTagTrack = track;
        EditTagTitle = track.Title;
        EditTagArtist = track.Artist;
        EditTagAlbum = track.Album;
        IsTagEditorOpen = true;
    }

    private void RefreshUpNextQueue()
    {
        UpNextQueue.Clear();
        var src = _activeQueue.Count > 0 ? _activeQueue : AllTracks.ToList();
        foreach (var t in src)
            UpNextQueue.Add(t);
    }

    private void ApplyCoverToMatchingTracks(TrackItem target, string savedPath, bool rebuildViews = true)
    {
        string key = NormalizeTrackKey(target.Artist, target.Title);
        foreach (var t in AllTracks)
        {
            if (ReferenceEquals(t, target)
                || string.Equals(t.FilePath, target.FilePath, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrEmpty(key) && string.Equals(NormalizeTrackKey(t.Artist, t.Title), key, StringComparison.OrdinalIgnoreCase)))
            {
                t.CoverPath = savedPath;
            }
        }
        target.CoverPath = savedPath;
        if (CurrentTrack is not null && (ReferenceEquals(CurrentTrack, target)
            || string.Equals(CurrentTrack.FilePath, target.FilePath, StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrEmpty(key) && string.Equals(NormalizeTrackKey(CurrentTrack.Artist, CurrentTrack.Title), key, StringComparison.OrdinalIgnoreCase))))
        {
            CurrentTrack.CoverPath = savedPath;
            OnPropertyChanged(nameof(CurrentTrack));
        }

        if (rebuildViews)
        {
            RebuildViews();
            OnPropertyChanged(nameof(SelectedPlaylistCoverPath));
            _persistence.SaveLibrary(AllTracks);
        }
    }

    [RelayCommand]
    private async Task FetchCoverOnlineAsync(TrackItem? track)
    {
        track ??= _editingTagTrack ?? CurrentTrack;
        if (track is null) return;

        ShowToast(IsRussian ? $"Поиск обложки: {track.Title}..." : $"Searching cover: {track.Title}...");
        string? saved = await OnlineCoverService.FetchAndSaveCoverAsync(track.Artist, track.Title);
        if (!string.IsNullOrEmpty(saved))
        {
            ApplyCoverToMatchingTracks(track, saved, rebuildViews: true);
            ShowToast(IsRussian ? $"Обложка обновлена: {track.Title}" : $"Cover updated: {track.Title}");
        }
        else
        {
            ShowToast(IsRussian ? "Обложка не найдена в iTunes / Deezer" : "Cover not found on iTunes / Deezer");
        }
    }

    [RelayCommand]
    private async Task FetchAllMissingCoversAsync()
    {
        if (IsFetchingAllCovers) return;
        IsFetchingAllCovers = true;
        try
        {
            var targets = AllTracks.Where(t => IsPlaceholderOrMissingCover(t.CoverPath)).ToList();
            if (targets.Count == 0)
            {
                ShowToast(IsRussian ? "У всех треков уже есть обложки!" : "All tracks already have covers!");
                return;
            }

            ShowToast(IsRussian ? $"Поиск обложек для {targets.Count} трек..." : $"Fetching covers for {targets.Count} tracks...");
            int updated = 0;
            foreach (var track in targets)
            {
                string? saved = await OnlineCoverService.FetchAndSaveCoverAsync(track.Artist, track.Title);
                if (!string.IsNullOrEmpty(saved))
                {
                    ApplyCoverToMatchingTracks(track, saved, rebuildViews: false);
                    updated++;
                }
            }

            if (updated > 0)
            {
                RebuildViews();
                OnPropertyChanged(nameof(CurrentTrack));
                OnPropertyChanged(nameof(SelectedPlaylistCoverPath));
                _persistence.SaveLibrary(AllTracks);
            }

            ShowToast(IsRussian
                ? $"Обложки докачаны: {updated} из {targets.Count}"
                : $"Fetched covers: {updated} of {targets.Count}");
        }
        finally
        {
            IsFetchingAllCovers = false;
        }
    }

    [RelayCommand]
    private void CloseTagEditor()
    {
        IsTagEditorOpen = false;
        _editingTagTrack = null;
    }

    [RelayCommand]
    private void SaveTagEditor()
    {
        if (_editingTagTrack is null) return;
        var track = _editingTagTrack;
        string newTitle = EditTagTitle.Trim();
        string newArtist = EditTagArtist.Trim();
        string newAlbum = EditTagAlbum.Trim();

        if (!string.IsNullOrEmpty(newTitle)) track.Title = newTitle;
        if (!string.IsNullOrEmpty(newArtist)) track.Artist = newArtist;
        if (!string.IsNullOrEmpty(newAlbum)) track.Album = newAlbum;

        try
        {
            if (File.Exists(track.FilePath))
            {
                using var file = TagLib.File.Create(track.FilePath);
                file.Tag.Title = track.Title;
                file.Tag.Performers = [track.Artist];
                file.Tag.Album = track.Album;
                file.Save();
            }
            ShowToast(IsRussian ? "Теги сохранены в файл" : "Tags saved to file");
        }
        catch
        {
            ShowToast(IsRussian ? "Теги обновлены в библиотеке (файл занят)" : "Updated in library (file busy)");
        }

        IsTagEditorOpen = false;
        _editingTagTrack = null;
        RebuildViews();
        OnPropertyChanged(nameof(CurrentTrack));
        _persistence.ScheduleSaveLibrary(AllTracks);
    }

    [RelayCommand]
    private void SeekToLyric(LyricLine? line)
    {
        if (line is null) return;
        SeekTo(Math.Max(0, line.TimeSeconds + LyricOffsetSeconds));
    }

    partial void OnLyricOffsetSecondsChanged(double value)
    {
        OnPropertyChanged(nameof(LyricOffsetText));
        if (CurrentTrack is not null)
        {
            CurrentTrack.LyricOffsetSeconds = value;
            _persistence.ScheduleSaveLibrary(AllTracks);
        }
        UpdateActiveLyricLine(PositionSeconds);
    }

    [RelayCommand]
    private void AdjustLyricOffset(string deltaStr)
    {
        if (string.Equals(deltaStr, "0", StringComparison.Ordinal))
            LyricOffsetSeconds = 0;
        else if (double.TryParse(deltaStr, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double delta))
            LyricOffsetSeconds = Math.Clamp(Math.Round(LyricOffsetSeconds + delta, 1), -15.0, 15.0);
    }

    public void LoadLyricsForPath(string lrcPath)
    {
        var lines = LyricsService.ParseLrcFile(lrcPath);
        LyricLines.Clear();
        foreach (var l in lines)
            LyricLines.Add(l);
        HasLyrics = LyricLines.Count > 0;
        LyricsStatusText = HasLyrics
            ? System.IO.Path.GetFileName(lrcPath)
            : (IsRussian ? "Файл .lrc не содержит таймкодов" : "No timestamps found in .lrc");
        UpdateActiveLyricLine(PositionSeconds);
    }

    private void LoadLyricsForTrack(TrackItem? track)
    {
        LyricLines.Clear();
        _lastActiveLyricIndex = -1;
        HasLyrics = false;
        if (track is null)
        {
            LyricsStatusText = IsRussian ? "Выберите трек" : "Select a track";
            return;
        }

        // Sync per-track lyric offset into the UI slider/buttons
        _lyricOffsetSeconds = track.LyricOffsetSeconds;
        OnPropertyChanged(nameof(LyricOffsetSeconds));
        OnPropertyChanged(nameof(LyricOffsetText));

        string? lrc = LyricsService.FindSidecarLrcPath(track.FilePath);
        if (lrc is null)
        {
            LyricsStatusText = IsRussian ? "Поиск текста в LRCLIB..." : "Searching LRCLIB...";
            _ = FetchLyricsOnlineAsync();
            return;
        }

        LoadLyricsForPath(lrc);
    }

    private void UpdateActiveLyricLine(double posSec)
    {
        if (LyricLines.Count == 0)
            return;

        double effectivePos = posSec - LyricOffsetSeconds;
        int activeIdx = -1;
        for (int i = 0; i < LyricLines.Count; i++)
        {
            if (LyricLines[i].TimeSeconds <= effectivePos)
                activeIdx = i;
            else
                break;
        }

        for (int i = 0; i < LyricLines.Count; i++)
            LyricLines[i].IsActive = (i == activeIdx);

        if (activeIdx != _lastActiveLyricIndex)
        {
            _lastActiveLyricIndex = activeIdx;
            if (activeIdx >= 0)
                ActiveLyricIndexChanged?.Invoke(activeIdx);
        }
    }

    [RelayCommand]
    private void SetVisualizerMode(string mode)
    {
        if (Enum.TryParse<VisualizerMode>(mode, out var parsed))
            VisualizerMode = parsed;
    }

    [RelayCommand]
    private void ReanalyzeAllTracks()
    {
        foreach (var t in AllTracks)
            t.IsAnalyzed = false;
        _ = AnalyzeTracksAsync(AllTracks.ToList());
        ShowToast(IsRussian ? "Пересчёт LUFS и тишины..." : "Re-analyzing LUFS & silence...");
    }

    private void OnEqBandChanged(int index, float gainDb)
    {
        if (!_suppressEqPresetSwitch)
            ActiveEqPreset = "Custom";
        SaveEqSettings();
    }

    private void SaveEqSettings()
    {
        var gains = EqBands.Select(b => (float)b.GainDb).ToArray();
        var room = EqPreset.RoomProfiles.FirstOrDefault(p => string.Equals(p.Key, ActiveRoomProfile, StringComparison.OrdinalIgnoreCase));
        var combined = new float[10];
        for (int i = 0; i < 10; i++)
        {
            float r = room is not null ? room.Gains[i] : 0f;
            combined[i] = Math.Clamp(gains[i] + r, -12f, 12f);
        }

        _player.SetEqGains(combined);
        Settings.EqGains = gains;
        Settings.ActiveEqPreset = ActiveEqPreset;
        Settings.ActiveRoomProfile = ActiveRoomProfile;
        _persistence.ScheduleSaveSettings(Settings);
    }

    // File & Folder Importing (supports Drag&Drop folders + optional target playlist)
    private static string CleanDisplayTitle(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string x = raw.Trim();
        foreach (var noise in new[] { "(TuneMir.com)", "[audiovk.com]", "(zvukoff.ru)", "(mp3party.net)" })
            x = x.Replace(noise, string.Empty, StringComparison.OrdinalIgnoreCase);
        return x.Trim();
    }

    private static string NormalizeTrackKey(string? artist, string? title)
    {
        return $"{CleanDisplayTitle(artist).ToLowerInvariant()}|{CleanDisplayTitle(title).ToLowerInvariant()}";
    }

    private void DeduplicateLibraryAndPlaylists()
    {
        bool titleCleaned = false;
        foreach (var t in AllTracks)
        {
            string cleaned = CleanDisplayTitle(t.Title);
            if (!string.IsNullOrEmpty(cleaned) && !string.Equals(t.Title, cleaned, StringComparison.Ordinal))
            {
                t.Title = cleaned;
                titleCleaned = true;
            }
        }

        if (AllTracks.Count <= 1)
        {
            if (titleCleaned)
                _persistence.ScheduleSaveLibrary(AllTracks);
            return;
        }

        var grouped = AllTracks.GroupBy(t => NormalizeTrackKey(t.Artist, t.Title)).ToList();
        var replacements = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var toRemove = new List<TrackItem>();

        foreach (var group in grouped)
        {
            var items = group.ToList();
            if (items.Count <= 1) continue;

            // Keep best entry: prefer non-TelegramCache existing file, then one with custom cover
            var keeper = items
                .OrderByDescending(t => File.Exists(t.FilePath) && !t.FilePath.Contains("TelegramCache", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(t => !string.IsNullOrEmpty(t.CoverPath) && Path.GetFileName(t.CoverPath).StartsWith("custom_", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(t => !string.IsNullOrEmpty(t.CoverPath) && File.Exists(t.CoverPath))
                .First();

            foreach (var dup in items)
            {
                if (ReferenceEquals(dup, keeper)) continue;

                // Preserve favorite flag and best cover onto keeper
                if (dup.IsFavorite)
                    keeper.IsFavorite = true;

                bool dupHasCustomCover = !string.IsNullOrEmpty(dup.CoverPath) && File.Exists(dup.CoverPath)
                    && Path.GetFileName(dup.CoverPath).StartsWith("custom_", StringComparison.OrdinalIgnoreCase);
                bool keeperHasCustomCover = !string.IsNullOrEmpty(keeper.CoverPath) && File.Exists(keeper.CoverPath)
                    && Path.GetFileName(keeper.CoverPath).StartsWith("custom_", StringComparison.OrdinalIgnoreCase);

                if (dupHasCustomCover && !keeperHasCustomCover)
                    keeper.CoverPath = dup.CoverPath;
                else if (string.IsNullOrEmpty(keeper.CoverPath) && !string.IsNullOrEmpty(dup.CoverPath) && File.Exists(dup.CoverPath))
                    keeper.CoverPath = dup.CoverPath;

                replacements[dup.FilePath] = keeper.FilePath;
                toRemove.Add(dup);
            }
        }

        if (toRemove.Count == 0)
        {
            if (titleCleaned)
            {
                RebuildViews();
                _persistence.ScheduleSaveLibrary(AllTracks);
            }
            return;
        }

        foreach (var dup in toRemove)
            AllTracks.Remove(dup);

        bool playlistsChanged = false;
        foreach (var pl in Playlists)
        {
            var updated = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in pl.TrackPaths)
            {
                string mapped = replacements.TryGetValue(p, out var keepPath) ? keepPath : p;
                if (seen.Add(mapped))
                    updated.Add(mapped);
                if (!string.Equals(mapped, p, StringComparison.OrdinalIgnoreCase))
                    playlistsChanged = true;
            }
            if (updated.Count != pl.TrackPaths.Count)
                playlistsChanged = true;
            pl.TrackPaths = updated;
        }

        RebuildViews();
        _persistence.ScheduleSaveLibrary(AllTracks);
        if (playlistsChanged)
            _persistence.ScheduleSavePlaylists(Playlists);
    }

    public async Task ImportFilePathsAsync(IEnumerable<string> inputPaths, PlaylistModel? targetPlaylist = null)
    {
        var expandedFiles = new List<string>();
        foreach (var p in inputPaths)
        {
            if (Directory.Exists(p))
                expandedFiles.AddRange(await Task.Run(() => FolderWatchService.ScanFolders([p])));
            else if (File.Exists(p) && MetadataAndCoverService.IsSupportedAudioFile(p))
                expandedFiles.Add(p);
        }

        var existingPaths = AllTracks.Select(t => t.FilePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var existingByKey = AllTracks
            .GroupBy(t => NormalizeTrackKey(t.Artist, t.Title))
            .ToDictionary(g => g.Key, g => g.First().FilePath, StringComparer.OrdinalIgnoreCase);
        var addedToLib = new List<TrackItem>();
        var allImportedPaths = new List<string>();

        foreach (var path in expandedFiles.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (existingPaths.Contains(path))
            {
                allImportedPaths.Add(path);
                continue;
            }

            var meta = await Task.Run(() => _metadataService.ReadMetadata(path));
            string key = NormalizeTrackKey(meta.Artist, meta.Title);

            // Prevent duplicate songs imported from TelegramCache vs Downloads/Music!
            if (existingByKey.TryGetValue(key, out var existingSameSong))
            {
                allImportedPaths.Add(existingSameSong);
                continue;
            }

            var track = new TrackItem
            {
                FilePath = path,
                Title = CleanDisplayTitle(meta.Title),
                Artist = meta.Artist,
                Album = meta.Album,
                TrackNumber = meta.TrackNumber,
                DurationSeconds = meta.DurationSeconds,
                TrimEndSeconds = meta.DurationSeconds,
                CoverPath = meta.CoverPath,
                DateAdded = DateTime.UtcNow
            };
            AllTracks.Add(track);
            addedToLib.Add(track);
            allImportedPaths.Add(path);
            existingPaths.Add(path);
            existingByKey[key] = path;
        }

        int addedToPlaylist = 0;
        if (targetPlaylist is not null)
        {
            var plSet = targetPlaylist.TrackPaths.ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var p in allImportedPaths)
            {
                if (plSet.Add(p))
                {
                    targetPlaylist.TrackPaths.Add(p);
                    addedToPlaylist++;
                }
            }
            if (addedToPlaylist > 0)
                _persistence.ScheduleSavePlaylists(Playlists);
        }

        if (addedToLib.Count > 0 || addedToPlaylist > 0)
        {
            RebuildViews();
            if (addedToLib.Count > 0)
                _persistence.ScheduleSaveLibrary(AllTracks);

            if (targetPlaylist is not null && addedToPlaylist > 0)
                ShowToast(IsRussian ? $"В «{targetPlaylist.Name}» добавлено: {addedToPlaylist}" : $"Added {addedToPlaylist} to \"{targetPlaylist.Name}\"");
            else if (addedToLib.Count > 0)
                ShowToast(IsRussian ? $"Добавлено треков: {addedToLib.Count}" : $"Imported {addedToLib.Count} tracks");

            if (addedToLib.Count > 0)
            {
                _ = FetchMissingCoversInBackgroundAsync(addedToLib);
                await AnalyzeTracksAsync(addedToLib);
            }
        }
        else if (expandedFiles.Count > 0)
        {
            ShowToast(IsRussian ? "Эти треки уже есть в библиотеке" : "Tracks are already in your library");
        }
    }

    private static bool IsPlaceholderOrMissingCover(string? coverPath)
    {
        if (string.IsNullOrWhiteSpace(coverPath) || !File.Exists(coverPath))
            return true;

        string dir = Path.GetDirectoryName(coverPath) ?? string.Empty;
        if (!string.Equals(dir, AppPaths.CoversDir, StringComparison.OrdinalIgnoreCase))
            return false; // sidecar folder artwork

        string name = Path.GetFileName(coverPath);
        return !name.StartsWith("custom_", StringComparison.OrdinalIgnoreCase)
               && !name.StartsWith("online_", StringComparison.OrdinalIgnoreCase)
               && !name.Contains("_art.", StringComparison.OrdinalIgnoreCase);
    }

    private async Task FetchMissingCoversInBackgroundAsync(IReadOnlyList<TrackItem> tracks)
    {
        bool anyUpdated = false;
        foreach (var track in tracks)
        {
            if (!IsPlaceholderOrMissingCover(track.CoverPath))
                continue;

            string? saved = await OnlineCoverService.FetchAndSaveCoverAsync(track.Artist, track.Title);
            if (!string.IsNullOrEmpty(saved))
            {
                anyUpdated = true;
                Dispatcher.UIThread.Post(() => ApplyCoverToMatchingTracks(track, saved, rebuildViews: false));
            }
        }

        if (anyUpdated)
        {
            Dispatcher.UIThread.Post(() =>
            {
                RebuildViews();
                OnPropertyChanged(nameof(CurrentTrack));
                OnPropertyChanged(nameof(SelectedPlaylistCoverPath));
                _persistence.SaveLibrary(AllTracks);
            });
        }
    }

    public async Task AddWatchedFolderAsync(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            return;

        if (!WatchedFolders.Contains(folderPath, StringComparer.OrdinalIgnoreCase))
        {
            WatchedFolders.Add(folderPath);
            Settings.WatchedFolders = WatchedFolders.ToList();
            _persistence.ScheduleSaveSettings(Settings);
            _folderWatch.UpdateWatchedFolders(WatchedFolders);
        }

        var files = await Task.Run(() => FolderWatchService.ScanFolders([folderPath]));
        await ImportFilePathsAsync(files);
    }

    [RelayCommand]
    private void RemoveWatchedFolder(string folderPath)
    {
        WatchedFolders.Remove(folderPath);
        Settings.WatchedFolders = WatchedFolders.ToList();
        _persistence.ScheduleSaveSettings(Settings);
        _folderWatch.UpdateWatchedFolders(WatchedFolders);
    }

    [RelayCommand]
    private async Task RescanWatchedFoldersAsync()
    {
        if (WatchedFolders.Count == 0)
            return;
        var files = await Task.Run(() => FolderWatchService.ScanFolders(WatchedFolders));
        await ImportFilePathsAsync(files);
    }

    private void OnWatchedFilesDetected(IReadOnlyList<string> paths)
    {
        Dispatcher.UIThread.Post(() => _ = ImportFilePathsAsync(paths));
    }

    // Telegram Bot API channel sync commands
    partial void OnTelegramBotTokenChanged(string value)
    {
        Settings.TelegramBotToken = value?.Trim() ?? string.Empty;
        _persistence.ScheduleSaveSettings(Settings);
    }

    partial void OnTelegramChannelIdChanged(string value)
    {
        Settings.TelegramChannelId = value?.Trim() ?? string.Empty;
        _persistence.ScheduleSaveSettings(Settings);
    }

    partial void OnTelegramAutoSyncOnStartupChanged(bool value)
    {
        Settings.TelegramAutoSyncOnStartup = value;
        _persistence.ScheduleSaveSettings(Settings);
    }

    [RelayCommand]
    private async Task TestTelegramConnectionAsync()
    {
        if (IsTelegramSyncBusy) return;
        IsTelegramSyncBusy = true;
        TelegramStatusText = "Проверка подключения к Telegram...";
        try
        {
            var result = await TelegramSyncService.TestConnectionAsync(TelegramBotToken, TelegramChannelId);
            TelegramStatusText = result.Message;
            if (result.Ok && !string.IsNullOrWhiteSpace(result.DetectedChannelId) && string.IsNullOrWhiteSpace(TelegramChannelId))
                TelegramChannelId = result.DetectedChannelId;
            ShowToast(result.Ok ? "Telegram подключён" : "Ошибка подключения Telegram");
        }
        finally
        {
            IsTelegramSyncBusy = false;
        }
    }

    [RelayCommand]
    private async Task SyncTelegramFromChannelAsync()
    {
        if (IsTelegramSyncBusy) return;
        IsTelegramSyncBusy = true;
        TelegramStatusText = "Синхронизация с Telegram-каналом...";
        try
        {
            var result = await TelegramSyncService.SyncFromChannelAsync(
                TelegramBotToken,
                TelegramChannelId,
                Settings.TelegramLastUpdateId,
                status => Dispatcher.UIThread.Post(() => TelegramStatusText = status));

            if (result.DownloadedTracks.Count > 0)
                await ImportFilePathsAsync(result.DownloadedTracks);

            if (result.TrackCoversByFileName is { Count: > 0 })
            {
                bool coverChanged = false;
                var normalizedCovers = result.TrackCoversByFileName
                    .ToDictionary(
                        kv => NormalizeTrackKey(string.Empty, Path.GetFileNameWithoutExtension(kv.Key)),
                        kv => kv.Value,
                        StringComparer.OrdinalIgnoreCase);

                foreach (var t in AllTracks)
                {
                    string fn = Path.GetFileName(t.FilePath);
                    string? localCover = null;
                    if (result.TrackCoversByFileName.TryGetValue(fn, out var exactCov) && File.Exists(exactCov))
                        localCover = exactCov;
                    else
                    {
                        string titleKey = NormalizeTrackKey(string.Empty, t.Title);
                        var fuzzyMatch = result.TrackCoversByFileName.FirstOrDefault(kv =>
                            kv.Key.Contains(t.Title.Split('(')[0].Trim(), StringComparison.OrdinalIgnoreCase));
                        if (!string.IsNullOrEmpty(fuzzyMatch.Value) && File.Exists(fuzzyMatch.Value))
                            localCover = fuzzyMatch.Value;
                        else if (normalizedCovers.TryGetValue(titleKey, out var nCov) && File.Exists(nCov))
                            localCover = nCov;
                    }

                    if (localCover is not null && !string.Equals(t.CoverPath, localCover, StringComparison.OrdinalIgnoreCase))
                    {
                        bool localIsMissingOrPlaceholder = IsPlaceholderOrMissingCover(t.CoverPath);
                        bool remoteIsPlaceholder = IsPlaceholderOrMissingCover(localCover);
                        bool localIsCustom = !string.IsNullOrEmpty(t.CoverPath)
                                             && Path.GetFileName(t.CoverPath).StartsWith("custom_", StringComparison.OrdinalIgnoreCase);

                        // Never let an old Telegram placeholder overwrite an online or custom cover!
                        if (localIsMissingOrPlaceholder || (!remoteIsPlaceholder && !localIsCustom))
                        {
                            t.CoverPath = localCover;
                            coverChanged = true;
                        }
                    }
                }
                if (coverChanged)
                {
                    RebuildViews();
                    OnPropertyChanged(nameof(CurrentTrack));
                    _persistence.ScheduleSaveLibrary(AllTracks);
                }
            }

            if (result.SyncedPlaylists is not null)
                ApplySyncedPlaylists(result.SyncedPlaylists);

            DeduplicateLibraryAndPlaylists();

            if (result.Ok && result.NewLastUpdateId > Settings.TelegramLastUpdateId)
            {
                Settings.TelegramLastUpdateId = result.NewLastUpdateId;
                _persistence.ScheduleSaveSettings(Settings);
            }

            TelegramStatusText = result.SkippedTooLarge.Count > 0
                ? $"{result.Message} (>20 МБ: {string.Join(", ", result.SkippedTooLarge.Take(3))})"
                : result.Message;
            ShowToast(result.Ok ? result.Message : "Ошибка синхронизации Telegram");
        }
        finally
        {
            IsTelegramSyncBusy = false;
        }
    }

    private void ApplySyncedPlaylists(TelegramPlaylistBundle bundle)
    {
        var byFileName = AllTracks
            .GroupBy(t => Path.GetFileName(t.FilePath), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().FilePath, StringComparer.OrdinalIgnoreCase);
        var byBaseName = AllTracks
            .GroupBy(t => Path.GetFileNameWithoutExtension(t.FilePath), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().FilePath, StringComparer.OrdinalIgnoreCase);

        foreach (var entry in bundle.Playlists)
        {
            if (Settings.DeletedPlaylistNames.Contains(entry.Name, StringComparer.OrdinalIgnoreCase))
                continue;

            var existing = Playlists.FirstOrDefault(p => string.Equals(p.Name, entry.Name, StringComparison.OrdinalIgnoreCase));
            var resolvedPaths = new List<string>();
            foreach (var fileName in entry.TrackFileNames)
            {
                if (byFileName.TryGetValue(fileName, out var fullPath))
                    resolvedPaths.Add(fullPath);
                else if (byBaseName.TryGetValue(Path.GetFileNameWithoutExtension(fileName), out var fuzzyPath))
                    resolvedPaths.Add(fuzzyPath);
            }

            string? syncedCover = null;
            if (bundle.PlaylistCovers is not null && bundle.PlaylistCovers.TryGetValue(entry.Name, out var pc) && File.Exists(pc))
                syncedCover = pc;

            if (existing is null)
            {
                Playlists.Add(new PlaylistModel
                {
                    Name = entry.Name,
                    TrackPaths = resolvedPaths,
                    CustomCoverPath = syncedCover
                });
            }
            else
            {
                // Merge remote tracks without wiping locally added tracks or local order
                var existingSet = existing.TrackPaths.ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var rp in resolvedPaths)
                {
                    if (existingSet.Add(rp))
                        existing.TrackPaths.Add(rp);
                }
                if (syncedCover is not null)
                    existing.CustomCoverPath = syncedCover;
            }
        }

        OnPropertyChanged(nameof(SelectedPlaylistCoverPath));
        RefreshPlaylistSidebar();
        RefreshSelectedPlaylistTracks();
        RefreshLufsChart();
        _persistence.SavePlaylists(Playlists);
    }

    [RelayCommand]
    private async Task UploadPlaylistsToTelegramAsync()
    {
        if (IsTelegramSyncBusy) return;
        IsTelegramSyncBusy = true;
        TelegramStatusText = "Выгрузка плейлистов в Telegram...";
        try
        {
            var (ok, message) = await TelegramSyncService.UploadPlaylistsAsync(TelegramBotToken, TelegramChannelId, Playlists);
            TelegramStatusText = message;
            ShowToast(message);
        }
        finally
        {
            IsTelegramSyncBusy = false;
        }
    }

    [RelayCommand]
    private async Task UploadAllLibraryTracksToTelegramAsync()
    {
        if (IsTelegramSyncBusy) return;
        await UploadTracksToTelegramCoreAsync(AllTracks.ToList(), "библиотеки");
    }

    [RelayCommand]
    private async Task UploadSelectedPlaylistTracksToTelegramAsync()
    {
        if (IsTelegramSyncBusy) return;

        var tracks = SelectedPlaylistTracks.Count > 0
            ? SelectedPlaylistTracks.ToList()
            : CurrentTrack is not null ? [CurrentTrack] : [];

        await UploadTracksToTelegramCoreAsync(tracks, "плейлиста");
    }

    private async Task UploadTracksToTelegramCoreAsync(List<TrackItem> tracks, string sourceLabel)
    {
        if (tracks.Count == 0)
        {
            TelegramStatusText = "Нет треков для выгрузки.";
            return;
        }

        IsTelegramSyncBusy = true;
        int sent = 0;
        int skippedExisting = 0;
        int failed = 0;
        string lastError = string.Empty;
        var uploadedEntries = new List<TelegramCatalogTrack>();
        try
        {
            TelegramStatusText = "Проверка уже выгруженных треков в Telegram...";
            var alreadyUploaded = await TelegramSyncService.GetUploadedTrackFileNamesAsync(TelegramBotToken, TelegramChannelId);

            for (int i = 0; i < tracks.Count; i++)
            {
                var track = tracks[i];
                string fileName = Path.GetFileName(track.FilePath);
                if (alreadyUploaded.Contains(fileName))
                {
                    skippedExisting++;
                    continue;
                }

                TelegramStatusText = $"Отправка из {sourceLabel} ({i + 1}/{tracks.Count}): {track.Title}...";
                var uploadRes = await TelegramSyncService.UploadTrackAsync(TelegramBotToken, TelegramChannelId, track);
                if (uploadRes.Ok)
                {
                    sent++;
                    alreadyUploaded.Add(fileName);
                    if (uploadRes.TrackEntry is not null)
                        uploadedEntries.Add(uploadRes.TrackEntry);
                }
                else
                {
                    failed++;
                    lastError = uploadRes.Message;
                }
                if (i < tracks.Count - 1)
                    await Task.Delay(350); // gentle pacing against Telegram rate limits
            }

            // Publish & pin unified library_catalog.json so any phone/PC can download all tracks forever!
            var plRes = await TelegramSyncService.UploadCatalogAndPinAsync(TelegramBotToken, TelegramChannelId, Playlists, uploadedEntries);
            TelegramStatusText = failed == 0
                ? $"Новых выгружено: {sent}, уже было в TG: {skippedExisting}. {plRes.Message}"
                : $"Выгружено: {sent}, уже было: {skippedExisting}, ошибок: {failed} ({lastError}). {plRes.Message}";
            ShowToast(TelegramStatusText);
        }
        finally
        {
            IsTelegramSyncBusy = false;
        }
    }

    [RelayCommand]
    private void OpenTelegramCacheFolder()
    {
        try
        {
            AppPaths.EnsureCreated();
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = AppPaths.TelegramCacheDir,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            TelegramStatusText = $"Не удалось открыть папку кэша: {ex.Message}";
        }
    }

    // Telegram MTProto (WTelegramClient) commands
    partial void OnMtprotoApiIdChanged(string value)
    {
        Settings.MtprotoApiId = value?.Trim() ?? string.Empty;
        _persistence.ScheduleSaveSettings(Settings);
    }

    partial void OnMtprotoApiHashChanged(string value)
    {
        Settings.MtprotoApiHash = value?.Trim() ?? string.Empty;
        _persistence.ScheduleSaveSettings(Settings);
    }

    partial void OnMtprotoPhoneChanged(string value)
    {
        Settings.MtprotoPhone = value?.Trim() ?? string.Empty;
        _persistence.ScheduleSaveSettings(Settings);
    }

    partial void OnSelectedMtprotoChannelChanged(MtprotoChannelItem? value)
    {
        if (value is null) return;
        Settings.MtprotoChannelId = value.Id;
        Settings.MtprotoChannelTitle = value.Title;
        _persistence.ScheduleSaveSettings(Settings);
    }

    private async Task RestoreMtprotoSessionAsync()
    {
        var res = await _mtproto.TryRestoreSessionAsync(MtprotoApiId, MtprotoApiHash);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            MtprotoIsLoggedIn = res.IsLoggedIn;
            MtprotoStatusText = res.Message;
        });
        if (res.IsLoggedIn)
            await RefreshMtprotoChannelsInternalAsync();
    }

    [RelayCommand]
    private async Task MtprotoLoginAsync()
    {
        if (IsMtprotoBusy) return;
        IsMtprotoBusy = true;
        MtprotoStatusText = "Подключение к Telegram (MTProto)...";
        try
        {
            var input = MtprotoNeedsVerification ? MtprotoVerificationInput : null;
            var res = await _mtproto.StartOrContinueLoginAsync(MtprotoApiId, MtprotoApiHash, MtprotoPhone, input);
            MtprotoStatusText = res.Message;
            MtprotoIsLoggedIn = res.IsLoggedIn;

            if (res.IsLoggedIn)
            {
                MtprotoNeedsVerification = false;
                MtprotoVerificationInput = string.Empty;
                await RefreshMtprotoChannelsInternalAsync();
                ShowToast($"MTProto: вход выполнен");
            }
            else if (res.NextPrompt is not null)
            {
                MtprotoNeedsVerification = true;
                MtprotoVerificationInput = string.Empty;
                MtprotoVerificationPrompt = res.NextPrompt == "password"
                    ? "Облачный пароль (2FA)"
                    : "Код подтверждения из Telegram";
            }
        }
        finally
        {
            IsMtprotoBusy = false;
        }
    }

    [RelayCommand]
    private async Task RefreshMtprotoChannelsAsync()
    {
        if (IsMtprotoBusy || !MtprotoIsLoggedIn) return;
        IsMtprotoBusy = true;
        try
        {
            await RefreshMtprotoChannelsInternalAsync();
        }
        finally
        {
            IsMtprotoBusy = false;
        }
    }

    private async Task RefreshMtprotoChannelsInternalAsync()
    {
        var channels = await _mtproto.GetChannelsAsync();
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            MtprotoChannels.Clear();
            foreach (var c in channels)
                MtprotoChannels.Add(c);

            var match = channels.FirstOrDefault(c => c.Id == Settings.MtprotoChannelId)
                        ?? channels.FirstOrDefault(c => string.Equals(c.Title, "vovamusic", StringComparison.OrdinalIgnoreCase))
                        ?? channels.FirstOrDefault();
            if (match is not null)
                SelectedMtprotoChannel = match;
        });
    }

    [RelayCommand]
    private async Task SyncMtprotoFullChannelAsync()
    {
        if (IsMtprotoBusy) return;
        if (!MtprotoIsLoggedIn)
        {
            MtprotoStatusText = "Сначала войди в аккаунт Telegram.";
            return;
        }
        if (SelectedMtprotoChannel is null)
        {
            MtprotoStatusText = "Выбери канал из списка.";
            return;
        }

        IsMtprotoBusy = true;
        MtprotoStatusText = $"Синхронизация всей истории «{SelectedMtprotoChannel.Title}»...";
        try
        {
            var result = await _mtproto.SyncFullChannelAsync(
                SelectedMtprotoChannel.Id,
                status => Dispatcher.UIThread.Post(() => MtprotoStatusText = status));

            if (result.DownloadedTracks.Count > 0)
                await ImportFilePathsAsync(result.DownloadedTracks);

            if (result.SyncedPlaylists is not null)
                ApplySyncedPlaylists(result.SyncedPlaylists);

            MtprotoStatusText = result.Message;
            ShowToast(result.Message);
        }
        finally
        {
            IsMtprotoBusy = false;
        }
    }

    [RelayCommand]
    private async Task UploadPlaylistsMtprotoAsync()
    {
        if (IsMtprotoBusy || !MtprotoIsLoggedIn || SelectedMtprotoChannel is null) return;
        IsMtprotoBusy = true;
        MtprotoStatusText = "Выгрузка плейлистов (MTProto)...";
        try
        {
            var (_, msg) = await _mtproto.UploadPlaylistsAsync(SelectedMtprotoChannel.Id, Playlists);
            MtprotoStatusText = msg;
            ShowToast(msg);
        }
        finally
        {
            IsMtprotoBusy = false;
        }
    }

    [RelayCommand]
    private async Task UploadSelectedPlaylistMtprotoAsync()
    {
        if (IsMtprotoBusy || !MtprotoIsLoggedIn || SelectedMtprotoChannel is null) return;
        var tracks = SelectedPlaylistTracks.Count > 0
            ? SelectedPlaylistTracks.ToList()
            : CurrentTrack is not null ? [CurrentTrack] : [];

        if (tracks.Count == 0)
        {
            MtprotoStatusText = "Выбери плейлист с треками или запусти трек.";
            return;
        }

        IsMtprotoBusy = true;
        int sent = 0, failed = 0;
        string lastErr = string.Empty;
        try
        {
            for (int i = 0; i < tracks.Count; i++)
            {
                MtprotoStatusText = $"Выгрузка ({i + 1}/{tracks.Count}): {tracks[i].Title}...";
                var (ok, msg) = await _mtproto.UploadTrackAsync(SelectedMtprotoChannel.Id, tracks[i]);
                if (ok) sent++;
                else { failed++; lastErr = msg; }
            }
            var plRes = await _mtproto.UploadPlaylistsAsync(SelectedMtprotoChannel.Id, Playlists);
            MtprotoStatusText = failed == 0
                ? $"Выгружено треков: {sent}. {plRes.Message}"
                : $"Выгружено: {sent}, ошибок: {failed} ({lastErr}).";
            ShowToast(MtprotoStatusText);
        }
        finally
        {
            IsMtprotoBusy = false;
        }
    }

    [RelayCommand]
    private void MtprotoLogout()
    {
        _mtproto.Logout();
        MtprotoIsLoggedIn = false;
        MtprotoNeedsVerification = false;
        MtprotoVerificationInput = string.Empty;
        MtprotoChannels.Clear();
        SelectedMtprotoChannel = null;
        MtprotoStatusText = "Выход выполнен. Локальная сессия удалена.";
    }

    // Property change hooks (debounced persistence!)
    partial void OnVolumePercentChanged(double value)
    {
        double normalized = Math.Clamp(value / 100.0, 0, 1);
        _player.SetVolume(normalized, IsMuted);
        Settings.Volume = normalized;
        _persistence.ScheduleSaveSettings(Settings);
    }

    partial void OnIsMutedChanged(bool value)
    {
        _player.SetVolume(Math.Clamp(VolumePercent / 100.0, 0, 1), value);
        Settings.IsMuted = value;
        _persistence.ScheduleSaveSettings(Settings);
    }

    partial void OnRepeatModeChanged(RepeatMode value)
    {
        OnPropertyChanged(nameof(RepeatLabel));
        Settings.RepeatMode = value;
        _persistence.ScheduleSaveSettings(Settings);
    }

    partial void OnIsShuffleChanged(bool value)
    {
        Settings.IsShuffle = value;
        _persistence.ScheduleSaveSettings(Settings);
    }

    partial void OnSilenceTrimmingEnabledChanged(bool value)
    {
        Settings.SilenceTrimmingEnabled = value;
        _persistence.ScheduleSaveSettings(Settings);
        _player.UpdateSettings(Settings);
    }

    partial void OnSilenceThresholdDbChanged(double value)
    {
        Settings.SilenceThresholdDb = value;
        _persistence.ScheduleSaveSettings(Settings);
    }

    partial void OnAutoLufsEnabledChanged(bool value)
    {
        Settings.AutoLufsEnabled = value;
        _persistence.ScheduleSaveSettings(Settings);
        _player.SetAutoLufs(value);
    }

    partial void OnMicroCrossfadeEnabledChanged(bool value)
    {
        Settings.MicroCrossfadeEnabled = value;
        _persistence.ScheduleSaveSettings(Settings);
        _player.UpdateSettings(Settings);
    }

    partial void OnVisualizerModeChanged(VisualizerMode value)
    {
        Settings.VisualizerMode = value;
        _persistence.ScheduleSaveSettings(Settings);
    }

    partial void OnIsDarkThemeChanged(bool value)
    {
        Settings.Theme = value ? "Dark" : "Light";
        ThemePaletteService.ApplyTheme(Settings.Theme);
        _persistence.ScheduleSaveSettings(Settings);
    }

    partial void OnIsRussianChanged(bool value)
    {
        OnPropertyChanged(nameof(LanguageBadge));
        Settings.Language = value ? "RU" : "EN";
        Loc.SetLanguage(Settings.Language);
        RebuildLocalizedSortOptions();
        OnPropertyChanged(nameof(SelectedPlaylistStatsText));
        _persistence.ScheduleSaveSettings(Settings);
    }

    private void OnPlayerPositionUpdated(double pos, double dur)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_isSeekingFromUi)
                return;
            if (DateTime.UtcNow < _seekGraceUntilUtc && Math.Abs(pos - PositionSeconds) > 0.75)
                return;

            PositionSeconds = pos;
            UpdateActiveLyricLine(pos);
            if (dur > 0)
                DurationSeconds = dur;
            OnPropertyChanged(nameof(ElapsedTimeText));
            OnPropertyChanged(nameof(TotalTimeText));
            OnPropertyChanged(nameof(CurrentProgressRatio));
        });
    }

    private void OnPlayerStateChanged(bool playing)
    {
        Dispatcher.UIThread.Post(() =>
        {
            IsPlaying = playing;
            if (CurrentTrack is not null)
                CurrentTrack.IsPlaying = playing;
        });
    }

    private void OnPlayerTrackEnded()
    {
        Dispatcher.UIThread.Post(() => AdvanceTrack(fromAutoEnd: true));
    }

    public void AdjustVolume(double deltaPercent) =>
        VolumePercent = Math.Clamp(VolumePercent + deltaPercent, 0, 100);

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
        _toastCts?.Cancel();
        _folderWatch.Dispose();
        _player.Dispose();
        _analysis.Dispose();
        _persistence.FlushPending(Settings, AllTracks, Playlists);
        _persistence.Dispose();
    }
}
