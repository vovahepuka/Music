using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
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
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };

    static LyricsService()
    {
        try { Http.DefaultRequestHeaders.UserAgent.ParseAdd("MusicPlayer/1.3.0 (https://github.com/vovahepuka/Music)"); }
        catch { }
    }

    [GeneratedRegex(@"\[(\d{1,3}):(\d{2})(?:[.:](\d{1,3}))?\]")]
    private static partial Regex LrcTimestampRegex();

    public static string GetCachedLrcPath(string audioFilePath)
    {
        AppPaths.EnsureCreated();
        string baseName = Path.GetFileNameWithoutExtension(audioFilePath);
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(baseName.Length);
        foreach (char c in baseName)
            sb.Append(invalid.Contains(c) ? '_' : c);
        return Path.Combine(AppPaths.LyricsCacheDir, sb.ToString().Trim() + ".lrc");
    }

    public static string? FindSidecarLrcPath(string audioFilePath)
    {
        if (string.IsNullOrWhiteSpace(audioFilePath))
            return null;

        string? dir = Path.GetDirectoryName(audioFilePath);
        string name = Path.GetFileNameWithoutExtension(audioFilePath);
        if (!string.IsNullOrEmpty(dir) && !string.IsNullOrEmpty(name))
        {
            string lrcPath = Path.Combine(dir, name + ".lrc");
            if (File.Exists(lrcPath))
                return lrcPath;
        }

        string cached = GetCachedLrcPath(audioFilePath);
        return File.Exists(cached) ? cached : null;
    }

    public static async Task<(List<LyricLine> Lines, string Source)> FetchFromLrclibAsync(
        string artist,
        string title,
        double durationSeconds,
        string audioFilePath,
        CancellationToken ct = default)
    {
        string cleanTitle = CleanQuery(title);
        string cleanArtist = CleanQuery(artist);
        if (string.Equals(cleanArtist, "Unknown Artist", StringComparison.OrdinalIgnoreCase))
            cleanArtist = string.Empty;

        try
        {
            // 1. Exact lookup on lrclib.net
            if (!string.IsNullOrEmpty(cleanTitle))
            {
                string url = $"https://lrclib.net/api/get?track_name={Uri.EscapeDataString(cleanTitle)}";
                if (!string.IsNullOrEmpty(cleanArtist))
                    url += $"&artist_name={Uri.EscapeDataString(cleanArtist)}";
                if (durationSeconds > 10)
                    url += $"&duration={(int)Math.Round(durationSeconds)}";

                using var resp = await Http.GetAsync(url, ct);
                if (resp.IsSuccessStatusCode)
                {
                    var body = await resp.Content.ReadAsStringAsync(ct);
                    var parsed = TryExtractSyncedOrPlain(body, audioFilePath);
                    if (parsed.Count > 0)
                        return (parsed, "LRCLIB");
                }
            }

            // 2. Fallback fuzzy search
            string query = string.IsNullOrEmpty(cleanArtist) ? cleanTitle : $"{cleanArtist} {cleanTitle}";
            if (!string.IsNullOrWhiteSpace(query))
            {
                using var sResp = await Http.GetAsync($"https://lrclib.net/api/search?q={Uri.EscapeDataString(query)}", ct);
                if (sResp.IsSuccessStatusCode)
                {
                    var sBody = await sResp.Content.ReadAsStringAsync(ct);
                    using var doc = JsonDocument.Parse(sBody);
                    if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
                    {
                        foreach (var item in doc.RootElement.EnumerateArray())
                        {
                            var synced = item.TryGetProperty("syncedLyrics", out var sl) ? sl.GetString() : null;
                            if (!string.IsNullOrWhiteSpace(synced))
                            {
                                SaveToCache(audioFilePath, synced);
                                return (ParseLrcContent(synced), "LRCLIB");
                            }
                        }
                        var first = doc.RootElement[0];
                        var plain = first.TryGetProperty("plainLyrics", out var pl) ? pl.GetString() : null;
                        if (!string.IsNullOrWhiteSpace(plain))
                            return (ParsePlainLyrics(plain), "LRCLIB (без тайминга)");
                    }
                }
            }
        }
        catch { }

        return ([], "Текст не найден");
    }

    private static List<LyricLine> TryExtractSyncedOrPlain(string json, string audioFilePath)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var synced = doc.RootElement.TryGetProperty("syncedLyrics", out var sl) ? sl.GetString() : null;
            if (!string.IsNullOrWhiteSpace(synced))
            {
                SaveToCache(audioFilePath, synced);
                return ParseLrcContent(synced);
            }

            var plain = doc.RootElement.TryGetProperty("plainLyrics", out var pl) ? pl.GetString() : null;
            if (!string.IsNullOrWhiteSpace(plain))
                return ParsePlainLyrics(plain);
        }
        catch { }
        return [];
    }

    private static List<LyricLine> ParsePlainLyrics(string plain)
    {
        var result = new List<LyricLine>();
        double t = 0;
        foreach (var line in plain.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            result.Add(new LyricLine { TimeSeconds = t, Text = line.Trim() });
            t += 4.0;
        }
        return result;
    }

    private static void SaveToCache(string audioFilePath, string lrcContent)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(audioFilePath)) return;
            File.WriteAllText(GetCachedLrcPath(audioFilePath), lrcContent, Encoding.UTF8);
        }
        catch { }
    }

    private static string CleanQuery(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string s = raw.Trim();
        foreach (var noise in new[] { "(TuneMir.com)", "[audiovk.com]", "(zvukoff.ru)", "(mp3party.net)" })
            s = s.Replace(noise, string.Empty, StringComparison.OrdinalIgnoreCase);
        // Strip leading track numbers like "01 "
        s = Regex.Replace(s, @"^\d{1,2}\s*[-.]?\s+", string.Empty);
        return s.Trim();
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
