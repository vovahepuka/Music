using NordicAirPlayer.Models;
using SoundFlow.Abstracts;

namespace NordicAirPlayer.Services.Audio;

public sealed class MasterDspModifier : SoundModifier
{
    private readonly StereoBiquad[] _eqFilters = new StereoBiquad[10];
    private readonly float[] _gains = new float[10];
    private readonly int _sampleRate;
    private readonly FftProcessor _fft;

    private volatile float _masterVolume = 0.72f;
    private volatile bool _isMuted;
    private volatile bool _autoLufsEnabled = true;
    private volatile float _targetLufsGain = 1.0f;
    private volatile float _fadeTarget = 1.0f;
    private float _currentFade = 1.0f;
    private float _currentLufsGain = 1.0f;
    private float _fadeStepPerSample = 1.0f / (48000 * 0.25f);
    private readonly Lock _eqLock = new();

    public override string Name { get; set; } = "NordicAirMasterDsp";

    public MasterDspModifier(int sampleRate, FftProcessor fft)
    {
        _sampleRate = sampleRate;
        _fft = fft;
        for (int i = 0; i < _eqFilters.Length; i++)
            _eqFilters[i] = new StereoBiquad();
    }

    public void UpdateEqGains(ReadOnlySpan<float> gains)
    {
        lock (_eqLock)
        {
            int count = Math.Min(gains.Length, 10);
            for (int i = 0; i < count; i++)
            {
                _gains[i] = Math.Clamp(gains[i], -12f, 12f);
                float freq = EqPreset.Frequencies[i];
                if (i == 0)
                    _eqFilters[i].SetLowShelf(_sampleRate, freq, 0.9, _gains[i]);
                else if (i == 9)
                    _eqFilters[i].SetHighShelf(_sampleRate, freq, 0.9, _gains[i]);
                else
                    _eqFilters[i].SetPeaking(_sampleRate, freq, 1.41, _gains[i]);
            }
        }
    }

    public void SetVolume(float volume, bool muted)
    {
        _masterVolume = Math.Clamp(volume, 0f, 1f);
        _isMuted = muted;
    }

    public void SetAutoLufs(bool enabled, double trackLufs, double targetLufs = -14.0)
    {
        _autoLufsEnabled = enabled;
        if (!enabled)
        {
            _targetLufsGain = 1.0f;
            return;
        }

        double diffDb = Math.Clamp(targetLufs - trackLufs, -12.0, 9.0);
        _targetLufsGain = (float)Math.Pow(10.0, diffDb / 20.0);
    }

    public void StartFadeIn(double durationSeconds = 0.25)
    {
        _currentFade = 0f;
        _fadeTarget = 1f;
        _fadeStepPerSample = (float)(1.0 / Math.Max(64.0, _sampleRate * durationSeconds));
    }

    public void StartFadeOut(double durationSeconds = 0.25)
    {
        _fadeTarget = 0f;
        _fadeStepPerSample = (float)(1.0 / Math.Max(64.0, _sampleRate * durationSeconds));
    }

    public void ResetFadeFull()
    {
        _currentFade = 1f;
        _fadeTarget = 1f;
    }

    public override void Process(Span<float> buffer, int channels)
    {
        if (buffer.IsEmpty || channels <= 0)
            return;

        float vol = _isMuted ? 0f : _masterVolume;
        float targetLufs = _autoLufsEnabled ? _targetLufsGain : 1f;

        float[]? preVolBuf = null;
        if (!_isMuted && buffer.Length > 0)
            preVolBuf = new float[buffer.Length];

        lock (_eqLock)
        {
            for (int i = 0; i + channels <= buffer.Length; i += channels)
            {
                float l = buffer[i];
                float r = channels >= 2 ? buffer[i + 1] : l;

                for (int b = 0; b < 10; b++)
                    _eqFilters[b].ProcessStereo(ref l, ref r);

                // Smooth LUFS gain & crossfade envelope per frame
                _currentLufsGain += (targetLufs - _currentLufsGain) * 0.002f;

                if (_currentFade < _fadeTarget)
                    _currentFade = MathF.Min(_fadeTarget, _currentFade + _fadeStepPerSample);
                else if (_currentFade > _fadeTarget)
                    _currentFade = MathF.Max(_fadeTarget, _currentFade - _fadeStepPerSample);

                // Capture pre-volume (EQ + LUFS + fade) signal for lively visualizer even at low volume
                if (preVolBuf is not null)
                {
                    float vizScale = _currentLufsGain * _currentFade;
                    preVolBuf[i] = Math.Clamp(l * vizScale, -1f, 1f);
                    if (channels >= 2)
                        preVolBuf[i + 1] = Math.Clamp(r * vizScale, -1f, 1f);
                }

                float scale = vol * _currentLufsGain * _currentFade;
                l *= scale;
                r *= scale;

                // Soft clipper to keep loud peaks clean
                if (MathF.Abs(l) > 0.94f) l = MathF.Tanh(l);
                if (MathF.Abs(r) > 0.94f) r = MathF.Tanh(r);

                buffer[i] = l;
                if (channels >= 2)
                    buffer[i + 1] = r;
            }
        }

        _fft.PushInterleavedStereo(preVolBuf is not null ? preVolBuf : buffer, channels);
    }

    public override float ProcessSample(float sample, int channel)
    {
        float vol = _isMuted ? 0f : _masterVolume;
        return sample * vol;
    }
}
