using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Island.Models;

namespace Island.Helpers;

/// <summary>
/// Utilitas normalisasi judul/artis, validasi kecocokan lagu, dan parser format LRC.
/// </summary>
public static partial class LyricsHelper
{
    private static readonly Regex LrcTimestampRegex = CreateLrcTimestampRegex();
    private static readonly Regex ParenSuffixRegex = CreateParenSuffixRegex();
    private static readonly Regex DashSuffixRegex = CreateDashSuffixRegex();
    private static readonly Regex MultiSpaceRegex = CreateMultiSpaceRegex();
    private static readonly Regex PunctuationRegex = CreatePunctuationRegex();

    public static string CleanTrackTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return string.Empty;
        }

        string cleaned = ParenSuffixRegex.Replace(title, " ");
        cleaned = DashSuffixRegex.Replace(cleaned, string.Empty);
        cleaned = MultiSpaceRegex.Replace(cleaned, " ").Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? title.Trim() : cleaned;
    }

    public static string CleanArtistName(string artist)
    {
        if (string.IsNullOrWhiteSpace(artist))
        {
            return string.Empty;
        }

        string cleaned = ParenSuffixRegex.Replace(artist, " ");
        int commaIdx = cleaned.IndexOf(',');
        if (commaIdx > 0)
        {
            cleaned = cleaned[..commaIdx];
        }

        return MultiSpaceRegex.Replace(cleaned, " ").Trim();
    }

    public static string NormalizeForComparison(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        string cleaned = CleanTrackTitle(value).ToLowerInvariant();
        cleaned = PunctuationRegex.Replace(cleaned, " ");
        return MultiSpaceRegex.Replace(cleaned, " ").Trim();
    }

    public static bool IsTrackMatch(
        string expectedTitle,
        string expectedArtist,
        double expectedDurationSec,
        string? actualTitle,
        string? actualArtist,
        double actualDurationSec)
    {
        if (!IsTextMatch(expectedTitle, actualTitle))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(expectedArtist) && !string.IsNullOrWhiteSpace(actualArtist))
        {
            if (!IsTextMatch(expectedArtist, actualArtist))
            {
                return false;
            }
        }

        if (expectedDurationSec > 0 && actualDurationSec > 0)
        {
            if (Math.Abs(expectedDurationSec - actualDurationSec) > 3.0)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsTextMatch(string expected, string? actual)
    {
        if (string.IsNullOrWhiteSpace(actual))
        {
            return false;
        }

        string normExp = NormalizeForComparison(expected);
        string normAct = NormalizeForComparison(actual);
        if (string.IsNullOrEmpty(normExp) || string.IsNullOrEmpty(normAct))
        {
            return false;
        }

        if (string.Equals(normExp, normAct, StringComparison.Ordinal))
        {
            return true;
        }

        if (normExp.Length >= 4 && normAct.Contains(normExp, StringComparison.Ordinal))
        {
            return true;
        }

        if (normAct.Length >= 4 && normExp.Contains(normAct, StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }

    public static IReadOnlyList<LyricLine> ParseLrc(string lrcContent)
    {
        if (string.IsNullOrWhiteSpace(lrcContent))
        {
            return Array.Empty<LyricLine>();
        }

        var lines = new List<LyricLine>();
        string[] rawLines = lrcContent.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);

        foreach (string rawLine in rawLines)
        {
            MatchCollection matches = LrcTimestampRegex.Matches(rawLine);
            if (matches.Count == 0)
            {
                continue;
            }

            int lastMatchEnd = matches[^1].Index + matches[^1].Length;
            string text = rawLine[lastMatchEnd..].Trim();

            foreach (Match m in matches)
            {
                if (!int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int min) ||
                    !int.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int sec))
                {
                    continue;
                }

                int ms = 0;
                if (m.Groups[3].Success)
                {
                    string frac = m.Groups[3].Value;
                    if (frac.Length == 2 && int.TryParse(frac, NumberStyles.Integer, CultureInfo.InvariantCulture, out int cs))
                    {
                        ms = cs * 10;
                    }
                    else if (frac.Length >= 3 && int.TryParse(frac[..3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int msv))
                    {
                        ms = msv;
                    }
                }

                lines.Add(new LyricLine(new TimeSpan(0, 0, min, sec, ms), text));
            }
        }

        if (lines.Count == 0)
        {
            return Array.Empty<LyricLine>();
        }

        lines.Sort((a, b) => a.Time.CompareTo(b.Time));
        return lines;
    }

    public static string SerializeLrc(IReadOnlyList<LyricLine> lines, string sourceName)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(sourceName))
        {
            sb.Append("# Source: ");
            sb.AppendLine(sourceName);
        }

        foreach (LyricLine line in lines)
        {
            sb.Append('[');
            sb.Append(line.Time.ToString(@"mm\:ss\.ff", CultureInfo.InvariantCulture));
            sb.Append(']');
            sb.AppendLine(line.Text);
        }

        return sb.ToString();
    }

    [GeneratedRegex(@"\[(\d{1,3}):(\d{2})(?:\.(\d{1,3}))?\]")]
    private static partial Regex CreateLrcTimestampRegex();

    [GeneratedRegex(@"\s*[\(\[]\s*(?:feat\.?|ft\.?|featuring|remaster(?:ed)?(?:\s+\d{4})?|live(?:\s+[^)\]]*)?|acoustic|radio\s+edit|deluxe(?:\s+edition)?|bonus\s+track|official\s+(?:video|audio|music\s+video|lyric\s+video)|explicit|clean|mono|stereo)\b[^)\]]*[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex CreateParenSuffixRegex();

    [GeneratedRegex(@"\s+-\s+(?:\d{4}\s+remaster(?:ed)?|remaster(?:ed)?(?:\s+\d{4})?|live(?:\s+.*)?|acoustic(?:\s+version)?|radio\s+edit|single\s+version|album\s+version|deluxe(?:\s+edition)?|explicit|mono|stereo)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex CreateDashSuffixRegex();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex CreateMultiSpaceRegex();

    [GeneratedRegex(@"[^\p{L}\p{N}\s]")]
    private static partial Regex CreatePunctuationRegex();
}
