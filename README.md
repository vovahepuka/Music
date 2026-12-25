<div align="center">

# 🎵 Music

**Кроссплатформенный музыкальный плеер для Windows и Android на C# / .NET 10 + Avalonia**

Автор: **Саушкин Владимир, 241 - 327**

[![Version](https://img.shields.io/badge/version-1.4.0-1877F2?style=flat-square)](https://github.com/vovahepuka/Music/releases)
[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square&logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Avalonia](https://img.shields.io/badge/Avalonia-11.3-8B5CF6?style=flat-square)](https://avaloniaui.net/)
[![Platform](https://img.shields.io/badge/platform-Windows%20%7C%20Android-0EA5E9?style=flat-square)](#установка-и-запуск)
[![Releases](https://img.shields.io/github/v/release/vovahepuka/Music?style=flat-square&label=release)](https://github.com/vovahepuka/Music/releases)

Лёгкий, быстрый и современный плеер с выравниванием громкости (**Auto −14 LUFS**), обрезкой тишины, кроссфейдом, полноэкранным режимом **Apple Music / Cider** с синхронным текстом, автопоиском обложек и облачной синхронизацией медиатеки через **Telegram**.

[Скачать последний релиз](https://github.com/vovahepuka/Music/releases) • [Возможности](#возможности) • [Скриншоты](#скриншоты) • [Сборка из исходников](#сборка-из-исходников)

</div>

---

## Скриншоты

### Главное окно и плейлисты
![Главное окно и плейлисты](docs/screenshots/desktop-playlists.jpg)

### Полноэкранный плеер с синхронным текстом (Apple Music / Cider)
![Полноэкранный плеер с текстом](docs/screenshots/fullscreen-lyrics.jpg)

### Вкладка «Очередь» в большом плеере
![Вкладка Очередь](docs/screenshots/fullscreen-queue.jpg)

---

## Возможности

### Воспроизведение и звук (Audio Lab)
- **Авто −14 LUFS (нормализация громкости)** — все треки звучат на комфортной одинаковой громкости без резких перепадов.
- **Обрезка тишины** — автоматический пропуск тихих участков в начале и конце треков.
- **Кроссфейд (0.1–12.0 с)** — плавное сведение треков с двойной декой.
- **10-полосный эквалайзер и профили наушников** (AutoEQ + пользовательские пресеты).
- **Живой анализатор** (спектр / волна / осциллограф) и отображение LUFS по каждому треку.
- **Таймер сна** (15 / 30 / 60 мин).

### Интерфейс и полноэкранный плеер
- **Светлая (Nordic Air) и тёмная (Nordic Night) темы** + переключение языка **RU / EN**.
- **Полноэкранный режим в стиле Apple Music / Cider**:
  - Плавная анимация раскрытия и сворачивания прямо из мини-плеера (`Плеер` / `Свернуть ×` / `Esc`).
  - Размытый фон в цветах текущей обложки.
  - Пропорциональное масштабирование под любой экран (от компактного окна до 2K / 4K).
  - Переключатель **«Текст / Очередь»** справа.
- **Сворачивание в системный трей Windows** (возле часов) с меню управления (`Открыть Music`, `Пауза / Воспроизведение`, `Следующий трек`, `Выход`) и защитой от запуска дубликатов.

### Синхронные тексты (`.lrc`) и обложки
- **Автопоиск синхронного текста через [LRCLIB](https://lrclib.net/)** (без API-ключей) с локальным кэшем.
- **Плавная автопрокрутка** к активной строке, клик по строке для перемотки.
- **Индивидуальный сдвиг текста для каждого трека** (`−0.5с` / `0.0с` / `+0.5с`), синхронизируется между устройствами.
- **Автоматический поиск обложек** через **iTunes Search API** (`600×600`) с fallback на **Deezer API** — при добавлении новых треков, через кнопку **«Найти обложку»** в редакторе тегов и массово кнопкой **«Докачать обложки»** в Настройках.
- **Редактор тегов** (название, исполнитель, альбом) на базе `TagLibSharp`.

### Плейлисты и библиотека
- Импорт файлов и папок (`mp3`, `wav`, `flac`, `ogg`, `m4a`, `aac`, `wma`, `opus`), Drag & Drop.
- Отслеживаемые папки с автоматическим сканированием новых файлов.
- Автоматическая дедупликация треков и корректная нумерация новых плейлистов без дубликатов.
- Пользовательские обложки для треков, альбомов и плейлистов — всегда синхронизированы между Библиотекой, Альбомами, Плейлистами и мини-плеером.

### Синхронизация через Telegram
- **Bot API** — быстрая синхронизация треков, плейлистов, обложек и сдвигов текста через закрытый канал и закреплённый каталог `library_catalog.json` (не перезаписывает локально добавленные треки и пользовательские обложки).
- **MTProto (`WTelegramClient`)** — опциональный модуль для загрузки полной истории канала без ограничения Bot API в 20 МБ.

### Обновления и Android-версия
- **Проверка обновлений с GitHub Releases** прямо в Настройках (`v1.4.0` → сравнивает с `releases/latest` и предлагает скачать новую версию).
- **Android-клиент (`Music.Android`)** с общими моделями и сервисами (Telegram-синхронизация, `LRCLIB`, `Авто −14 LUFS`, `Обрезка тишины`, скорость `0.75×–2.0×`, таймер сна, `WakeLock`).

---

## Установка и запуск

### Windows (`Music.exe`)
1. Перейдите во вкладку [**Releases**](https://github.com/vovahepuka/Music/releases).
2. Скачайте автономный **`Music.exe`** из последнего релиза (не требует установки .NET).
3. Запустите двойным кликом.

Данные, кэш обложек, текстов и плейлистов хранятся в `%AppData%\NordicAirPlayer`.

### Android (`Music.apk`)
- APK собирается автоматически через GitHub Actions (`.github/workflows/build-android.yml`).
- Скачайте свежий **`Music.apk`** из Releases или артефактов Actions и установите на устройство.

---

## Горячие клавиши

| Клавиша | Действие |
| :--- | :--- |
| `Space` | Воспроизведение / Пауза |
| `S` | Стоп |
| `H` | Перемешивание (Shuffle) |
| `R` | Режим повтора (Repeat) |
| `M` | Выключить / включить звук (Mute) |
| `Esc` | Свернуть большой плеер / закрыть окно выбора треков |

---

## Настройка синхронизации через Telegram

1. Создайте бота через **@BotFather** и скопируйте его токен.
2. Создайте закрытый Telegram-канал и добавьте туда бота администратором (с правами на публикацию и закрепление сообщений).
3. Откройте **Настройки → Синхронизация через Telegram (Bot API)** в плеере.
4. Вставьте токен бота и ID канала (например `-100...`).
5. При желании включите переключатель **«Авто»** для автоматической синхронизации при запуске.

> ⚠️ **Важно:** никогда не публикуйте токен бота в открытых репозиториях или скриншотах.

---

## Сборка из исходников

### Требования
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- Для Windows-публикации: Windows 10/11 (x64)

### Обычная сборка (Debug / Release)
```bash
git clone https://github.com/vovahepuka/Music.git
cd Music
dotnet build NordicAirPlayer.csproj -c Release
```

### Автономный `Music.exe` (single-file)
```bash
dotnet publish NordicAirPlayer.csproj -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -o ../Music_release
```
*(После публикации переименуйте `NordicAirPlayer.exe` в `Music.exe`.)*

---

## Структура проекта

```text
├── Assets/                  # Иконки приложения
├── Controls/                # Кастомные UI-контролы (визуализатор, графики LUFS)
├── Converters/              # Конвертеры значений и обложек
├── Models/                  # Модели (TrackItem, PlaylistModel, AppSettings, EqPreset)
├── Music.Android/           # Android-клиент (net10.0-android)
├── Services/
│   ├── Audio/               # Аудиодвижок, DSP, LUFS-нормализация, обрезка тишины
│   ├── LyricsService.cs     # Поиск и кэширование .lrc через LRCLIB
│   ├── OnlineCoverService.cs# Автопоиск обложек (iTunes / Deezer)
│   ├── TelegramSyncService.cs    # Синхронизация через Bot API + pinned catalog
│   ├── TelegramMtprotoService.cs # Опциональная синхронизация через MTProto
│   ├── ThemePaletteService.cs    # Палитры Nordic Air / Nordic Night
│   └── UpdateCheckService.cs     # Проверка обновлений через GitHub Releases
├── Styles/                  # Векторные иконки и стили Avalonia
├── ViewModels/              # MVVM ViewModel (CommunityToolkit.Mvvm)
├── Views/                   # Главное окно и полноэкранный плеер
└── .github/workflows/       # CI-сборка Android APK
```

---

## Технологии

| Компонент | Технология |
| :--- | :--- |
| Язык и платформа | C# / .NET 10 |
| UI-фреймворк | Avalonia UI 11.3 |
| Архитектура | MVVM (`CommunityToolkit.Mvvm`) |
| Аудио и DSP | NAudio / собственная обработка LUFS & FFT |
| Теги и обложки | TagLibSharp, SkiaSharp |
| Тексты песен | LRCLIB API (`.lrc`) |
| Онлайн-обложки | iTunes Search API + Deezer API |
| Синхронизация | Telegram Bot API + WTelegramClient (MTProto) |
| CI/CD | GitHub Actions (`build-android.yml`) |

---

<div align="center">
Сделано для комфортного прослушивания музыки на ПК и телефоне.
</div>
