using CommunityToolkit.Mvvm.ComponentModel;

namespace NordicAirPlayer.Services;

public sealed partial class LocalizationService : ObservableObject
{
    public static LocalizationService Instance { get; } = new();

    [ObservableProperty]
    private string _language = "RU";

    private static readonly Dictionary<string, (string Ru, string En)> Strings = new()
    {
        ["Search"] = ("Поиск", "Search"),
        ["SearchPlaceholder"] = ("Поиск по названию, исполнителю...", "Search title, artist, album..."),
        ["NavListenNow"] = ("Слушать сейчас", "Listen Now"),
        ["NavLibrary"] = ("Библиотека", "Library"),
        ["NavAlbums"] = ("Альбомы", "Albums"),
        ["NavPlaylists"] = ("Плейлисты", "Playlists"),
        ["NavAudioLab"] = ("Аудио Лаб", "Audio Lab"),
        ["NavSettings"] = ("Настройки", "Settings"),

        ["AddMusicCta"] = ("Добавить музыку", "Add Music"),
        ["AddAudioFilesMenu"] = ("Выбрать аудиофайлы (MP3, FLAC, WAV)...", "Choose Audio Files (MP3, FLAC, WAV)..."),
        ["AddFolderMenu"] = ("Добавить папку с музыкой...", "Add Music Folder..."),
        ["ScanMyMusicMenu"] = ("Импорт из папки «Музыка» на ПК", "Import from System Music Folder"),
        ["DragDropHint"] = ("Перетащите файлы или папки с музыкой сюда", "Drop audio files or music folders anywhere"),
        ["DemoBannerText"] = ("Загружены демо-треки. Перетащите свои файлы или добавьте папку.", "Demo tracks loaded. Drop your files or add a music folder."),
        ["ClearDemoBtn"] = ("Убрать демо", "Remove Demo"),

        ["FilterAll"] = ("Все", "All"),
        ["FilterRecent"] = ("Недавние", "Recent"),
        ["FilterFavorites"] = ("Избранное", "Favorites"),

        ["SelectedTracks"] = ("Выбранные треки", "Selected Tracks"),
        ["AllTracks"] = ("Все треки", "All Tracks"),
        ["AddFiles"] = ("Файлы", "Files"),
        ["AddFolder"] = ("Папка", "Folder"),
        ["SortTitle"] = ("Название", "Title"),
        ["SortArtist"] = ("Исполнитель", "Artist"),
        ["SortAlbum"] = ("Альбом", "Album"),
        ["SortDuration"] = ("Длительность", "Duration"),
        ["SortDateAdded"] = ("Дата добавления", "Date Added"),
        ["SortLoudness"] = ("Громкость (LUFS)", "Loudness (LUFS)"),

        ["ColTrack"] = ("ТРЕК", "TRACK"),
        ["ColAlbum"] = ("АЛЬБОМ", "ALBUM"),
        ["ColLoudness"] = ("ГРОМКОСТЬ", "LOUDNESS"),
        ["ColTime"] = ("ВРЕМЯ", "TIME"),

        ["AudioAnalysis"] = ("Анализ аудио", "Audio Analysis"),
        ["PlaylistLoudness"] = ("Громкость (LUFS)", "Playlist Loudness (LUFS)"),
        ["AutoLufsShort"] = ("Авто -14 LUFS", "Auto -14 LUFS"),
        ["SilenceTrimming"] = ("Обрезка тишины", "Silence Trimming"),
        ["SilenceSaved"] = ("сведено тишины:", "silence trimmed:"),
        ["NoTrackSelected"] = ("Трек не выбран", "No track selected"),

        ["RecentlyAdded"] = ("Недавно добавленные", "Recently Added"),
        ["ListeningHistory"] = ("История прослушивания", "Listening History"),
        ["ClearHistory"] = ("Очистить", "Clear"),
        ["NowPlayingHero"] = ("Сейчас играет", "Now Playing"),
        ["PlayNow"] = ("Воспроизвести", "Play Now"),

        ["PlaylistNameHint"] = ("Новый плейлист...", "New playlist..."),
        ["Rename"] = ("Переименовать", "Rename"),
        ["Delete"] = ("Удалить", "Delete"),
        ["Save"] = ("Сохранить", "Save"),
        ["PlayPlaylist"] = ("Играть", "Play"),
        ["ShufflePlaylist"] = ("Перемешать", "Shuffle"),
        ["AddFromLibrary"] = ("Из библиотеки", "From Library"),
        ["AddFilesToPlaylist"] = ("Файлы с ПК", "Files from PC"),
        ["AddToPlaylist"] = ("В плейлист", "Add to Playlist"),
        ["NewPlaylistWithTrack"] = ("Создать новый плейлист с треком", "New Playlist from Track"),
        ["RemoveFromPlaylist"] = ("Убрать из плейлиста", "Remove from Playlist"),
        ["RemoveFromLibrary"] = ("Удалить из библиотеки", "Remove from Library"),
        ["MoveUp"] = ("Выше", "Up"),
        ["MoveDown"] = ("Ниже", "Down"),
        ["PickerTitle"] = ("Добавить треки в плейлист", "Add Tracks to Playlist"),
        ["AddAllFiltered"] = ("Добавить все", "Add All"),
        ["Done"] = ("Готово", "Done"),
        ["AlreadyInPlaylist"] = ("В плейлисте", "Added"),
        ["AddShort"] = ("Добавить", "Add"),
        ["ChangeTrackCover"] = ("Сменить обложку трека...", "Change Track Cover..."),
        ["ChangeAlbumCover"] = ("Сменить обложку альбома...", "Change Album Cover..."),
        ["ChangePlaylistCover"] = ("Сменить обложку плейлиста", "Change Playlist Cover"),
        ["CoverUpdatedToast"] = ("Обложка обновлена", "Cover art updated"),
        ["CoverErrorToast"] = ("Не удалось загрузить изображение", "Could not load image"),
        ["EmptyPlaylistTitle"] = ("В этом плейлисте пока нет треков", "This playlist has no tracks yet"),
        ["EmptyPlaylistHint"] = ("Выберите композиции из вашей библиотеки или перетащите файлы прямо сюда.", "Pick songs from your library or drop audio files directly into this window."),

        ["LiveVisualizer"] = ("Визуализация звука", "Live Sound Visualizer"),
        ["ModeBars"] = ("Спектр", "Spectrum"),
        ["ModeLiquid"] = ("Волна", "Liquid"),
        ["ModeScope"] = ("Осциллограф", "Scope"),
        ["GraphicEqualizer"] = ("10-полосный графический эквалайзер", "10-Band Graphic Equalizer"),
        ["ResetEq"] = ("Сброс", "Reset"),
        ["DspTransitionTitle"] = ("Анализ громкости и сведение пустоты", "Loudness Analysis & Silence Mixing"),
        ["AutoNormalizeDesc"] = ("Авто-выравнивание громкости под -14 LUFS", "Auto-normalize loudness to -14 LUFS"),
        ["SilenceTrimDesc"] = ("Сведение пустоты в начале и конце трека", "Trim leading & trailing silence gaps"),
        ["MicroCrossfadeDesc"] = ("Плавный 250 мс микро-кроссфейд без щелчков", "Smooth 250 ms click-free micro-crossfade"),
        ["SilenceThreshold"] = ("Порог тишины:", "Silence threshold:"),
        ["ReanalyzeAll"] = ("Пересчитать LUFS и тишину", "Re-analyze All Tracks"),

        ["SettingsTheme"] = ("Оформление (Liquid Glass)", "Appearance (Liquid Glass)"),
        ["ThemeLight"] = ("Nordic Air (Светлая)", "Nordic Air (Light)"),
        ["ThemeDark"] = ("Nordic Night (Тёмная)", "Nordic Night (Dark)"),
        ["SettingsLanguage"] = ("Язык интерфейса", "Interface Language"),
        ["SettingsWatchedFolders"] = ("Отслеживаемые папки (авто-сканирование)", "Watched Folders (Auto-scan)"),
        ["RescanFolders"] = ("Сканировать сейчас", "Rescan Now"),
        ["HotkeysTitle"] = ("Горячие клавиши управления", "Keyboard Shortcuts"),
        ["HotkeysList"] = (
            "Space — Пауза / Воспроизведение   |   S — Стоп\n" +
            "← / → — Перемотка ±5 сек   |   Ctrl + ← / → — Пред. / След. трек\n" +
            "↑ / ↓ — Громкость ±5%   |   M — Без звука\n" +
            "R — Повтор (Выкл / Все / Один)   |   H — Случайный порядок\n" +
            "Ctrl + O — Добавить файлы   |   Ctrl + Shift + O — Добавить папку\n" +
            "Ctrl + E — Открыть эквалайзер",
            "Space — Play / Pause   |   S — Stop\n" +
            "← / → — Seek ±5s   |   Ctrl + ← / → — Previous / Next Track\n" +
            "↑ / ↓ — Volume ±5%   |   M — Mute / Unmute\n" +
            "R — Repeat (Off / All / One)   |   H — Shuffle\n" +
            "Ctrl + O — Add Audio Files   |   Ctrl + Shift + O — Add Music Folder\n" +
            "Ctrl + E — Open Equalizer"),

        ["TracksCountSuffix"] = ("треков", "tracks")
    };

    public string this[string key] => Get(key);

    public string Get(string key)
    {
        if (!Strings.TryGetValue(key, out var pair))
            return key;
        return string.Equals(Language, "EN", StringComparison.OrdinalIgnoreCase) ? pair.En : pair.Ru;
    }

    public bool IsRussian => !string.Equals(Language, "EN", StringComparison.OrdinalIgnoreCase);

    public void SetLanguage(string language)
    {
        var normalized = string.Equals(language, "EN", StringComparison.OrdinalIgnoreCase) ? "EN" : "RU";
        if (Language == normalized)
            return;
        Language = normalized;
    }

    partial void OnLanguageChanged(string value)
    {
        OnPropertyChanged(nameof(IsRussian));
        OnPropertyChanged("Item");
        OnPropertyChanged("Item[]");
    }
}
