using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NordicAirPlayer.Services;

public static partial class OnlineCoverService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };

    static OnlineCoverService()
    {
        try { Http.DefaultRequestHeaders.UserAgent.ParseAdd("MusicPlayer/1.3.1 (https://github.com/vovahepuka/Music)"); }
        catch { }
    }

    [GeneratedRegex(@"^\d{1,2}\s*[-.]?\s+")]
    private static partial Regex LeadingTrackNumRegex();

    public static async Task<string?> FetchAndSaveCoverAsync(
        string? artist,
        string? title,
        CancellationToken ct = default)
    {
        string cleanTitle = CleanQuery(title);
        string cleanArtist = CleanQuery(artist);
        if (string.Equals(cleanArtist, "Unknown Artist", StringComparison.OrdinalIgnoreCase))
            cleanArtist = string.Empty;

        string query = string.IsNullOrEmpty(cleanArtist) ? cleanTitle : $"{cleanArtist} {cleanTitle}";
        if (string.IsNullOrWhiteSpace(query))
            return null;

        AppPaths.EnsureCreated();
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(query.ToLowerInvariant())))[..16];
        string destPath = Path.Combine(AppPaths.CoversDir, $"online_{hash}.jpg");
        if (File.Exists(destPath) && new FileInfo(destPath).Length > 1000)
            return destPath;

        string? imageUrl = await TryItunesAsync(query, ct)
                           ?? await TryDeezerAsync(query, ct);

        if (string.IsNullOrWhiteSpace(imageUrl))
            return null;

        try
        {
            var bytes = await Http.GetByteArrayAsync(imageUrl, ct);
            if (bytes.Length < 1000)
                return null;

            await File.WriteAllBytesAsync(destPath, bytes, ct);
            return destPath;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<string?> TryItunesAsync(string query, CancellationToken ct)
    {
        try
        {
            string url = $"https://itunes.apple.com/search?term={Uri.EscapeDataString(query)}&entity=song&limit=3";
            using var resp = await Http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode)
                return null;

            var json = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0)
                return null;

            foreach (var item in results.EnumerateArray())
            {
                if (item.TryGetProperty("artworkUrl100", out var artProp))
                {
                    string? art = artProp.GetString();
                    if (!string.IsNullOrWhiteSpace(art))
                        return art.Replace("100x100bb", "600x600bb", StringComparison.OrdinalIgnoreCase);
                }
            }
        }
        catch { }
        return null;
    }

    private static async Task<string?> TryDeezerAsync(string query, CancellationToken ct)
    {
        try
        {
            string url = $"https://api.deezer.com/search?q={Uri.EscapeDataString(query)}&limit=3";
            using var resp = await Http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode)
                return null;

            var json = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.GetArrayLength() == 0)
                return null;

            foreach (var item in data.EnumerateArray())
            {
                if (item.TryGetProperty("album", out var album))
                {
                    if (album.TryGetProperty("cover_big", out var big) && !string.IsNullOrWhiteSpace(big.GetString()))
                        return big.GetString();
                    if (album.TryGetProperty("cover_medium", out var med) && !string.IsNullOrWhiteSpace(med.GetString()))
                        return med.GetString();
                }
            }
        }
        catch { }
        return null;
    }

    private static string CleanQuery(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string s = raw.Trim();
        foreach (var noise in new[] { "(TuneMir.com)", "[audiovk.com]", "(zvukoff.ru)", "(mp3party.net)" })
            s = s.Replace(noise, string.Empty, StringComparison.OrdinalIgnoreCase);
        s = LeadingTrackNumRegex().Replace(s, string.Empty);
        return s.Trim();
    }
}
