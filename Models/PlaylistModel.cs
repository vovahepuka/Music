using CommunityToolkit.Mvvm.ComponentModel;

namespace NordicAirPlayer.Models;

public partial class PlaylistModel : ObservableObject
{
    [ObservableProperty]
    private string _id = Guid.NewGuid().ToString("N");

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private List<string> _trackPaths = [];

    [ObservableProperty]
    private string? _customCoverPath;

    [ObservableProperty]
    private DateTime _createdAt = DateTime.UtcNow;
}
