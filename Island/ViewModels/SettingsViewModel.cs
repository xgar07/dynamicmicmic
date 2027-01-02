using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using Island.Helpers;
using Island.Models;
using Island.Services;
using Microsoft.Win32;

namespace Island.ViewModels;

/// <summary>
/// ViewModel untuk jendela Pengaturan (dibuat hanya saat dibuka dan dibuang saat ditutup).
/// </summary>
public sealed class SettingsViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly SettingsService _settingsService;
    private readonly StartupService _startupService;
    private readonly LocalizationService _localizationService;
    private readonly ThemeService _themeService;
    private readonly PrivacyIndicatorService _privacyService;
    private readonly LoggerService _logger;

    private int _selectedTabIndex;
    private bool _disposed;
    private string _latitudeInput = string.Empty;
    private string _longitudeInput = string.Empty;
    private string _prayerUtcOffsetInput = string.Empty;
    private string _fajrOffsetInput = "0";
    private string _sunriseOffsetInput = "0";
    private string _dhuhrOffsetInput = "0";
    private string _asrOffsetInput = "0";
    private string _maghribOffsetInput = "0";
    private string _ishaOffsetInput = "0";
    private string _prayerReminderMinutesInput = "10";
    private bool _updatingPrayerInput;

    public SettingsViewModel(
        SettingsService settingsService,
        StartupService startupService,
        LocalizationService localizationService,
        ThemeService themeService,
        PrivacyIndicatorService privacyService,
        LoggerService logger)
    {
        _settingsService = settingsService;
        _startupService = startupService;
        _localizationService = localizationService;
        _themeService = themeService;
        _privacyService = privacyService;
        _logger = logger;

        _settingsService.SettingsChanged += OnSettingsChanged;
        SyncPrayerInputsFromSettings();

        SelectTabCommand = new RelayCommand(p =>
        {
            if (p is string s && int.TryParse(s, out int idx))
            {
                SelectedTabIndex = idx;
            }
        });
        SelectAccentCommand = new RelayCommand(p =>
        {
            if (p is string hex)
            {
                SetAccentColor(hex);
            }
        });
        ExportCommand = new RelayCommand(ExportSettings);
        ImportCommand = new RelayCommand(ImportSettings);
        ResetCommand = new RelayCommand(ResetToDefaults);
        OpenLogsFolderCommand = new RelayCommand(OpenLogsFolder);
        MoveLyricsSourceUpCommand = new RelayCommand(p => MoveLyricsSource(p as LyricsSourceItemViewModel, -1));
        MoveLyricsSourceDownCommand = new RelayCommand(p => MoveLyricsSource(p as LyricsSourceItemViewModel, 1));

        LyricsSources = new ObservableCollection<LyricsSourceItemViewModel>();
        SyncLyricsSourcesFromSettings();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ICommand SelectTabCommand { get; }
    public ICommand SelectAccentCommand { get; }
    public ICommand ExportCommand { get; }
    public ICommand ImportCommand { get; }
    public ICommand ResetCommand { get; }
    public ICommand OpenLogsFolderCommand { get; }
    public ICommand MoveLyricsSourceUpCommand { get; }
    public ICommand MoveLyricsSourceDownCommand { get; }

    public ObservableCollection<LyricsSourceItemViewModel> LyricsSources { get; }

    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set
        {
            if (_selectedTabIndex != value)
            {
                _selectedTabIndex = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsGeneralTab));
                OnPropertyChanged(nameof(IsAppearanceTab));
                OnPropertyChanged(nameof(IsBehaviorTab));
                OnPropertyChanged(nameof(IsMusicTab));
                OnPropertyChanged(nameof(IsAboutTab));
            }
        }
    }

    public bool IsGeneralTab => _selectedTabIndex == 0;
    public bool IsAppearanceTab => _selectedTabIndex == 1;
    public bool IsBehaviorTab => _selectedTabIndex == 2;
    public bool IsMusicTab => _selectedTabIndex == 3;
    public bool IsAboutTab => _selectedTabIndex == 4;

    // Umum
    public bool IsIndonesian
    {
        get => _settingsService.Current.Language == "id";
        set
        {
            if (value && _settingsService.Current.Language != "id")
            {
                SetLanguage("id");
            }
        }
    }

    public bool IsEnglish
    {
        get => _settingsService.Current.Language == "en";
        set
        {
            if (value && _settingsService.Current.Language != "en")
            {
                SetLanguage("en");
            }
        }
    }

    public bool StartWithWindows
    {
        get => _settingsService.Current.StartWithWindows;
        set
        {
            if (_settingsService.Current.StartWithWindows == value)
            {
                return;
            }

            if (_startupService.SetEnabled(value))
            {
                _settingsService.Update(s => s.StartWithWindows = value);
            }
            else
            {
                OnPropertyChanged();
                MessageBox.Show(
                    LocalizationService.GetString("StartupErrorMessage"),
                    LocalizationService.GetString("AppTitle"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
    }

    public bool IsPrimaryMonitor
    {
        get => _settingsService.Current.MonitorMode == "primary";
        set
        {
            if (value && _settingsService.Current.MonitorMode != "primary")
            {
                _settingsService.Update(s => s.MonitorMode = "primary");
            }
        }
    }

    public bool IsCursorMonitor
    {
        get => _settingsService.Current.MonitorMode == "cursor";
        set
        {
            if (value && _settingsService.Current.MonitorMode != "cursor")
            {
                _settingsService.Update(s => s.MonitorMode = "cursor");
            }
        }
    }

    // Tampilan
    public bool IsThemeDark
    {
        get => _settingsService.Current.Theme == "dark";
        set { if (value) SetTheme("dark"); }
    }

    public bool IsThemeLight
    {
        get => _settingsService.Current.Theme == "light";
        set { if (value) SetTheme("light"); }
    }

    public bool IsThemeSystem
    {
        get => _settingsService.Current.Theme == "system";
        set { if (value) SetTheme("system"); }
    }

    public bool IsSerifFont
    {
        get => _settingsService.Current.FontStyle == "serif";
        set { if (value) _settingsService.Update(s => s.FontStyle = "serif"); }
    }

    public bool IsSystemFont
    {
        get => _settingsService.Current.FontStyle == "system";
        set { if (value) _settingsService.Update(s => s.FontStyle = "system"); }
    }

    public string AccentColor => _settingsService.Current.AccentColor;
    public bool IsAccentCyan => string.Equals(AccentColor, "#00E5FF", StringComparison.OrdinalIgnoreCase);
    public bool IsAccentBlue => string.Equals(AccentColor, "#3B82F6", StringComparison.OrdinalIgnoreCase);
    public bool IsAccentEmerald => string.Equals(AccentColor, "#10B981", StringComparison.OrdinalIgnoreCase);
    public bool IsAccentViolet => string.Equals(AccentColor, "#8B5CF6", StringComparison.OrdinalIgnoreCase);
    public bool IsAccentAmber => string.Equals(AccentColor, "#F59E0B", StringComparison.OrdinalIgnoreCase);
    public bool IsAccentRose => string.Equals(AccentColor, "#F43F5E", StringComparison.OrdinalIgnoreCase);

    public bool IsSizeSmall
    {
        get => _settingsService.Current.Size == "small";
        set { if (value) _settingsService.Update(s => s.Size = "small"); }
    }

    public bool IsSizeMedium
    {
        get => _settingsService.Current.Size == "medium";
        set { if (value) _settingsService.Update(s => s.Size = "medium"); }
    }

    public bool IsSizeLarge
    {
        get => _settingsService.Current.Size == "large";
        set { if (value) _settingsService.Update(s => s.Size = "large"); }
    }

    public int AnimationDurationMs
    {
        get => _settingsService.Current.AnimationDurationMs;
        set
        {
            if (_settingsService.Current.AnimationDurationMs != value)
            {
                _settingsService.Update(s => s.AnimationDurationMs = value);
                OnPropertyChanged(nameof(AnimationDurationLabel));
            }
        }
    }

    public string AnimationDurationLabel => $"{AnimationDurationMs} ms";

    public bool PowerSaver
    {
        get => _settingsService.Current.PowerSaver;
        set
        {
            if (_settingsService.Current.PowerSaver != value)
            {
                _settingsService.Update(s => s.PowerSaver = value);
                OnPropertyChanged(nameof(CanEditAnimationDuration));
            }
        }
    }

    public bool CanEditAnimationDuration => !PowerSaver;

    // Perilaku
    public int CollapseDelayMs
    {
        get => _settingsService.Current.CollapseDelayMs;
        set
        {
            if (_settingsService.Current.CollapseDelayMs != value)
            {
                _settingsService.Update(s => s.CollapseDelayMs = value);
                OnPropertyChanged(nameof(CollapseDelayLabel));
            }
        }
    }

    public string CollapseDelayLabel => $"{CollapseDelayMs} ms";

    public bool ShowClockWhenIdle
    {
        get => _settingsService.Current.ShowClockWhenIdle;
        set
        {
            if (_settingsService.Current.ShowClockWhenIdle != value)
            {
                _settingsService.Update(s => s.ShowClockWhenIdle = value);
            }
        }
    }

    public bool HideOnFullscreen
    {
        get => _settingsService.Current.HideOnFullscreen;
        set
        {
            if (_settingsService.Current.HideOnFullscreen != value)
            {
                _settingsService.Update(s => s.HideOnFullscreen = value);
            }
        }
    }

    public bool NotifyBattery
    {
        get => _settingsService.Current.NotifyBattery;
        set
        {
            if (_settingsService.Current.NotifyBattery != value)
            {
                _settingsService.Update(s => s.NotifyBattery = value);
            }
        }
    }

    public bool NotifyVolume
    {
        get => _settingsService.Current.NotifyVolume;
        set
        {
            if (_settingsService.Current.NotifyVolume != value)
            {
                _settingsService.Update(s => s.NotifyVolume = value);
            }
        }
    }

    public bool NotifyMicCamera
    {
        get => _settingsService.Current.NotifyMicCamera;
        set
        {
            if (_settingsService.Current.NotifyMicCamera != value)
            {
                _settingsService.Update(s => s.NotifyMicCamera = value);
                _privacyService.SetEnabled(value);
            }
        }
    }

    public bool ShowCalendar
    {
        get => _settingsService.Current.ShowCalendar;
        set
        {
            if (_settingsService.Current.ShowCalendar != value)
            {
                _settingsService.Update(s => s.ShowCalendar = value);
            }
        }
    }

    public bool NotifyEvents
    {
        get => _settingsService.Current.NotifyEvents;
        set
        {
            if (_settingsService.Current.NotifyEvents != value)
            {
                _settingsService.Update(s => s.NotifyEvents = value);
            }
        }
    }

    public bool ShowTimer
    {
        get => _settingsService.Current.ShowTimer;
        set
        {
            if (_settingsService.Current.ShowTimer != value)
            {
                _settingsService.Update(s => s.ShowTimer = value);
            }
        }
    }

    public bool TimerSound
    {
        get => _settingsService.Current.TimerSound;
        set
        {
            if (_settingsService.Current.TimerSound != value)
            {
                _settingsService.Update(s => s.TimerSound = value);
            }
        }
    }

    public bool ShowPrayer
    {
        get => _settingsService.Current.ShowPrayer;
        set
        {
            if (_settingsService.Current.ShowPrayer != value)
            {
                _settingsService.Update(s => s.ShowPrayer = value);
            }
        }
    }

    public bool NotifyPrayer
    {
        get => _settingsService.Current.NotifyPrayer;
        set
        {
            if (_settingsService.Current.NotifyPrayer != value)
            {
                _settingsService.Update(s => s.NotifyPrayer = value);
            }
        }
    }

    public bool PrayerSound
    {
        get => _settingsService.Current.PrayerSound;
        set
        {
            if (_settingsService.Current.PrayerSound != value)
            {
                _settingsService.Update(s => s.PrayerSound = value);
            }
        }
    }

    public string PrayerReminderMinutesInput
    {
        get => _prayerReminderMinutesInput;
        set
        {
            SetField(ref _prayerReminderMinutesInput, value);
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int minutes)
                && minutes is >= 0 and <= 180)
            {
                UpdatePrayerSettings(s => s.PrayerReminderMinutes = minutes);
            }
        }
    }

    public string LatitudeInput
    {
        get => _latitudeInput;
        set
        {
            SetField(ref _latitudeInput, value);
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double latitude)
                && latitude is >= -90 and <= 90)
            {
                UpdatePrayerSettings(s => s.Latitude = latitude);
            }
        }
    }

    public string LongitudeInput
    {
        get => _longitudeInput;
        set
        {
            SetField(ref _longitudeInput, value);
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double longitude)
                && longitude is >= -180 and <= 180)
            {
                UpdatePrayerSettings(s => s.Longitude = longitude);
            }
        }
    }

    public string PrayerUtcOffsetInput
    {
        get => _prayerUtcOffsetInput;
        set
        {
            SetField(ref _prayerUtcOffsetInput, value);
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double offset)
                && offset is >= -12 and <= 14)
            {
                UpdatePrayerSettings(s => s.PrayerUtcOffsetHours = offset);
            }
        }
    }

    public string FajrOffsetInput { get => _fajrOffsetInput; set => SetPrayerOffsetInput(ref _fajrOffsetInput, "fajr", value); }
    public string SunriseOffsetInput { get => _sunriseOffsetInput; set => SetPrayerOffsetInput(ref _sunriseOffsetInput, "sunrise", value); }
    public string DhuhrOffsetInput { get => _dhuhrOffsetInput; set => SetPrayerOffsetInput(ref _dhuhrOffsetInput, "dhuhr", value); }
    public string AsrOffsetInput { get => _asrOffsetInput; set => SetPrayerOffsetInput(ref _asrOffsetInput, "asr", value); }
    public string MaghribOffsetInput { get => _maghribOffsetInput; set => SetPrayerOffsetInput(ref _maghribOffsetInput, "maghrib", value); }
    public string IshaOffsetInput { get => _ishaOffsetInput; set => SetPrayerOffsetInput(ref _ishaOffsetInput, "isha", value); }

    // Musik
    public bool EnableMusic
    {
        get => _settingsService.Current.EnableMusic;
        set
        {
            if (_settingsService.Current.EnableMusic != value)
            {
                _settingsService.Update(s => s.EnableMusic = value);
            }
        }
    }

    public bool ShowTrackPopup
    {
        get => _settingsService.Current.ShowTrackPopup;
        set
        {
            if (_settingsService.Current.ShowTrackPopup != value)
            {
                _settingsService.Update(s => s.ShowTrackPopup = value);
            }
        }
    }

    public bool ShowLyricsOnIdle
    {
        get => _settingsService.Current.ShowLyricsOnIdle;
        set
        {
            if (_settingsService.Current.ShowLyricsOnIdle != value)
            {
                _settingsService.Update(s => s.ShowLyricsOnIdle = value);
            }
        }
    }

    // Tentang
    public string AppVersion => Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
    public string SettingsFilePath => _settingsService.SettingsFilePath;

    private void SetLanguage(string language)
    {
        _localizationService.ApplyLanguage(language);
        _settingsService.Update(s => s.Language = language);
    }

    private void SetTheme(string theme)
    {
        if (_settingsService.Current.Theme == theme)
        {
            return;
        }

        _themeService.ApplyTheme(theme, _settingsService.Current.AccentColor);
        _settingsService.Update(s => s.Theme = theme);
    }

    private void SetAccentColor(string hex)
    {
        if (string.Equals(_settingsService.Current.AccentColor, hex, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _themeService.ApplyTheme(_settingsService.Current.Theme, hex);
        _settingsService.Update(s => s.AccentColor = hex);
    }

    private void ExportSettings()
    {
        var dialog = new SaveFileDialog
        {
            Filter = "JSON (*.json)|*.json",
            FileName = "island-settings.json",
            DefaultExt = ".json"
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            _settingsService.ExportToFile(dialog.FileName);
            MessageBox.Show(
                LocalizationService.GetString("MsgExportSuccess"),
                LocalizationService.GetString("SettingsWindowTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            _logger.Error("Gagal mengekspor pengaturan", ex);
            string msg = string.Format(LocalizationService.GetString("MsgExportError"), ex.Message);
            MessageBox.Show(msg, LocalizationService.GetString("SettingsWindowTitle"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ImportSettings()
    {
        var dialog = new OpenFileDialog
        {
            Filter = "JSON (*.json)|*.json",
            DefaultExt = ".json"
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        if (!_settingsService.TryImportFromFile(dialog.FileName))
        {
            MessageBox.Show(
                LocalizationService.GetString("MsgImportInvalid"),
                LocalizationService.GetString("SettingsWindowTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        ApplySideEffectsFromCurrentSettings();
        MessageBox.Show(
            LocalizationService.GetString("MsgImportSuccess"),
            LocalizationService.GetString("SettingsWindowTitle"),
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void ResetToDefaults()
    {
        MessageBoxResult confirm = MessageBox.Show(
            LocalizationService.GetString("MsgResetConfirm"),
            LocalizationService.GetString("SettingsWindowTitle"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        _settingsService.ResetToDefaults();
        ApplySideEffectsFromCurrentSettings();

        MessageBox.Show(
            LocalizationService.GetString("MsgResetDone"),
            LocalizationService.GetString("SettingsWindowTitle"),
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void ApplySideEffectsFromCurrentSettings()
    {
        AppSettings s = _settingsService.Current;
        _localizationService.ApplyLanguage(s.Language);
        _themeService.ApplyTheme(s.Theme, s.AccentColor);
        _privacyService.SetEnabled(s.NotifyMicCamera);
        _ = _startupService.SetEnabled(s.StartWithWindows);
    }

    private void OpenLogsFolder()
    {
        try
        {
            Directory.CreateDirectory(_logger.LogDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", _logger.LogDirectory) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _logger.Error("Gagal membuka folder log", ex);
            string msg = string.Format(LocalizationService.GetString("MsgOpenFolderError"), ex.Message);
            MessageBox.Show(msg, LocalizationService.GetString("SettingsWindowTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnSettingsChanged(object? sender, AppSettings e)
    {
        // Sinkronkan seluruh binding saat pengaturan diubah dari tray atau impor/reset
        SyncLyricsSourcesFromSettings();
        if (!_updatingPrayerInput)
        {
            SyncPrayerInputsFromSettings();
        }

        OnPropertyChanged(string.Empty);
    }

    private void SyncPrayerInputsFromSettings()
    {
        AppSettings settings = _settingsService.Current;
        _latitudeInput = settings.Latitude.ToString("0.####", CultureInfo.InvariantCulture);
        _longitudeInput = settings.Longitude.ToString("0.####", CultureInfo.InvariantCulture);
        _prayerUtcOffsetInput = settings.PrayerUtcOffsetHours.ToString("0.##", CultureInfo.InvariantCulture);
        _prayerReminderMinutesInput = settings.PrayerReminderMinutes.ToString(CultureInfo.InvariantCulture);
        _fajrOffsetInput = GetPrayerOffset("fajr");
        _sunriseOffsetInput = GetPrayerOffset("sunrise");
        _dhuhrOffsetInput = GetPrayerOffset("dhuhr");
        _asrOffsetInput = GetPrayerOffset("asr");
        _maghribOffsetInput = GetPrayerOffset("maghrib");
        _ishaOffsetInput = GetPrayerOffset("isha");
    }

    private string GetPrayerOffset(string key)
        => _settingsService.Current.PrayerOffsets.TryGetValue(key, out int minutes)
            ? minutes.ToString(CultureInfo.InvariantCulture)
            : "0";

    private void SetPrayerOffsetInput(ref string field, string key, string value)
    {
        if (field == value)
        {
            return;
        }

        field = value;
        OnPropertyChanged(key switch
        {
            "fajr" => nameof(FajrOffsetInput),
            "sunrise" => nameof(SunriseOffsetInput),
            "dhuhr" => nameof(DhuhrOffsetInput),
            "asr" => nameof(AsrOffsetInput),
            "maghrib" => nameof(MaghribOffsetInput),
            "isha" => nameof(IshaOffsetInput),
            _ => null
        });
        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int minutes)
            && minutes is >= -10 and <= 10)
        {
            UpdatePrayerSettings(s => s.PrayerOffsets[key] = minutes);
        }
    }

    private void UpdatePrayerSettings(Action<AppSettings> update)
    {
        _updatingPrayerInput = true;
        try
        {
            _settingsService.Update(update);
        }
        finally
        {
            _updatingPrayerInput = false;
        }
    }

    private void SetField(ref string field, string value, [CallerMemberName] string? propertyName = null)
    {
        if (field != value)
        {
            field = value;
            OnPropertyChanged(propertyName);
        }
    }

    private void SyncLyricsSourcesFromSettings()
    {
        LyricsSources.Clear();
        List<LyricsSourceSetting> list = _settingsService.Current.LyricsSources;
        for (int i = 0; i < list.Count; i++)
        {
            LyricsSourceSetting item = list[i];
            LyricsSources.Add(new LyricsSourceItemViewModel(
                item.Name,
                item.Enabled,
                canMoveUp: i > 0,
                canMoveDown: i < list.Count - 1,
                onToggle: SaveLyricsSourcesOrder));
        }
    }

    private void MoveLyricsSource(LyricsSourceItemViewModel? item, int delta)
    {
        if (item is null)
        {
            return;
        }

        int oldIndex = LyricsSources.IndexOf(item);
        int newIndex = oldIndex + delta;
        if (oldIndex < 0 || newIndex < 0 || newIndex >= LyricsSources.Count)
        {
            return;
        }

        LyricsSources.Move(oldIndex, newIndex);
        SaveLyricsSourcesOrder();
    }

    private void SaveLyricsSourcesOrder()
    {
        List<LyricsSourceSetting> updated = LyricsSources
            .Select(s => new LyricsSourceSetting { Name = s.Name, Enabled = s.Enabled })
            .ToList();
        _settingsService.Update(s => s.LyricsSources = updated);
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
        _settingsService.SettingsChanged -= OnSettingsChanged;
    }
}

/// <summary>
/// Item tampilan satu baris sumber lirik pada halaman pengaturan Musik.
/// </summary>
public sealed class LyricsSourceItemViewModel : INotifyPropertyChanged
{
    private readonly Action _onToggle;
    private bool _enabled;

    public LyricsSourceItemViewModel(
        string name,
        bool enabled,
        bool canMoveUp,
        bool canMoveDown,
        Action onToggle)
    {
        Name = name;
        _enabled = enabled;
        CanMoveUp = canMoveUp;
        CanMoveDown = canMoveDown;
        _onToggle = onToggle;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; }
    public bool CanMoveUp { get; }
    public bool CanMoveDown { get; }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled != value)
            {
                _enabled = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Enabled)));
                _onToggle();
            }
        }
    }
}
