using System.Net.Http;
using System.Text.Json;
using Island.Models;

namespace Island.Services;

/// <summary>
/// Provider lirik dari LyricsPlus (lyricsplus.binimum.org).
/// </summary>
public sealed class LyricsPlusProvider : ILyricsProvider
{
    private readonly HttpClient _http;

    public LyricsPlusProvider(HttpClient http)
    {
        _http = http;
    }

    public string Name => "LyricsPlus";

    public async Task<IReadOnlyList<LyricLine>?> SearchAsync(
        string title,
        string artist,
        TimeSpan duration,
        CancellationToken ct)
    {
        int durationSec = duration > TimeSpan.Zero ? (int)Math.Round(duration.TotalSeconds) : 0;
        string url = durationSec > 0
            ? $"https://lyricsplus.binimum.org/v2/lyrics/get?title={Uri.EscapeDataString(title)}&artist={Uri.EscapeDataString(artist)}&duration={durationSec}"
            : $"https://lyricsplus.binimum.org/v2/lyrics/get?title={Uri.EscapeDataString(title)}&artist={Uri.EscapeDataString(artist)}";

        using HttpResponseMessage response = await _http.GetAsync(url, ct);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        string json = await response.Content.ReadAsStringAsync(ct);
        using JsonDocument doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("lyrics", out JsonElement lyricsEl) ||
            lyricsEl.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var lines = new List<LyricLine>();
        foreach (JsonElement item in lyricsEl.EnumerateArray())
        {
            if (!item.TryGetProperty("time", out JsonElement timeEl) ||
                !timeEl.TryGetInt64(out long timeMs))
            {
                continue;
            }

            string text = item.TryGetProperty("text", out JsonElement textEl) && textEl.ValueKind == JsonValueKind.String
                ? textEl.GetString()?.Trim() ?? string.Empty
                : string.Empty;

            lines.Add(new LyricLine(TimeSpan.FromMilliseconds(Math.Max(0, timeMs)), text));
        }

        if (lines.Count == 0)
        {
            return null;
        }

        lines.Sort((a, b) => a.Time.CompareTo(b.Time));
        return lines;
    }
}
