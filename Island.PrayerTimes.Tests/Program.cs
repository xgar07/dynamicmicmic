using Island.Models;
using Island.Services;

var defaultOffsets = new Dictionary<string, int>();
IReadOnlyList<PrayerTimeEntry> january = PrayerTimesCalculator.Calculate(
    new DateOnly(2026, 1, 15), -6.8886, 109.6753, 7, defaultOffsets);
IReadOnlyList<PrayerTimeEntry> june = PrayerTimesCalculator.Calculate(
    new DateOnly(2026, 6, 15), -6.8886, 109.6753, 7, defaultOffsets);
IReadOnlyList<PrayerTimeEntry> leapDay = PrayerTimesCalculator.Calculate(
    new DateOnly(2024, 2, 29), -6.8886, 109.6753, 7, defaultOffsets);

Check(january.Count == 6, "Expected six daily entries.");
Console.WriteLine(string.Join(", ", january.Select(entry => $"{entry.Key}={entry.Time:HH:mm}")));
Check(january.Select((entry, index) => index == 0 || entry.Time > january[index - 1].Time).All(value => value),
    "Prayer times must be strictly ordered.");
Check(january.Single(entry => entry.Key == "dhuhr").Time.Hour is >= 11 and <= 12,
    "Dhuhr should be near local noon.");
Check(january.Select(entry => entry.Time).SequenceEqual(june.Select(entry => entry.Time)) == false,
    "Different dates should have different schedules.");
Check(leapDay.Count == 6, "Leap-day calculation should complete.");

foreach (double latitude in new[] { -90d, -89d, 0d, 89d, 90d })
{
    IReadOnlyList<PrayerTimeEntry> extremeLatitude = PrayerTimesCalculator.Calculate(
        new DateOnly(2026, 6, 21), latitude, 0, 0, defaultOffsets);
    Check(extremeLatitude.Count == 6, $"Extreme latitude {latitude} should produce six entries.");
    Check(extremeLatitude.All(entry => entry.Time.Hour is >= 0 and <= 23),
        $"Extreme latitude {latitude} produced an invalid time.");
    Check(extremeLatitude.Select((entry, index) => index == 0 || entry.Time > extremeLatitude[index - 1].Time).All(value => value),
        $"Extreme latitude {latitude} must remain ordered.");
}

Console.WriteLine("Prayer time sanity checks passed.");

static void Check(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}
