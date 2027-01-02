using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Threading;
using Island.Models;
using Island.Services;

namespace Island.ViewModels;

/// <summary>
/// Data tab ibadah. Timer menit hanya hidup selama view tab sedang aktif.
/// </summary>
public sealed class PrayerViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly PrayerService _prayerService;
    private readonly SettingsService _settingsService;
    private readonly DispatcherTimer _minuteTimer;
    private string _nextPrayerText = string.Empty;
    private bool _isActive;
    private bool _disposed;

    public PrayerViewModel(PrayerService prayerService, SettingsService settingsService)
    {
        _prayerService = prayerService;
        _settingsService = settingsService;
        PrayerRows = new ObservableCollection<PrayerTimeRowViewModel>();
        _minuteTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMinutes(1)
        };
        _minuteTimer.Tick += OnMinuteTimerTick;
        _prayerService.ScheduleChanged += OnScheduleChanged;
        _settingsService.SettingsChanged += OnSettingsChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public ObservableCollection<PrayerTimeRowViewModel> PrayerRows { get; }

    public string NextPrayerText
    {
        get => _nextPrayerText;
        private set
        {
            if (_nextPrayerText != value)
            {
                _nextPrayerText = value;
                OnPropertyChanged();
            }
        }
    }

    public void SetActive(bool active)
    {
        if (_isActive == active)
        {
            return;
        }

        _isActive = active;
        if (active)
        {
            Refresh();
            _minuteTimer.Start();
        }
        else
        {
            _minuteTimer.Stop();
        }
    }

    private void OnMinuteTimerTick(object? sender, EventArgs e) => Refresh();

    private void OnScheduleChanged(object? sender, EventArgs e)
    {
        if (_isActive)
        {
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (!_disposed && _isActive)
                {
                    Refresh();
                }
            });
        }
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        if (_isActive)
        {
            Refresh();
        }
    }

    private void Refresh()
    {
        DateTimeOffset now = _prayerService.GetLocalNow();
        IReadOnlyList<PrayerTimeEntry> schedule = _prayerService.GetScheduleFor(DateOnly.FromDateTime(now.DateTime));
        (PrayerTimeEntry nextPrayer, DateTimeOffset prayerAt) = _prayerService.GetNextPrayer(now);
        PrayerRows.Clear();

        foreach (PrayerTimeEntry entry in schedule)
        {
            PrayerRows.Add(new PrayerTimeRowViewModel(
                LocalizationService.GetString($"PrayerName{ToResourceSuffix(entry.Key)}"),
                entry.Time.ToString("HH:mm"),
                entry.Key == "sunrise")
            {
                IsNext = entry.Key == nextPrayer.Key
            });
        }

        int remainingMinutes = Math.Max(0, (int)Math.Ceiling((prayerAt - now).TotalMinutes));
        string remaining = remainingMinutes >= 60
            ? string.Format(
                LocalizationService.GetString("PrayerHoursMinutesFormat"),
                remainingMinutes / 60,
                remainingMinutes % 60)
            : string.Format(LocalizationService.GetString("PrayerMinutesFormat"), remainingMinutes);
        string prayerName = LocalizationService.GetString($"PrayerName{ToResourceSuffix(nextPrayer.Key)}");
        NextPrayerText = string.Format(LocalizationService.GetString("PrayerCountdownFormat"), prayerName, remaining);
    }

    private static string ToResourceSuffix(string key) => key switch
    {
        "fajr" => "Fajr",
        "sunrise" => "Sunrise",
        "dhuhr" => "Dhuhr",
        "asr" => "Asr",
        "maghrib" => "Maghrib",
        "isha" => "Isha",
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, "Nama waktu salat tidak dikenal.")
    };

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _minuteTimer.Stop();
        _minuteTimer.Tick -= OnMinuteTimerTick;
        _prayerService.ScheduleChanged -= OnScheduleChanged;
        _settingsService.SettingsChanged -= OnSettingsChanged;
    }
}
