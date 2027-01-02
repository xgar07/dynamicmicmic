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
    private FontService? _fontService;
    private FullscreenWatcher? _fullscreenWatcher;
    private MediaService? _mediaService;
    private LyricsService? _lyricsService;
    private CalendarService? _calendarService;
    private PrayerService? _prayerService;
    private TimerService? _timerService;
    private BatteryService? _batteryService;
    private VolumeService? _volumeService;
    private PrivacyIndicatorService? _privacyService;
    private IslandViewModel? _viewModel;
    private IslandWindow? _islandWindow;
    private SettingsWindow? _settingsWindow;
    private TaskbarIcon? _trayIcon;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _logger = new LoggerService();
        _localizationService = new LocalizationService();
        _settingsService = new SettingsService(_logger);
        _settingsService.Load();
        _localizationService.ApplyLanguage(_settingsService.Current.Language);
        _fontService = new FontService(_settingsService, _logger);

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
            _logger?.Error($"Unhandled UI exception | {args.Exception.ToString()}");
            args.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            _logger?.Error("Unobserved task exception", args.Exception);
            args.SetObserved();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                _logger?.Error("Unhandled domain exception", ex);
            }
            else
            {
                _logger?.Error($"Unhandled domain exception | {args.ExceptionObject}");
            }
        };

        _themeService = new ThemeService(_logger);
        _themeService.ApplyTheme(_settingsService.Current.Theme, _settingsService.Current.AccentColor);

        _startupService = new StartupService(_logger);
        _fullscreenWatcher = new FullscreenWatcher(_logger);
        _mediaService = new MediaService(_logger);
        _lyricsService = new LyricsService(_settingsService, _logger);
        _calendarService = new CalendarService(_logger);
        _calendarService.Initialize(_settingsService.Current.NotifyEvents);
        _prayerService = new PrayerService(_settingsService, _logger);
        _prayerService.Initialize();
        _timerService = new TimerService(_logger);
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
            _prayerService,
            _timerService,
            _batteryService,
            _volumeService,
            _privacyService,
            _logger);
        _viewModel.OpenSettingsRequested += (_, _) => OpenOrFocusSettingsWindow();
        _viewModel.ExitRequested += (_, _) => Shutdown();

        _trayIcon = (TaskbarIcon)FindResource("IslandTrayIcon");
        _trayIcon.DataContext = _viewModel;

        IslandWindow islandWindow = new(
            _viewModel,
            _calendarService,
            _prayerService,
            _settingsService,
            _localizationService,
            _fullscreenWatcher,
            _batteryService);
        _islandWindow = islandWindow;
        islandWindow.Loaded += OnIslandWindowLoaded;
        MainWindow = islandWindow;
        islandWindow.Show();

        _volumeService.Start();
        _ = _mediaService.InitializeAsync();

        if (e.Args.Contains("--settings", StringComparer.OrdinalIgnoreCase))
        {
            OpenOrFocusSettingsWindow();
        }

        _logger.Info("Aplikasi Island Fase 5a berhasil dijalankan.");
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

    private void OnIslandWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not IslandWindow islandWindow)
        {
            return;
        }

        islandWindow.Loaded -= OnIslandWindowLoaded;
        _fontService?.LogStartupVerification(islandWindow);
    }

    protected override void OnExit(ExitEventArgs e)
    {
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

        _prayerService?.Dispose();
        _prayerService = null;

        _timerService?.Dispose();
        _timerService = null;

        _themeService?.Dispose();
        _themeService = null;

        _fontService?.Dispose();
        _fontService = null;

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
