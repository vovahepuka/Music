namespace NordicAirPlayer.Models;

public sealed class HistoryEntry
{
    public string TrackPath { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Artist { get; set; } = string.Empty;
    public string? CoverPath { get; set; }
    public DateTime PlayedAt { get; set; } = DateTime.UtcNow;

    public string PlayedAtFormatted => PlayedAt.ToLocalTime().ToString("dd.MM HH:mm");
}
