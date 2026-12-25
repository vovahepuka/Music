namespace NordicAirPlayer.Services;

public static class AppPaths
{
    public static string DataRoot { get; } = Path.Combine(
#if __ANDROID__
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
#else
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
#endif
        "NordicAirPlayer");

    public static string CoversDir { get; } = Path.Combine(DataRoot, "Covers");
    public static string SampleMusicDir { get; } = Path.Combine(DataRoot, "SampleMusic");
    public static string TelegramCacheDir { get; } = Path.Combine(DataRoot, "TelegramCache");
    public static string LyricsCacheDir { get; } = Path.Combine(DataRoot, "LyricsCache");
    public static string TelegramSessionFile { get; } = Path.Combine(DataRoot, "telegram.session");
    public static string TelegramCatalogFile { get; } = Path.Combine(DataRoot, "telegram_catalog.json");
    public static string SettingsFile { get; } = Path.Combine(DataRoot, "settings.json");
    public static string LibraryFile { get; } = Path.Combine(DataRoot, "library.json");
    public static string PlaylistsFile { get; } = Path.Combine(DataRoot, "playlists.json");
    public static string HistoryFile { get; } = Path.Combine(DataRoot, "history.json");

    public static void EnsureCreated()
    {
        Directory.CreateDirectory(DataRoot);
        Directory.CreateDirectory(CoversDir);
        Directory.CreateDirectory(SampleMusicDir);
        Directory.CreateDirectory(TelegramCacheDir);
        Directory.CreateDirectory(LyricsCacheDir);
    }
}
