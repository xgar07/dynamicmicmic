using Island.Models;

namespace Island.Services;

/// <summary>
/// Menghitung waktu salat secara lokal dari posisi Matahari; tidak memakai layanan eksternal.
/// </summary>
public static class PrayerTimesCalculator
{
    private const double FajrAngle = 20;
    private const double IshaAngle = 18;
    private const double SunriseAngle = 0.833;
    private const double AsrShadowFactor = 1;
    private const int IhtiyathMinutes = 2;
    private const double DegreesToRadians = Math.PI / 180;
    private const double RadiansToDegrees = 180 / Math.PI;

    // Sudut Subuh/Isya 20°/18° mengikuti metode SG yang memakai parameter sama;
    // rumus solar dan tinggi terbit 0,833° mengikuti USNO/PrayTimes (praytimes.org/docs/calculation).
    // Asar Syafi'i memakai faktor bayangan 1. Ihtiyath +2 menit adalah default praktis,
    // bukan klaim bahwa besarnya seragam untuk semua jadwal resmi Kemenag.
    public static IReadOnlyList<PrayerTimeEntry> Calculate(
        DateOnly date,
        double latitude,
        double longitude,
        double utcOffsetHours,
        IReadOnlyDictionary<string, int>? corrections = null)
    {
        if (!double.IsFinite(latitude) || !double.IsFinite(longitude) || !double.IsFinite(utcOffsetHours))
        {
            throw new ArgumentOutOfRangeException(nameof(latitude), "Koordinat dan zona waktu harus berupa angka terbatas.");
        }

        latitude = Math.Clamp(latitude, -89.8, 89.8);
        longitude = Math.Clamp(longitude, -180, 180);
        utcOffsetHours = Math.Clamp(utcOffsetHours, -12, 14);

        (double declination, double equationOfTime) = GetSolarCoordinates(date);
        double noon = 12 + utcOffsetHours - longitude / 15 - equationOfTime;
        double sunrise = GetHourAngleTime(noon, latitude, declination, -SunriseAngle, beforeNoon: true)
            ?? noon - 6;
        double sunset = GetHourAngleTime(noon, latitude, declination, -SunriseAngle, beforeNoon: false)
            ?? noon + 6;
        double fajr = GetHourAngleTime(noon, latitude, declination, -FajrAngle, beforeNoon: true)
            ?? GetHighLatitudeTime(sunrise, sunset, FajrAngle, beforeSunrise: true);
        double asrAltitude = Math.Atan(1 / (AsrShadowFactor + Math.Tan(Math.Abs(latitude - declination) * DegreesToRadians)))
            * RadiansToDegrees;
        double asr = GetHourAngleTime(noon, latitude, declination, asrAltitude, beforeNoon: false)
            ?? (noon + sunset) / 2;
        double isha = GetHourAngleTime(noon, latitude, declination, -IshaAngle, beforeNoon: false)
            ?? GetHighLatitudeTime(sunrise, sunset, IshaAngle, beforeSunrise: false);
        double ihtiyathHours = IhtiyathMinutes / 60.0;

        var values = new[]
        {
            ("fajr", fajr + ihtiyathHours),
            ("sunrise", sunrise),
            ("dhuhr", noon + ihtiyathHours),
            ("asr", asr + ihtiyathHours),
            ("maghrib", sunset + ihtiyathHours),
            ("isha", isha + ihtiyathHours)
        };

        var result = new List<PrayerTimeEntry>(values.Length);
        int previousMinute = -1;
        foreach ((string key, double hour) in values)
        {
            int correction = corrections is not null && corrections.TryGetValue(key, out int minutes)
                ? Math.Clamp(minutes, -10, 10)
                : 0;
            int minuteOfDay = (int)Math.Round(hour * 60, MidpointRounding.AwayFromZero) + correction;
            minuteOfDay = Math.Clamp(minuteOfDay, 0, 1439);
            minuteOfDay = Math.Max(minuteOfDay, previousMinute + 1);
            minuteOfDay = Math.Min(minuteOfDay, 1439);
            previousMinute = minuteOfDay;
            result.Add(new PrayerTimeEntry(key, TimeOnly.MinValue.AddMinutes(minuteOfDay)));
        }

        return result;
    }

    private static (double Declination, double EquationOfTime) GetSolarCoordinates(DateOnly date)
    {
        double julianDay = GetJulianDay(date);
        double daysSinceJ2000 = julianDay - 2451545.0;
        double meanAnomaly = NormalizeDegrees(357.529 + 0.98560028 * daysSinceJ2000);
        double meanLongitude = NormalizeDegrees(280.459 + 0.98564736 * daysSinceJ2000);
        double eclipticLongitude = NormalizeDegrees(
            meanLongitude
            + 1.915 * Math.Sin(meanAnomaly * DegreesToRadians)
            + 0.020 * Math.Sin(2 * meanAnomaly * DegreesToRadians));
        double obliquity = 23.439 - 0.00000036 * daysSinceJ2000;
        double rightAscension = Math.Atan2(
            Math.Cos(obliquity * DegreesToRadians) * Math.Sin(eclipticLongitude * DegreesToRadians),
            Math.Cos(eclipticLongitude * DegreesToRadians))
            * RadiansToDegrees / 15;
        rightAscension = NormalizeHours(rightAscension);

        double equationOfTime = NormalizeHours(meanLongitude / 15 - rightAscension);
        if (equationOfTime > 12)
        {
            equationOfTime -= 24;
        }

        double declination = Math.Asin(
            Math.Sin(obliquity * DegreesToRadians) * Math.Sin(eclipticLongitude * DegreesToRadians))
            * RadiansToDegrees;

        return (declination, equationOfTime);
    }

    private static double? GetHourAngleTime(
        double noon,
        double latitude,
        double declination,
        double altitude,
        bool beforeNoon)
    {
        double latRadians = latitude * DegreesToRadians;
        double declinationRadians = declination * DegreesToRadians;
        double altitudeRadians = altitude * DegreesToRadians;
        double denominator = Math.Cos(latRadians) * Math.Cos(declinationRadians);
        if (Math.Abs(denominator) < 1e-12)
        {
            return null;
        }

        double cosineHourAngle = (Math.Sin(altitudeRadians)
            - Math.Sin(latRadians) * Math.Sin(declinationRadians)) / denominator;
        if (!double.IsFinite(cosineHourAngle) || cosineHourAngle < -1 || cosineHourAngle > 1)
        {
            return null;
        }

        double hourAngle = Math.Acos(cosineHourAngle) * RadiansToDegrees / 15;
        return beforeNoon ? noon - hourAngle : noon + hourAngle;
    }

    private static double GetHighLatitudeTime(double sunrise, double sunset, double angle, bool beforeSunrise)
    {
        double daylightHours = sunset - sunrise;
        if (daylightHours < 0)
        {
            daylightHours += 24;
        }

        double nightFraction = Math.Min(angle / 60, 0.5);
        double adjustment = (24 - daylightHours) * nightFraction;
        return beforeSunrise ? sunrise - adjustment : sunset + adjustment;
    }

    private static double GetJulianDay(DateOnly date)
    {
        int a = (14 - date.Month) / 12;
        int year = date.Year + 4800 - a;
        int month = date.Month + 12 * a - 3;
        return date.Day
            + (153 * month + 2) / 5
            + 365 * year
            + year / 4
            - year / 100
            + year / 400
            - 32045;
    }

    private static double NormalizeDegrees(double degrees)
    {
        double normalized = degrees % 360;
        return normalized < 0 ? normalized + 360 : normalized;
    }

    private static double NormalizeHours(double hours)
    {
        double normalized = hours % 24;
        return normalized < 0 ? normalized + 24 : normalized;
    }
}
