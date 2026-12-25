using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using NordicAirPlayer.Models;
using NordicAirPlayer.Services;
using NordicAirPlayer.ViewModels;

namespace NordicAirPlayer.Views;

public partial class MainWindow : Window
{
    private bool _seekDragActive;
    private MainWindowViewModel? _subscribedVm;
    private CancellationTokenSource? _fullscreenHideCts;
    private TrayIcon? _trayIcon;
    private bool _allowRealExit;
    private Avalonia.Threading.DispatcherTimer? _lyricScrollTimer;
    private double _lyricScrollStartY;
    private double _lyricScrollTargetY;
    private DateTime _lyricScrollStartUtc;
    private const double LyricScrollDurationMs = 520.0;

    public MainWindow()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);

        SeekSlider.AddHandler(PointerPressedEvent, OnSeekPointerPressed, RoutingStrategies.Tunnel);
        SeekSlider.AddHandler(PointerReleasedEvent, OnSeekPointerReleasedEvent, RoutingStrategies.Tunnel);
        FullscreenSeekSlider.AddHandler(PointerPressedEvent, OnSeekPointerPressed, RoutingStrategies.Tunnel);
        FullscreenSeekSlider.AddHandler(PointerReleasedEvent, OnSeekPointerReleasedEvent, RoutingStrategies.Tunnel);

        RootDropTarget.AddHandler(DragDrop.DragEnterEvent, OnDragEnter);
        RootDropTarget.AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        RootDropTarget.AddHandler(DragDrop.DropEvent, OnDrop);
        RootDropTarget.AddHandler(PointerPressedEvent, OnRootPointerPressed, RoutingStrategies.Bubble);

        PropertyChanged += OnWindowPropertyChanged;
        DataContextChanged += OnMainDataContextChanged;
        Closing += OnWindowClosing;
        InitializeTrayIcon();
    }

    private void InitializeTrayIcon()
    {
        try
        {
            using var iconStream = Avalonia.Platform.AssetLoader.Open(new Uri("avares://NordicAirPlayer/Assets/app-icon.ico"));
            var menu = new NativeMenu();

            var showItem = new NativeMenuItem("Открыть Music");
            showItem.Click += (_, _) => RestoreFromTray();
            menu.Add(showItem);

            var playPauseItem = new NativeMenuItem("Пауза / Воспроизведение");
            playPauseItem.Click += (_, _) => Vm?.TogglePlayPauseCommand.Execute(null);
            menu.Add(playPauseItem);

            var nextItem = new NativeMenuItem("Следующий трек");
            nextItem.Click += (_, _) => Vm?.NextTrackCommand.Execute(null);
            menu.Add(nextItem);

            menu.Add(new NativeMenuItemSeparator());

            var exitItem = new NativeMenuItem("Выход");
            exitItem.Click += (_, _) =>
            {
                _allowRealExit = true;
                _trayIcon?.Dispose();
                _trayIcon = null;
                Close();
            };
            menu.Add(exitItem);

            _trayIcon = new TrayIcon
            {
                Icon = new WindowIcon(iconStream),
                ToolTipText = "Music",
                Menu = menu,
                IsVisible = true
            };
            _trayIcon.Clicked += (_, _) => RestoreFromTray();
            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            {
                try { _trayIcon?.Dispose(); } catch { }
            };
        }
        catch { }
    }

    private void RestoreFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (!_allowRealExit && _trayIcon is not null)
        {
            e.Cancel = true;
            Hide();
        }
    }

    private void OnMainDataContextChanged(object? sender, EventArgs e)
    {
        if (_subscribedVm is not null)
        {
            _subscribedVm.PropertyChanged -= OnVmPropertyChanged;
            _subscribedVm.ActiveLyricIndexChanged -= ScrollActiveLyricIntoView;
        }
        _subscribedVm = Vm;
        if (_subscribedVm is not null)
        {
            _subscribedVm.PropertyChanged += OnVmPropertyChanged;
            _subscribedVm.ActiveLyricIndexChanged += ScrollActiveLyricIntoView;
        }
    }

    private void ScrollActiveLyricIntoView(int index)
    {
        if (index < 0) return;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (FullscreenLyricsScrollViewer is null || FullscreenLyricsItems is null)
                return;
            if (Vm?.ShowFullscreenLyrics != true || Vm?.IsFullscreenLyricsTab != true)
                return;

            var container = FullscreenLyricsItems.ContainerFromIndex(index);
            if (container is not Control itemControl)
                return;

            var pos = itemControl.TranslatePoint(new Point(0, itemControl.Bounds.Height * 0.5), FullscreenLyricsItems);
            if (pos is null)
                return;

            double maxOffset = Math.Max(0, FullscreenLyricsScrollViewer.Extent.Height - FullscreenLyricsScrollViewer.Viewport.Height);
            double target = Math.Clamp(pos.Value.Y - FullscreenLyricsScrollViewer.Viewport.Height * 0.42, 0, maxOffset);

            _lyricScrollStartY = FullscreenLyricsScrollViewer.Offset.Y;
            _lyricScrollTargetY = target;
            if (Math.Abs(_lyricScrollTargetY - _lyricScrollStartY) < 2.0)
                return;

            _lyricScrollStartUtc = DateTime.UtcNow;
            if (_lyricScrollTimer is null)
            {
                _lyricScrollTimer = new Avalonia.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(16)
                };
                _lyricScrollTimer.Tick += (_, _) =>
                {
                    if (FullscreenLyricsScrollViewer is null)
                    {
                        _lyricScrollTimer.Stop();
                        return;
                    }

                    double t = (DateTime.UtcNow - _lyricScrollStartUtc).TotalMilliseconds / LyricScrollDurationMs;
                    if (t >= 1.0)
                    {
                        FullscreenLyricsScrollViewer.Offset = new Vector(0, _lyricScrollTargetY);
                        _lyricScrollTimer.Stop();
                        return;
                    }

                    // Cubic ease-out for silky smooth deceleration
                    double ease = 1.0 - Math.Pow(1.0 - t, 3);
                    double y = _lyricScrollStartY + (_lyricScrollTargetY - _lyricScrollStartY) * ease;
                    FullscreenLyricsScrollViewer.Offset = new Vector(0, y);
                };
            }

            _lyricScrollTimer.Start();
        }, Avalonia.Threading.DispatcherPriority.Background);
    }

    private void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainWindowViewModel.ShowFullscreenLyrics) || Vm is null)
            return;

        _fullscreenHideCts?.Cancel();
        _fullscreenHideCts?.Dispose();
        _fullscreenHideCts = null;

        if (Vm.ShowFullscreenLyrics)
        {
            FullscreenPlayerOverlay.IsVisible = true;
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (Vm?.ShowFullscreenLyrics == true)
                {
                    FullscreenPlayerOverlay.Opacity = 1.0;
                    FullscreenPlayerOverlay.CornerRadius = new CornerRadius(0);
                    FullscreenPlayerOverlay.RenderTransform =
                        Avalonia.Media.Transformation.TransformOperations.Parse("scale(1, 1)");
                }
            }, Avalonia.Threading.DispatcherPriority.Render);
        }
        else
        {
            FullscreenPlayerOverlay.Opacity = 0.0;
            FullscreenPlayerOverlay.CornerRadius = new CornerRadius(28);
            FullscreenPlayerOverlay.RenderTransform =
                Avalonia.Media.Transformation.TransformOperations.Parse("scale(0.18, 0.18)");
            var cts = new CancellationTokenSource();
            _fullscreenHideCts = cts;
            _ = HideFullscreenOverlayAfterDelayAsync(cts.Token);
        }
    }

    private async Task HideFullscreenOverlayAfterDelayAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(330, ct);
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (!ct.IsCancellationRequested && Vm?.ShowFullscreenLyrics != true)
                    FullscreenPlayerOverlay.IsVisible = false;
            });
        }
        catch (TaskCanceledException) { }
    }

    private MainWindowViewModel? Vm => DataContext as MainWindowViewModel;

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == WindowStateProperty)
        {
            bool isMax = WindowState == WindowState.Maximized;
            if (MaximizeIcon is not null) MaximizeIcon.IsVisible = !isMax;
            if (RestoreIcon is not null) RestoreIcon.IsVisible = isMax;
            if (ResizeHandlesLayer is not null) ResizeHandlesLayer.IsVisible = !isMax;
        }
    }

    private void OnDragEnter(object? sender, DragEventArgs e)
    {
        if (Vm is null) return;
        if (e.DataTransfer.Contains(DataFormat.File))
        {
            e.DragEffects = DragDropEffects.Copy;
            Vm.IsDragOver = true;
        }
        else
        {
            e.DragEffects = DragDropEffects.None;
        }
    }

    private void OnDragLeave(object? sender, DragEventArgs e)
    {
        if (Vm is not null)
            Vm.IsDragOver = false;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        if (Vm is null) return;
        Vm.IsDragOver = false;

        var files = e.DataTransfer.TryGetFiles();
        if (files is null) return;

        var paths = files
            .Select(f => f.TryGetLocalPath())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Cast<string>()
            .ToList();

        if (paths.Count > 0)
        {
            var targetPlaylist = Vm.IsNavPlaylists ? Vm.SelectedPlaylist : null;
            await Vm.ImportFilePathsAsync(paths, targetPlaylist);
        }
    }

    private static bool IsInteractiveControl(Visual? visual)
    {
        var cur = visual;
        while (cur is not null)
        {
            if (cur is Button or TextBox or Slider or ToggleSwitch or ListBoxItem or ScrollBar or Thumb or RepeatButton or CheckBox or ComboBox)
                return true;
            cur = cur.GetVisualParent();
        }
        return false;
    }

    private void OnRootPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled) return;
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && !IsInteractiveControl(e.Source as Visual))
            BeginMoveDrag(e);
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && !IsInteractiveControl(e.Source as Visual))
            BeginMoveDrag(e);
    }

    private void OnTitleBarDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is not Button && e.Source is not TextBox)
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void OnResizeEdgePressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control { Tag: string tag } || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        WindowEdge edge = tag switch
        {
            "North" => WindowEdge.North,
            "South" => WindowEdge.South,
            "West" => WindowEdge.West,
            "East" => WindowEdge.East,
            "NorthWest" => WindowEdge.NorthWest,
            "NorthEast" => WindowEdge.NorthEast,
            "SouthWest" => WindowEdge.SouthWest,
            _ => WindowEdge.SouthEast
        };
        BeginResizeDrag(edge, e);
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
    private void OnMinimizeClick(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximizeClick(object? sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnAlbumCardPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { DataContext: AlbumGroup album })
            Vm?.SelectAlbumCommand.Execute(album);
    }

    private void OnAlbumCardDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: AlbumGroup album })
            Vm?.PlayAlbumCommand.Execute(album);
    }

    private void OnTrackRowDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: TrackItem track })
            Vm?.PlayTrackCommand.Execute(track);
    }

    private void OnAddTrackToSpecificPlaylistClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null || sender is not Button btn || btn.Tag is not PlaylistModel playlist)
            return;

        var track = FindTrackInParentChain(btn);
        if (track is not null)
            Vm.AddTrackToSpecificPlaylist(track, playlist);
    }

    private async void OnChangeTrackCoverClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null || sender is not Button btn) return;
        var track = btn.Tag as TrackItem ?? FindTrackInParentChain(btn);
        if (track is null) return;

        string? img = await PickImageFileAsync();
        if (!string.IsNullOrEmpty(img))
            await Vm.SetTrackCoverFromFileAsync(track, img, applyToWholeAlbum: false);
    }

    private async void OnChangeAlbumCoverClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null || sender is not Button btn) return;
        var track = btn.Tag as TrackItem ?? FindTrackInParentChain(btn);
        if (track is null) return;

        string? img = await PickImageFileAsync();
        if (!string.IsNullOrEmpty(img))
            await Vm.SetTrackCoverFromFileAsync(track, img, applyToWholeAlbum: true);
    }

    private async void OnChangeCurrentTrackCoverClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.CurrentTrack is null) return;
        string? img = await PickImageFileAsync();
        if (!string.IsNullOrEmpty(img))
            await Vm.SetTrackCoverFromFileAsync(Vm.CurrentTrack, img, applyToWholeAlbum: false);
    }

    private async void OnChangePlaylistCoverClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.SelectedPlaylist is null) return;
        string? img = await PickImageFileAsync();
        if (!string.IsNullOrEmpty(img))
            await Vm.SetSelectedPlaylistCoverFromFileAsync(img);
    }

    private static TrackItem? FindTrackInParentChain(StyledElement element)
    {
        StyledElement? cur = element;
        while (cur is not null)
        {
            if (cur.DataContext is TrackItem track)
                return track;
            cur = cur.Parent;
        }
        return null;
    }

    private async Task<string?> PickImageFileAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = false,
            Title = "Select Cover Image",
            FileTypeFilter =
            [
                new FilePickerFileType("Images")
                {
                    Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp"]
                }
            ]
        });

        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    private void OnNewPlaylistKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Vm?.CreatePlaylistCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnLufsChartTrackClicked(TrackItem track) => Vm?.PlayTrackCommand.Execute(track);

    private void OnSeekPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _seekDragActive = true;
        Vm?.BeginSeek();
    }

    private void OnSeekPointerReleasedEvent(object? sender, PointerReleasedEventArgs e)
    {
        if (!_seekDragActive) return;
        _seekDragActive = false;
        var slider = sender as Slider ?? SeekSlider;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (slider is not null)
                Vm?.EndSeek(slider.Value);
        });
    }

    private void OnSeekPointerReleased(object? sender, PointerCaptureLostEventArgs e)
    {
        if (!_seekDragActive) return;
        _seekDragActive = false;
        var slider = sender as Slider ?? SeekSlider;
        if (slider is not null)
            Vm?.EndSeek(slider.Value);
    }

    private async void OnAddFilesClick(object? sender, RoutedEventArgs e) => await PickAndAddFilesAsync(null);
    private async void OnAddFilesToPlaylistClick(object? sender, RoutedEventArgs e) => await PickAndAddFilesAsync(Vm?.SelectedPlaylist);
    private async void OnAddFolderClick(object? sender, RoutedEventArgs e) => await PickAndAddFolderAsync();

    private async void OnLoadLrcClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = false,
            Title = "Select .lrc Lyrics File",
            FileTypeFilter = [new FilePickerFileType("LRC Lyrics") { Patterns = ["*.lrc"] }]
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            Vm.LoadLyricsForPath(path);
    }

    private async Task PickAndAddFilesAsync(PlaylistModel? targetPlaylist)
    {
        if (Vm is null) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = true,
            Title = "Select Audio Files",
            FileTypeFilter =
            [
                new FilePickerFileType("Audio Files")
                {
                    Patterns = MetadataAndCoverService.SupportedExtensions.Select(ext => $"*{ext}").ToList()
                }
            ]
        });

        var paths = files.Select(f => f.TryGetLocalPath()).Where(p => !string.IsNullOrEmpty(p)).Cast<string>().ToList();
        if (paths.Count > 0)
            await Vm.ImportFilePathsAsync(paths, targetPlaylist);
    }

    private async Task PickAndAddFolderAsync()
    {
        if (Vm is null) return;
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            AllowMultiple = false,
            Title = "Select Music Folder"
        });

        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
            await Vm.AddWatchedFolderAsync(path);
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (Vm is null) return;
        if (e.Key == Key.Escape && Vm.IsTrackPickerOpen)
        {
            Vm.CloseTrackPickerCommand.Execute(null);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && Vm.ShowFullscreenLyrics)
        {
            Vm.ToggleFullscreenLyricsCommand.Execute(null);
            e.Handled = true;
            return;
        }
        if (e.Source is TextBox) return;

        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        switch (e.Key)
        {
            case Key.Space:
                Vm.TogglePlayPauseCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.S when !ctrl:
                Vm.StopPlaybackCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Left when ctrl:
                Vm.PreviousTrackCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Right when ctrl:
                Vm.NextTrackCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Left:
                Vm.SeekRelative(-5);
                e.Handled = true;
                break;
            case Key.Right:
                Vm.SeekRelative(5);
                e.Handled = true;
                break;
            case Key.Up:
                Vm.AdjustVolume(5);
                e.Handled = true;
                break;
            case Key.Down:
                Vm.AdjustVolume(-5);
                e.Handled = true;
                break;
            case Key.M:
                Vm.ToggleMuteCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.R:
                Vm.CycleRepeatCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.H:
                Vm.ToggleShuffleCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.O when ctrl && shift:
                _ = PickAndAddFolderAsync();
                e.Handled = true;
                break;
            case Key.O when ctrl:
                _ = PickAndAddFilesAsync(null);
                e.Handled = true;
                break;
            case Key.E when ctrl:
                Vm.NavigateCommand.Execute("AudioLab");
                e.Handled = true;
                break;
        }
    }
}
