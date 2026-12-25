using CommunityToolkit.Mvvm.ComponentModel;
using System.Text.Json.Serialization;

namespace NordicAirPlayer.Models;

public enum RepeatMode
{
    Off,
    All,
    One
}

public enum LibrarySortField
{
    Title,
    Artist,
    Album,
    Duration,
    DateAdded,
    Loudness
}

public enum VisualizerMode
{
    SpectrumBars,
    LiquidWave,
    Oscilloscope
}

public partial class TrackItem : ObservableObject
{
    [ObservableProperty]
    private string _filePath = string.Empty;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _artist = "Unknown Artist";

    [ObservableProperty]
    private string _album = "Unknown Album";

    [ObservableProperty]
    private int _trackNumber;

    [ObservableProperty]
    private double _durationSeconds;

    [ObservableProperty]
    private string? _coverPath;

    [ObservableProperty]
    private double _integratedLufs = -14.0;

    [ObservableProperty]
    private double _trimStartSeconds;

    [ObservableProperty]
    private double _trimEndSeconds;

    [ObservableProperty]
    private float[] _waveformPeaks = [];

    [ObservableProperty]
    private DateTime _dateAdded = DateTime.UtcNow;

    [ObservableProperty]
    private bool _isFavorite;

    [ObservableProperty]
    private bool _isAnalyzed;

    [ObservableProperty]
    private double _estimatedBpm = 110.0;

    [ObservableProperty]
    private double _energyScore = 0.5;

    [ObservableProperty]
    private double _lyricOffsetSeconds;

    [ObservableProperty]
    [property: JsonIgnore]
    private bool _isPlaying;

    [ObservableProperty]
    [property: JsonIgnore]
    private bool _isCurrent;

    [ObservableProperty]
    [property: JsonIgnore]
    private int _displayIndex;

    [JsonIgnore]
    public string DurationFormatted => FormatTime(DurationSeconds);

    [JsonIgnore]
    public string LufsFormatted => $"{IntegratedLufs:0.0} LUFS";

    [JsonIgnore]
    public bool IsLoudPeak => IntegratedLufs > -13.0;

    [JsonIgnore]
    public double TrimmedSilenceSeconds =>
        Math.Max(0, TrimStartSeconds) + Math.Max(0, DurationSeconds - (TrimEndSeconds > 0 ? TrimEndSeconds : DurationSeconds));

    partial void OnDurationSecondsChanged(double value)
    {
        OnPropertyChanged(nameof(DurationFormatted));
        OnPropertyChanged(nameof(TrimmedSilenceSeconds));
    }

    partial void OnIntegratedLufsChanged(double value)
    {
        OnPropertyChanged(nameof(LufsFormatted));
        OnPropertyChanged(nameof(IsLoudPeak));
    }

    partial void OnTrimStartSecondsChanged(double value) => OnPropertyChanged(nameof(TrimmedSilenceSeconds));
    partial void OnTrimEndSecondsChanged(double value) => OnPropertyChanged(nameof(TrimmedSilenceSeconds));

    public static string FormatTime(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0)
            seconds = 0;
        var ts = TimeSpan.FromSeconds(seconds);
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours}:{ts.Minutes:D2}:{ts.Seconds:D2}"
            : $"{ts.Minutes}:{ts.Seconds:D2}";
    }
}
