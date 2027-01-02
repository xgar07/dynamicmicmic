namespace Island.ViewModels;

public sealed class PrayerTimeRowViewModel(string name, string timeText, bool isSunrise)
{
    public string Name { get; } = name;
    public string TimeText { get; } = timeText;
    public bool IsSunrise { get; } = isSunrise;
    public bool IsNext { get; set; }
}
