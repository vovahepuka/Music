namespace NordicAirPlayer.Services.Audio;

public sealed class StereoBiquad
{
    private double _b0 = 1, _b1, _b2, _a1, _a2;
    private double _z1L, _z2L, _z1R, _z2R;

    public void Reset()
    {
        _z1L = _z2L = _z1R = _z2R = 0;
    }

    public void ProcessStereo(ref float left, ref float right)
    {
        double outL = _b0 * left + _z1L;
        _z1L = _b1 * left - _a1 * outL + _z2L;
        _z2L = _b2 * left - _a2 * outL;

        double outR = _b0 * right + _z1R;
        _z1R = _b1 * right - _a1 * outR + _z2R;
        _z2R = _b2 * right - _a2 * outR;

        // Guard against denormals
        if (Math.Abs(_z1L) < 1e-24) _z1L = 0;
        if (Math.Abs(_z2L) < 1e-24) _z2L = 0;
        if (Math.Abs(_z1R) < 1e-24) _z1R = 0;
        if (Math.Abs(_z2R) < 1e-24) _z2R = 0;

        left = (float)outL;
        right = (float)outR;
    }

    public void SetPeaking(double sampleRate, double freq, double q, double gainDb)
    {
        if (Math.Abs(gainDb) < 0.01)
        {
            SetBypass();
            return;
        }

        double a = Math.Pow(10.0, gainDb / 40.0);
        double w0 = 2.0 * Math.PI * Math.Clamp(freq, 20.0, sampleRate * 0.45) / sampleRate;
        double cosW0 = Math.Cos(w0);
        double alpha = Math.Sin(w0) / (2.0 * q);

        double b0 = 1.0 + alpha * a;
        double b1 = -2.0 * cosW0;
        double b2 = 1.0 - alpha * a;
        double a0 = 1.0 + alpha / a;
        double a1 = -2.0 * cosW0;
        double a2 = 1.0 - alpha / a;

        Normalize(b0, b1, b2, a0, a1, a2);
    }

    public void SetLowShelf(double sampleRate, double freq, double slope, double gainDb)
    {
        if (Math.Abs(gainDb) < 0.01)
        {
            SetBypass();
            return;
        }

        double a = Math.Pow(10.0, gainDb / 40.0);
        double w0 = 2.0 * Math.PI * freq / sampleRate;
        double cosW0 = Math.Cos(w0);
        double sinW0 = Math.Sin(w0);
        double alpha = sinW0 / 2.0 * Math.Sqrt((a + 1.0 / a) * (1.0 / slope - 1.0) + 2.0);
        double twoSqrtAAlpha = 2.0 * Math.Sqrt(a) * alpha;

        double b0 = a * ((a + 1.0) - (a - 1.0) * cosW0 + twoSqrtAAlpha);
        double b1 = 2.0 * a * ((a - 1.0) - (a + 1.0) * cosW0);
        double b2 = a * ((a + 1.0) - (a - 1.0) * cosW0 - twoSqrtAAlpha);
        double a0 = (a + 1.0) + (a - 1.0) * cosW0 + twoSqrtAAlpha;
        double a1 = -2.0 * ((a - 1.0) + (a + 1.0) * cosW0);
        double a2 = (a + 1.0) + (a - 1.0) * cosW0 - twoSqrtAAlpha;

        Normalize(b0, b1, b2, a0, a1, a2);
    }

    public void SetHighShelf(double sampleRate, double freq, double slope, double gainDb)
    {
        if (Math.Abs(gainDb) < 0.01)
        {
            SetBypass();
            return;
        }

        double a = Math.Pow(10.0, gainDb / 40.0);
        double w0 = 2.0 * Math.PI * Math.Clamp(freq, 20.0, sampleRate * 0.45) / sampleRate;
        double cosW0 = Math.Cos(w0);
        double sinW0 = Math.Sin(w0);
        double alpha = sinW0 / 2.0 * Math.Sqrt((a + 1.0 / a) * (1.0 / slope - 1.0) + 2.0);
        double twoSqrtAAlpha = 2.0 * Math.Sqrt(a) * alpha;

        double b0 = a * ((a + 1.0) + (a - 1.0) * cosW0 + twoSqrtAAlpha);
        double b1 = -2.0 * a * ((a - 1.0) + (a + 1.0) * cosW0);
        double b2 = a * ((a + 1.0) + (a - 1.0) * cosW0 - twoSqrtAAlpha);
        double a0 = (a + 1.0) - (a - 1.0) * cosW0 + twoSqrtAAlpha;
        double a1 = 2.0 * ((a - 1.0) - (a + 1.0) * cosW0);
        double a2 = (a + 1.0) - (a - 1.0) * cosW0 - twoSqrtAAlpha;

        Normalize(b0, b1, b2, a0, a1, a2);
    }

    /// <summary>
    /// ITU-R BS.1770-4 Stage 1 Pre-filter (+4 dB high-shelf above ~1681 Hz).
    /// </summary>
    public void SetBs1770PreFilter(double sampleRate)
    {
        const double db = 3.999843853973347;
        const double f0 = 1681.974450955533;
        const double q = 0.7071752369554196;

        double k = Math.Tan(Math.PI * f0 / sampleRate);
        double vh = Math.Pow(10.0, db / 20.0);
        double vb = Math.Pow(vh, 0.4996667741545416);

        double a0 = 1.0 + k / q + k * k;
        double b0 = (vh + vb * k / q + k * k) / a0;
        double b1 = 2.0 * (k * k - vh) / a0;
        double b2 = (vh - vb * k / q + k * k) / a0;
        double a1 = 2.0 * (k * k - 1.0) / a0;
        double a2 = (1.0 - k / q + k * k) / a0;

        _b0 = b0; _b1 = b1; _b2 = b2; _a1 = a1; _a2 = a2;
    }

    /// <summary>
    /// ITU-R BS.1770-4 Stage 2 RLB High-Pass filter (~38.1 Hz).
    /// </summary>
    public void SetBs1770RlbHighPass(double sampleRate)
    {
        const double f0 = 38.13547087602444;
        const double q = 0.5003270373238773;

        double k = Math.Tan(Math.PI * f0 / sampleRate);
        double a0 = 1.0 + k / q + k * k;
        double b0 = 1.0 / a0;
        double b1 = -2.0 / a0;
        double b2 = 1.0 / a0;
        double a1 = 2.0 * (k * k - 1.0) / a0;
        double a2 = (1.0 - k / q + k * k) / a0;

        _b0 = b0; _b1 = b1; _b2 = b2; _a1 = a1; _a2 = a2;
    }

    private void SetBypass()
    {
        _b0 = 1; _b1 = 0; _b2 = 0; _a1 = 0; _a2 = 0;
    }

    private void Normalize(double b0, double b1, double b2, double a0, double a1, double a2)
    {
        _b0 = b0 / a0;
        _b1 = b1 / a0;
        _b2 = b2 / a0;
        _a1 = a1 / a0;
        _a2 = a2 / a0;
    }
}
