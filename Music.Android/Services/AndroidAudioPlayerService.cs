using Android.Media;

namespace Music.Android.Services;

public sealed class AndroidAudioPlayerService : IDisposable
{
    private MediaPlayer? _player;
    private float _volume = 0.8f;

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

    public void PlayFile(string filePath)
    {
        Stop();
        if (!File.Exists(filePath))
            return;

        _player = new MediaPlayer();
        _player.SetAudioAttributes(new AudioAttributes.Builder()
            ?.SetUsage(AudioUsageKind.Media)
            ?.SetContentType(AudioContentType.Music)
            ?.Build());
        _player.SetDataSource(filePath);
        _player.SetVolume(_volume, _volume);
        _player.Completion += (_, _) => TrackEnded?.Invoke();
        _player.Prepare();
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
        try { _player?.SetVolume(_volume, _volume); }
        catch { }
    }

    public void Dispose() => Stop();
}
