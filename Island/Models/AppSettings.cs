using System.Text.Json.Serialization;

namespace Island.Models;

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

    public AppSettings Clone() => new()
    {
        Language = Language,
        StartWithWindows = StartWithWindows,
        MonitorMode = MonitorMode,
        Theme = Theme,
        Size = Size,
        AccentColor = AccentColor,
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
        ShowLyricsOnIdle = ShowLyricsOnIdle
    };
}
