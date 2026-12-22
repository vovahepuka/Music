using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;

namespace NordicAirPlayer.Services;

public partial class LyricLine : ObservableObject
{
    public double TimeSeconds { get; init; }
    public string Text { get; init; } = string.Empty;
    public string TimeFormatted => Models.TrackItem.FormatTime(TimeSeconds);

    [ObservableProperty]
    private bool _isActive;
}

public static partial class LyricsService
{
    [GeneratedRegex(@"\[(\d{1,3}):(\d{2})(?:[.:](\d{1,3}))?\]")]
    private static partial Regex LrcTimestampRegex();

    public static string? FindSidecarLrcPath(string audioFilePath)
    {
        if (string.IsNullOrWhiteSpace(audioFilePath))
            return null;

        string? dir = Path.GetDirectoryName(audioFilePath);
        string name = Path.GetFileNameWithoutExtension(audioFilePath);
        if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(name))
            return null;

        string lrcPath = Path.Combine(dir, name + ".lrc");
        return File.Exists(lrcPath) ? lrcPath : null;
    }

    public static List<LyricLine> ParseLrcFile(string lrcPath)
    {
        if (!File.Exists(lrcPath))
            return [];

        return ParseLrcContent(File.ReadAllText(lrcPath));
    }

    public static List<LyricLine> ParseLrcContent(string content)
    {
        var result = new List<LyricLine>();
        if (string.IsNullOrWhiteSpace(content))
            return result;

        foreach (var rawLine in content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var matches = LrcTimestampRegex().Matches(rawLine);
            if (matches.Count == 0)
                continue;

            string text = LrcTimestampRegex().Replace(rawLine, string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(text))
                text = "♪";

            foreach (Match m in matches)
            {
                if (!int.TryParse(m.Groups[1].Value, out int min)) continue;
                if (!int.TryParse(m.Groups[2].Value, out int sec)) continue;

                double frac = 0;
                if (m.Groups[3].Success)
                {
                    string fStr = m.Groups[3].Value;
                    if (double.TryParse("0." + fStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double fVal))
                        frac = fVal;
                }

                result.Add(new LyricLine
                {
                    TimeSeconds = min * 60.0 + sec + frac,
                    Text = text
                });
            }
        }

        result.Sort((a, b) => a.TimeSeconds.CompareTo(b.TimeSeconds));
        return result;
    }
}
