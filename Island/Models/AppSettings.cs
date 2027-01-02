using System.Text.Json.Serialization;

namespace Island.Models;

/// <summary>
/// Konfigurasi satu sumber lirik beserta status aktif dan urutannya.
/// </summary>
public sealed class LyricsSourceSetting
{
    [JsonPropertyName("nama")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("aktif")]
    public bool Enabled { get; set; } = true;
}

/// <summary>
/// Model pengaturan aplikasi yang disimpan di %AppData%\Island\settings.json.
/// </summary>
public sealed class AppSettings
{
    [JsonPropertyName("language")]
    public string Language { get; set; } = "id";

    [JsonPropertyName("startWithWindows")]
    public bool StartWithWindows { get; set; } = false;

    [JsonPropertyName("monitorMode")]
    public string MonitorMode { get; set; } = "primary";

    [JsonPropertyName("theme")]
    public string Theme { get; set; } = "dark";

    [JsonPropertyName("size")]
    public string Size { get; set; } = "medium";

    [JsonPropertyName("accentColor")]
    public string AccentColor { get; set; } = "#00E5FF";

    [JsonPropertyName("fontStyle")]
    public string FontStyle { get; set; } = "serif";

    [JsonPropertyName("animationDurationMs")]
    public int AnimationDurationMs { get; set; } = 250;

    [JsonPropertyName("powerSaver")]
    public bool PowerSaver { get; set; } = false;

    [JsonPropertyName("collapseDelayMs")]
    public int CollapseDelayMs { get; set; } = 400;

    [JsonPropertyName("showClockWhenIdle")]
    public bool ShowClockWhenIdle { get; set; } = true;

    [JsonPropertyName("hideOnFullscreen")]
    public bool HideOnFullscreen { get; set; } = true;

    [JsonPropertyName("notifyBattery")]
    public bool NotifyBattery { get; set; } = true;

    [JsonPropertyName("notifyVolume")]
    public bool NotifyVolume { get; set; } = true;

    [JsonPropertyName("notifyMicCamera")]
    public bool NotifyMicCamera { get; set; } = true;

    [JsonPropertyName("enableMusic")]
    public bool EnableMusic { get; set; } = true;

    [JsonPropertyName("showTrackPopup")]
    public bool ShowTrackPopup { get; set; } = true;

    [JsonPropertyName("showLyricsOnIdle")]
    public bool ShowLyricsOnIdle { get; set; } = true;

    [JsonPropertyName("showCalendar")]
    public bool ShowCalendar { get; set; } = true;

    [JsonPropertyName("notifyEvents")]
    public bool NotifyEvents { get; set; } = true;

    [JsonPropertyName("showTimer")]
    public bool ShowTimer { get; set; } = true;

    [JsonPropertyName("timerSound")]
    public bool TimerSound { get; set; } = true;

    [JsonPropertyName("showPrayer")]
    public bool ShowPrayer { get; set; } = true;

    [JsonPropertyName("notifyPrayer")]
    public bool NotifyPrayer { get; set; } = true;

    [JsonPropertyName("prayerReminderMinutes")]
    public int PrayerReminderMinutes { get; set; } = 10;

    [JsonPropertyName("prayerSound")]
    public bool PrayerSound { get; set; }

    [JsonPropertyName("latitude")]
    public double Latitude { get; set; } = -6.8886;

    [JsonPropertyName("longitude")]
    public double Longitude { get; set; } = 109.6753;

    [JsonPropertyName("prayerUtcOffsetHours")]
    public double PrayerUtcOffsetHours { get; set; } = 7;

    [JsonPropertyName("prayerOffsets")]
    public Dictionary<string, int> PrayerOffsets { get; set; } = CreateDefaultPrayerOffsets();

    [JsonPropertyName("lyricsSources")]
    public List<LyricsSourceSetting> LyricsSources { get; set; } = CreateDefaultLyricsSources();

    public static Dictionary<string, int> CreateDefaultPrayerOffsets() => new(StringComparer.Ordinal)
    {
        ["fajr"] = 0,
        ["sunrise"] = 0,
        ["dhuhr"] = 0,
        ["asr"] = 0,
        ["maghrib"] = 0,
        ["isha"] = 0
    };

    public static List<LyricsSourceSetting> CreateDefaultLyricsSources() => new()
    {
        new LyricsSourceSetting { Name = "LRCLIB", Enabled = true },
        new LyricsSourceSetting { Name = "LyricsPlus", Enabled = true },
        new LyricsSourceSetting { Name = "LrcApi (KuGou)", Enabled = true }
    };

    public AppSettings Clone() => new()
    {
        Language = Language,
        StartWithWindows = StartWithWindows,
        MonitorMode = MonitorMode,
        Theme = Theme,
        Size = Size,
        AccentColor = AccentColor,
        FontStyle = FontStyle,
        AnimationDurationMs = AnimationDurationMs,
        PowerSaver = PowerSaver,
        CollapseDelayMs = CollapseDelayMs,
        ShowClockWhenIdle = ShowClockWhenIdle,
        HideOnFullscreen = HideOnFullscreen,
        NotifyBattery = NotifyBattery,
        NotifyVolume = NotifyVolume,
        NotifyMicCamera = NotifyMicCamera,
        EnableMusic = EnableMusic,
        ShowTrackPopup = ShowTrackPopup,
        ShowLyricsOnIdle = ShowLyricsOnIdle,
        ShowCalendar = ShowCalendar,
        NotifyEvents = NotifyEvents,
        ShowTimer = ShowTimer,
        TimerSound = TimerSound,
        ShowPrayer = ShowPrayer,
        NotifyPrayer = NotifyPrayer,
        PrayerReminderMinutes = PrayerReminderMinutes,
        PrayerSound = PrayerSound,
        Latitude = Latitude,
        Longitude = Longitude,
        PrayerUtcOffsetHours = PrayerUtcOffsetHours,
        PrayerOffsets = PrayerOffsets.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal),
        LyricsSources = LyricsSources.Select(s => new LyricsSourceSetting { Name = s.Name, Enabled = s.Enabled }).ToList()
    };
}
