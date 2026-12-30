using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Island.Models;

namespace Island.Services;

/// <summary>
/// Mengambil, mem-parse, dan meng-cache lirik tersinkronisasi dari lrclib.net (event-driven, sekali per lagu).
/// </summary>
public sealed partial class LyricsService : IDisposable
{
    private const int MaxDiskCacheFiles = 50;

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(5)
    };

    private static readonly Regex LrcTimestampRegex = CreateLrcTimestampRegex();
    private static readonly Regex ParenSuffixRegex = CreateParenSuffixRegex();
    private static readonly Regex DashSuffixRegex = CreateDashSuffixRegex();
    private static readonly Regex MultiSpaceRegex = CreateMultiSpaceRegex();

    private readonly LoggerService _logger;
    private readonly string _cacheDirectory;
    private string _lastTrackKey = string.Empty;
    private LyricsResult _lastResult = LyricsResult.Empty;
    private bool _disposed;

    static LyricsService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("Island/1.0 (https://github.com/xgar07/Island)");
    }

    public LyricsService(LoggerService logger)
    {
        _logger = logger;
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        _cacheDirectory = Path.Combine(appData, "Island", "lyrics");
    }

    /// <summary>
    /// Mengambil lirik untuk lagu saat ini dari cache memori/disk atau lrclib.net.
    /// </summary>
    public async Task<LyricsResult> GetLyricsAsync(string rawTitle, string rawArtist, TimeSpan duration, CancellationToken ct = default)
    {
        if (_disposed || string.IsNullOrWhiteSpace(rawTitle))
        {
            return LyricsResult.Empty;
        }

        string cleanTitle = CleanTrackTitle(rawTitle);
        string cleanArtist = CleanArtistName(rawArtist);
        int durationSec = duration > TimeSpan.Zero ? (int)Math.Round(duration.TotalSeconds) : 0;
        string trackKey = $"{cleanTitle.ToLowerInvariant()}|{cleanArtist.ToLowerInvariant()}|{durationSec}";

        if (string.Equals(trackKey, _lastTrackKey, StringComparison.Ordinal))
        {
            return _lastResult;
        }

        if (TryLoadFromDiskCache(trackKey, out LyricsResult cached))
        {
            _lastTrackKey = trackKey;
            _lastResult = cached;
            LogLyricsSummary(cleanTitle, cleanArtist, durationSec, "DISK_CACHE", cached);
            return cached;
        }

        LyricsResult fetched = await FetchFromLrcLibAsync(cleanTitle, cleanArtist, durationSec, ct);
        if (ct.IsCancellationRequested)
        {
            return LyricsResult.Empty;
        }

        _lastTrackKey = trackKey;
        _lastResult = fetched;

        if (fetched.HasSyncedLyrics)
        {
            SaveToDiskCache(trackKey, fetched);
        }

        return fetched;
    }

    /// <summary>
    /// Membersihkan akhiran remaster, live, feat, dll. agar pencocokan LRCLIB lebih akurat.
    /// </summary>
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

    private static string CleanArtistName(string artist)
    {
        if (string.IsNullOrWhiteSpace(artist))
        {
            return string.Empty;
        }

        // Ambil artis utama jika dipisahkan koma atau "feat."
        string cleaned = ParenSuffixRegex.Replace(artist, " ");
        int commaIdx = cleaned.IndexOf(',');
        if (commaIdx > 0)
        {
            cleaned = cleaned[..commaIdx];
        }

        return MultiSpaceRegex.Replace(cleaned, " ").Trim();
    }

    private async Task<LyricsResult> FetchFromLrcLibAsync(string title, string artist, int durationSec, CancellationToken ct)
    {
        string encodedTitle = Uri.EscapeDataString(title);
        string encodedArtist = Uri.EscapeDataString(artist);
        string getUrl = durationSec > 0
            ? $"https://lrclib.net/api/get?track_name={encodedTitle}&artist_name={encodedArtist}&duration={durationSec}"
            : $"https://lrclib.net/api/get?track_name={encodedTitle}&artist_name={encodedArtist}";

        try
        {
            using HttpResponseMessage response = await Http.GetAsync(getUrl, ct);
            int statusCode = (int)response.StatusCode;

            if (response.IsSuccessStatusCode)
            {
                string json = await response.Content.ReadAsStringAsync(ct);
                using JsonDocument doc = JsonDocument.Parse(json);
                string? synced = doc.RootElement.TryGetProperty("syncedLyrics", out JsonElement el) && el.ValueKind == JsonValueKind.String
                    ? el.GetString()
                    : null;

                if (!string.IsNullOrWhiteSpace(synced))
                {
                    LyricsResult result = ParseLrc(synced);
                    LogLyricsSummary(title, artist, durationSec, $"GET {statusCode}", result);
                    return result;
                }

                _logger.Info($"LRCLIB GET {statusCode} tanpa syncedLyrics untuk '{title}' - '{artist}', coba /api/search");
            }
            else if (response.StatusCode == HttpStatusCode.NotFound)
            {
                _logger.Info($"LRCLIB GET 404 untuk '{title}' - '{artist}' ({durationSec}s), fallback ke /api/search");
            }
            else
            {
                _logger.Warn($"LRCLIB GET gagal ({statusCode}) untuk '{title}' - '{artist}'");
                return LyricsResult.Empty;
            }
        }
        catch (OperationCanceledException)
        {
            return LyricsResult.Empty;
        }
        catch (Exception ex)
        {
            _logger.Warn($"LRCLIB GET error untuk '{title}': {ex.Message}");
            return LyricsResult.Empty;
        }

        // Fallback ke /api/search
        return await SearchFromLrcLibAsync(title, artist, durationSec, ct);
    }

    private async Task<LyricsResult> SearchFromLrcLibAsync(string title, string artist, int durationSec, CancellationToken ct)
    {
        string encodedTitle = Uri.EscapeDataString(title);
        string encodedArtist = Uri.EscapeDataString(artist);
        string searchUrl = string.IsNullOrWhiteSpace(artist)
            ? $"https://lrclib.net/api/search?track_name={encodedTitle}"
            : $"https://lrclib.net/api/search?track_name={encodedTitle}&artist_name={encodedArtist}";

        try
        {
            using HttpResponseMessage response = await Http.GetAsync(searchUrl, ct);
            int statusCode = (int)response.StatusCode;
            if (!response.IsSuccessStatusCode)
            {
                _logger.Warn($"LRCLIB SEARCH gagal ({statusCode}) untuk '{title}' - '{artist}'");
                return LyricsResult.Empty;
            }

            string json = await response.Content.ReadAsStringAsync(ct);
            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return LyricsResult.Empty;
            }

            string? bestSynced = null;
            double bestDiff = double.MaxValue;

            foreach (JsonElement item in doc.RootElement.EnumerateArray())
            {
                if (!item.TryGetProperty("syncedLyrics", out JsonElement syncedEl) ||
                    syncedEl.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                string? syncedText = syncedEl.GetString();
                if (string.IsNullOrWhiteSpace(syncedText))
                {
                    continue;
                }

                if (durationSec <= 0)
                {
                    bestSynced = syncedText;
                    break;
                }

                if (item.TryGetProperty("duration", out JsonElement durEl) && durEl.TryGetDouble(out double itemDur))
                {
                    double diff = Math.Abs(itemDur - durationSec);
                    if (diff <= 3.0 && diff < bestDiff)
                    {
                        bestDiff = diff;
                        bestSynced = syncedText;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(bestSynced))
            {
                _logger.Info($"LRCLIB SEARCH {statusCode}: tidak ada syncedLyrics cocok (toleransi 3s) untuk '{title}' - '{artist}' ({durationSec}s)");
                return LyricsResult.Empty;
            }

            LyricsResult result = ParseLrc(bestSynced);
            LogLyricsSummary(title, artist, durationSec, $"SEARCH {statusCode}", result);
            return result;
        }
        catch (OperationCanceledException)
        {
            return LyricsResult.Empty;
        }
        catch (Exception ex)
        {
            _logger.Warn($"LRCLIB SEARCH error untuk '{title}': {ex.Message}");
            return LyricsResult.Empty;
        }
    }

    public static LyricsResult ParseLrc(string lrcContent)
    {
        if (string.IsNullOrWhiteSpace(lrcContent))
        {
            return LyricsResult.Empty;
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
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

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

                var ts = new TimeSpan(0, 0, min, sec, ms);
                lines.Add(new LyricLine(ts, text));
            }
        }

        if (lines.Count == 0)
        {
            return LyricsResult.Empty;
        }

        lines.Sort((a, b) => a.Time.CompareTo(b.Time));
        return new LyricsResult(lines);
    }

    private void LogLyricsSummary(string title, string artist, int durationSec, string sourceStatus, LyricsResult result)
    {
        string firstTime = result.HasSyncedLyrics
            ? result.Lines[0].Time.ToString(@"mm\:ss\.ff", CultureInfo.InvariantCulture)
            : "-";
        _logger.Info($"Lirik [{sourceStatus}] '{title}' - '{artist}' ({durationSec}s): {result.Lines.Count} baris, baris pertama @ {firstTime}");
    }

    private string GetCacheFilePath(string trackKey)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(trackKey));
        string hex = Convert.ToHexString(hash)[..16].ToLowerInvariant();
        return Path.Combine(_cacheDirectory, $"{hex}.lrc");
    }

    private bool TryLoadFromDiskCache(string trackKey, out LyricsResult result)
    {
        result = LyricsResult.Empty;
        try
        {
            string path = GetCacheFilePath(trackKey);
            if (!File.Exists(path))
            {
                return false;
            }

            string content = File.ReadAllText(path);
            result = ParseLrc(content);
            if (result.HasSyncedLyrics)
            {
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
                return true;
            }
        }
        catch
        {
            // Abaikan error baca cache disk
        }

        return false;
    }

    private void SaveToDiskCache(string trackKey, LyricsResult result)
    {
        try
        {
            Directory.CreateDirectory(_cacheDirectory);
            string path = GetCacheFilePath(trackKey);

            var sb = new StringBuilder();
            foreach (LyricLine line in result.Lines)
            {
                sb.Append('[');
                sb.Append(line.Time.ToString(@"mm\:ss\.ff", CultureInfo.InvariantCulture));
                sb.Append(']');
                sb.AppendLine(line.Text);
            }

            File.WriteAllText(path, sb.ToString());
            TrimDiskCache();
        }
        catch (Exception ex)
        {
            _logger.Warn($"Gagal menyimpan cache lirik: {ex.Message}");
        }
    }

    private void TrimDiskCache()
    {
        try
        {
            var files = new DirectoryInfo(_cacheDirectory).GetFiles("*.lrc");
            if (files.Length <= MaxDiskCacheFiles)
            {
                return;
            }

            Array.Sort(files, (a, b) => a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc));
            int toDelete = files.Length - MaxDiskCacheFiles;
            for (int i = 0; i < toDelete; i++)
            {
                files[i].Delete();
            }
        }
        catch
        {
            // Abaikan error trim cache
        }
    }

    public void Dispose()
    {
        _disposed = true;
    }

    [GeneratedRegex(@"\[(\d{1,3}):(\d{2})(?:\.(\d{1,3}))?\]")]
    private static partial Regex CreateLrcTimestampRegex();

    [GeneratedRegex(@"\s*[\(\[]\s*(?:feat\.?|ft\.?|featuring|remaster(?:ed)?(?:\s+\d{4})?|live(?:\s+[^)\]]*)?|acoustic|radio\s+edit|deluxe(?:\s+edition)?|bonus\s+track|official\s+(?:video|audio|music\s+video|lyric\s+video)|explicit|clean|mono|stereo)\b[^)\]]*[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex CreateParenSuffixRegex();

    [GeneratedRegex(@"\s+-\s+(?:\d{4}\s+remaster(?:ed)?|remaster(?:ed)?(?:\s+\d{4})?|live(?:\s+.*)?|acoustic(?:\s+version)?|radio\s+edit|single\s+version|album\s+version|deluxe(?:\s+edition)?|explicit|mono|stereo)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex CreateDashSuffixRegex();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex CreateMultiSpaceRegex();
}
