using System.Numerics;

namespace NordicAirPlayer.Services.Audio;

public sealed class FftProcessor
{
    private const int FftSize = 1024;
    private const int RingSize = 2048;
    private const int BandCount = 40;

    private readonly float[] _ringBuffer = new float[RingSize];
    private int _writePos;

    private readonly float[] _window = new float[FftSize];
    private readonly Complex[] _fftBuffer = new Complex[FftSize];
    private readonly float[] _smoothedBands = new float[BandCount];
    private readonly float[] _waveformSnapshot = new float[128];
    private readonly Lock _lock = new();

    public FftProcessor()
    {
        for (int i = 0; i < FftSize; i++)
            _window[i] = 0.5f * (1f - MathF.Cos(2f * MathF.PI * i / (FftSize - 1)));
    }

    public void PushInterleavedStereo(ReadOnlySpan<float> buffer, int channels)
    {
        if (buffer.IsEmpty || channels <= 0)
            return;

        lock (_lock)
        {
            for (int i = 0; i < buffer.Length; i += channels)
            {
                float mono = channels >= 2
                    ? 0.5f * (buffer[i] + buffer[i + 1])
                    : buffer[i];
                _ringBuffer[_writePos] = mono;
                _writePos = (_writePos + 1) % RingSize;
            }
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            Array.Clear(_ringBuffer);
            Array.Clear(_smoothedBands);
            Array.Clear(_waveformSnapshot);
        }
    }

    public void ComputeSnapshot(Span<float> targetBands, Span<float> targetWave, int sampleRate = 48000)
    {
        lock (_lock)
        {
            // Fill FFT buffer from most recent FftSize samples
            int start = (_writePos - FftSize + RingSize) % RingSize;
            for (int i = 0; i < FftSize; i++)
            {
                float sample = _ringBuffer[(start + i) % RingSize];
                _fftBuffer[i] = new Complex(sample * _window[i], 0);
            }

            // Downsample 128 waveform points from recent 512 samples
            int waveLen = Math.Min(targetWave.Length, _waveformSnapshot.Length);
            int waveStart = (_writePos - 512 + RingSize) % RingSize;
            for (int i = 0; i < waveLen; i++)
            {
                float s = _ringBuffer[(waveStart + i * 4) % RingSize];
                _waveformSnapshot[i] = _waveformSnapshot[i] * 0.35f + s * 0.65f;
                targetWave[i] = _waveformSnapshot[i];
            }
        }

        FftInPlace(_fftBuffer);

        int halfBins = FftSize / 2;
        double minFreq = 32.0;
        double maxFreq = Math.Min(16000.0, sampleRate * 0.45);
        int count = Math.Min(targetBands.Length, BandCount);

        for (int b = 0; b < count; b++)
        {
            double t0 = (double)b / count;
            double t1 = (double)(b + 1) / count;
            double f0 = minFreq * Math.Pow(maxFreq / minFreq, t0);
            double f1 = minFreq * Math.Pow(maxFreq / minFreq, t1);

            int bin0 = Math.Clamp((int)(f0 * FftSize / sampleRate), 1, halfBins - 1);
            int bin1 = Math.Clamp((int)Math.Ceiling(f1 * FftSize / sampleRate), bin0 + 1, halfBins);

            double maxMag = 0;
            for (int k = bin0; k < bin1; k++)
            {
                double mag = _fftBuffer[k].Magnitude / (FftSize * 0.25);
                if (mag > maxMag) maxMag = mag;
            }

            float db = (float)(20.0 * Math.Log10(maxMag + 1e-6));
            float normalized = Math.Clamp((db + 54f) / 50f, 0f, 1f);

            float prev = _smoothedBands[b];
            float next = normalized > prev
                ? prev * 0.35f + normalized * 0.65f
                : prev * 0.85f + normalized * 0.15f;

            _smoothedBands[b] = next;
            targetBands[b] = next;
        }
    }

    private static void FftInPlace(Complex[] buffer)
    {
        int n = buffer.Length;
        int j = 0;
        for (int i = 0; i < n; i++)
        {
            if (i < j)
                (buffer[i], buffer[j]) = (buffer[j], buffer[i]);

            int m = n >> 1;
            while (m >= 1 && j >= m)
            {
                j -= m;
                m >>= 1;
            }
            j += m;
        }

        for (int len = 2; len <= n; len <<= 1)
        {
            double angle = -2.0 * Math.PI / len;
            Complex wlen = new(Math.Cos(angle), Math.Sin(angle));
            for (int i = 0; i < n; i += len)
            {
                Complex w = Complex.One;
                int half = len >> 1;
                for (int k = 0; k < half; k++)
                {
                    Complex u = buffer[i + k];
                    Complex v = buffer[i + k + half] * w;
                    buffer[i + k] = u + v;
                    buffer[i + k + half] = u - v;
                    w *= wlen;
                }
            }
        }
    }
}
