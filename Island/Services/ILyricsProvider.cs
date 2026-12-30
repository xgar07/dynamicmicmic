using Island.Models;

namespace Island.Services;

/// <summary>
/// Kontrak sumber lirik tersinkronisasi per baris.
/// </summary>
public interface ILyricsProvider
{
    string Name { get; }

    Task<IReadOnlyList<LyricLine>?> SearchAsync(
        string title,
        string artist,
        TimeSpan duration,
        CancellationToken ct);
}
