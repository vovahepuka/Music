using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace NordicAirPlayer.Controls;

public sealed class InlineWaveformControl : Control
{
    public static readonly StyledProperty<float[]?> PeaksProperty =
        AvaloniaProperty.Register<InlineWaveformControl, float[]?>(nameof(Peaks));

    public static readonly StyledProperty<bool> IsActiveProperty =
        AvaloniaProperty.Register<InlineWaveformControl, bool>(nameof(IsActive));

    public static readonly StyledProperty<double> ProgressProperty =
        AvaloniaProperty.Register<InlineWaveformControl, double>(nameof(Progress));

    public float[]? Peaks
    {
        get => GetValue(PeaksProperty);
        set => SetValue(PeaksProperty, value);
    }

    public bool IsActive
    {
        get => GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    public double Progress
    {
        get => GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    private static readonly SolidColorBrush PlayedBrush = new(Color.Parse("#1877F2"));
    private static readonly SolidColorBrush UnplayedBrush = new(Color.Parse("#86B6F2"));

    static InlineWaveformControl()
    {
        AffectsRender<InlineWaveformControl>(PeaksProperty, IsActiveProperty, ProgressProperty);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (!IsActive)
            return;

        double w = Bounds.Width;
        double h = Bounds.Height;
        if (w < 20 || h < 8)
            return;

        var peaks = Peaks is { Length: > 0 } ? Peaks : FallbackPeaks;
        const int barCount = 26;
        double step = w / barCount;
        double barW = Math.Clamp(step * 0.52, 1.5, 2.8);
        double midY = h * 0.5;
        double prog = Math.Clamp(Progress, 0, 1);

        for (int i = 0; i < barCount; i++)
        {
            float amp = peaks[i * peaks.Length / barCount];
            double barH = Math.Max(3.0, amp * (h - 2));
            double x = i * step + (step - barW) * 0.5;
            double y = midY - barH * 0.5;
            bool isPlayed = (i / (double)barCount) <= prog;

            context.DrawRectangle(
                isPlayed ? PlayedBrush : UnplayedBrush,
                null,
                new RoundedRect(new Rect(x, y, barW, barH), barW * 0.5));
        }
    }

    private static readonly float[] FallbackPeaks =
    [
        0.2f, 0.45f, 0.7f, 0.5f, 0.85f, 0.6f, 0.35f, 0.9f, 0.75f, 0.4f, 0.65f, 0.85f, 0.55f,
        0.4f, 0.75f, 0.9f, 0.6f, 0.35f, 0.7f, 0.85f, 0.5f, 0.65f, 0.45f, 0.3f, 0.55f, 0.25f
    ];
}
