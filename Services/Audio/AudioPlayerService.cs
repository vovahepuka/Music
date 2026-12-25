using NordicAirPlayer.Models;
using SoundFlow.Abstracts.Devices;
using SoundFlow.Backends.MiniAudio;
using SoundFlow.Components;
using SoundFlow.Enums;
using SoundFlow.Providers;
using SoundFlow.Structs;
using System.Threading.Channels;

namespace NordicAirPlayer.Services.Audio;

public sealed class AudioPlayerService : IDisposable
{
    private readonly FftProcessor _fftProcessor;
    private readonly Channel<Action> _commandChannel;
    private readonly Task _workerTask;
    private readonly Timer _pollTimer;
    private readonly Lock _deckLock = new();

    private MiniAudioEngine? _engine;
    private AudioPlaybackDevice? _device;
    private Deck? _activeDeck;
    private Deck? _outgoingDeck;
    private volatile TrackItem? _currentTrack;

    private volatile float _volume = 0.72f;
    private volatile bool _isMuted;
    private volatile bool _silenceTrimmingEnabled = true;
    private volatile bool _autoLufsEnabled = true;
    private volatile bool _microCrossfadeEnabled = true;
    private double _crossfadeDurationSeconds = 0.25;
    private double _targetLufs = -14.0;
    private readonly float[] _eqGains = new float[10];
    private volatile bool _crossfadeTriggeredForCurrent;
    private int _playRequestVersion;

    // Fallback state when running on headless machines without audio hardware
    private volatile bool _isHeadlessFallback;
    private volatile bool _fallbackPlaying;
    private double _fallbackPositionSec;
    private DateTime _lastTickUtc = DateTime.UtcNow;

    public FftProcessor Fft => _fftProcessor;

    public bool IsPlaying
    {
        get
        {
            if (_isHeadlessFallback) return _fallbackPlaying;
            lock (_deckLock)
                return _activeDeck?.Player.State == PlaybackState.Playing;
        }
    }

    public double CurrentTimeSeconds
    {
        get
        {
            if (_isHeadlessFallback) return _fallbackPositionSec;
            lock (_deckLock)
                return _activeDeck?.Player.Time ?? 0;
        }
    }

    public double DurationSeconds => _currentTrack?.DurationSeconds ?? 0;

    public event Action<double, double>? PositionUpdated;
    public event Action<bool>? PlayStateChanged;
    public event Action? TrackEnded;

    public AudioPlayerService()
    {
        _fftProcessor = new FftProcessor();
        _commandChannel = Channel.CreateUnbounded<Action>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });

        _pollTimer = new Timer(OnPollTick, null, Timeout.Infinite, Timeout.Infinite);
        _workerTask = Task.Factory.StartNew(
            WorkerLoop,
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
    }

    private void WorkerLoop()
    {
        InitializeAudioHardware();

        try
        {
            var reader = _commandChannel.Reader;
            while (reader.WaitToReadAsync().AsTask().GetAwaiter().GetResult())
            {
                while (reader.TryRead(out var action))
                {
                    try
                    {
                        action();
                    }
                    catch
                    {
                        // Keep audio worker alive on transient decode/device errors.
                    }
                }
            }
        }
        catch
        {
            // Channel completed during shutdown.
        }
        finally
        {
            CleanupHardware();
        }
    }

    private void InitializeAudioHardware()
    {
        try
        {
            _engine = new MiniAudioEngine();
            var devices = _engine.PlaybackDevices;
            if (devices.Length > 0)
            {
                var defaultDevice = devices.FirstOrDefault(x => x.IsDefault);
                if (string.IsNullOrEmpty(defaultDevice.Name))
                    defaultDevice = devices[0];

                _device = _engine.InitializePlaybackDevice(defaultDevice, AudioFormat.Dvd);
                _device.Start();
            }
            else
            {
                _isHeadlessFallback = true;
            }
        }
        catch
        {
            _isHeadlessFallback = true;
        }
    }

    private void CleanupHardware()
    {
        lock (_deckLock)
        {
            if (_outgoingDeck is not null)
            {
                DisposeDeck(_outgoingDeck);
                _outgoingDeck = null;
            }
            if (_activeDeck is not null)
            {
                DisposeDeck(_activeDeck);
                _activeDeck = null;
            }
        }

        try { _device?.Stop(); } catch { }
        try { _device?.Dispose(); } catch { }
        try { _engine?.Dispose(); } catch { }
    }

    private void StartPolling() => _pollTimer.Change(45, 45);
    private void StopPolling() => _pollTimer.Change(Timeout.Infinite, Timeout.Infinite);

    public void UpdateSettings(AppSettings settings)
    {
        _volume = (float)Math.Clamp(settings.Volume, 0, 1);
        _isMuted = settings.IsMuted;
        _silenceTrimmingEnabled = settings.SilenceTrimmingEnabled;
        _autoLufsEnabled = settings.AutoLufsEnabled;
        _microCrossfadeEnabled = settings.MicroCrossfadeEnabled;
        _crossfadeDurationSeconds = Math.Clamp(settings.CrossfadeDurationSeconds, 0.05, 12.0);
        _targetLufs = settings.TargetLufs;
        lock (_eqGains)
            Array.Copy(settings.EqGains, _eqGains, Math.Min(settings.EqGains.Length, 10));

        ApplyDspToActiveDeck();
    }

    public void SetVolume(double volume, bool muted)
    {
        _volume = (float)Math.Clamp(volume, 0, 1);
        _isMuted = muted;
        lock (_deckLock)
            _activeDeck?.Dsp.SetVolume(_volume, _isMuted);
    }

    public void SetEqGains(float[] gains)
    {
        float[] copy = new float[10];
        Array.Copy(gains, copy, Math.Min(gains.Length, 10));
        lock (_eqGains)
            Array.Copy(copy, _eqGains, 10);

        lock (_deckLock)
            _activeDeck?.Dsp.UpdateEqGains(copy);
    }

    public void SetAutoLufs(bool enabled)
    {
        _autoLufsEnabled = enabled;
        var current = _currentTrack;
        lock (_deckLock)
        {
            if (_activeDeck is not null && current is not null)
                _activeDeck.Dsp.SetAutoLufs(enabled, current.IntegratedLufs, _targetLufs);
        }
    }

    public void PlayTrack(TrackItem track, bool fromCrossfade = false)
    {
        if (!File.Exists(track.FilePath))
            return;

        _currentTrack = track;
        _crossfadeTriggeredForCurrent = false;
        int reqId = Interlocked.Increment(ref _playRequestVersion);

        double startSec = _silenceTrimmingEnabled && track.TrimStartSeconds > 0.05
            ? Math.Min(track.TrimStartSeconds, Math.Max(0, track.DurationSeconds - 0.5))
            : 0;

        _commandChannel.Writer.TryWrite(() => PlayTrackWorker(track, startSec, fromCrossfade, reqId));
    }

    private void PlayTrackWorker(TrackItem track, double startSec, bool fromCrossfade, int reqId)
    {
        if (reqId != Volatile.Read(ref _playRequestVersion))
            return;

        if (_isHeadlessFallback || _engine is null || _device is null)
        {
            _fallbackPositionSec = startSec;
            _fallbackPlaying = true;
            _lastTickUtc = DateTime.UtcNow;
            StartPolling();
            PlayStateChanged?.Invoke(true);
            PositionUpdated?.Invoke(_fallbackPositionSec, track.DurationSeconds);
            return;
        }

        Deck newDeck;
        try
        {
            var fs = File.OpenRead(track.FilePath);
            var provider = new StreamDataProvider(_engine, _device.Format, fs);
            var player = new SoundPlayer(_engine, _device.Format, provider);
            var dsp = new MasterDspModifier(_device.Format.SampleRate, _fftProcessor);

            float[] eqSnapshot = new float[10];
            lock (_eqGains)
                Array.Copy(_eqGains, eqSnapshot, 10);

            dsp.UpdateEqGains(eqSnapshot);
            dsp.SetVolume(_volume, _isMuted);
            dsp.SetAutoLufs(_autoLufsEnabled, track.IntegratedLufs, _targetLufs);
            if (fromCrossfade || (_silenceTrimmingEnabled && startSec > 0.02))
                dsp.StartFadeIn(0.25);
            else
                dsp.ResetFadeFull();

            player.AddModifier(dsp);
            newDeck = new Deck(fs, provider, player, dsp);
        }
        catch
        {
            PlayStateChanged?.Invoke(false);
            return;
        }

        if (reqId != Volatile.Read(ref _playRequestVersion))
        {
            DisposeDeck(newDeck);
            return;
        }

        Deck? previousToFade = null;
        lock (_deckLock)
        {
            if (_outgoingDeck is not null)
            {
                DisposeDeck(_outgoingDeck);
                _outgoingDeck = null;
            }

            if (fromCrossfade && _activeDeck is not null)
            {
                double fadeSec = _microCrossfadeEnabled ? Math.Clamp(_crossfadeDurationSeconds, 0.1, 12.0) : 0.05;
                _outgoingDeck = _activeDeck;
                _outgoingDeck.Dsp.StartFadeOut(fadeSec);
                _outgoingDeck.RetireAtUtc = DateTime.UtcNow.AddMilliseconds(fadeSec * 1000.0 + 40.0);
            }
            else if (_activeDeck is not null)
            {
                previousToFade = _activeDeck;
            }

            _activeDeck = newDeck;
            _device.MasterMixer.AddComponent(newDeck.Player);

            if (startSec > 0.02 && newDeck.Provider.CanSeek)
                newDeck.Player.Seek((float)startSec);

            newDeck.Player.PlaybackEnded += OnPlayerPlaybackEnded;
            newDeck.Player.Play();
        }

        if (previousToFade is not null)
            DisposeDeck(previousToFade);

        StartPolling();
        PlayStateChanged?.Invoke(true);
    }

    public void Pause()
    {
        _commandChannel.Writer.TryWrite(() =>
        {
            if (_isHeadlessFallback)
            {
                _fallbackPlaying = false;
                StopPolling();
                PlayStateChanged?.Invoke(false);
                return;
            }

            lock (_deckLock)
                _activeDeck?.Player.Pause();

            StopPolling();
            PlayStateChanged?.Invoke(false);
        });
    }

    public void Resume()
    {
        _commandChannel.Writer.TryWrite(() =>
        {
            if (_isHeadlessFallback)
            {
                _fallbackPlaying = true;
                _lastTickUtc = DateTime.UtcNow;
                StartPolling();
                PlayStateChanged?.Invoke(true);
                return;
            }

            lock (_deckLock)
                _activeDeck?.Player.Play();

            StartPolling();
            PlayStateChanged?.Invoke(true);
        });
    }

    public void Stop()
    {
        _commandChannel.Writer.TryWrite(() =>
        {
            var track = _currentTrack;
            double resetSec = _silenceTrimmingEnabled ? (track?.TrimStartSeconds ?? 0) : 0;

            if (_isHeadlessFallback)
            {
                _fallbackPlaying = false;
                _fallbackPositionSec = resetSec;
                StopPolling();
                _fftProcessor.Clear();
                PlayStateChanged?.Invoke(false);
                PositionUpdated?.Invoke(_fallbackPositionSec, DurationSeconds);
                return;
            }

            lock (_deckLock)
            {
                if (_activeDeck is not null)
                {
                    _activeDeck.Player.Pause();
                    if (_activeDeck.Provider.CanSeek)
                        _activeDeck.Player.Seek((float)resetSec);
                }
            }

            StopPolling();
            _fftProcessor.Clear();
            PlayStateChanged?.Invoke(false);
            PositionUpdated?.Invoke(resetSec, DurationSeconds);
        });
    }

    public void Seek(double seconds)
    {
        var track = _currentTrack;
        if (track is null)
            return;

        double clamped = Math.Clamp(seconds, 0, Math.Max(0, track.DurationSeconds - 0.05));
        _crossfadeTriggeredForCurrent = false;

        _commandChannel.Writer.TryWrite(() =>
        {
            if (_isHeadlessFallback)
            {
                _fallbackPositionSec = clamped;
                PositionUpdated?.Invoke(clamped, track.DurationSeconds);
                return;
            }

            lock (_deckLock)
            {
                if (_activeDeck is not null && _activeDeck.Provider.CanSeek)
                    _activeDeck.Player.Seek((float)clamped);
            }

            PositionUpdated?.Invoke(clamped, track.DurationSeconds);
        });
    }

    private void ApplyDspToActiveDeck()
    {
        float[] eqSnapshot = new float[10];
        lock (_eqGains)
            Array.Copy(_eqGains, eqSnapshot, 10);

        var track = _currentTrack;
        lock (_deckLock)
        {
            if (_activeDeck is null)
                return;

            _activeDeck.Dsp.UpdateEqGains(eqSnapshot);
            _activeDeck.Dsp.SetVolume(_volume, _isMuted);
            if (track is not null)
                _activeDeck.Dsp.SetAutoLufs(_autoLufsEnabled, track.IntegratedLufs, _targetLufs);
        }
    }

    private void OnPlayerPlaybackEnded(object? sender, EventArgs e)
    {
        lock (_deckLock)
        {
            if (_activeDeck is null || !ReferenceEquals(sender, _activeDeck.Player))
                return;
        }

        if (!_crossfadeTriggeredForCurrent)
        {
            _crossfadeTriggeredForCurrent = true;
            TrackEnded?.Invoke();
        }
    }

    private void OnPollTick(object? state)
    {
        Deck? toDispose = null;
        lock (_deckLock)
        {
            if (_outgoingDeck is not null && DateTime.UtcNow >= _outgoingDeck.RetireAtUtc)
            {
                toDispose = _outgoingDeck;
                _outgoingDeck = null;
            }
        }
        if (toDispose is not null)
            _commandChannel.Writer.TryWrite(() => DisposeDeck(toDispose));

        var track = _currentTrack;
        if (track is null)
            return;

        double pos;
        double dur = track.DurationSeconds;
        bool isPlaying;

        if (_isHeadlessFallback)
        {
            isPlaying = _fallbackPlaying;
            if (isPlaying)
            {
                var now = DateTime.UtcNow;
                _fallbackPositionSec += (now - _lastTickUtc).TotalSeconds;
                _lastTickUtc = now;
            }
            pos = _fallbackPositionSec;
        }
        else
        {
            lock (_deckLock)
            {
                if (_activeDeck is null)
                    return;
                isPlaying = _activeDeck.Player.State == PlaybackState.Playing;
                pos = _activeDeck.Player.Time;
                if (dur <= 0 && _activeDeck.Player.Duration > 0)
                    dur = _activeDeck.Player.Duration;
            }
        }

        PositionUpdated?.Invoke(pos, dur);

        if (!isPlaying || _crossfadeTriggeredForCurrent || dur <= 0)
            return;

        double effectiveEnd = _silenceTrimmingEnabled && track.TrimEndSeconds > 1.0
            ? Math.Min(track.TrimEndSeconds, dur)
            : dur;

        double leadOutWindow = _microCrossfadeEnabled ? Math.Clamp(_crossfadeDurationSeconds, 0.1, 12.0) : 0.05;
        if (pos >= effectiveEnd - leadOutWindow)
        {
            _crossfadeTriggeredForCurrent = true;
            TrackEnded?.Invoke();
        }
    }

    private void DisposeDeck(Deck deck)
    {
        try
        {
            deck.Player.PlaybackEnded -= OnPlayerPlaybackEnded;
            _device?.MasterMixer.RemoveComponent(deck.Player);
            deck.Player.Stop();
            deck.Player.Dispose();
            deck.Provider.Dispose();
            deck.Stream.Dispose();
        }
        catch
        {
            // Ignore disposal races on shutdown.
        }
    }

    public void Dispose()
    {
        _pollTimer.Dispose();
        _commandChannel.Writer.TryComplete();
        try { _workerTask.Wait(1500); } catch { }
    }

    private sealed class Deck(FileStream stream, StreamDataProvider provider, SoundPlayer player, MasterDspModifier dsp)
    {
        public FileStream Stream { get; } = stream;
        public StreamDataProvider Provider { get; } = provider;
        public SoundPlayer Player { get; } = player;
        public MasterDspModifier Dsp { get; } = dsp;
        public DateTime RetireAtUtc { get; set; }
    }
}
