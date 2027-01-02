namespace Island.Models;

/// <summary>
/// Jenis pop-up notifikasi ringan pada Dynamic Island.
/// </summary>
public enum NotificationKind
{
    Track,
    Battery,
    Volume,
    Event,
    Timer,
    Prayer
}

/// <summary>
/// Data notifikasi singkat untuk diantrekan dan ditampilkan sebagai pop-up island.
/// </summary>
public sealed class NotificationItem
{
    public required NotificationKind Kind { get; init; }
    public TimeSpan Duration { get; init; } = TimeSpan.FromSeconds(3);
    public string Title { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public int Percent { get; init; }
    public bool IsCharging { get; init; }
    public bool IsLowWarning { get; init; }
    public bool IsFull { get; init; }
    public bool IsMuted { get; init; }
}
