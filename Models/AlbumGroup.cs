using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.ObjectModel;

namespace NordicAirPlayer.Models;

public partial class AlbumGroup : ObservableObject
{
    [ObservableProperty]
    private string _albumTitle = string.Empty;

    [ObservableProperty]
    private string _artist = string.Empty;

    [ObservableProperty]
    private string? _coverPath;

    [ObservableProperty]
    private DateTime _latestDateAdded = DateTime.UtcNow;

    [ObservableProperty]
    private bool _hasFavorites;

    [ObservableProperty]
    private bool _isSelected;

    public ObservableCollection<TrackItem> Tracks { get; } = [];

    public int TrackCount => Tracks.Count;
}
