using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using NordicAirPlayer.Models;

namespace NordicAirPlayer.Services;

public sealed record TelegramPlaylistEntry(
    string Name,
    List<string> TrackFileNames,
    string? CoverFileId = null,
    string? CoverFileName = null);

public sealed record TelegramPlaylistBundle(
    DateTime UpdatedUtc,
    List<TelegramPlaylistEntry> Playlists,
    Dictionary<string, string>? PlaylistCovers = null);

public sealed record TelegramCatalogTrack(
    string FileName,
    string Title,
    string Artist,
    string FileId,
    long FileSize,
    string? CoverFileId = null,
    string? CoverFileName = null,
    double IntegratedLufs = -14.0,
    double TrimStartSeconds = 0.0,
    double TrimEndSeconds = 0.0,
    double LyricOffsetSeconds = 0.0);

public sealed record TelegramLibraryCatalog(
    DateTime UpdatedUtc,
    List<TelegramCatalogTrack> Tracks,
    List<TelegramPlaylistEntry> Playlists);

public sealed record TelegramUploadTrackResult(
    bool Ok,
    string Message,
    TelegramCatalogTrack? TrackEntry = null);

public sealed record TelegramTestResult(bool Ok, string Message, string? DetectedChannelId = null, string? DetectedChannelTitle = null);

public sealed record TelegramSyncResult(
    bool Ok,
    string Message,
    List<string> DownloadedTracks,
    List<string> SkippedTooLarge,
    TelegramPlaylistBundle? SyncedPlaylists,
    long NewLastUpdateId,
    int NewlyDiscoveredCatalogTracks = 0,
    Dictionary<string, string>? TrackCoversByFileName = null,
    List<TelegramCatalogTrack>? CatalogTracks = null);

public sealed class TelegramSyncService
{
    public const long BotApiMaxDownloadBytes = 20L * 1024 * 1024; // 20 MB Telegram Bot API download limit
    public const long BotApiMaxUploadBytes = 50L * 1024 * 1024;   // 50 MB Telegram Bot API upload limit
    public const string PlaylistsFileName = "playlists_sync.json";
    public const string CatalogFileName = "library_catalog.json";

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

    public static List<TelegramCatalogTrack> LoadLocalCatalogTracks()
    {
        try
        {
            if (File.Exists(AppPaths.TelegramCatalogFile))
            {
                var json = File.ReadAllText(AppPaths.TelegramCatalogFile);
                return JsonSerializer.Deserialize<List<TelegramCatalogTrack>>(json, JsonOptions) ?? [];
            }
        }
        catch { }
        return [];
    }

    public static void SaveLocalCatalogTracks(IEnumerable<TelegramCatalogTrack> tracks)
    {
        try
        {
            AppPaths.EnsureCreated();
            var deduped = tracks
                .Where(t => !string.IsNullOrWhiteSpace(t.FileId) && !string.IsNullOrWhiteSpace(t.FileName))
                .GroupBy(t => t.FileName, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.Last())
                .ToList();
            File.WriteAllText(AppPaths.TelegramCatalogFile, JsonSerializer.Serialize(deduped, JsonOptions));
        }
        catch { }
    }

    public static void UpsertLocalCatalogTrack(TelegramCatalogTrack track)
    {
        var list = LoadLocalCatalogTracks();
        list.RemoveAll(t => string.Equals(t.FileName, track.FileName, StringComparison.OrdinalIgnoreCase));
        list.Add(track);
        SaveLocalCatalogTracks(list);
    }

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

    /// <summary>
    /// Syncs from Telegram channel using BOTH:
    /// 1) The pinned library_catalog.json message (permanent file_ids — works forever on any new PC/phone!).
    /// 2) Recent channel_post updates via getUpdates WITHOUT acknowledging offset, so devices don't steal updates from each other.
    /// </summary>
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
        var trackCovers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var playlistCovers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var newlyDownloadedCount = 0;
        var catalogDiscoveredCount = 0;
        TelegramPlaylistBundle? latestPlaylists = null;
        long newLastUpdateId = lastUpdateId;

        if (string.IsNullOrEmpty(botToken) || string.IsNullOrEmpty(channelId))
            return new TelegramSyncResult(false, "Укажи токен бота и ID канала.", downloaded, skippedLarge, null, lastUpdateId);

        AppPaths.EnsureCreated();
        var localCatalog = LoadLocalCatalogTracks();
        var catalogByName = localCatalog.ToDictionary(t => t.FileName, StringComparer.OrdinalIgnoreCase);

        try
        {
            // STEP 1: Read pinned library_catalog.json via getChat (works on ANY new device forever!)
            onStatus?.Invoke("Проверка закреплённого каталога в канале...");
            var pinnedCatalog = await TryFetchPinnedCatalogAsync(botToken, channelId, onStatus, ct);
            if (pinnedCatalog is not null)
            {
                await DownloadCatalogCoversAsync(botToken, pinnedCatalog, trackCovers, playlistCovers, onStatus, ct);
                latestPlaylists = new TelegramPlaylistBundle(pinnedCatalog.UpdatedUtc, pinnedCatalog.Playlists, playlistCovers);
                foreach (var entry in pinnedCatalog.Tracks)
                {
                    if (!catalogByName.ContainsKey(entry.FileName))
                        catalogDiscoveredCount++;
                    catalogByName[entry.FileName] = entry;

                    string safeName = SanitizeFileName(entry.FileName);
                    if (entry.FileSize > BotApiMaxDownloadBytes)
                    {
                        if (!skippedLarge.Contains(safeName, StringComparer.OrdinalIgnoreCase))
                            skippedLarge.Add(safeName);
                        continue;
                    }

                    string destPath = Path.Combine(AppPaths.TelegramCacheDir, safeName);
                    if (File.Exists(destPath) && new FileInfo(destPath).Length > 0)
                    {
                        if (!downloaded.Contains(destPath, StringComparer.OrdinalIgnoreCase))
                            downloaded.Add(destPath);
                        continue;
                    }

                    onStatus?.Invoke($"Скачивание из каталога: {safeName}...");
                    var bytes = await DownloadTelegramFileAsync(botToken, entry.FileId, ct);
                    if (bytes is not null && bytes.Length > 0)
                    {
                        await File.WriteAllBytesAsync(destPath, bytes, ct);
                        downloaded.Add(destPath);
                        newlyDownloadedCount++;
                    }
                }
            }

            // STEP 2: Check recent getUpdates WITHOUT advancing offset so other devices still see them!
            onStatus?.Invoke("Проверка свежих сообщений в канале...");
            string url = $"https://api.telegram.org/bot{botToken}/getUpdates?allowed_updates=%5B%22channel_post%22%2C%22edited_channel_post%22%5D&timeout=0";
            using var resp = await Http.GetAsync(url, ct);
            var json = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("ok", out var okProp) && okProp.GetBoolean()
                && doc.RootElement.TryGetProperty("result", out var results))
            {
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

                    if (post.TryGetProperty("audio", out var audio))
                    {
                        var (path, catTrack, wasNew) = await TryDownloadAudioElementAsync(botToken, audio, isAudioElement: true, skippedLarge, onStatus, ct);
                        if (catTrack is not null)
                        {
                            if (!catalogByName.ContainsKey(catTrack.FileName))
                                catalogDiscoveredCount++;
                            catalogByName[catTrack.FileName] = catTrack;
                        }
                        if (path is not null && !downloaded.Contains(path, StringComparer.OrdinalIgnoreCase))
                            downloaded.Add(path);
                        if (wasNew) newlyDownloadedCount++;
                        continue;
                    }

                    if (post.TryGetProperty("document", out var document))
                    {
                        string fileName = document.TryGetProperty("file_name", out var fn) ? fn.GetString() ?? string.Empty : string.Empty;
                        if (string.Equals(fileName, CatalogFileName, StringComparison.OrdinalIgnoreCase))
                        {
                            var cat = await TryDownloadJsonDocumentAsync<TelegramLibraryCatalog>(botToken, document, onStatus, ct);
                            if (cat is not null)
                            {
                                latestPlaylists = new TelegramPlaylistBundle(cat.UpdatedUtc, cat.Playlists);
                                foreach (var entry in cat.Tracks)
                                {
                                    catalogByName[entry.FileName] = entry;
                                    string safeName = SanitizeFileName(entry.FileName);
                                    if (entry.FileSize > BotApiMaxDownloadBytes) continue;
                                    string destPath = Path.Combine(AppPaths.TelegramCacheDir, safeName);
                                    if (!File.Exists(destPath) || new FileInfo(destPath).Length == 0)
                                    {
                                        onStatus?.Invoke($"Скачивание: {safeName}...");
                                        var bytes = await DownloadTelegramFileAsync(botToken, entry.FileId, ct);
                                        if (bytes is not null && bytes.Length > 0)
                                        {
                                            await File.WriteAllBytesAsync(destPath, bytes, ct);
                                            downloaded.Add(destPath);
                                            newlyDownloadedCount++;
                                        }
                                    }
                                }
                            }
                        }
                        else if (string.Equals(fileName, PlaylistsFileName, StringComparison.OrdinalIgnoreCase))
                        {
                            var bundle = await TryDownloadJsonDocumentAsync<TelegramPlaylistBundle>(botToken, document, onStatus, ct);
                            if (bundle is not null)
                                latestPlaylists = bundle;
                        }
                        else if (AudioExtensions.Contains(Path.GetExtension(fileName)))
                        {
                            var (path, catTrack, wasNew) = await TryDownloadAudioElementAsync(botToken, document, isAudioElement: false, skippedLarge, onStatus, ct);
                            if (catTrack is not null)
                            {
                                if (!catalogByName.ContainsKey(catTrack.FileName))
                                    catalogDiscoveredCount++;
                                catalogByName[catTrack.FileName] = catTrack;
                            }
                            if (path is not null && !downloaded.Contains(path, StringComparer.OrdinalIgnoreCase))
                                downloaded.Add(path);
                            if (wasNew) newlyDownloadedCount++;
                        }
                    }
                }
            }

            if (catalogByName.Count > 0)
                SaveLocalCatalogTracks(catalogByName.Values);

            var parts = new List<string>();
            if (newlyDownloadedCount > 0) parts.Add($"скачано новых: {newlyDownloadedCount}");
            else if (downloaded.Count > 0) parts.Add($"в кэше: {downloaded.Count}");
            if (latestPlaylists is not null) parts.Add($"плейлисты ({latestPlaylists.Playlists.Count})");
            if (trackCovers.Count + playlistCovers.Count > 0) parts.Add($"обложек: {trackCovers.Count + playlistCovers.Count}");
            if (skippedLarge.Count > 0) parts.Add($"пропущено > 20 МБ: {skippedLarge.Count}");

            string msg = parts.Count > 0
                ? $"Синхронизация завершена: {string.Join(", ", parts)}."
                : "Новых треков и плейлистов нет.";

            return new TelegramSyncResult(true, msg, downloaded, skippedLarge, latestPlaylists, newLastUpdateId, catalogDiscoveredCount, trackCovers, catalogByName.Values.ToList());
        }
        catch (Exception ex)
        {
            return new TelegramSyncResult(false, $"Ошибка синхронизации: {ex.Message}", downloaded, skippedLarge, latestPlaylists, lastUpdateId);
        }
    }

    private static async Task<TelegramLibraryCatalog?> TryFetchPinnedCatalogAsync(
        string botToken,
        string channelId,
        Action<string>? onStatus,
        CancellationToken ct)
    {
        try
        {
            using var chatResp = await Http.GetAsync($"https://api.telegram.org/bot{botToken}/getChat?chat_id={Uri.EscapeDataString(channelId)}", ct);
            var chatJson = await chatResp.Content.ReadAsStringAsync(ct);
            using var chatDoc = JsonDocument.Parse(chatJson);
            if (!chatDoc.RootElement.TryGetProperty("ok", out var ok) || !ok.GetBoolean())
                return null;

            var result = chatDoc.RootElement.GetProperty("result");
            if (!result.TryGetProperty("pinned_message", out var pinned))
                return null;

            if (!pinned.TryGetProperty("document", out var doc))
                return null;

            string fileName = doc.TryGetProperty("file_name", out var fn) ? fn.GetString() ?? string.Empty : string.Empty;
            if (!string.Equals(fileName, CatalogFileName, StringComparison.OrdinalIgnoreCase))
                return null;

            return await TryDownloadJsonDocumentAsync<TelegramLibraryCatalog>(botToken, doc, onStatus, ct);
        }
        catch
        {
            return null;
        }
    }

    public static async Task<(bool Ok, string Message)> UploadCatalogAndPinAsync(
        string botToken,
        string channelId,
        IEnumerable<PlaylistModel> playlists,
        IEnumerable<TelegramCatalogTrack>? extraTracks = null,
        CancellationToken ct = default)
    {
        botToken = botToken.Trim();
        channelId = channelId.Trim();
        if (string.IsNullOrEmpty(botToken) || string.IsNullOrEmpty(channelId))
            return (false, "Укажи токен бота и ID канала.");

        try
        {
            var merged = LoadLocalCatalogTracks()
                .ToDictionary(t => t.FileName, StringComparer.OrdinalIgnoreCase);

            if (extraTracks is not null)
            {
                foreach (var t in extraTracks)
                    merged[t.FileName] = t;
            }

            SaveLocalCatalogTracks(merged.Values);

            var playlistEntries = new List<TelegramPlaylistEntry>();
            var uploadedCoverCache = new Dictionary<string, (string FileId, string FileName)>(StringComparer.OrdinalIgnoreCase);

            foreach (var p in playlists)
            {
                string? coverFileId = null;
                string? coverFileName = null;
                if (!string.IsNullOrWhiteSpace(p.CustomCoverPath) && File.Exists(p.CustomCoverPath))
                {
                    if (uploadedCoverCache.TryGetValue(p.CustomCoverPath, out var cached))
                    {
                        coverFileId = cached.FileId;
                        coverFileName = cached.FileName;
                    }
                    else
                    {
                        var cov = await UploadCoverImageAsync(botToken, channelId, p.CustomCoverPath, ct);
                        if (cov.Ok && cov.FileId is not null && cov.FileName is not null)
                        {
                            coverFileId = cov.FileId;
                            coverFileName = cov.FileName;
                            uploadedCoverCache[p.CustomCoverPath] = (cov.FileId, cov.FileName);
                        }
                    }
                }

                playlistEntries.Add(new TelegramPlaylistEntry(
                    p.Name,
                    p.TrackPaths.Select(Path.GetFileName).Where(n => !string.IsNullOrEmpty(n)).Select(n => n!).ToList(),
                    coverFileId,
                    coverFileName));
            }

            var catalog = new TelegramLibraryCatalog(DateTime.UtcNow, merged.Values.ToList(), playlistEntries);
            string json = JsonSerializer.Serialize(catalog, JsonOptions);

            using var form = new MultipartFormDataContent();
            form.Add(new StringContent(channelId), "chat_id");
            form.Add(new StringContent($"Каталог Music • треков: {catalog.Tracks.Count}, плейлистов: {catalog.Playlists.Count} ({DateTime.Now:dd.MM.yyyy HH:mm})"), "caption");
            var fileContent = new ByteArrayContent(Encoding.UTF8.GetBytes(json));
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            form.Add(fileContent, "document", CatalogFileName);

            using var resp = await Http.PostAsync($"https://api.telegram.org/bot{botToken}/sendDocument", form, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("ok", out var okProp) || !okProp.GetBoolean())
            {
                string desc = doc.RootElement.TryGetProperty("description", out var d) ? d.GetString() ?? "ошибка" : "ошибка";
                return (false, $"Не удалось отправить каталог: {desc}");
            }

            // Pin the message so any phone/PC can read it forever via getChat!
            bool pinned = false;
            if (doc.RootElement.TryGetProperty("result", out var res) && res.TryGetProperty("message_id", out var msgIdProp))
            {
                long msgId = msgIdProp.GetInt64();
                using var pinForm = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["chat_id"] = channelId,
                    ["message_id"] = msgId.ToString(),
                    ["disable_notification"] = "true"
                });
                using var pinResp = await Http.PostAsync($"https://api.telegram.org/bot{botToken}/pinChatMessage", pinForm, ct);
                var pinBody = await pinResp.Content.ReadAsStringAsync(ct);
                using var pinDoc = JsonDocument.Parse(pinBody);
                pinned = pinDoc.RootElement.TryGetProperty("ok", out var pOk) && pOk.GetBoolean();
            }

            return pinned
                ? (true, $"Каталог закреплён в канале (треков: {catalog.Tracks.Count}, плейлистов: {catalog.Playlists.Count}).")
                : (true, $"Каталог отправлен (треков: {catalog.Tracks.Count}). Чтобы телефон видел его всегда, дай боту право «Закреплять сообщения».");
        }
        catch (Exception ex)
        {
            return (false, $"Ошибка выгрузки каталога: {ex.Message}");
        }
    }

    public static async Task<HashSet<string>> GetUploadedTrackFileNamesAsync(
        string botToken,
        string channelId,
        CancellationToken ct = default)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in LoadLocalCatalogTracks())
        {
            if (!string.IsNullOrWhiteSpace(t.FileName))
                names.Add(t.FileName);
        }

        try
        {
            var pinned = await TryFetchPinnedCatalogAsync(botToken.Trim(), channelId.Trim(), null, ct);
            if (pinned is not null)
            {
                SaveLocalCatalogTracks(pinned.Tracks);
                foreach (var t in pinned.Tracks)
                {
                    if (!string.IsNullOrWhiteSpace(t.FileName))
                        names.Add(t.FileName);
                }
            }
        }
        catch { }

        return names;
    }

    public static Task<(bool Ok, string Message)> UploadPlaylistsAsync(
        string botToken,
        string channelId,
        IEnumerable<PlaylistModel> playlists,
        CancellationToken ct = default)
        => UploadCatalogAndPinAsync(botToken, channelId, playlists, null, ct);

    public static async Task<TelegramUploadTrackResult> UploadTrackAsync(
        string botToken,
        string channelId,
        TrackItem track,
        CancellationToken ct = default)
    {
        botToken = botToken.Trim();
        channelId = channelId.Trim();
        if (string.IsNullOrEmpty(botToken) || string.IsNullOrEmpty(channelId))
            return new TelegramUploadTrackResult(false, "Укажи токен бота и ID канала.");

        if (!File.Exists(track.FilePath))
            return new TelegramUploadTrackResult(false, $"Файл не найден: {track.FilePath}");

        var info = new FileInfo(track.FilePath);
        if (info.Length > BotApiMaxUploadBytes)
            return new TelegramUploadTrackResult(false, $"Файл «{info.Name}» больше 50 МБ — лимит Bot API.");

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
                return new TelegramUploadTrackResult(false, $"Ошибка отправки «{info.Name}»: {desc}");
            }

            TelegramCatalogTrack? catalogTrack = null;
            if (doc.RootElement.TryGetProperty("result", out var result)
                && result.TryGetProperty("audio", out var audio)
                && audio.TryGetProperty("file_id", out var fileIdProp))
            {
                string fileId = fileIdProp.GetString() ?? string.Empty;
                if (!string.IsNullOrEmpty(fileId))
                {
                    string? coverFileId = null;
                    string? coverFileName = null;
                    if (!string.IsNullOrWhiteSpace(track.CoverPath) && File.Exists(track.CoverPath))
                    {
                        var cov = await UploadCoverImageAsync(botToken, channelId, track.CoverPath, ct);
                        if (cov.Ok)
                        {
                            coverFileId = cov.FileId;
                            coverFileName = cov.FileName;
                        }
                    }

                    catalogTrack = new TelegramCatalogTrack(
                        info.Name, track.Title, track.Artist, fileId, info.Length,
                        coverFileId, coverFileName,
                        track.IntegratedLufs, track.TrimStartSeconds, track.TrimEndSeconds,
                        track.LyricOffsetSeconds);
                    UpsertLocalCatalogTrack(catalogTrack);
                }
            }

            string warning = info.Length > BotApiMaxDownloadBytes
                ? " (внимание: > 20 МБ, другой ПК через Bot API скачать не сможет)"
                : string.Empty;
            return new TelegramUploadTrackResult(true, $"Отправлен «{track.Title}»{warning}", catalogTrack);
        }
        catch (Exception ex)
        {
            return new TelegramUploadTrackResult(false, $"Ошибка отправки: {ex.Message}");
        }
    }

    public static async Task<(bool Ok, string? FileId, string? FileName)> UploadCoverImageAsync(
        string botToken,
        string channelId,
        string imagePath,
        CancellationToken ct = default)
    {
        try
        {
            if (!File.Exists(imagePath))
                return (false, null, null);

            var info = new FileInfo(imagePath);
            if (info.Length == 0 || info.Length > BotApiMaxDownloadBytes)
                return (false, null, null);

            string safeName = SanitizeFileName(info.Name);
            await using var fs = File.OpenRead(imagePath);
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent(channelId), "chat_id");
            form.Add(new StringContent(true.ToString().ToLowerInvariant()), "disable_notification");
            var streamContent = new StreamContent(fs);
            streamContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            form.Add(streamContent, "document", safeName);

            using var resp = await Http.PostAsync($"https://api.telegram.org/bot{botToken}/sendDocument", form, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("ok", out var okProp) || !okProp.GetBoolean())
                return (false, null, null);

            if (doc.RootElement.TryGetProperty("result", out var result)
                && result.TryGetProperty("document", out var docEl)
                && docEl.TryGetProperty("file_id", out var fileIdProp))
            {
                return (true, fileIdProp.GetString(), safeName);
            }
            return (false, null, null);
        }
        catch
        {
            return (false, null, null);
        }
    }

    private static async Task DownloadCatalogCoversAsync(
        string botToken,
        TelegramLibraryCatalog catalog,
        Dictionary<string, string> trackCovers,
        Dictionary<string, string> playlistCovers,
        Action<string>? onStatus,
        CancellationToken ct)
    {
        AppPaths.EnsureCreated();

        foreach (var t in catalog.Tracks)
        {
            if (string.IsNullOrWhiteSpace(t.CoverFileId) || string.IsNullOrWhiteSpace(t.CoverFileName))
                continue;
            string dest = Path.Combine(AppPaths.CoversDir, SanitizeFileName(t.CoverFileName));
            if (!File.Exists(dest) || new FileInfo(dest).Length == 0)
            {
                onStatus?.Invoke($"Загрузка обложки: {t.Title}...");
                var bytes = await DownloadTelegramFileAsync(botToken, t.CoverFileId, ct);
                if (bytes is not null && bytes.Length > 0)
                    await File.WriteAllBytesAsync(dest, bytes, ct);
            }
            if (File.Exists(dest) && new FileInfo(dest).Length > 0)
                trackCovers[t.FileName] = dest;
        }

        foreach (var p in catalog.Playlists)
        {
            if (string.IsNullOrWhiteSpace(p.CoverFileId) || string.IsNullOrWhiteSpace(p.CoverFileName))
                continue;
            string dest = Path.Combine(AppPaths.CoversDir, SanitizeFileName(p.CoverFileName));
            if (!File.Exists(dest) || new FileInfo(dest).Length == 0)
            {
                onStatus?.Invoke($"Загрузка обложки плейлиста: {p.Name}...");
                var bytes = await DownloadTelegramFileAsync(botToken, p.CoverFileId, ct);
                if (bytes is not null && bytes.Length > 0)
                    await File.WriteAllBytesAsync(dest, bytes, ct);
            }
            if (File.Exists(dest) && new FileInfo(dest).Length > 0)
                playlistCovers[p.Name] = dest;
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

    private static async Task<(string? Path, TelegramCatalogTrack? CatalogTrack, bool WasNewlyDownloaded)> TryDownloadAudioElementAsync(
        string botToken,
        JsonElement element,
        bool isAudioElement,
        List<string> skippedLarge,
        Action<string>? onStatus,
        CancellationToken ct)
    {
        string fileId = element.GetProperty("file_id").GetString() ?? string.Empty;
        if (string.IsNullOrEmpty(fileId))
            return (null, null, false);

        long fileSize = element.TryGetProperty("file_size", out var fsProp) ? fsProp.GetInt64() : 0;
        string title = element.TryGetProperty("title", out var tProp) ? tProp.GetString() ?? string.Empty : string.Empty;
        string performer = element.TryGetProperty("performer", out var pProp) ? pProp.GetString() ?? string.Empty : string.Empty;
        string rawName = element.TryGetProperty("file_name", out var fnProp) ? fnProp.GetString() ?? string.Empty : string.Empty;

        if (string.IsNullOrWhiteSpace(rawName) && isAudioElement)
        {
            string fallbackTitle = string.IsNullOrWhiteSpace(title) ? "track" : title;
            rawName = string.IsNullOrWhiteSpace(performer) ? $"{fallbackTitle}.mp3" : $"{performer} - {fallbackTitle}.mp3";
        }
        if (string.IsNullOrWhiteSpace(rawName))
            rawName = $"{fileId[..Math.Min(12, fileId.Length)]}.mp3";

        string safeName = SanitizeFileName(rawName);
        var catalogTrack = new TelegramCatalogTrack(
            safeName,
            string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(safeName) : title,
            performer,
            fileId,
            fileSize);

        if (fileSize > BotApiMaxDownloadBytes)
        {
            if (!skippedLarge.Contains(safeName, StringComparer.OrdinalIgnoreCase))
                skippedLarge.Add(safeName);
            return (null, catalogTrack, false);
        }

        string destPath = Path.Combine(AppPaths.TelegramCacheDir, safeName);
        if (File.Exists(destPath) && new FileInfo(destPath).Length > 0)
            return (destPath, catalogTrack, false);

        onStatus?.Invoke($"Скачивание: {safeName}...");
        var bytes = await DownloadTelegramFileAsync(botToken, fileId, ct);
        if (bytes is null || bytes.Length == 0)
            return (null, catalogTrack, false);

        await File.WriteAllBytesAsync(destPath, bytes, ct);
        return (destPath, catalogTrack, true);
    }

    private static async Task<T?> TryDownloadJsonDocumentAsync<T>(
        string botToken,
        JsonElement document,
        Action<string>? onStatus,
        CancellationToken ct)
    {
        string fileId = document.GetProperty("file_id").GetString() ?? string.Empty;
        if (string.IsNullOrEmpty(fileId))
            return default;

        onStatus?.Invoke("Загрузка каталога из канала...");
        var bytes = await DownloadTelegramFileAsync(botToken, fileId, ct);
        if (bytes is null || bytes.Length == 0)
            return default;

        try
        {
            string json = Encoding.UTF8.GetString(bytes);
            return JsonSerializer.Deserialize<T>(json, JsonOptions);
        }
        catch
        {
            return default;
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
