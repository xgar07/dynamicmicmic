using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using Island.Helpers;
using Island.Models;
using Island.Services;

namespace Island.ViewModels;

/// <summary>
/// ViewModel untuk panel kalender mini (dibuat hanya saat dibuka dan dibuang saat ditutup).
/// </summary>
public sealed class CalendarViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly CalendarService _calendarService;
    private readonly SettingsService _settingsService;
    private readonly LocalizationService _localizationService;

    private DateTime _displayMonth;
    private DateTime _selectedDate;
    private string? _editingEventId;
    private string _draftTitle = string.Empty;
    private string _draftTime = string.Empty;
    private bool _isEditorOpen;
    private bool _disposed;

    public CalendarViewModel(
        CalendarService calendarService,
        SettingsService settingsService,
        LocalizationService localizationService)
    {
        _calendarService = calendarService;
        _settingsService = settingsService;
        _localizationService = localizationService;

        DateTime today = DateTime.Today;
        _displayMonth = new DateTime(today.Year, today.Month, 1);
        _selectedDate = today;

        Days = new ObservableCollection<CalendarDayViewModel>();
        DayHeaders = new ObservableCollection<string>();
        SelectedDateEvents = new ObservableCollection<CalendarEventItemViewModel>();

        PrevMonthCommand = new RelayCommand(() => ChangeMonth(-1));
        NextMonthCommand = new RelayCommand(() => ChangeMonth(1));
        GoTodayCommand = new RelayCommand(GoToToday);
        SelectDayCommand = new RelayCommand(p =>
        {
            if (p is CalendarDayViewModel day)
            {
                SelectDate(day.Date);
            }
        });
        OpenAddEditorCommand = new RelayCommand(OpenAddEditor);
        EditEventCommand = new RelayCommand(p =>
        {
            if (p is CalendarEventItemViewModel item)
            {
                OpenEditEditor(item);
            }
        });
        DeleteEventCommand = new RelayCommand(p =>
        {
            if (p is CalendarEventItemViewModel item)
            {
                _calendarService.DeleteEvent(item.Id);
            }
        });
        SaveEditorCommand = new RelayCommand(SaveEditor, () => !string.IsNullOrWhiteSpace(DraftTitle));
        CancelEditorCommand = new RelayCommand(CloseEditor);
        DeleteEditingCommand = new RelayCommand(DeleteEditing, () => _editingEventId is not null);

        _calendarService.EventsChanged += OnEventsChanged;
        _settingsService.SettingsChanged += OnSettingsChanged;

        BuildDayHeaders();
        RebuildCalendarGrid();
        RefreshSelectedDateDetails();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<string> DayHeaders { get; }
    public ObservableCollection<CalendarDayViewModel> Days { get; }
    public ObservableCollection<CalendarEventItemViewModel> SelectedDateEvents { get; }

    public ICommand PrevMonthCommand { get; }
    public ICommand NextMonthCommand { get; }
    public ICommand GoTodayCommand { get; }
    public ICommand SelectDayCommand { get; }
    public ICommand OpenAddEditorCommand { get; }
    public ICommand EditEventCommand { get; }
    public ICommand DeleteEventCommand { get; }
    public ICommand SaveEditorCommand { get; }
    public ICommand CancelEditorCommand { get; }
    public ICommand DeleteEditingCommand { get; }

    public string MonthYearTitle => _displayMonth.ToString("MMMM yyyy", _localizationService.CurrentCulture);
    public string SelectedDateLabel => _selectedDate.ToString("dddd, dd MMM yyyy", _localizationService.CurrentCulture);

    public string? SelectedHolidayName =>
        _calendarService.GetHolidayName(_selectedDate, _settingsService.Current.Language);

    public bool HasSelectedHoliday => !string.IsNullOrWhiteSpace(SelectedHolidayName);
    public bool HasNoSelectedEvents => SelectedDateEvents.Count == 0;
    public bool IsEditingExisting => _editingEventId is not null;

    public string? NearestHolidayText
    {
        get
        {
            string lang = _settingsService.Current.Language;
            CultureInfo culture = _localizationService.CurrentCulture;
            DateTime start = _selectedDate.Date;

            for (int offset = 0; offset <= 60; offset++)
            {
                DateTime d = start.AddDays(offset);
                string? name = _calendarService.GetHolidayName(d, lang);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    if (offset == 0)
                    {
                        return string.Format(LocalizationService.GetString("CalendarNearestHolidayToday"), name);
                    }

                    string dateStr = d.ToString("ddd, d MMM", culture);
                    return string.Format(LocalizationService.GetString("CalendarNearestHolidayFormat"), name, dateStr, offset);
                }
            }

            return null;
        }
    }

    public bool HasNearestHoliday => !string.IsNullOrWhiteSpace(NearestHolidayText);

    public bool IsEditorOpen
    {
        get => _isEditorOpen;
        private set
        {
            if (_isEditorOpen != value)
            {
                _isEditorOpen = value;
                OnPropertyChanged();
            }
        }
    }

    public string DraftTitle
    {
        get => _draftTitle;
        set
        {
            if (_draftTitle != value)
            {
                _draftTitle = value;
                OnPropertyChanged();
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public string DraftTime
    {
        get => _draftTime;
        set
        {
            if (_draftTime != value)
            {
                _draftTime = value;
                OnPropertyChanged();
            }
        }
    }

    private void ChangeMonth(int delta)
    {
        _displayMonth = _displayMonth.AddMonths(delta);
        OnPropertyChanged(nameof(MonthYearTitle));
        RebuildCalendarGrid();
    }

    private void GoToToday()
    {
        DateTime today = DateTime.Today;
        _displayMonth = new DateTime(today.Year, today.Month, 1);
        _selectedDate = today;
        OnPropertyChanged(nameof(MonthYearTitle));
        RebuildCalendarGrid();
        RefreshSelectedDateDetails();
    }

    private void SelectDate(DateTime date)
    {
        _selectedDate = date.Date;
        if (date.Month != _displayMonth.Month || date.Year != _displayMonth.Year)
        {
            _displayMonth = new DateTime(date.Year, date.Month, 1);
            OnPropertyChanged(nameof(MonthYearTitle));
        }

        RebuildCalendarGrid();
        RefreshSelectedDateDetails();
    }

    private void OpenAddEditor()
    {
        _editingEventId = null;
        DraftTitle = string.Empty;
        DraftTime = string.Empty;
        OnPropertyChanged(nameof(IsEditingExisting));
        IsEditorOpen = true;
    }

    private void OpenEditEditor(CalendarEventItemViewModel item)
    {
        _editingEventId = item.Id;
        DraftTitle = item.Title;
        DraftTime = item.RawTime ?? string.Empty;
        OnPropertyChanged(nameof(IsEditingExisting));
        IsEditorOpen = true;
    }

    private void DeleteEditing()
    {
        if (_editingEventId is not null)
        {
            _calendarService.DeleteEvent(_editingEventId);
        }

        CloseEditor();
    }

    private void SaveEditor()
    {
        if (string.IsNullOrWhiteSpace(DraftTitle))
        {
            return;
        }

        if (_editingEventId is null)
        {
            _calendarService.AddEvent(DraftTitle, _selectedDate, DraftTime);
        }
        else
        {
            _calendarService.UpdateEvent(_editingEventId, DraftTitle, _selectedDate, DraftTime);
        }

        CloseEditor();
    }

    private void CloseEditor()
    {
        _editingEventId = null;
        DraftTitle = string.Empty;
        DraftTime = string.Empty;
        IsEditorOpen = false;
    }

    private void BuildDayHeaders()
    {
        DayHeaders.Clear();
        CultureInfo culture = _localizationService.CurrentCulture;
        // Senin sebagai awal minggu
        DateTime monday = new(2026, 1, 5);
        for (int i = 0; i < 7; i++)
        {
            DayHeaders.Add(monday.AddDays(i).ToString("ddd", culture));
        }
    }

    private void RebuildCalendarGrid()
    {
        Days.Clear();
        DateTime today = DateTime.Today;
        DateTime firstOfMonth = _displayMonth;

        // Hitung offset dari Senin (Senin=0 .. Minggu=6)
        int offset = ((int)firstOfMonth.DayOfWeek + 6) % 7;
        DateTime startCell = firstOfMonth.AddDays(-offset);
        string lang = _settingsService.Current.Language;

        for (int i = 0; i < 42; i++)
        {
            DateTime cellDate = startCell.AddDays(i);
            bool isCurrentMonth = cellDate.Month == _displayMonth.Month && cellDate.Year == _displayMonth.Year;
            bool isToday = cellDate == today;
            bool isSelected = cellDate == _selectedDate;
            string? holidayName = _calendarService.GetHolidayName(cellDate, lang);
            bool hasEvents = _calendarService.HasEventsOnDate(cellDate);

            Days.Add(new CalendarDayViewModel(
                cellDate,
                isCurrentMonth,
                isToday,
                isSelected,
                holidayName is not null,
                holidayName,
                hasEvents));
        }
    }

    private void RefreshSelectedDateDetails()
    {
        SelectedDateEvents.Clear();
        foreach (CalendarEvent ev in _calendarService.GetEventsForDate(_selectedDate).Take(3))
        {
            string displayTime = string.IsNullOrWhiteSpace(ev.Time)
                ? "•"
                : ev.Time;
            SelectedDateEvents.Add(new CalendarEventItemViewModel(ev.Id, ev.Title, ev.Time, displayTime));
        }

        OnPropertyChanged(nameof(SelectedDateLabel));
        OnPropertyChanged(nameof(SelectedHolidayName));
        OnPropertyChanged(nameof(HasSelectedHoliday));
        OnPropertyChanged(nameof(NearestHolidayText));
        OnPropertyChanged(nameof(HasNearestHoliday));
        OnPropertyChanged(nameof(HasNoSelectedEvents));
    }

    private void OnEventsChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        RebuildCalendarGrid();
        RefreshSelectedDateDetails();
    }

    private void OnSettingsChanged(object? sender, AppSettings e)
    {
        if (_disposed)
        {
            return;
        }

        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (_disposed)
            {
                return;
            }

            BuildDayHeaders();
            OnPropertyChanged(nameof(MonthYearTitle));
            RebuildCalendarGrid();
            RefreshSelectedDateDetails();
        });
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _calendarService.EventsChanged -= OnEventsChanged;
        _settingsService.SettingsChanged -= OnSettingsChanged;
    }
}

public sealed class CalendarDayViewModel
{
    public CalendarDayViewModel(
        DateTime date,
        bool isCurrentMonth,
        bool isToday,
        bool isSelected,
        bool isHoliday,
        string? holidayName,
        bool hasEvents)
    {
        Date = date;
        DayNumber = date.Day.ToString(CultureInfo.InvariantCulture);
        IsCurrentMonth = isCurrentMonth;
        IsToday = isToday;
        IsSelected = isSelected;
        IsHoliday = isHoliday;
        HolidayName = holidayName;
        HasEvents = hasEvents;
    }

    public DateTime Date { get; }
    public string DayNumber { get; }
    public bool IsCurrentMonth { get; }
    public bool IsToday { get; }
    public bool IsSelected { get; }
    public bool IsHoliday { get; }
    public string? HolidayName { get; }
    public bool HasEvents { get; }
}

public sealed class CalendarEventItemViewModel
{
    public CalendarEventItemViewModel(string id, string title, string? rawTime, string displayTime)
    {
        Id = id;
        Title = title;
        RawTime = rawTime;
        DisplayTime = displayTime;
    }

    public string Id { get; }
    public string Title { get; }
    public string? RawTime { get; }
    public string DisplayTime { get; }
}
