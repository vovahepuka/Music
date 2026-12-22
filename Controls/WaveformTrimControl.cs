using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using NordicAirPlayer.Models;

namespace NordicAirPlayer.Controls;

public sealed class WaveformTrimControl : Control
{
    public static readonly StyledProperty<TrackItem?> TrackProperty =
        AvaloniaProperty.Register<WaveformTrimControl, TrackItem?>(nameof(Track));

    public static readonly StyledProperty<double> PositionSecondsProperty =
        AvaloniaProperty.Register<WaveformTrimControl, double>(nameof(PositionSeconds));

    public static readonly StyledProperty<bool> SilenceTrimmingEnabledProperty =
        AvaloniaProperty.Register<WaveformTrimControl, bool>(nameof(SilenceTrimmingEnabled), true);

    public static readonly StyledProperty<bool> IsDarkThemeProperty =
        AvaloniaProperty.Register<WaveformTrimControl, bool>(nameof(IsDarkTheme));

    public TrackItem? Track
    {
        get => GetValue(TrackProperty);
        set => SetValue(TrackProperty, value);
    }

    public double PositionSeconds
    {
        get => GetValue(PositionSecondsProperty);
        set => SetValue(PositionSecondsProperty, value);
    }

    public bool SilenceTrimmingEnabled
    {
        get => GetValue(SilenceTrimmingEnabledProperty);
        set => SetValue(SilenceTrimmingEnabledProperty, value);
    }

    public bool IsDarkTheme
    {
        get => GetValue(IsDarkThemeProperty);
        set => SetValue(IsDarkThemeProperty, value);
    }

    private static readonly SolidColorBrush ActiveBrush = new(Color.Parse("#1877F2"));
    private static readonly SolidColorBrush LightNormalBrush = new(Color.Parse("#B4C0D0"));
    private static readonly SolidColorBrush DarkNormalBrush = new(Color.Parse("#6F86A8"));
    private static readonly SolidColorBrush LightTrimmedBrush = new(Color.Parse("#55FF4778"));
    private static readonly SolidColorBrush DarkTrimmedBrush = new(Color.Parse("#55FF5E88"));
    private static readonly SolidColorBrush TrimZoneBgBrush = new(Color.Parse("#14FF4778"));
    private static readonly Pen LightAxisPen = new(new SolidColorBrush(Color.Parse("#1F6B7E99")), 1);
    private static readonly Pen DarkAxisPen = new(new SolidColorBrush(Color.Parse("#22FFFFFF")), 1);
    private static readonly Pen PlayheadPen = new(ActiveBrush, 1.5);

    static WaveformTrimControl()
    {
        AffectsRender<WaveformTrimControl>(TrackProperty, PositionSecondsProperty, SilenceTrimmingEnabledProperty, IsDarkThemeProperty);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        double w = Bounds.Width;
        double h = Bounds.Height;
        if (w < 20 || h < 12)
            return;

        double centerY = h * 0.5;
        var peaks = Track?.WaveformPeaks;
        if (peaks is null || peaks.Length == 0)
            peaks = DefaultWave;

        double dur = Track?.DurationSeconds ?? 18.0;
        double trimStartFrac = dur > 0 ? Math.Clamp((Track?.TrimStartSeconds ?? 0) / dur, 0, 0.45) : 0;
        double trimEndFrac = dur > 0 && (Track?.TrimEndSeconds ?? 0) > 0
            ? Math.Clamp(Track!.TrimEndSeconds / dur, 0.55, 1.0)
            : 1.0;

        double progressFrac = dur > 0 ? Math.Clamp(PositionSeconds / dur, 0, 1) : 0;

        var normalBrush = IsDarkTheme ? DarkNormalBrush : LightNormalBrush;
        var trimmedBrush = IsDarkTheme ? DarkTrimmedBrush : LightTrimmedBrush;

        context.DrawLine(IsDarkTheme ? DarkAxisPen : LightAxisPen, new Point(0, centerY), new Point(w, centerY));

        if (SilenceTrimmingEnabled)
        {
            if (trimStartFrac > 0.01)
                context.DrawRectangle(TrimZoneBgBrush, null, new RoundedRect(new Rect(0, 2, w * trimStartFrac, h - 4), 4));
            if (trimEndFrac < 0.99)
                context.DrawRectangle(TrimZoneBgBrush, null, new RoundedRect(new Rect(w * trimEndFrac, 2, w * (1 - trimEndFrac), h - 4), 4));
        }

        int count = Math.Min(peaks.Length, 48);
        double step = w / count;
        double barW = Math.Clamp(step * 0.55, 1.8, 3.5);

        for (int i = 0; i < count; i++)
        {
            int srcIdx = i * peaks.Length / count;
            float amp = peaks[srcIdx];
            double frac = (i + 0.5) / count;
            double barH = Math.Max(3.0, amp * (h - 6));

            bool inTrimmedEdge = SilenceTrimmingEnabled && (frac < trimStartFrac || frac > trimEndFrac);
            bool passed = frac <= progressFrac;

            IBrush brush = inTrimmedEdge
                ? trimmedBrush
                : (passed ? ActiveBrush : normalBrush);

            double x = i * step + (step - barW) * 0.5;
            double y = centerY - barH * 0.5;
            context.DrawRectangle(brush, null, new RoundedRect(new Rect(x, y, barW, barH), barW * 0.5));
        }

        if (Track is not null && progressFrac > 0.002)
        {
            double px = progressFrac * w;
            context.DrawLine(PlayheadPen, new Point(px, 2), new Point(px, h - 2));
        }
    }

    private static readonly float[] DefaultWave =
    [
        0.06f, 0.06f, 0.14f, 0.34f, 0.62f, 0.48f, 0.76f, 0.90f, 0.54f, 0.40f, 0.72f, 0.85f,
        0.64f, 0.38f, 0.80f, 0.95f, 0.68f, 0.45f, 0.78f, 0.60f, 0.88f, 0.52f, 0.35f, 0.74f,
        0.86f, 0.58f, 0.42f, 0.65f, 0.30f, 0.14f, 0.06f, 0.06f
    ];
}
