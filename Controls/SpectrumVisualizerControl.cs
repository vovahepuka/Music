using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using NordicAirPlayer.Models;
using NordicAirPlayer.Services.Audio;

namespace NordicAirPlayer.Controls;

public sealed class SpectrumVisualizerControl : Control
{
    public static readonly StyledProperty<FftProcessor?> FftProcessorProperty =
        AvaloniaProperty.Register<SpectrumVisualizerControl, FftProcessor?>(nameof(FftProcessor));

    public static readonly StyledProperty<bool> IsPlayingProperty =
        AvaloniaProperty.Register<SpectrumVisualizerControl, bool>(nameof(IsPlaying));

    public static readonly StyledProperty<VisualizerMode> ModeProperty =
        AvaloniaProperty.Register<SpectrumVisualizerControl, VisualizerMode>(nameof(Mode), VisualizerMode.SpectrumBars);

    public static readonly StyledProperty<bool> IsDarkThemeProperty =
        AvaloniaProperty.Register<SpectrumVisualizerControl, bool>(nameof(IsDarkTheme));

    public FftProcessor? FftProcessor
    {
        get => GetValue(FftProcessorProperty);
        set => SetValue(FftProcessorProperty, value);
    }

    public bool IsPlaying
    {
        get => GetValue(IsPlayingProperty);
        set => SetValue(IsPlayingProperty, value);
    }

    public VisualizerMode Mode
    {
        get => GetValue(ModeProperty);
        set => SetValue(ModeProperty, value);
    }

    public bool IsDarkTheme
    {
        get => GetValue(IsDarkThemeProperty);
        set => SetValue(IsDarkThemeProperty, value);
    }

    private static readonly Pen LightAxisPen = new(new SolidColorBrush(Color.Parse("#1A435C7D")), 1);
    private static readonly Pen DarkAxisPen = new(new SolidColorBrush(Color.Parse("#1FFFFFFF")), 1);
    private static readonly Pen WaveStrokePen = new(new SolidColorBrush(Color.Parse("#1877F2")), 2.2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    private static readonly LinearGradientBrush BarBrush = new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.Parse("#59B2FF"), 0.0), new GradientStop(Color.Parse("#1877F2"), 1.0) }
    };
    private static readonly LinearGradientBrush HotBrush = new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.Parse("#FF7597"), 0.0), new GradientStop(Color.Parse("#1877F2"), 1.0) }
    };
    private static readonly LinearGradientBrush LiquidFillBrush = new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Color.Parse("#551877F2"), 0.0),
            new GradientStop(Color.Parse("#7758B5FF"), 0.5),
            new GradientStop(Color.Parse("#55FF4778"), 1.0)
        }
    };

    private readonly DispatcherTimer _timer;
    private readonly float[] _bands = new float[40];
    private readonly float[] _wave = new float[128];

    static SpectrumVisualizerControl()
    {
        AffectsRender<SpectrumVisualizerControl>(ModeProperty, IsDarkThemeProperty, IsPlayingProperty);
    }

    public SpectrumVisualizerControl()
    {
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
        _timer.Tick += OnTick;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        SyncTimerState();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer.Stop();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsPlayingProperty || change.Property == IsVisibleProperty)
            SyncTimerState();
    }

    private void SyncTimerState()
    {
        if (IsVisible && IsPlaying && VisualRoot is not null)
        {
            if (!_timer.IsEnabled)
                _timer.Start();
        }
        else
        {
            if (_timer.IsEnabled)
                _timer.Stop();
            Array.Clear(_bands);
            Array.Clear(_wave);
            InvalidateVisual();
        }
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (FftProcessor is not null && IsPlaying)
            FftProcessor.ComputeSnapshot(_bands, _wave);
        else
            _timer.Stop();
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        double w = Bounds.Width;
        double h = Bounds.Height;
        if (w < 20 || h < 20)
            return;

        context.DrawLine(IsDarkTheme ? DarkAxisPen : LightAxisPen, new Point(0, h * 0.5), new Point(w, h * 0.5));

        switch (Mode)
        {
            case VisualizerMode.SpectrumBars:
                RenderBars(context, w, h);
                break;
            case VisualizerMode.LiquidWave:
                RenderLiquidWave(context, w, h);
                break;
            case VisualizerMode.Oscilloscope:
                RenderOscilloscope(context, w, h);
                break;
        }
    }

    private void RenderBars(DrawingContext context, double w, double h)
    {
        int n = _bands.Length;
        double gap = Math.Clamp(w / n * 0.28, 2, 6);
        double barW = Math.Max(3, (w - gap * (n - 1)) / n);
        double midY = h * 0.86;
        double maxH = h * 0.78;

        for (int i = 0; i < n; i++)
        {
            float v = _bands[i];
            if (!IsPlaying)
                v = 0.03f + 0.02f * MathF.Sin(i * 0.45f);

            double bh = Math.Max(4, v * maxH);
            double x = i * (barW + gap);
            double y = midY - bh;
            context.DrawRectangle(v > 0.72f ? HotBrush : BarBrush, null, new RoundedRect(new Rect(x, y, barW, bh), barW * 0.45));
        }
    }

    private void RenderLiquidWave(DrawingContext context, double w, double h)
    {
        double midY = h * 0.5;
        int n = _bands.Length;
        var topPoints = new Point[n];
        var bottomPoints = new Point[n];

        for (int i = 0; i < n; i++)
        {
            double x = i * w / (n - 1);
            float v = IsPlaying ? _bands[i] : 0.05f + 0.03f * MathF.Sin(i * 0.3f);
            double dy = Math.Max(3, v * h * 0.42);
            topPoints[i] = new Point(x, midY - dy);
            bottomPoints[i] = new Point(x, midY + dy);
        }

        var fillGeom = new StreamGeometry();
        using (var ctx = fillGeom.Open())
        {
            ctx.BeginFigure(topPoints[0], true);
            for (int i = 1; i < topPoints.Length; i++)
                ctx.LineTo(topPoints[i]);
            for (int i = bottomPoints.Length - 1; i >= 0; i--)
                ctx.LineTo(bottomPoints[i]);
            ctx.EndFigure(true);
        }

        context.DrawGeometry(LiquidFillBrush, WaveStrokePen, fillGeom);
    }

    private void RenderOscilloscope(DrawingContext context, double w, double h)
    {
        double midY = h * 0.5;
        int n = _wave.Length;
        var geom = new StreamGeometry();

        using (var ctx = geom.Open())
        {
            for (int i = 0; i < n; i++)
            {
                double x = i * w / (n - 1);
                double sample = IsPlaying ? Math.Clamp(_wave[i], -1f, 1f) : 0.0;
                double y = midY - sample * (h * 0.40);

                if (i == 0) ctx.BeginFigure(new Point(x, y), false);
                else ctx.LineTo(new Point(x, y));
            }
            ctx.EndFigure(false);
        }

        context.DrawGeometry(null, WaveStrokePen, geom);
    }
}
