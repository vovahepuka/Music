using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace NordicAirPlayer.Services;

public sealed record UpdateCheckResult(
    bool Ok,
    bool HasUpdate,
    string LatestVersion,
    string ReleaseUrl,
    string Message);

public static class UpdateCheckService
{
    public const string CurrentVersion = "1.4.0";
    public const string ReleasesPageUrl = "https://github.com/vovahepuka/Music/releases";
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/vovahepuka/Music/releases/latest";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    static UpdateCheckService()
    {
        try
        {
            Http.DefaultRequestHeaders.UserAgent.ParseAdd($"MusicPlayer/{CurrentVersion} ({ReleasesPageUrl})");
            Http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        }
        catch { }
    }

    public static async Task<UpdateCheckResult> CheckLatestAsync(CancellationToken ct = default)
    {
        try
        {
            using var resp = await Http.GetAsync(LatestReleaseApiUrl, ct);
            if (resp.StatusCode == HttpStatusCode.NotFound)
            {
                return new UpdateCheckResult(
                    Ok: true,
                    HasUpdate: false,
                    LatestVersion: CurrentVersion,
                    ReleaseUrl: ReleasesPageUrl,
                    Message: $"Релизов пока нет (установлена {CurrentVersion}).");
            }

            if (!resp.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(
                    Ok: false,
                    HasUpdate: false,
                    LatestVersion: CurrentVersion,
                    ReleaseUrl: ReleasesPageUrl,
                    Message: $"Ошибка проверки: HTTP {(int)resp.StatusCode}");
            }

            var json = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            string rawTag = root.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() ?? string.Empty : string.Empty;
            string htmlUrl = root.TryGetProperty("html_url", out var urlProp) ? urlProp.GetString() ?? ReleasesPageUrl : ReleasesPageUrl;

            string normalizedLatest = rawTag.Trim().TrimStart('v', 'V');
            bool hasUpdate = IsNewerVersion(normalizedLatest, CurrentVersion);

            string msg = hasUpdate
                ? $"Доступна новая версия: {normalizedLatest} (у тебя {CurrentVersion})"
                : $"У тебя актуальная версия ({CurrentVersion})";

            return new UpdateCheckResult(true, hasUpdate, string.IsNullOrEmpty(normalizedLatest) ? rawTag : normalizedLatest, htmlUrl, msg);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(
                Ok: false,
                HasUpdate: false,
                LatestVersion: CurrentVersion,
                ReleaseUrl: ReleasesPageUrl,
                Message: $"Не удалось проверить обновления: {ex.Message}");
        }
    }

    private static bool IsNewerVersion(string latestRaw, string currentRaw)
    {
        if (!Version.TryParse(latestRaw, out var latest))
            return false;
        if (!Version.TryParse(currentRaw, out var current))
            return false;
        return latest > current;
    }
}
