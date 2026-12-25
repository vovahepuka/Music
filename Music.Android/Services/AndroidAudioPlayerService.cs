using Android.Media;
using Android.OS;

namespace Music.Android.Services;

public sealed class AndroidAudioPlayerService : IDisposable
{
    private MediaPlayer? _player;
    private float _volume = 0.85f;
    private float _lufsGain = 1.0f;
    private float _speed = 1.0f;

    public event Action? TrackEnded;

    public bool IsPlaying
    {
        get
        {
            try { return _player?.IsPlaying ?? false; }
            catch { return false; }
        }
    }

    public double CurrentSeconds
    {
        get
        {
            try { return (_player?.CurrentPosition ?? 0) / 1000.0; }
            catch { return 0; }
        }
    }

    public double DurationSeconds
    {
        get
        {
            try { return Math.Max(0.1, (_player?.Duration ?? 0) / 1000.0); }
            catch { return 0.1; }
        }
    }

    public void PlayFile(string filePath, double startSeconds = 0, float lufsGain = 1.0f)
    {
        Stop();
        if (!File.Exists(filePath))
            return;

        _lufsGain = Math.Clamp(lufsGain, 0.25f, 2.85f);
        _player = new MediaPlayer();
        _player.SetAudioAttributes(new AudioAttributes.Builder()
            ?.SetUsage(AudioUsageKind.Media)
            ?.SetContentType(AudioContentType.Music)
            ?.Build());
        try { _player.SetWakeMode(global::Android.App.Application.Context, WakeLockFlags.Partial); }
        catch { }

        _player.SetDataSource(filePath);
        ApplyEffectiveVolume();
        _player.Completion += (_, _) => TrackEnded?.Invoke();
        _player.Prepare();
        ApplyPlaybackSpeed();

        if (startSeconds > 0.05)
        {
            try { _player.SeekTo((int)(startSeconds * 1000.0)); }
            catch { }
        }

        _player.Start();
    }

    public void Pause()
    {
        try
        {
            if (_player?.IsPlaying == true)
                _player.Pause();
        }
        catch { }
    }

    public void Resume()
    {
        try
        {
            if (_player is not null && !_player.IsPlaying)
                _player.Start();
        }
        catch { }
    }

    public void Stop()
    {
        try
        {
            if (_player is not null)
            {
                if (_player.IsPlaying)
                    _player.Stop();
                _player.Release();
                _player.Dispose();
                _player = null;
            }
        }
        catch { _player = null; }
    }

    public void SeekTo(double seconds)
    {
        try
        {
            if (_player is not null)
                _player.SeekTo((int)Math.Max(0, seconds * 1000.0));
        }
        catch { }
    }

    public void SetVolume(float volume)
    {
        _volume = Math.Clamp(volume, 0f, 1f);
        ApplyEffectiveVolume();
    }

    public void SetLufsGain(float lufsGain)
    {
        _lufsGain = Math.Clamp(lufsGain, 0.25f, 2.85f);
        ApplyEffectiveVolume();
    }

    public void SetSpeed(float speed)
    {
        _speed = Math.Clamp(speed, 0.5f, 2.0f);
        ApplyPlaybackSpeed();
    }

    private void ApplyEffectiveVolume()
    {
        float effective = Math.Clamp(_volume * _lufsGain, 0f, 1f);
        try { _player?.SetVolume(effective, effective); }
        catch { }
    }

    private void ApplyPlaybackSpeed()
    {
        try
        {
            if (_player is not null && Build.VERSION.SdkInt >= BuildVersionCodes.M)
            {
                var p = _player.PlaybackParams ?? new PlaybackParams();
                p.SetSpeed(_speed);
                _player.PlaybackParams = p;
            }
        }
        catch { }
    }

    public void Dispose() => Stop();
}
