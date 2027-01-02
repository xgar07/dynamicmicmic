namespace Island.Models;

public sealed class PrayerNotificationEventArgs(
    string prayerKey,
    TimeOnly prayerTime,
    bool isReminder) : EventArgs
{
    public string PrayerKey { get; } = prayerKey;
    public TimeOnly PrayerTime { get; } = prayerTime;
    public bool IsReminder { get; } = isReminder;
}
