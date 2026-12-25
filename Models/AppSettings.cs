namespace NordicAirPlayer.Models;

public sealed class AppSettings
{
    public double Volume { get; set; } = 0.72;
    public bool IsMuted { get; set; }
    public RepeatMode RepeatMode { get; set; } = RepeatMode.All;
    public bool IsShuffle { get; set; }
    public string Theme { get; set; } = "Light"; // "Light" (Nordic Air) | "Dark" (Nordic Night)
    public string Language { get; set; } = "RU"; // "RU" | "EN"
    public List<string> WatchedFolders { get; set; } = [];
    public string ActiveEqPreset { get; set; } = "Flat";
    public string ActiveRoomProfile { get; set; } = "Flat Room";
    public float[] EqGains { get; set; } = new float[10];
    public bool SilenceTrimmingEnabled { get; set; } = true;
    public double SilenceThresholdDb { get; set; } = -42.0;
    public bool AutoLufsEnabled { get; set; } = true;
    public double TargetLufs { get; set; } = -14.0;
    public bool MicroCrossfadeEnabled { get; set; } = true;
    public double CrossfadeDurationSeconds { get; set; } = 0.25;
    public double LyricOffsetSeconds { get; set; }
    public double PlaybackSpeed { get; set; } = 1.0;
    public string ActiveHeadphoneProfile { get; set; } = "None";
    public VisualizerMode VisualizerMode { get; set; } = VisualizerMode.SpectrumBars;
    public LibrarySortField SortField { get; set; } = LibrarySortField.DateAdded;
    public bool SortDescending { get; set; } = true;
    public string? LastTrackPath { get; set; }

    // Telegram Bot API channel sync
    public string TelegramBotToken { get; set; } = string.Empty;
    public string TelegramChannelId { get; set; } = string.Empty;
    public long TelegramLastUpdateId { get; set; }
    public bool TelegramAutoSyncOnStartup { get; set; }
    public List<string> DeletedPlaylistNames { get; set; } = [];

    // Telegram MTProto (WTelegramClient) full channel history sync (up to 2 GB)
    public string MtprotoApiId { get; set; } = string.Empty;
    public string MtprotoApiHash { get; set; } = string.Empty;
    public string MtprotoPhone { get; set; } = string.Empty;
    public long MtprotoChannelId { get; set; }
    public string MtprotoChannelTitle { get; set; } = string.Empty;
}
