using System.Net.Http;
using System.Text.Json;
using Island.Helpers;
using Island.Models;

namespace Island.Services;

/// <summary>
/// Provider lirik dari agregator publik LrcApi / KuGou (api.lrc.cx).
/// </summary>
public sealed class LrcApiProvider : ILyricsProvider
{
    private readonly HttpClient _http;

    public LrcApiProvider(HttpClient http)
    {
        _http = http;
    }

    public string Name => "LrcApi (KuGou)";

    public async Task<IReadOnlyList<LyricLine>?> SearchAsync(
        string title,
        string artist,
        TimeSpan duration,
        CancellationToken ct)
    {
        double durationSec = duration > TimeSpan.Zero ? duration.TotalSeconds : 0;
        string url = string.IsNullOrWhiteSpace(artist)
            ? $"https://api.lrc.cx/jsonapi?title={Uri.EscapeDataString(title)}"
            : $"https://api.lrc.cx/jsonapi?title={Uri.EscapeDataString(title)}&artist={Uri.EscapeDataString(artist)}";

        using HttpResponseMessage response = await _http.GetAsync(url, ct);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        string json = await response.Content.ReadAsStringAsync(ct);
        using JsonDocument doc = JsonDocument.Parse(json);

        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in doc.RootElement.EnumerateArray())
            {
                IReadOnlyList<LyricLine>? match = TryExtractMatchingLyrics(item, title, artist, durationSec);
                if (match is not null)
                {
                    return match;
                }
            }
        }
        else if (doc.RootElement.ValueKind == JsonValueKind.Object)
        {
            return TryExtractMatchingLyrics(doc.RootElement, title, artist, durationSec);
        }

        return null;
    }

    private static IReadOnlyList<LyricLine>? TryExtractMatchingLyrics(
        JsonElement item,
        string expectedTitle,
        string expectedArtist,
        double expectedDurationSec)
    {
        if (!item.TryGetProperty("lrc", out JsonElement lrcEl) || lrcEl.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        string? lrc = lrcEl.GetString();
        if (string.IsNullOrWhiteSpace(lrc))
        {
            return null;
        }

        string? actualTitle = item.TryGetProperty("title", out JsonElement tEl) ? tEl.GetString() : null;
        string? actualArtist = item.TryGetProperty("artist", out JsonElement aEl) ? aEl.GetString() : null;
        double actualDur = item.TryGetProperty("duration", out JsonElement dEl) && dEl.TryGetDouble(out double dVal) ? dVal : 0;

        if (!LyricsHelper.IsTrackMatch(expectedTitle, expectedArtist, expectedDurationSec, actualTitle, actualArtist, actualDur))
        {
            return null;
        }

        IReadOnlyList<LyricLine> parsed = LyricsHelper.ParseLrc(lrc);
        return parsed.Count > 0 ? parsed : null;
    }
}
