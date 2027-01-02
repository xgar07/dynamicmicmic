using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Threading;
using Island.Models;
using Microsoft.Win32;

namespace Island.Services;

/// <summary>
/// Mengelola agenda lokal (%AppData%\Island\events.json), hari libur nasional, dan pengingat sekali jalan.
/// </summary>
public sealed class CalendarService : IDisposable
{
    private const int SaveDebounceMs = 450;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly LoggerService _logger;
    private readonly string _eventsDir;
    private readonly string _eventsFilePath;
    private readonly object _lock = new();
    private readonly List<CalendarEvent> _events = new();
    private readonly Dictionary<DateTime, (string NameId, string NameEn)> _holidays = new();
    private readonly HashSet<string> _triggeredEventKeys = new();
    private readonly Timer _saveDebounceTimer;
    private readonly DispatcherTimer _reminderTimer;
    private readonly DispatcherTimer _midnightTimer;

    private CalendarEvent? _nextReminderEvent;
    private bool _hasPendingSave;
    private bool _notificationsEnabled = true;
    private bool _disposed;

    public CalendarService(LoggerService logger)
    {
        _logger = logger;
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        _eventsDir = Path.Combine(appData, "Island");
        _eventsFilePath = Path.Combine(_eventsDir, "events.json");

        _saveDebounceTimer = new Timer(_ => FlushSave(), null, Timeout.Infinite, Timeout.Infinite);
        _reminderTimer = new DispatcherTimer(DispatcherPriority.Normal);
        _reminderTimer.Tick += OnReminderTimerTick;

        _midnightTimer = new DispatcherTimer(DispatcherPriority.Background);
        _midnightTimer.Tick += OnMidnightTimerTick;

        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    public event EventHandler? EventsChanged;
    public event EventHandler<CalendarEvent>? EventReminderTriggered;

    public void Initialize(bool notificationsEnabled)
    {
        _notificationsEnabled = notificationsEnabled;
        LoadHolidays();
        LoadEvents();
        ScheduleMidnightRefresh();
        RescheduleNextReminder();
    }

    public void SetNotificationsEnabled(bool enabled)
    {
        if (_notificationsEnabled == enabled)
        {
            return;
        }

        _notificationsEnabled = enabled;
        RescheduleNextReminder();
    }

    public IReadOnlyList<CalendarEvent> GetEventsForDate(DateTime date)
    {
        DateTime target = date.Date;
        lock (_lock)
        {
            return _events
                .Where(e => e.ParsedDate == target)
                .OrderBy(e => e.ParsedTime ?? TimeSpan.MaxValue)
                .ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
    }

    public bool HasEventsOnDate(DateTime date)
    {
        DateTime target = date.Date;
        lock (_lock)
        {
            return _events.Any(e => e.ParsedDate == target);
        }
    }

    public string? GetHolidayName(DateTime date, string languageCode)
    {
        if (_holidays.TryGetValue(date.Date, out (string NameId, string NameEn) info))
        {
            return languageCode == "en" ? info.NameEn : info.NameId;
        }

        return null;
    }

    public void AddEvent(string title, DateTime date, string? time)
    {
        string trimmed = title.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return;
        }

        var item = new CalendarEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            Title = trimmed,
            Date = date.ToString("yyyy-MM-dd"),
            Time = NormalizeTime(time)
        };

        lock (_lock)
        {
            _events.Add(item);
        }

        OnEventsModified();
    }

    public void UpdateEvent(string id, string title, DateTime date, string? time)
    {
        string trimmed = title.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return;
        }

        lock (_lock)
        {
            CalendarEvent? existing = _events.FirstOrDefault(e => e.Id == id);
            if (existing is null)
            {
                return;
            }

            existing.Title = trimmed;
            existing.Date = date.ToString("yyyy-MM-dd");
            existing.Time = NormalizeTime(time);
            _triggeredEventKeys.RemoveWhere(k => k.StartsWith(id + "|", StringComparison.Ordinal));
        }

        OnEventsModified();
    }

    public void DeleteEvent(string id)
    {
        lock (_lock)
        {
            int removed = _events.RemoveAll(e => e.Id == id);
            if (removed == 0)
            {
                return;
            }

            _triggeredEventKeys.RemoveWhere(k => k.StartsWith(id + "|", StringComparison.Ordinal));
        }

        OnEventsModified();
    }

    private void OnEventsModified()
    {
        ScheduleDebouncedSave();
        RescheduleNextReminder();
        EventsChanged?.Invoke(this, EventArgs.Empty);
    }

    private static string? NormalizeTime(string? time)
    {
        if (string.IsNullOrWhiteSpace(time))
        {
            return null;
        }

        if (TimeSpan.TryParseExact(time.Trim(), @"hh\:mm", System.Globalization.CultureInfo.InvariantCulture, out TimeSpan t) ||
            TimeSpan.TryParseExact(time.Trim(), @"h\:mm", System.Globalization.CultureInfo.InvariantCulture, out t))
        {
            return t.ToString(@"hh\:mm");
        }

        return null;
    }

    private void LoadHolidays()
    {
        _holidays.Clear();
        try
        {
            var uri = new Uri("pack://application:,,,/Resources/Fonts/holidays.json", UriKind.Absolute);
            var streamInfo = Application.GetResourceStream(uri);
            if (streamInfo is null)
            {
                return;
            }

            using Stream stream = streamInfo.Stream;
            HolidayFile? file = JsonSerializer.Deserialize<HolidayFile>(stream);
            if (file?.Holidays is null)
            {
                return;
            }

            foreach (HolidayEntry h in file.Holidays)
            {
                if (DateTime.TryParseExact(h.Date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out DateTime dt))
                {
                    _holidays[dt.Date] = (h.NameId ?? string.Empty, h.NameEn ?? h.NameId ?? string.Empty);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Warn($"Gagal memuat holidays.json: {ex.Message}");
        }
    }

    private void LoadEvents()
    {
        lock (_lock)
        {
            _events.Clear();
        }

        try
        {
            if (!File.Exists(_eventsFilePath))
            {
                return;
            }

            string json = File.ReadAllText(_eventsFilePath);
            List<CalendarEvent>? loaded = JsonSerializer.Deserialize<List<CalendarEvent>>(json, JsonOptions);
            if (loaded is null)
            {
                return;
            }

            lock (_lock)
            {
                foreach (CalendarEvent ev in loaded)
                {
                    if (!string.IsNullOrWhiteSpace(ev.Title) && ev.ParsedDate is not null)
                    {
                        if (string.IsNullOrWhiteSpace(ev.Id))
                        {
                            ev.Id = Guid.NewGuid().ToString("N");
                        }

                        _events.Add(ev);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Error("Gagal membaca events.json, mulai dengan daftar agenda kosong", ex);
        }
    }

    private void ScheduleDebouncedSave()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _hasPendingSave = true;
            _saveDebounceTimer.Change(SaveDebounceMs, Timeout.Infinite);
        }
    }

    public void FlushSave()
    {
        List<CalendarEvent> snapshot;
        lock (_lock)
        {
            if (!_hasPendingSave)
            {
                return;
            }

            _hasPendingSave = false;
            snapshot = _events.ToList();
        }

        try
        {
            Directory.CreateDirectory(_eventsDir);
            string json = JsonSerializer.Serialize(snapshot, JsonOptions);
            File.WriteAllText(_eventsFilePath, json);
        }
        catch (Exception ex)
        {
            _logger.Error("Gagal menyimpan events.json", ex);
        }
    }

    private void RescheduleNextReminder()
    {
        _reminderTimer.Stop();
        _nextReminderEvent = null;

        if (_disposed || !_notificationsEnabled)
        {
            return;
        }

        DateTime now = DateTime.Now;
        CalendarEvent? nearest = null;
        DateTime nearestAt = DateTime.MaxValue;

        lock (_lock)
        {
            foreach (CalendarEvent ev in _events)
            {
                if (ev.ParsedDate is not DateTime date || ev.ParsedTime is not TimeSpan time)
                {
                    continue;
                }

                DateTime triggerAt = date.Add(time);
                string key = $"{ev.Id}|{triggerAt:yyyyMMddHHmm}";
                if (_triggeredEventKeys.Contains(key))
                {
                    continue;
                }

                if (triggerAt >= now.AddSeconds(-5) && triggerAt < nearestAt)
                {
                    nearestAt = triggerAt;
                    nearest = ev;
                }
            }
        }

        if (nearest is null)
        {
            return;
        }

        _nextReminderEvent = nearest;
        TimeSpan delay = nearestAt - now;
        if (delay < TimeSpan.FromMilliseconds(50))
        {
            delay = TimeSpan.FromMilliseconds(50);
        }

        _reminderTimer.Interval = delay;
        _reminderTimer.Start();
    }

    private void OnReminderTimerTick(object? sender, EventArgs e)
    {
        _reminderTimer.Stop();
        CalendarEvent? ev = _nextReminderEvent;
        _nextReminderEvent = null;

        if (_disposed || ev is null || !_notificationsEnabled)
        {
            return;
        }

        if (ev.ParsedDate is DateTime d && ev.ParsedTime is TimeSpan t)
        {
            string key = $"{ev.Id}|{d.Add(t):yyyyMMddHHmm}";
            lock (_lock)
            {
                _triggeredEventKeys.Add(key);
            }
        }

        EventReminderTriggered?.Invoke(this, ev);
        RescheduleNextReminder();
    }

    private void ScheduleMidnightRefresh()
    {
        _midnightTimer.Stop();
        if (_disposed)
        {
            return;
        }

        DateTime nextMidnight = DateTime.Today.AddDays(1).AddSeconds(1);
        TimeSpan delay = nextMidnight - DateTime.Now;
        if (delay < TimeSpan.FromSeconds(1))
        {
            delay = TimeSpan.FromSeconds(1);
        }

        _midnightTimer.Interval = delay;
        _midnightTimer.Start();
    }

    private void OnMidnightTimerTick(object? sender, EventArgs e)
    {
        ScheduleMidnightRefresh();
        RescheduleNextReminder();
        EventsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (_disposed || e.Mode != PowerModes.Resume)
        {
            return;
        }

        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (!_disposed)
            {
                ScheduleMidnightRefresh();
                RescheduleNextReminder();
                EventsChanged?.Invoke(this, EventArgs.Empty);
            }
        });
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;

        _reminderTimer.Stop();
        _reminderTimer.Tick -= OnReminderTimerTick;
        _midnightTimer.Stop();
        _midnightTimer.Tick -= OnMidnightTimerTick;

        _saveDebounceTimer.Change(Timeout.Infinite, Timeout.Infinite);
        FlushSave();
        _saveDebounceTimer.Dispose();
    }

    private sealed class HolidayFile
    {
        [JsonPropertyName("holidays")]
        public List<HolidayEntry>? Holidays { get; set; }
    }

    private sealed class HolidayEntry
    {
        [JsonPropertyName("date")]
        public string Date { get; set; } = string.Empty;

        [JsonPropertyName("name_id")]
        public string? NameId { get; set; }

        [JsonPropertyName("name_en")]
        public string? NameEn { get; set; }
    }
}
