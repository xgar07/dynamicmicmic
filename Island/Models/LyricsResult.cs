namespace Island.Models;

/// <summary>
/// Satu baris lirik tersinkronisasi beserta timestamp kemunculannya.
/// </summary>
public readonly record struct LyricLine(TimeSpan Time, string Text);

/// <summary>
/// Hasil pengambilan dan parsing lirik untuk satu lagu.
/// </summary>
public sealed class LyricsResult
{
    public static LyricsResult Empty { get; } = new(Array.Empty<LyricLine>());

    public LyricsResult(IReadOnlyList<LyricLine> lines)
    {
        Lines = lines;
    }

    public IReadOnlyList<LyricLine> Lines { get; }
    public bool HasSyncedLyrics => Lines.Count > 0;
}
