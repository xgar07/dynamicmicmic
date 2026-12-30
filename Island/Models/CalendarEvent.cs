using System.Text.Json.Serialization;

namespace Island.Models;

/// <summary>
/// Satu agenda lokal pengguna yang disimpan di %AppData%\Island\events.json.
/// </summary>
public sealed class CalendarEvent
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("date")]
    public string Date { get; set; } = string.Empty; // Format yyyy-MM-dd

    [JsonPropertyName("time")]
    public string? Time { get; set; } // Opsional, format HH:mm

    [JsonIgnore]
    public DateTime? ParsedDate => DateTime.TryParseExact(
        Date,
        "yyyy-MM-dd",
        System.Globalization.CultureInfo.InvariantCulture,
        System.Globalization.DateTimeStyles.None,
        out DateTime d)
        ? d.Date
        : null;

    [JsonIgnore]
    public TimeSpan? ParsedTime => !string.IsNullOrWhiteSpace(Time) && TimeSpan.TryParseExact(
        Time,
        @"hh\:mm",
        System.Globalization.CultureInfo.InvariantCulture,
        out TimeSpan t)
        ? t
        : null;
}
