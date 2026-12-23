using System.Text;
using System.Text.Json;
using NordicAirPlayer.Models;
using TL;
using WTelegram;

namespace NordicAirPlayer.Services;

public sealed record MtprotoChannelItem(long Id, string Title)
{
    public override string ToString() => Title;
}

public sealed record MtprotoLoginStepResult(
    bool IsLoggedIn,
    string? NextPrompt, // "verification_code" | "password" | null
    string Message,
    string? UserDisplayName = null);

public sealed record MtprotoSyncResult(
    bool Ok,
    string Message,
    List<string> DownloadedTracks,
    TelegramPlaylistBundle? SyncedPlaylists);

public sealed class TelegramMtprotoService : IDisposable
{
    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".flac", ".wav", ".ogg", ".m4a", ".opus", ".aac"
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private Client? _client;
    private readonly Dictionary<long, Channel> _channels = [];
    private string _pendingPhone = string.Empty;
    private string _pendingApiId = string.Empty;
    private string _pendingApiHash = string.Empty;

    public bool IsLoggedIn => _client?.User is not null;
    public string? LoggedInUserName => _client?.User is { } u
        ? $"{u.first_name} {u.last_name}".Trim() + (string.IsNullOrEmpty(u.username) ? "" : $" (@{u.username})")
        : null;

    static TelegramMtprotoService()
    {
        WTelegram.Helpers.Log = (_, _) => { };
    }

    private Client CreateClient(int apiId, string apiHash)
    {
        AppPaths.EnsureCreated();
        _client?.Dispose();
        _client = new Client(apiId, apiHash, AppPaths.TelegramSessionFile);
        return _client;
    }

    public async Task<MtprotoLoginStepResult> TryRestoreSessionAsync(string apiIdStr, string apiHash)
    {
        if (!File.Exists(AppPaths.TelegramSessionFile))
            return new MtprotoLoginStepResult(false, null, "Сессия не найдена.");

        if (!int.TryParse(apiIdStr.Trim(), out int apiId) || string.IsNullOrWhiteSpace(apiHash))
            return new MtprotoLoginStepResult(false, null, "Укажи api_id и api_hash.");

        try
        {
            _pendingApiId = apiIdStr.Trim();
            _pendingApiHash = apiHash.Trim();
            var client = CreateClient(apiId, _pendingApiHash);
            var user = await client.LoginUserIfNeeded(reloginOnFailedResume: false);
            if (user is not null)
                return new MtprotoLoginStepResult(true, null, $"Вход выполнен: {LoggedInUserName}", LoggedInUserName);
            return new MtprotoLoginStepResult(false, null, "Требуется повторный вход по коду.");
        }
        catch (Exception ex)
        {
            return new MtprotoLoginStepResult(false, null, $"Сессия не восстановлена: {ex.Message}");
        }
    }

    public async Task<MtprotoLoginStepResult> StartOrContinueLoginAsync(
        string apiIdStr,
        string apiHash,
        string phone,
        string? verificationInput = null)
    {
        if (!int.TryParse(apiIdStr.Trim(), out int apiId))
            return new MtprotoLoginStepResult(false, null, "api_id должен быть числом (с my.telegram.org).");
        if (string.IsNullOrWhiteSpace(apiHash))
            return new MtprotoLoginStepResult(false, null, "Укажи api_hash (с my.telegram.org).");
        if (string.IsNullOrWhiteSpace(phone))
            return new MtprotoLoginStepResult(false, null, "Укажи номер телефона (например, +79991234567).");

        try
        {
            bool needNewClient = _client is null
                                 || !string.Equals(_pendingApiId, apiIdStr.Trim(), StringComparison.Ordinal)
                                 || !string.Equals(_pendingApiHash, apiHash.Trim(), StringComparison.Ordinal)
                                 || !string.Equals(_pendingPhone, phone.Trim(), StringComparison.Ordinal);

            if (needNewClient)
            {
                _pendingApiId = apiIdStr.Trim();
                _pendingApiHash = apiHash.Trim();
                _pendingPhone = phone.Trim();
                CreateClient(apiId, _pendingApiHash);
            }

            string loginInfo = string.IsNullOrWhiteSpace(verificationInput)
                ? _pendingPhone
                : verificationInput.Trim();

            string? needed = await _client!.Login(loginInfo);
            return needed switch
            {
                null => new MtprotoLoginStepResult(true, null, $"Успешный вход: {LoggedInUserName}", LoggedInUserName),
                "verification_code" => new MtprotoLoginStepResult(false, "verification_code", "Введи код подтверждения из Telegram и нажми «Подтвердить»."),
                "password" => new MtprotoLoginStepResult(false, "password", "Введи облачный пароль (2FA) и нажми «Подтвердить»."),
                _ => new MtprotoLoginStepResult(false, needed, $"Telegram запросил: {needed}")
            };
        }
        catch (Exception ex)
        {
            return new MtprotoLoginStepResult(false, null, $"Ошибка входа: {ex.Message}");
        }
    }

    public async Task<List<MtprotoChannelItem>> GetChannelsAsync()
    {
        var list = new List<MtprotoChannelItem>();
        if (_client?.User is null)
            return list;

        _channels.Clear();
        var chats = await _client.Messages_GetAllChats();
        foreach (var (id, chatBase) in chats.chats)
        {
            if (chatBase is Channel ch && ch.IsChannel)
            {
                _channels[id] = ch;
                list.Add(new MtprotoChannelItem(id, ch.title));
            }
        }

        return list.OrderBy(c => c.Title, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<MtprotoSyncResult> SyncFullChannelAsync(
        long channelId,
        Action<string>? onStatus = null,
        CancellationToken ct = default)
    {
        var downloaded = new List<string>();
        TelegramPlaylistBundle? latestPlaylists = null;

        if (_client?.User is null)
            return new MtprotoSyncResult(false, "Сначала выполни вход в Telegram (MTProto).", downloaded, null);

        if (!_channels.TryGetValue(channelId, out var channel))
        {
            await GetChannelsAsync();
            if (!_channels.TryGetValue(channelId, out channel))
                return new MtprotoSyncResult(false, "Канал не найден. Обнови список каналов.", downloaded, null);
        }

        AppPaths.EnsureCreated();
        int offsetId = 0;
        int scanned = 0;
        int newlyDownloaded = 0;
        int alreadyCached = 0;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                onStatus?.Invoke($"Чтение истории канала «{channel.title}» (просмотрено {scanned})...");
                var history = await _client.Messages_GetHistory(channel, offset_id: offsetId, limit: 100);
                if (history.Messages.Length == 0)
                    break;

                foreach (var msgBase in history.Messages)
                {
                    scanned++;
                    if (msgBase is not Message msg || msg.media is not MessageMediaDocument { document: Document doc })
                        continue;

                    string fileName = ResolveDocumentFileName(doc);

                    // History comes newest -> oldest, so the first playlists_sync.json we see is the latest!
                    if (string.Equals(fileName, TelegramSyncService.PlaylistsFileName, StringComparison.OrdinalIgnoreCase))
                    {
                        if (latestPlaylists is null)
                        {
                            onStatus?.Invoke("Загрузка последнего списка плейлистов...");
                            using var ms = new MemoryStream();
                            await _client.DownloadFileAsync(doc, ms);
                            string json = Encoding.UTF8.GetString(ms.ToArray());
                            latestPlaylists = JsonSerializer.Deserialize<TelegramPlaylistBundle>(json, JsonOptions);
                        }
                        continue;
                    }

                    bool isAudio = doc.mime_type.StartsWith("audio/", StringComparison.OrdinalIgnoreCase)
                                   || AudioExtensions.Contains(Path.GetExtension(fileName));
                    if (!isAudio)
                        continue;

                    string safeName = SanitizeFileName(fileName);
                    string destPath = Path.Combine(AppPaths.TelegramCacheDir, safeName);

                    if (File.Exists(destPath) && new FileInfo(destPath).Length > 0)
                    {
                        alreadyCached++;
                        downloaded.Add(destPath);
                        continue;
                    }

                    onStatus?.Invoke($"Скачивание: {safeName} ({doc.size / (1024.0 * 1024.0):F1} МБ)...");
                    await using (var fs = File.Create(destPath))
                    {
                        await _client.DownloadFileAsync(doc, fs);
                    }
                    newlyDownloaded++;
                    downloaded.Add(destPath);
                }

                offsetId = history.Messages[^1].ID;
                if (history.Messages.Length < 100)
                    break;
            }

            var summary = new List<string> { $"проверено сообщений: {scanned}" };
            if (newlyDownloaded > 0) summary.Add($"скачано новых: {newlyDownloaded}");
            if (alreadyCached > 0) summary.Add($"уже в кэше: {alreadyCached}");
            if (latestPlaylists is not null) summary.Add($"плейлисты обновлены ({latestPlaylists.Playlists.Count})");

            return new MtprotoSyncResult(true, $"Готово ({string.Join(", ", summary)}).", downloaded, latestPlaylists);
        }
        catch (Exception ex)
        {
            return new MtprotoSyncResult(false, $"Ошибка синхронизации MTProto: {ex.Message}", downloaded, latestPlaylists);
        }
    }

    public async Task<(bool Ok, string Message)> UploadPlaylistsAsync(long channelId, IEnumerable<PlaylistModel> playlists)
    {
        if (_client?.User is null)
            return (false, "Сначала выполни вход в Telegram (MTProto).");
        if (!_channels.TryGetValue(channelId, out var channel))
        {
            await GetChannelsAsync();
            if (!_channels.TryGetValue(channelId, out channel))
                return (false, "Канал не найден.");
        }

        try
        {
            var bundle = new TelegramPlaylistBundle(
                DateTime.UtcNow,
                playlists.Select(p => new TelegramPlaylistEntry(
                    p.Name,
                    p.TrackPaths.Select(Path.GetFileName).Where(n => !string.IsNullOrEmpty(n)).Select(n => n!).ToList()
                )).ToList());

            string json = JsonSerializer.Serialize(bundle, JsonOptions);
            using var ms = new MemoryStream(Encoding.UTF8.GetBytes(json));
            var uploaded = await _client.UploadFileAsync(ms, TelegramSyncService.PlaylistsFileName);
            await _client.SendMediaAsync(channel, $"Плейлисты Music • {bundle.Playlists.Count} шт. ({DateTime.Now:dd.MM.yyyy HH:mm})", uploaded);
            return (true, $"Плейлисты выгружены в «{channel.title}» ({bundle.Playlists.Count} шт.).");
        }
        catch (Exception ex)
        {
            return (false, $"Ошибка выгрузки плейлистов: {ex.Message}");
        }
    }

    public async Task<(bool Ok, string Message)> UploadTrackAsync(long channelId, TrackItem track)
    {
        if (_client?.User is null)
            return (false, "Сначала выполни вход в Telegram (MTProto).");
        if (!File.Exists(track.FilePath))
            return (false, $"Файл не найден: {track.FilePath}");
        if (!_channels.TryGetValue(channelId, out var channel))
        {
            await GetChannelsAsync();
            if (!_channels.TryGetValue(channelId, out channel))
                return (false, "Канал не найден.");
        }

        try
        {
            string fileName = Path.GetFileName(track.FilePath);
            var uploaded = await _client.UploadFileAsync(track.FilePath);
            string mime = Path.GetExtension(fileName).ToLowerInvariant() switch
            {
                ".flac" => "audio/flac",
                ".wav" => "audio/wav",
                ".ogg" => "audio/ogg",
                ".m4a" => "audio/mp4",
                ".opus" => "audio/opus",
                _ => "audio/mpeg"
            };
            var media = new InputMediaUploadedDocument(uploaded, mime, new DocumentAttributeFilename { file_name = fileName },
                new DocumentAttributeAudio
                {
                    title = track.Title,
                    performer = track.Artist,
                    duration = (int)Math.Max(0, track.DurationSeconds)
                });
            await _client.Messages_SendMedia(channel, media, string.Empty, WTelegram.Helpers.RandomLong());
            return (true, $"Отправлен «{track.Title}» в «{channel.title}».");
        }
        catch (Exception ex)
        {
            return (false, $"Ошибка отправки: {ex.Message}");
        }
    }

    public void Logout()
    {
        _client?.Dispose();
        _client = null;
        _channels.Clear();
        _pendingPhone = string.Empty;
        try
        {
            if (File.Exists(AppPaths.TelegramSessionFile))
                File.Delete(AppPaths.TelegramSessionFile);
        }
        catch { }
    }

    private static string ResolveDocumentFileName(Document doc)
    {
        foreach (var attr in doc.attributes)
        {
            if (attr is DocumentAttributeFilename fn && !string.IsNullOrWhiteSpace(fn.file_name))
                return fn.file_name;
        }
        foreach (var attr in doc.attributes)
        {
            if (attr is DocumentAttributeAudio audio)
            {
                string ext = doc.mime_type.Contains("flac", StringComparison.OrdinalIgnoreCase) ? ".flac"
                    : doc.mime_type.Contains("ogg", StringComparison.OrdinalIgnoreCase) ? ".ogg"
                    : doc.mime_type.Contains("wav", StringComparison.OrdinalIgnoreCase) ? ".wav"
                    : ".mp3";
                string name = string.IsNullOrWhiteSpace(audio.performer)
                    ? (audio.title ?? $"track_{doc.id}")
                    : $"{audio.performer} - {audio.title}";
                return $"{name}{ext}";
            }
        }
        return $"track_{doc.id}.mp3";
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (char c in name)
            sb.Append(invalid.Contains(c) ? '_' : c);
        return sb.ToString().Trim();
    }

    public void Dispose()
    {
        _client?.Dispose();
        _client = null;
    }
}
