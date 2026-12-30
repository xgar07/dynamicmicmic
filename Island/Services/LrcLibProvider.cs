using System.Net;
using System.Net.Http;
using System.Text.Json;
using Island.Helpers;
using Island.Models;

namespace Island.Services;

/// <summary>
/// Provider lirik utama menggunakan LRCLIB (lrclib.net).
/// </summary>
public sealed class LrcLibProvider : ILyricsProvider
{
    private readonly HttpClient _http;
    private readonly LoggerService _logger;

    public LrcLibProvider(HttpClient http, LoggerService logger)
    {
        _http = http;
        _logger = logger;
    }

    public string Name => "LRCLIB";

    public async Task<IReadOnlyList<LyricLine>?> SearchAsync(
        string title,
        string artist,
        TimeSpan duration,
        CancellationToken ct)
    {
        int durationSec = duration > TimeSpan.Zero ? (int)Math.Round(duration.TotalSeconds) : 0;
        string encodedTitle = Uri.EscapeDataString(title);
        string encodedArtist = Uri.EscapeDataString(artist);

        string getUrl = durationSec > 0
            ? $"https://lrclib.net/api/get?track_name={encodedTitle}&artist_name={encodedArtist}&duration={durationSec}"
            : $"https://lrclib.net/api/get?track_name={encodedTitle}&artist_name={encodedArtist}";

        try
        {
            using HttpResponseMessage response = await _http.GetAsync(getUrl, ct);
            if (response.IsSuccessStatusCode)
            {
                string json = await response.Content.ReadAsStringAsync(ct);
                using JsonDocument doc = JsonDocument.Parse(json);
                JsonElement root = doc.RootElement;

                string? synced = root.TryGetProperty("syncedLyrics", out JsonElement el) && el.ValueKind == JsonValueKind.String
                    ? el.GetString()
                    : null;

                if (!string.IsNullOrWhiteSpace(synced))
                {
                    string? actualTitle = root.TryGetProperty("trackName", out JsonElement tEl) ? tEl.GetString() : title;
                    string? actualArtist = root.TryGetProperty("artistName", out JsonElement aEl) ? aEl.GetString() : artist;
                    double actualDur = root.TryGetProperty("duration", out JsonElement dEl) && dEl.TryGetDouble(out double dVal) ? dVal : 0;

                    if (LyricsHelper.IsTrackMatch(title, artist, durationSec, actualTitle, actualArtist, actualDur))
                    {
                        IReadOnlyList<LyricLine> parsed = LyricsHelper.ParseLrc(synced);
                        if (parsed.Count > 0)
                        {
                            return parsed;
                        }
                    }
                }
            }
            else if (response.StatusCode != HttpStatusCode.NotFound)
            {
                _logger.Warn($"LRCLIB GET gagal ({(int)response.StatusCode}) untuk '{title}' - '{artist}'");
                return null;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warn($"LRCLIB GET error untuk '{title}': {ex.Message}");
            return null;
        }

        return await SearchFallbackAsync(title, artist, durationSec, ct);
    }

    private async Task<IReadOnlyList<LyricLine>?> SearchFallbackAsync(
        string title,
        string artist,
        int durationSec,
        CancellationToken ct)
    {
        string encodedTitle = Uri.EscapeDataString(title);
        string encodedArtist = Uri.EscapeDataString(artist);
        string searchUrl = string.IsNullOrWhiteSpace(artist)
            ? $"https://lrclib.net/api/search?track_name={encodedTitle}"
            : $"https://lrclib.net/api/search?track_name={encodedTitle}&artist_name={encodedArtist}";

        using HttpResponseMessage response = await _http.GetAsync(searchUrl, ct);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        string json = await response.Content.ReadAsStringAsync(ct);
        using JsonDocument doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            return null;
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

            string? actualTitle = item.TryGetProperty("trackName", out JsonElement tEl) ? tEl.GetString() : null;
            string? actualArtist = item.TryGetProperty("artistName", out JsonElement aEl) ? aEl.GetString() : null;
            double actualDur = item.TryGetProperty("duration", out JsonElement dEl) && dEl.TryGetDouble(out double dVal) ? dVal : 0;

            if (!LyricsHelper.IsTrackMatch(title, artist, durationSec, actualTitle, actualArtist, actualDur))
            {
                continue;
            }

            double diff = durationSec > 0 && actualDur > 0 ? Math.Abs(actualDur - durationSec) : 0;
            if (diff < bestDiff)
            {
                bestDiff = diff;
                bestSynced = syncedText;
            }
        }

        if (string.IsNullOrWhiteSpace(bestSynced))
        {
            return null;
        }

        IReadOnlyList<LyricLine> parsed = LyricsHelper.ParseLrc(bestSynced);
        return parsed.Count > 0 ? parsed : null;
    }
}
