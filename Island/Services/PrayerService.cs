using Island.Models;
using Microsoft.Win32;

namespace Island.Services;

/// <summary>
/// Menyimpan jadwal harian dan mengatur pengingat lewat satu timer sekali jalan.
/// </summary>
public sealed class PrayerService : IDisposable
{
    private readonly SettingsService _settingsService;
    private readonly LoggerService _logger;
    private readonly object _sync = new();
    private readonly System.Threading.Timer _scheduleTimer;
    private readonly Dictionary<DateOnly, IReadOnlyList<PrayerTimeEntry>> _scheduleCache = new();

    private IReadOnlyList<PrayerTimeEntry> _todaySchedule = Array.Empty<PrayerTimeEntry>();
    private PrayerSettingsSnapshot? _calculatedSettings;
    private ScheduledAction? _nextAction;
    private bool _disposed;

    public PrayerService(SettingsService settingsService, LoggerService logger)
    {
        _settingsService = settingsService;
        _logger = logger;
        _scheduleTimer = new System.Threading.Timer(OnScheduleTimer, null, Timeout.Infinite, Timeout.Infinite);
        _settingsService.SettingsChanged += OnSettingsChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    public event EventHandler? ScheduleChanged;
    public event EventHandler<PrayerNotificationEventArgs>? PrayerNotificationTriggered;

    public void Initialize() => RefreshSchedule(forceRecalculation: true);

    public IReadOnlyList<PrayerTimeEntry> GetScheduleFor(DateOnly date)
    {
        PrayerSettingsSnapshot settings = PrayerSettingsSnapshot.From(_settingsService.Current);
        lock (_sync)
        {
            if (_calculatedSettings?.Matches(settings) != true)
            {
                _scheduleCache.Clear();
                _calculatedSettings = settings;
            }

            if (!_scheduleCache.TryGetValue(date, out IReadOnlyList<PrayerTimeEntry>? schedule))
            {
                schedule = Calculate(date, settings);
                _scheduleCache[date] = schedule;
            }

            return schedule.ToArray();
        }
    }

    public DateTimeOffset GetLocalNow()
    {
        double offsetHours = _settingsService.Current.PrayerUtcOffsetHours;
        return DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(offsetHours));
    }

    public (PrayerTimeEntry Entry, DateTimeOffset AtLocal) GetNextPrayer(DateTimeOffset localNow)
    {
        DateOnly today = DateOnly.FromDateTime(localNow.DateTime);
        foreach (PrayerTimeEntry entry in GetScheduleFor(today).Where(IsPrayer))
        {
            DateTimeOffset at = AtLocalTime(today, entry.Time, localNow.Offset);
            if (at > localNow)
            {
                return (entry, at);
            }
        }

        DateOnly tomorrow = today.AddDays(1);
        PrayerTimeEntry firstPrayer = GetScheduleFor(tomorrow).First(IsPrayer);
        return (firstPrayer, AtLocalTime(tomorrow, firstPrayer.Time, localNow.Offset));
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
        => RefreshSchedule(forceRecalculation: false);

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (!_disposed && e.Mode == PowerModes.Resume)
        {
            RefreshSchedule(forceRecalculation: true);
        }
    }

    private void RefreshSchedule(bool forceRecalculation)
    {
        try
        {
            AppSettings settings = _settingsService.Current;
            PrayerSettingsSnapshot snapshot = PrayerSettingsSnapshot.From(settings);
            DateTimeOffset localNow = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(snapshot.UtcOffsetHours));
            DateOnly localDate = DateOnly.FromDateTime(localNow.DateTime);

            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }

                if (_calculatedSettings?.Matches(snapshot) != true)
                {
                    _scheduleCache.Clear();
                    _calculatedSettings = snapshot;
                }

                foreach (DateOnly staleDate in _scheduleCache.Keys.Where(date => date < localDate).ToArray())
                {
                    _scheduleCache.Remove(staleDate);
                }

                if (forceRecalculation || !_scheduleCache.ContainsKey(localDate))
                {
                    _scheduleCache[localDate] = Calculate(localDate, snapshot);
                }

                _todaySchedule = _scheduleCache[localDate];
                ScheduleNextAction(localNow, settings, snapshot);
            }

            ScheduleChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _logger.Error("Gagal menghitung jadwal ibadah", ex);
            lock (_sync)
            {
                _nextAction = null;
                _scheduleTimer.Change(Timeout.Infinite, Timeout.Infinite);
            }
        }
    }

    private void ScheduleNextAction(
        DateTimeOffset localNow,
        AppSettings settings,
        PrayerSettingsSnapshot snapshot)
    {
        _nextAction = null;
        if (!settings.ShowPrayer && !settings.NotifyPrayer)
        {
            _scheduleTimer.Change(Timeout.Infinite, Timeout.Infinite);
            return;
        }

        DateTimeOffset nextMidnight = AtLocalTime(
            DateOnly.FromDateTime(localNow.DateTime).AddDays(1),
            TimeOnly.MinValue,
            localNow.Offset);
        _nextAction = new ScheduledAction(
            nextMidnight,
            DateOnly.FromDateTime(localNow.DateTime),
            null,
            false,
            default);

        if (settings.NotifyPrayer)
        {
            DateOnly today = DateOnly.FromDateTime(localNow.DateTime);
            foreach (DateOnly prayerDate in new[] { today, today.AddDays(1) })
            {
                if (!_scheduleCache.TryGetValue(prayerDate, out IReadOnlyList<PrayerTimeEntry>? daySchedule))
                {
                    daySchedule = Calculate(prayerDate, snapshot);
                    _scheduleCache[prayerDate] = daySchedule;
                }
                foreach (PrayerTimeEntry entry in daySchedule.Where(IsPrayer))
                {
                    DateTimeOffset prayerAt = AtLocalTime(prayerDate, entry.Time, localNow.Offset);
                    if (settings.PrayerReminderMinutes > 0)
                    {
                        DateTimeOffset reminderAt = prayerAt.AddMinutes(-settings.PrayerReminderMinutes);
                        if (reminderAt > localNow && reminderAt < _nextAction.AtLocal)
                        {
                            _nextAction = new ScheduledAction(reminderAt, prayerDate, entry.Key, true, entry.Time);
                        }
                    }

                    if (prayerAt > localNow && prayerAt < _nextAction.AtLocal)
                    {
                        _nextAction = new ScheduledAction(prayerAt, prayerDate, entry.Key, false, entry.Time);
                    }
                }
            }
        }

        TimeSpan delay = _nextAction.AtLocal.UtcDateTime - DateTime.UtcNow;
        if (delay < TimeSpan.FromMilliseconds(50))
        {
            delay = TimeSpan.FromMilliseconds(50);
        }

        _scheduleTimer.Change(delay, Timeout.InfiniteTimeSpan);
    }

    private void OnScheduleTimer(object? state)
    {
        ScheduledAction? action;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            action = _nextAction;
            _nextAction = null;
        }

        if (action is { PrayerKey: not null } dueAction)
        {
            AppSettings settings = _settingsService.Current;
            DateTimeOffset now = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(settings.PrayerUtcOffsetHours));
            if (settings.NotifyPrayer
                && now >= dueAction.AtLocal
                && now - dueAction.AtLocal <= TimeSpan.FromMinutes(1)
                && IsCurrentAction(dueAction))
            {
                PrayerNotificationTriggered?.Invoke(
                    this,
                    new PrayerNotificationEventArgs(dueAction.PrayerKey, dueAction.PrayerTime, dueAction.IsReminder));
            }
        }

        RefreshSchedule(forceRecalculation: false);
    }

    private bool IsCurrentAction(ScheduledAction action)
    {
        PrayerTimeEntry? entry = GetScheduleFor(action.PrayerDate).FirstOrDefault(item =>
            item.Key == action.PrayerKey && item.Time == action.PrayerTime);
        return entry is not null;
    }

    private static IReadOnlyList<PrayerTimeEntry> Calculate(DateOnly date, PrayerSettingsSnapshot settings)
        => PrayerTimesCalculator.Calculate(
            date,
            settings.Latitude,
            settings.Longitude,
            settings.UtcOffsetHours,
            settings.Offsets);

    private static bool IsPrayer(PrayerTimeEntry entry) => entry.Key != "sunrise";

    private static DateTimeOffset AtLocalTime(DateOnly date, TimeOnly time, TimeSpan offset)
        => new(date.ToDateTime(time, DateTimeKind.Unspecified), offset);

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _nextAction = null;
            _scheduleTimer.Change(Timeout.Infinite, Timeout.Infinite);
        }

        _settingsService.SettingsChanged -= OnSettingsChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _scheduleTimer.Dispose();
    }

    private sealed record ScheduledAction(
        DateTimeOffset AtLocal,
        DateOnly PrayerDate,
        string? PrayerKey,
        bool IsReminder,
        TimeOnly PrayerTime);

    private sealed class PrayerSettingsSnapshot
    {
        private PrayerSettingsSnapshot(
            double latitude,
            double longitude,
            double utcOffsetHours,
            Dictionary<string, int> offsets)
        {
            Latitude = latitude;
            Longitude = longitude;
            UtcOffsetHours = utcOffsetHours;
            Offsets = offsets;
        }

        public double Latitude { get; }
        public double Longitude { get; }
        public double UtcOffsetHours { get; }
        public Dictionary<string, int> Offsets { get; }

        public static PrayerSettingsSnapshot From(AppSettings settings)
            => new(
                settings.Latitude,
                settings.Longitude,
                settings.PrayerUtcOffsetHours,
                new Dictionary<string, int>(settings.PrayerOffsets, StringComparer.Ordinal));

        public bool Matches(PrayerSettingsSnapshot other)
            => Latitude == other.Latitude
                && Longitude == other.Longitude
                && UtcOffsetHours == other.UtcOffsetHours
                && Offsets.Count == other.Offsets.Count
                && Offsets.All(pair => other.Offsets.TryGetValue(pair.Key, out int value) && value == pair.Value);
    }
}
