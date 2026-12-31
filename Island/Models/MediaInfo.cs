using Windows.Storage.Streams;

namespace Island.Models;

/// <summary>
/// Data ringkas media yang sedang diputar dari Windows Media Control (GSMTC).
/// </summary>
public sealed class MediaInfo
{
    public static MediaInfo Empty { get; } = new();

    public bool HasMedia { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Artist { get; init; } = string.Empty;
    public bool IsPlaying { get; init; }
    public bool CanPrevious { get; init; }
    public bool CanNext { get; init; }
    public bool CanTogglePlayPause { get; init; }
    public bool CanSeek { get; init; }
    public TimeSpan Position { get; init; }
    public TimeSpan Duration { get; init; }
    public DateTimeOffset LastUpdatedTime { get; init; }
    public IRandomAccessStreamReference? ThumbnailRef { get; init; }
}
