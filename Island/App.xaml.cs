using System.Windows;
using Hardcodet.Wpf.TaskbarNotification;
using Island.Services;
using Island.ViewModels;
using Island.Views;

namespace Island;

/// <summary>
/// Entry point aplikasi Island: single instance, inisialisasi service, tray icon, dan window utama.
/// </summary>
public partial class App : Application
{
    private const string SingleInstanceMutexName = "Local\\Island_DynamicIsland_SingleInstance_Mutex";

    private Mutex? _singleInstanceMutex;
    private LoggerService? _logger;
    private SettingsService? _settingsService;
    private StartupService? _startupService;
    private LocalizationService? _localizationService;
    private ThemeService? _themeService;
    private FullscreenWatcher? _fullscreenWatcher;
    private MediaService? _mediaService;
    private LyricsService? _lyricsService;
    private CalendarService? _calendarService;
    private BatteryService? _batteryService;
    private VolumeService? _volumeService;
    private PrivacyIndicatorService? _privacyService;
    private IslandViewModel? _viewModel;
    private IslandWindow? _islandWindow;
    private SettingsWindow? _settingsWindow;
    private CalendarWindow? _calendarWindow;
    private TaskbarIcon? _trayIcon;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _logger = new LoggerService();
        _localizationService = new LocalizationService();
        _settingsService = new SettingsService(_logger);
        _settingsService.Load();
        _localizationService.ApplyLanguage(_settingsService.Current.Language);

        _singleInstanceMutex = new Mutex(true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            MessageBox.Show(
                LocalizationService.GetString("AlreadyRunningMessage"),
                LocalizationService.GetString("AlreadyRunningTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            _logger?.Error("Unhandled UI exception", args.Exception);
            args.Handled = true;
        };

        _themeService = new ThemeService(_logger);
        _themeService.ApplyTheme(_settingsService.Current.Theme, _settingsService.Current.AccentColor);

        _startupService = new StartupService(_logger);
        _fullscreenWatcher = new FullscreenWatcher(_logger);
        _mediaService = new MediaService(_logger);
        _lyricsService = new LyricsService(_settingsService, _logger);
        _calendarService = new CalendarService(_logger);
        _calendarService.Initialize(_settingsService.Current.NotifyEvents);
        _batteryService = new BatteryService(_logger);
        _volumeService = new VolumeService(_logger);
        _privacyService = new PrivacyIndicatorService(_logger);

        _viewModel = new IslandViewModel(
            _settingsService,
            _startupService,
            _localizationService,
            _themeService,
            _mediaService,
            _lyricsService,
            _calendarService,
            _batteryService,
            _volumeService,
            _privacyService,
            _logger);
        _viewModel.OpenSettingsRequested += (_, _) => OpenOrFocusSettingsWindow();
        _viewModel.OpenCalendarRequested += (_, _) => OpenOrToggleCalendarWindow();
        _viewModel.ExitRequested += (_, _) => Shutdown();

        _trayIcon = (TaskbarIcon)FindResource("IslandTrayIcon");
        _trayIcon.DataContext = _viewModel;

        _islandWindow = new IslandWindow(_viewModel, _fullscreenWatcher, _batteryService);
        MainWindow = _islandWindow;
        _islandWindow.Show();

        _volumeService.Start();
        _ = _mediaService.InitializeAsync();

        if (e.Args.Contains("--settings", StringComparer.OrdinalIgnoreCase))
        {
            OpenOrFocusSettingsWindow();
        }

        _logger.Info("Aplikasi Island Fase 4 berhasil dijalankan.");
    }

    private void OpenOrFocusSettingsWindow()
    {
        if (_settingsWindow is not null)
        {
            if (_settingsWindow.WindowState == WindowState.Minimized)
            {
                _settingsWindow.WindowState = WindowState.Normal;
            }

            _settingsWindow.Activate();
            return;
        }

        if (_settingsService is null || _startupService is null || _localizationService is null ||
            _themeService is null || _privacyService is null || _logger is null)
        {
            return;
        }

        var vm = new SettingsViewModel(
            _settingsService,
            _startupService,
            _localizationService,
            _themeService,
            _privacyService,
            _logger);

        _settingsWindow = new SettingsWindow(vm);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
    }

    private void OpenOrToggleCalendarWindow()
    {
        if (_calendarWindow is not null)
        {
            _calendarWindow.SafeClose();
            return;
        }

        if (_calendarService is null || _settingsService is null || _localizationService is null ||
            _islandWindow is null || !_settingsService.Current.ShowCalendar)
        {
            return;
        }

        var vm = new CalendarViewModel(_calendarService, _settingsService, _localizationService);
        _calendarWindow = new CalendarWindow(vm);
        (double left, double top) = _islandWindow.GetCalendarAnchorDip(_calendarWindow.Width);
        _calendarWindow.Left = left;
        _calendarWindow.Top = top;
        _calendarWindow.Closed += (_, _) => _calendarWindow = null;
        _calendarWindow.Show();
        _calendarWindow.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_calendarWindow is not null)
        {
            _calendarWindow.SafeClose();
            _calendarWindow = null;
        }

        if (_settingsWindow is not null)
        {
            _settingsWindow.Close();
            _settingsWindow = null;
        }

        if (_islandWindow is not null)
        {
            _islandWindow.Close();
            _islandWindow = null;
        }

        _fullscreenWatcher?.Dispose();
        _fullscreenWatcher = null;

        _viewModel?.Dispose();
        _viewModel = null;

        _privacyService?.Dispose();
        _privacyService = null;

        _volumeService?.Dispose();
        _volumeService = null;

        _batteryService?.Dispose();
        _batteryService = null;

        _mediaService?.Dispose();
        _mediaService = null;

        _lyricsService?.Dispose();
        _lyricsService = null;

        _calendarService?.Dispose();
        _calendarService = null;

        _themeService?.Dispose();
        _themeService = null;

        _settingsService?.Dispose();
        _settingsService = null;

        _trayIcon?.Dispose();
        _trayIcon = null;

        if (_singleInstanceMutex is not null)
        {
            try
            {
                _singleInstanceMutex.ReleaseMutex();
            }
            catch
            {
                // Abaikan jika mutex tidak dimiliki lagi
            }

            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
        }

        base.OnExit(e);
    }
}
