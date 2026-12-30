namespace Island.Models;

/// <summary>
/// Satu baris lirik tersinkronisasi beserta timestamp kemunculannya.
/// </summary>
public readonly record struct LyricLine(TimeSpan Time, string Text);

/// <summary>
/// Hasil pengambilan dan parsing lirik untuk satu lagu beserta nama sumbernya.
/// </summary>
public sealed class LyricsResult
{
    public static LyricsResult Empty { get; } = new(Array.Empty<LyricLine>(), string.Empty);

    public LyricsResult(IReadOnlyList<LyricLine> lines, string sourceName = "")
    {
        Lines = lines;
        SourceName = sourceName;
    }

    public IReadOnlyList<LyricLine> Lines { get; }
    public string SourceName { get; }
    public bool HasSyncedLyrics => Lines.Count > 0;
}
