using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using NordicAirPlayer.Models;

namespace NordicAirPlayer.Services;

public sealed record TelegramPlaylistEntry(string Name, List<string> TrackFileNames);

public sealed record TelegramPlaylistBundle(DateTime UpdatedUtc, List<TelegramPlaylistEntry> Playlists);

public sealed record TelegramTestResult(bool Ok, string Message, string? DetectedChannelId = null, string? DetectedChannelTitle = null);

public sealed record TelegramSyncResult(
    bool Ok,
    string Message,
    List<string> DownloadedTracks,
    List<string> SkippedTooLarge,
    TelegramPlaylistBundle? SyncedPlaylists,
    long NewLastUpdateId);

public sealed class TelegramSyncService
{
    public const long BotApiMaxDownloadBytes = 20L * 1024 * 1024; // 20 MB Telegram Bot API download limit
    public const long BotApiMaxUploadBytes = 50L * 1024 * 1024;   // 50 MB Telegram Bot API upload limit
    public const string PlaylistsFileName = "playlists_sync.json";

    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".flac", ".wav", ".ogg", ".m4a", ".opus", ".aac"
    };

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromMinutes(3)
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static async Task<TelegramTestResult> TestConnectionAsync(string botToken, string channelId, CancellationToken ct = default)
    {
        botToken = botToken.Trim();
        channelId = channelId.Trim();
        if (string.IsNullOrEmpty(botToken))
            return new TelegramTestResult(false, "Не указан токен бота.");

        try
        {
            using var meResp = await Http.GetAsync($"https://api.telegram.org/bot{botToken}/getMe", ct);
            var meJson = await meResp.Content.ReadAsStringAsync(ct);
            using var meDoc = JsonDocument.Parse(meJson);
            if (!meDoc.RootElement.TryGetProperty("ok", out var okProp) || !okProp.GetBoolean())
                return new TelegramTestResult(false, "Неверный токен бота.");

            string botUsername = meDoc.RootElement.GetProperty("result").TryGetProperty("username", out var u)
                ? u.GetString() ?? "bot"
                : "bot";

            if (string.IsNullOrEmpty(channelId))
            {
                // Try auto-detecting a channel from recent updates
                var detected = await TryDetectChannelAsync(botToken, ct);
                if (detected is not null)
                    return new TelegramTestResult(true, $"Бот @{botUsername} подключён. Найден канал: {detected.Value.Title} ({detected.Value.Id})", detected.Value.Id, detected.Value.Title);

                return new TelegramTestResult(true, $"Бот @{botUsername} работает! Отправь любое сообщение в канал и нажми «Проверить» снова, либо введи ID канала вручную.");
            }

            using var chatResp = await Http.GetAsync($"https://api.telegram.org/bot{botToken}/getChat?chat_id={Uri.EscapeDataString(channelId)}", ct);
            var chatJson = await chatResp.Content.ReadAsStringAsync(ct);
            using var chatDoc = JsonDocument.Parse(chatJson);
            if (!chatDoc.RootElement.TryGetProperty("ok", out var chatOk) || !chatOk.GetBoolean())
            {
                string desc = chatDoc.RootElement.TryGetProperty("description", out var d) ? d.GetString() ?? "ошибка доступа" : "ошибка доступа";
                return new TelegramTestResult(false, $"Бот @{botUsername} OK, но канал недоступен: {desc}. Добавь бота администратором в канал.");
            }

            var chatResult = chatDoc.RootElement.GetProperty("result");
            string title = chatResult.TryGetProperty("title", out var t) ? t.GetString() ?? channelId : channelId;
            string numericId = chatResult.TryGetProperty("id", out var idProp) ? idProp.GetRawText() : channelId;
            return new TelegramTestResult(true, $"Подключено: @{botUsername} → «{title}» ({numericId})", numericId, title);
        }
        catch (Exception ex)
        {
            return new TelegramTestResult(false, $"Ошибка сети: {ex.Message}");
        }
    }

    private static async Task<(string Id, string Title)?> TryDetectChannelAsync(string botToken, CancellationToken ct)
    {
        using var resp = await Http.GetAsync(
            $"https://api.telegram.org/bot{botToken}/getUpdates?allowed_updates=%5B%22channel_post%22%2C%22my_chat_member%22%5D&timeout=0",
            ct);
        var json = await resp.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("ok", out var okProp) || !okProp.GetBoolean())
            return null;
        if (!doc.RootElement.TryGetProperty("result", out var results))
            return null;

        for (int i = results.GetArrayLength() - 1; i >= 0; i--)
        {
            var upd = results[i];
            if (upd.TryGetProperty("channel_post", out var post) && post.TryGetProperty("chat", out var chat))
            {
                string id = chat.GetProperty("id").GetRawText();
                string title = chat.TryGetProperty("title", out var t) ? t.GetString() ?? id : id;
                return (id, title);
            }
            if (upd.TryGetProperty("my_chat_member", out var member) && member.TryGetProperty("chat", out var mChat))
            {
                if (mChat.TryGetProperty("type", out var typeProp) && typeProp.GetString() == "channel")
                {
                    string id = mChat.GetProperty("id").GetRawText();
                    string title = mChat.TryGetProperty("title", out var t) ? t.GetString() ?? id : id;
                    return (id, title);
                }
            }
        }

        return null;
    }

    public static async Task<TelegramSyncResult> SyncFromChannelAsync(
        string botToken,
        string channelId,
        long lastUpdateId,
        Action<string>? onStatus = null,
        CancellationToken ct = default)
    {
        botToken = botToken.Trim();
        channelId = channelId.Trim();
        var downloaded = new List<string>();
        var skippedLarge = new List<string>();
        TelegramPlaylistBundle? latestPlaylists = null;
        long newLastUpdateId = lastUpdateId;

        if (string.IsNullOrEmpty(botToken) || string.IsNullOrEmpty(channelId))
            return new TelegramSyncResult(false, "Укажи токен бота и ID канала.", downloaded, skippedLarge, null, lastUpdateId);

        AppPaths.EnsureCreated();

        try
        {
            long offset = lastUpdateId > 0 ? lastUpdateId + 1 : 0;
            string url = $"https://api.telegram.org/bot{botToken}/getUpdates?offset={offset}&allowed_updates=%5B%22channel_post%22%2C%22edited_channel_post%22%5D&timeout=0";
            onStatus?.Invoke("Проверка новых сообщений в Telegram...");

            using var resp = await Http.GetAsync(url, ct);
            var json = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("ok", out var okProp) || !okProp.GetBoolean())
            {
                string desc = doc.RootElement.TryGetProperty("description", out var d) ? d.GetString() ?? "ошибка API" : "ошибка API";
                return new TelegramSyncResult(false, $"Telegram API: {desc}", downloaded, skippedLarge, null, lastUpdateId);
            }

            if (!doc.RootElement.TryGetProperty("result", out var results) || results.GetArrayLength() == 0)
                return new TelegramSyncResult(true, "Новых треков и плейлистов нет.", downloaded, skippedLarge, null, lastUpdateId);

            foreach (var upd in results.EnumerateArray())
            {
                long updateId = upd.GetProperty("update_id").GetInt64();
                if (updateId > newLastUpdateId)
                    newLastUpdateId = updateId;

                JsonElement post;
                if (upd.TryGetProperty("channel_post", out var cp))
                    post = cp;
                else if (upd.TryGetProperty("edited_channel_post", out var ecp))
                    post = ecp;
                else
                    continue;

                if (!post.TryGetProperty("chat", out var chat) || !IsMatchingChannel(chat, channelId))
                    continue;

                // 1. Audio post
                if (post.TryGetProperty("audio", out var audio))
                {
                    await TryDownloadAudioElementAsync(botToken, audio, isAudioElement: true, downloaded, skippedLarge, onStatus, ct);
                    continue;
                }

                // 2. Document post (either audio file or playlists_sync.json)
                if (post.TryGetProperty("document", out var document))
                {
                    string fileName = document.TryGetProperty("file_name", out var fn) ? fn.GetString() ?? string.Empty : string.Empty;
                    if (string.Equals(fileName, PlaylistsFileName, StringComparison.OrdinalIgnoreCase))
                    {
                        var bundle = await TryDownloadPlaylistsBundleAsync(botToken, document, onStatus, ct);
                        if (bundle is not null)
                            latestPlaylists = bundle;
                    }
                    else
                    {
                        string ext = Path.GetExtension(fileName);
                        if (AudioExtensions.Contains(ext))
                            await TryDownloadAudioElementAsync(botToken, document, isAudioElement: false, downloaded, skippedLarge, onStatus, ct);
                    }
                }
            }

            var parts = new List<string>();
            if (downloaded.Count > 0) parts.Add($"скачано треков: {downloaded.Count}");
            if (latestPlaylists is not null) parts.Add($"обновлены плейлисты ({latestPlaylists.Playlists.Count})");
            if (skippedLarge.Count > 0) parts.Add($"пропущено > 20 МБ: {skippedLarge.Count}");

            string msg = parts.Count > 0
                ? $"Синхронизация завершена: {string.Join(", ", parts)}."
                : "Новых аудиофайлов в канале не найдено.";

            return new TelegramSyncResult(true, msg, downloaded, skippedLarge, latestPlaylists, newLastUpdateId);
        }
        catch (Exception ex)
        {
            return new TelegramSyncResult(false, $"Ошибка синхронизации: {ex.Message}", downloaded, skippedLarge, latestPlaylists, lastUpdateId);
        }
    }

    public static async Task<(bool Ok, string Message)> UploadPlaylistsAsync(
        string botToken,
        string channelId,
        IEnumerable<PlaylistModel> playlists,
        CancellationToken ct = default)
    {
        botToken = botToken.Trim();
        channelId = channelId.Trim();
        if (string.IsNullOrEmpty(botToken) || string.IsNullOrEmpty(channelId))
            return (false, "Укажи токен бота и ID канала.");

        try
        {
            var bundle = new TelegramPlaylistBundle(
                DateTime.UtcNow,
                playlists.Select(p => new TelegramPlaylistEntry(
                    p.Name,
                    p.TrackPaths.Select(Path.GetFileName).Where(n => !string.IsNullOrEmpty(n)).Select(n => n!).ToList()
                )).ToList());

            string json = JsonSerializer.Serialize(bundle, JsonOptions);
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent(channelId), "chat_id");
            form.Add(new StringContent($"Плейлисты Music • {bundle.Playlists.Count} шт. ({DateTime.Now:dd.MM.yyyy HH:mm})"), "caption");
            var fileContent = new ByteArrayContent(Encoding.UTF8.GetBytes(json));
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            form.Add(fileContent, "document", PlaylistsFileName);

            using var resp = await Http.PostAsync($"https://api.telegram.org/bot{botToken}/sendDocument", form, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("ok", out var okProp) || !okProp.GetBoolean())
            {
                string desc = doc.RootElement.TryGetProperty("description", out var d) ? d.GetString() ?? "ошибка" : "ошибка";
                return (false, $"Не удалось отправить плейлисты: {desc}");
            }

            return (true, $"Плейлисты выгружены в канал ({bundle.Playlists.Count} шт.).");
        }
        catch (Exception ex)
        {
            return (false, $"Ошибка выгрузки плейлистов: {ex.Message}");
        }
    }

    public static async Task<(bool Ok, string Message)> UploadTrackAsync(
        string botToken,
        string channelId,
        TrackItem track,
        CancellationToken ct = default)
    {
        botToken = botToken.Trim();
        channelId = channelId.Trim();
        if (string.IsNullOrEmpty(botToken) || string.IsNullOrEmpty(channelId))
            return (false, "Укажи токен бота и ID канала.");

        if (!File.Exists(track.FilePath))
            return (false, $"Файл не найден: {track.FilePath}");

        var info = new FileInfo(track.FilePath);
        if (info.Length > BotApiMaxUploadBytes)
            return (false, $"Файл «{info.Name}» больше 50 МБ — лимит Bot API.");

        try
        {
            await using var fs = File.OpenRead(track.FilePath);
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent(channelId), "chat_id");
            if (!string.IsNullOrWhiteSpace(track.Title))
                form.Add(new StringContent(track.Title), "title");
            if (!string.IsNullOrWhiteSpace(track.Artist))
                form.Add(new StringContent(track.Artist), "performer");

            var streamContent = new StreamContent(fs);
            streamContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            form.Add(streamContent, "audio", info.Name);

            using var resp = await Http.PostAsync($"https://api.telegram.org/bot{botToken}/sendAudio", form, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("ok", out var okProp) || !okProp.GetBoolean())
            {
                string desc = doc.RootElement.TryGetProperty("description", out var d) ? d.GetString() ?? "ошибка" : "ошибка";
                return (false, $"Ошибка отправки «{info.Name}»: {desc}");
            }

            string warning = info.Length > BotApiMaxDownloadBytes
                ? " (внимание: > 20 МБ, другой ПК через Bot API скачать не сможет)"
                : string.Empty;
            return (true, $"Отправлен «{track.Title}»{warning}");
        }
        catch (Exception ex)
        {
            return (false, $"Ошибка отправки: {ex.Message}");
        }
    }

    private static bool IsMatchingChannel(JsonElement chat, string configuredChannelId)
    {
        string idStr = chat.TryGetProperty("id", out var idProp) ? idProp.GetRawText() : string.Empty;
        if (string.Equals(idStr, configuredChannelId, StringComparison.OrdinalIgnoreCase))
            return true;

        if (chat.TryGetProperty("username", out var usernameProp))
        {
            string username = usernameProp.GetString() ?? string.Empty;
            string normalizedConfigured = configuredChannelId.TrimStart('@');
            if (!string.IsNullOrEmpty(username) && string.Equals(username, normalizedConfigured, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static async Task TryDownloadAudioElementAsync(
        string botToken,
        JsonElement element,
        bool isAudioElement,
        List<string> downloaded,
        List<string> skippedLarge,
        Action<string>? onStatus,
        CancellationToken ct)
    {
        string fileId = element.GetProperty("file_id").GetString() ?? string.Empty;
        if (string.IsNullOrEmpty(fileId))
            return;

        long fileSize = element.TryGetProperty("file_size", out var fsProp) ? fsProp.GetInt64() : 0;
        string rawName = element.TryGetProperty("file_name", out var fnProp) ? fnProp.GetString() ?? string.Empty : string.Empty;
        if (string.IsNullOrWhiteSpace(rawName) && isAudioElement)
        {
            string title = element.TryGetProperty("title", out var tProp) ? tProp.GetString() ?? "track" : "track";
            string performer = element.TryGetProperty("performer", out var pProp) ? pProp.GetString() ?? string.Empty : string.Empty;
            rawName = string.IsNullOrWhiteSpace(performer) ? $"{title}.mp3" : $"{performer} - {title}.mp3";
        }
        if (string.IsNullOrWhiteSpace(rawName))
            rawName = $"{fileId[..Math.Min(12, fileId.Length)]}.mp3";

        string safeName = SanitizeFileName(rawName);
        if (fileSize > BotApiMaxDownloadBytes)
        {
            skippedLarge.Add(safeName);
            return;
        }

        string destPath = Path.Combine(AppPaths.TelegramCacheDir, safeName);
        if (File.Exists(destPath) && new FileInfo(destPath).Length > 0)
        {
            // Already cached locally, still report path so library ensures it's imported
            downloaded.Add(destPath);
            return;
        }

        onStatus?.Invoke($"Скачивание: {safeName}...");
        var bytes = await DownloadTelegramFileAsync(botToken, fileId, ct);
        if (bytes is null || bytes.Length == 0)
            return;

        await File.WriteAllBytesAsync(destPath, bytes, ct);
        downloaded.Add(destPath);
    }

    private static async Task<TelegramPlaylistBundle?> TryDownloadPlaylistsBundleAsync(
        string botToken,
        JsonElement document,
        Action<string>? onStatus,
        CancellationToken ct)
    {
        string fileId = document.GetProperty("file_id").GetString() ?? string.Empty;
        if (string.IsNullOrEmpty(fileId))
            return null;

        onStatus?.Invoke("Загрузка плейлистов из канала...");
        var bytes = await DownloadTelegramFileAsync(botToken, fileId, ct);
        if (bytes is null || bytes.Length == 0)
            return null;

        try
        {
            string json = Encoding.UTF8.GetString(bytes);
            return JsonSerializer.Deserialize<TelegramPlaylistBundle>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static async Task<byte[]?> DownloadTelegramFileAsync(string botToken, string fileId, CancellationToken ct)
    {
        using var fileMetaResp = await Http.GetAsync($"https://api.telegram.org/bot{botToken}/getFile?file_id={Uri.EscapeDataString(fileId)}", ct);
        var metaJson = await fileMetaResp.Content.ReadAsStringAsync(ct);
        using var metaDoc = JsonDocument.Parse(metaJson);
        if (!metaDoc.RootElement.TryGetProperty("ok", out var okProp) || !okProp.GetBoolean())
            return null;

        string? filePath = metaDoc.RootElement.GetProperty("result").TryGetProperty("file_path", out var fp)
            ? fp.GetString()
            : null;
        if (string.IsNullOrEmpty(filePath))
            return null;

        return await Http.GetByteArrayAsync($"https://api.telegram.org/file/bot{botToken}/{filePath}", ct);
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (char c in name)
            sb.Append(invalid.Contains(c) ? '_' : c);
        return sb.ToString().Trim();
    }
}
