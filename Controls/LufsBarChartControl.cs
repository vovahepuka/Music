using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using NordicAirPlayer.Models;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;

namespace NordicAirPlayer.Controls;

public sealed class LufsBarChartControl : Control
{
    public static readonly StyledProperty<IReadOnlyList<TrackItem>?> TracksProperty =
        AvaloniaProperty.Register<LufsBarChartControl, IReadOnlyList<TrackItem>?>(nameof(Tracks));

    public static readonly StyledProperty<TrackItem?> CurrentTrackProperty =
        AvaloniaProperty.Register<LufsBarChartControl, TrackItem?>(nameof(CurrentTrack));

    public static readonly StyledProperty<bool> IsDarkThemeProperty =
        AvaloniaProperty.Register<LufsBarChartControl, bool>(nameof(IsDarkTheme));

    public IReadOnlyList<TrackItem>? Tracks
    {
        get => GetValue(TracksProperty);
        set => SetValue(TracksProperty, value);
    }

    public TrackItem? CurrentTrack
    {
        get => GetValue(CurrentTrackProperty);
        set => SetValue(CurrentTrackProperty, value);
    }

    public bool IsDarkTheme
    {
        get => GetValue(IsDarkThemeProperty);
        set => SetValue(IsDarkThemeProperty, value);
    }

    public event Action<TrackItem>? TrackClicked;

    private static readonly SolidColorBrush LightLabelBrush = new(Color.Parse("#7B8A9E"));
    private static readonly SolidColorBrush DarkLabelBrush = new(Color.Parse("#8A9BB5"));
    private static readonly Pen LightGridPen = new(new SolidColorBrush(Color.Parse("#1A556E96")), 1, DashStyle.Dash);
    private static readonly Pen DarkGridPen = new(new SolidColorBrush(Color.Parse("#22FFFFFF")), 1, DashStyle.Dash);
    private static readonly SolidColorBrush LightActiveDotBrush = new(Color.Parse("#0F1A2C"));
    private static readonly SolidColorBrush DarkActiveDotBrush = new(Colors.White);
    private static readonly Typeface LabelTypeface = new("Inter", FontStyle.Normal, FontWeight.Medium);

    private static readonly LinearGradientBrush BlueBarBrush = new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.Parse("#4598FF"), 0.0), new GradientStop(Color.Parse("#1877F2"), 1.0) }
    };

    private static readonly LinearGradientBrush CoralBarBrush = new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.Parse("#FF6A90"), 0.0), new GradientStop(Color.Parse("#FF4778"), 1.0) }
    };

    private readonly List<(Rect HitRect, TrackItem Track)> _hitAreas = [];
    private INotifyCollectionChanged? _subscribedCollection;

    static LufsBarChartControl()
    {
        AffectsRender<LufsBarChartControl>(TracksProperty, CurrentTrackProperty, IsDarkThemeProperty);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TracksProperty)
        {
            if (_subscribedCollection is not null)
                _subscribedCollection.CollectionChanged -= OnCollectionChanged;

            if (change.NewValue is INotifyCollectionChanged col)
            {
                _subscribedCollection = col;
                col.CollectionChanged += OnCollectionChanged;
            }
            else
            {
                _subscribedCollection = null;
            }
        }
        else if (change.Property == CurrentTrackProperty)
        {
            if (change.OldValue is INotifyPropertyChanged oldT)
                oldT.PropertyChanged -= OnTrackChanged;
            if (change.NewValue is INotifyPropertyChanged newT)
                newT.PropertyChanged += OnTrackChanged;
        }
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => InvalidateVisual();
    private void OnTrackChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TrackItem.IntegratedLufs) or nameof(TrackItem.IsAnalyzed))
            InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var pt = e.GetPosition(this);
        foreach (var (rect, track) in _hitAreas)
        {
            if (rect.Contains(pt))
            {
                TrackClicked?.Invoke(track);
                e.Handled = true;
                return;
            }
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        _hitAreas.Clear();

        double w = Bounds.Width;
        double h = Bounds.Height;
        if (w < 40 || h < 40)
            return;

        const double leftPad = 56;
        const double rightPad = 6;
        const double topPad = 8;
        const double bottomPad = 6;

        double plotW = Math.Max(10, w - leftPad - rightPad);
        double plotH = Math.Max(10, h - topPad - bottomPad);

        var labelBrush = IsDarkTheme ? DarkLabelBrush : LightLabelBrush;
        var gridPen = IsDarkTheme ? DarkGridPen : LightGridPen;

        DrawRefLine(context, "-14 LUFS", -14.0, leftPad, topPad, plotW, plotH, labelBrush, gridPen);
        DrawRefLine(context, "-18 LUFS", -18.0, leftPad, topPad, plotW, plotH, labelBrush, gridPen);

        var list = Tracks;
        if (list is null || list.Count == 0)
            return;

        int count = Math.Min(list.Count, 20);
        double gap = Math.Clamp(plotW / Math.Max(count, 1) * 0.30, 3, 8);
        double barW = Math.Clamp((plotW - gap * Math.Max(0, count - 1)) / count, 5, 16);
        double totalBarsW = count * barW + Math.Max(0, count - 1) * gap;
        double startX = leftPad + Math.Max(0, (plotW - totalBarsW) * 0.5);

        var activeRingBrush = IsDarkTheme ? DarkActiveDotBrush : LightActiveDotBrush;

        for (int i = 0; i < count; i++)
        {
            var track = list[i];
            double norm = Math.Clamp((track.IntegratedLufs - (-24.0)) / (-6.0 - (-24.0)), 0.14, 1.0);
            double barH = Math.Max(10, norm * plotH);
            double x = startX + i * (barW + gap);
            double y = topPad + plotH - barH;

            bool isLoud = track.IntegratedLufs > -13.0;
            bool isCurrent = ReferenceEquals(track, CurrentTrack);

            var rect = new Rect(x, y, barW, barH);
            context.DrawRectangle(isLoud ? CoralBarBrush : BlueBarBrush, null, new RoundedRect(rect, 3));

            if (isCurrent)
            {
                double dotR = Math.Min(3.0, barW * 0.32);
                context.DrawEllipse(activeRingBrush, null, new Point(x + barW * 0.5, Math.Max(dotR + 1, y - 5)), dotR, dotR);
            }

            _hitAreas.Add((new Rect(x - gap * 0.5, topPad, barW + gap, plotH), track));
        }
    }

    private static void DrawRefLine(
        DrawingContext context,
        string text,
        double lufs,
        double leftPad,
        double topPad,
        double plotW,
        double plotH,
        IBrush labelBrush,
        IPen gridPen)
    {
        double norm = Math.Clamp((lufs - (-24.0)) / (-6.0 - (-24.0)), 0.05, 0.95);
        double y = topPad + plotH * (1.0 - norm);

        context.DrawLine(gridPen, new Point(leftPad, y), new Point(leftPad + plotW, y));

        var formatted = new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            LabelTypeface,
            10,
            labelBrush);
        context.DrawText(formatted, new Point(0, y - formatted.Height * 0.5));
    }
}
