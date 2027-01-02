using System.ComponentModel;
using System.Diagnostics;
using System.Media;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Island.Helpers;
using Island.Models;
using Island.Services;
using Windows.Storage.Streams;

namespace Island.ViewModels;

/// <summary>
/// ViewModel utama untuk mengatur state Dynamic Island, jam, musik, antrean notifikasi, dan system tray.
/// </summary>
public sealed class IslandViewModel : INotifyPropertyChanged, IDisposable
{
    private const int MaxNotificationQueueSize = 3;

    private readonly SettingsService _settingsService;
    private readonly StartupService _startupService;
    private readonly LocalizationService _localizationService;
    private readonly ThemeService _themeService;
    private readonly MediaService _mediaService;
    private readonly LyricsService _lyricsService;
    private readonly CalendarService _calendarService;
    private readonly PrayerService _prayerService;
    private readonly TimerService _timerService;
    private readonly BatteryService _batteryService;
    private readonly VolumeService _volumeService;
    private readonly PrivacyIndicatorService _privacyService;
    private readonly LoggerService _logger;
    private readonly DispatcherTimer _clockTimer;
    private readonly DispatcherTimer _collapseTimer;
    private readonly DispatcherTimer _popupTimer;
    private readonly DispatcherTimer _lyricTimer;
    private readonly DispatcherTimer _timerUiTimer;
    private readonly Stopwatch _positionStopwatch = new();
    private readonly List<NotificationItem> _notificationQueue = new();

    private IslandState _state = IslandState.Idle;
    private string _timeText = "00:00";
    private string _expandedTimeText = "00:00:00";
    private string _dateText = string.Empty;
    private int _lastClockMinute = -1;
    private Brush _accentBrush = new SolidColorBrush(Color.FromRgb(0x00, 0xE5, 0xFF));
    private Brush _popupBatteryBrush = new SolidColorBrush(Color.FromRgb(0x00, 0xE5, 0xFF));
    private Brush _popupVolumeBrush = new SolidColorBrush(Color.FromRgb(0x00, 0xE5, 0xFF));
    private bool _isHiddenByFullscreen;
    private MediaInfo _currentMedia = MediaInfo.Empty;
    private BitmapImage? _mediaThumbnail;
    private BitmapImage? _idleThumbnail;
    private string _loadedThumbnailTrackKey = string.Empty;
    private string _loadedIdleTrackKey = string.Empty;
    private string _lyricsTrackKey = string.Empty;
    private CancellationTokenSource? _thumbnailCts;
    private CancellationTokenSource? _idleThumbnailCts;
    private CancellationTokenSource? _lyricsCts;
    private LyricsResult _currentLyrics = LyricsResult.Empty;
    private TimeSpan _positionAnchor;
    private string _idleLyricText = string.Empty;
    private bool _isInstrumentalBreak;
    private bool _isMusicTabActive;
    private bool _isClockTabActive;
    private bool _isTimerTabActive;
    private string _timerDisplayText = "05:00";
    private string _timerCustomMinutesInput = "15";
    private bool _isLoadingLyrics;
    private int _activeLyricIndex = -2;
    private string _prevLyricText = string.Empty;
    private string _currentLyricText = string.Empty;
    private string _nextLyricText = string.Empty;
    private bool _isMusicTabInstrumental;
    private double _mediaProgress;
    private string _mediaTimeText = string.Empty;
    private string _mediaElapsedText = "00:00";
    private string _mediaDurationText = "00:00";
    private NotificationItem? _activePopup;
    private bool _disposed;

    public IslandViewModel(
        SettingsService settingsService,
        StartupService startupService,
        LocalizationService localizationService,
        ThemeService themeService,
        MediaService mediaService,
        LyricsService lyricsService,
        CalendarService calendarService,
        PrayerService prayerService,
        TimerService timerService,
        BatteryService batteryService,
        VolumeService volumeService,
        PrivacyIndicatorService privacyService,
        LoggerService logger)
    {
        _settingsService = settingsService;
        _startupService = startupService;
        _localizationService = localizationService;
        _themeService = themeService;
        _mediaService = mediaService;
        _lyricsService = lyricsService;
        _calendarService = calendarService;
        _prayerService = prayerService;
        _timerService = timerService;
        _batteryService = batteryService;
        _volumeService = volumeService;
        _privacyService = privacyService;
        _logger = logger;

        // Sinkronkan status autostart dari registry saat startup
        bool startupInRegistry = _startupService.IsEnabled();
        if (_settingsService.Current.StartWithWindows != startupInRegistry)
        {
            _settingsService.Update(s => s.StartWithWindows = startupInRegistry);
        }

        _timerUiTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _timerUiTimer.Tick += OnTimerUiTick;

        ApplySettings(_settingsService.Current);
        _settingsService.SettingsChanged += OnSettingsChanged;
        _mediaService.MediaChanged += OnMediaChanged;
        _mediaService.TrackChanged += OnTrackChanged;
        _batteryService.BatteryNotified += OnBatteryNotified;
        _volumeService.VolumeNotified += OnVolumeNotified;
        _privacyService.PrivacyChanged += OnPrivacyChanged;
        _calendarService.EventReminderTriggered += OnEventReminderTriggered;
        _prayerService.PrayerNotificationTriggered += OnPrayerNotificationTriggered;
        _timerService.StateChanged += OnTimerStateChanged;
        _timerService.Completed += OnTimerCompleted;

        _privacyService.SetEnabled(_settingsService.Current.NotifyMicCamera);

        _clockTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _clockTimer.Tick += OnClockTick;

        _collapseTimer = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = TimeSpan.FromMilliseconds(_settingsService.Current.CollapseDelayMs)
        };
        _collapseTimer.Tick += OnCollapseTimerTick;

        _popupTimer = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = TimeSpan.FromSeconds(3)
        };
        _popupTimer.Tick += OnPopupTimerTick;

        _lyricTimer = new DispatcherTimer(DispatcherPriority.Normal);
        _lyricTimer.Tick += OnLyricTimerTick;

        OpenSettingsCommand = new RelayCommand(() => OpenSettingsRequested?.Invoke(this, EventArgs.Empty));
        ToggleStartupCommand = new RelayCommand(ToggleStartup);
        SetMonitorPrimaryCommand = new RelayCommand(() => SetMonitorMode("primary"));
        SetMonitorCursorCommand = new RelayCommand(() => SetMonitorMode("cursor"));
        ToggleNotifyBatteryCommand = new RelayCommand(() => _settingsService.Update(s => s.NotifyBattery = !s.NotifyBattery));
        ToggleNotifyVolumeCommand = new RelayCommand(() => _settingsService.Update(s => s.NotifyVolume = !s.NotifyVolume));
        ToggleNotifyMicCameraCommand = new RelayCommand(ToggleNotifyMicCamera);
        ToggleShowLyricsOnIdleCommand = new RelayCommand(() => _settingsService.Update(s => s.ShowLyricsOnIdle = !s.ShowLyricsOnIdle));
        ToggleShowCalendarCommand = new RelayCommand(() => _settingsService.Update(s => s.ShowCalendar = !s.ShowCalendar));
        ToggleNotifyEventsCommand = new RelayCommand(ToggleNotifyEvents);
        ToggleShowTimerCommand = new RelayCommand(() => _settingsService.Update(s => s.ShowTimer = !s.ShowTimer));
        ToggleTimerSoundCommand = new RelayCommand(() => _settingsService.Update(s => s.TimerSound = !s.TimerSound));
        ToggleShowPrayerCommand = new RelayCommand(() => _settingsService.Update(s => s.ShowPrayer = !s.ShowPrayer));
        ToggleNotifyPrayerCommand = new RelayCommand(() => _settingsService.Update(s => s.NotifyPrayer = !s.NotifyPrayer));
        TogglePrayerSoundCommand = new RelayCommand(() => _settingsService.Update(s => s.PrayerSound = !s.PrayerSound));
        TimerStartPauseCommand = new RelayCommand(OnTimerStartPause);
        TimerResetCommand = new RelayCommand(() => _timerService.Reset());
        TimerPresetCommand = new RelayCommand(OnTimerPreset);
        TimerSetCustomCommand = new RelayCommand(OnTimerSetCustom);
        ExitCommand = new RelayCommand(() => ExitRequested?.Invoke(this, EventArgs.Empty));

        MediaPreviousCommand = new RelayCommand(() => _ = _mediaService.PreviousAsync(), () => CanMediaPrevious);
        MediaPlayPauseCommand = new RelayCommand(() => _ = _mediaService.TogglePlayPauseAsync(), () => CanMediaTogglePlayPause);
        MediaNextCommand = new RelayCommand(() => _ = _mediaService.NextAsync(), () => CanMediaNext);

        UpdateClockText();
        _clockTimer.Start();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler<IslandState>? StateChanged;
    public event EventHandler? OpenSettingsRequested;
    public event EventHandler? MonitorCheckRequested;
    public event EventHandler? MonitorModeChanged;
    public event EventHandler? VisibilityChanged;
    public event EventHandler? ExitRequested;
    public event EventHandler? MusicLyricLineChanged;

    public ICommand OpenSettingsCommand { get; }
    public ICommand ToggleStartupCommand { get; }
    public ICommand SetMonitorPrimaryCommand { get; }
    public ICommand SetMonitorCursorCommand { get; }
    public ICommand ToggleNotifyBatteryCommand { get; }
    public ICommand ToggleNotifyVolumeCommand { get; }
    public ICommand ToggleNotifyMicCameraCommand { get; }
    public ICommand ToggleShowLyricsOnIdleCommand { get; }
    public ICommand ToggleShowCalendarCommand { get; }
    public ICommand ToggleNotifyEventsCommand { get; }
    public ICommand ToggleShowTimerCommand { get; }
    public ICommand ToggleTimerSoundCommand { get; }
    public ICommand ToggleShowPrayerCommand { get; }
    public ICommand ToggleNotifyPrayerCommand { get; }
    public ICommand TogglePrayerSoundCommand { get; }
    public ICommand TimerStartPauseCommand { get; }
    public ICommand TimerResetCommand { get; }
    public ICommand TimerPresetCommand { get; }
    public ICommand TimerSetCustomCommand { get; }
    public ICommand ExitCommand { get; }
    public ICommand MediaPreviousCommand { get; }
    public ICommand MediaPlayPauseCommand { get; }
    public ICommand MediaNextCommand { get; }

    public IslandState State
    {
        get => _state;
        private set
        {
            if (_state == value)
            {
                return;
            }

            _state = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsIdle));
            OnPropertyChanged(nameof(IsPopup));
            OnPropertyChanged(nameof(IsExpanded));

            if (_state == IslandState.Expanded)
            {
                if (_isMusicTabActive)
                {
                    LoadThumbnailIfNeeded();
                }

                UpdateMediaProgress();
            }
            else
            {
                ReleaseThumbnail();
            }

            SyncLyricDisplayAndSchedule();
            SyncTimerUiTimer();
            StateChanged?.Invoke(this, _state);
        }
    }

    public bool IsIdle => _state == IslandState.Idle;
    public bool IsPopup => _state == IslandState.Popup;
    public bool IsExpanded => _state == IslandState.Expanded;

    public string TimeText
    {
        get => _timeText;
        private set
        {
            if (_timeText != value)
            {
                _timeText = value;
                OnPropertyChanged();
            }
        }
    }

    public string ExpandedTimeText
    {
        get => _expandedTimeText;
        private set
        {
            if (_expandedTimeText != value)
            {
                _expandedTimeText = value;
                OnPropertyChanged();
            }
        }
    }

    public string DateText
    {
        get => _dateText;
        private set
        {
            if (_dateText != value)
            {
                _dateText = value;
                OnPropertyChanged();
            }
        }
    }

    public Brush AccentBrush
    {
        get => _accentBrush;
        private set
        {
            _accentBrush = value;
            OnPropertyChanged();
        }
    }

    public bool HasMedia => _settingsService.Current.EnableMusic && _currentMedia.HasMedia;
    public bool IsMusicPlaying => HasMedia && _currentMedia.IsPlaying;

    public string MediaTitle => !HasMedia
        ? string.Empty
        : string.IsNullOrWhiteSpace(_currentMedia.Title)
            ? LocalizationService.GetString("MediaUnknownTitle")
            : _currentMedia.Title;

    public string MediaArtist => !HasMedia
        ? string.Empty
        : string.IsNullOrWhiteSpace(_currentMedia.Artist)
            ? LocalizationService.GetString("MediaUnknownArtist")
            : _currentMedia.Artist;

    public string MediaStatusText => !HasMedia
        ? string.Empty
        : IsMusicPlaying
            ? LocalizationService.GetString("MediaNowPlaying")
            : LocalizationService.GetString("MediaPaused");

    public string MediaPlayPauseTooltip => IsMusicPlaying
        ? LocalizationService.GetString("MediaPauseTooltip")
        : LocalizationService.GetString("MediaPlayTooltip");

    public bool CanMediaPrevious => HasMedia && _currentMedia.CanPrevious;
    public bool CanMediaTogglePlayPause => HasMedia && _currentMedia.CanTogglePlayPause;
    public bool CanMediaNext => HasMedia && _currentMedia.CanNext;
    public bool CanMediaSeek => HasMedia && _currentMedia.CanSeek && _currentMedia.Duration > TimeSpan.Zero;

    public bool IsLoadingLyrics
    {
        get => _isLoadingLyrics;
        private set
        {
            if (_isLoadingLyrics != value)
            {
                _isLoadingLyrics = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ShowLyricsUnavailable));
            }
        }
    }

    public bool HasSyncedLyrics => _currentLyrics.HasSyncedLyrics;
    public bool ShowLyricsUnavailable => !IsLoadingLyrics && !HasSyncedLyrics;

    public string PrevLyricText
    {
        get => _prevLyricText;
        private set { if (_prevLyricText != value) { _prevLyricText = value; OnPropertyChanged(); } }
    }

    public string CurrentLyricText
    {
        get => _currentLyricText;
        private set { if (_currentLyricText != value) { _currentLyricText = value; OnPropertyChanged(); } }
    }

    public string NextLyricText
    {
        get => _nextLyricText;
        private set { if (_nextLyricText != value) { _nextLyricText = value; OnPropertyChanged(); } }
    }

    public bool IsMusicTabInstrumental
    {
        get => _isMusicTabInstrumental;
        private set { if (_isMusicTabInstrumental != value) { _isMusicTabInstrumental = value; OnPropertyChanged(); } }
    }

    public string? MusicLyricsTooltip => HasSyncedLyrics && !string.IsNullOrWhiteSpace(_currentLyrics.SourceName)
        ? string.Format(LocalizationService.GetString("LyricsSourceTooltipFormat"), _currentLyrics.SourceName)
        : null;

    public BitmapImage? MediaThumbnail
    {
        get => _mediaThumbnail;
        private set
        {
            if (!ReferenceEquals(_mediaThumbnail, value))
            {
                _mediaThumbnail = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasThumbnail));
            }
        }
    }

    public bool HasThumbnail => _mediaThumbnail is not null;

    public BitmapImage? IdleThumbnail
    {
        get => _idleThumbnail;
        private set
        {
            if (!ReferenceEquals(_idleThumbnail, value))
            {
                _idleThumbnail = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasIdleThumbnail));
            }
        }
    }

    public bool HasIdleThumbnail => _idleThumbnail is not null;

    public bool ShowLyricsOnIdle => _settingsService.Current.ShowLyricsOnIdle;

    public bool ShowIdleLyricsBar => IsIslandVisible && _settingsService.Current.EnableMusic && ShowLyricsOnIdle && HasMedia;

    public string IdleLyricText
    {
        get => _idleLyricText;
        private set
        {
            if (_idleLyricText != value)
            {
                _idleLyricText = value;
                OnPropertyChanged();
            }
        }
    }

    public bool IsInstrumentalBreak
    {
        get => _isInstrumentalBreak;
        private set
        {
            if (_isInstrumentalBreak != value)
            {
                _isInstrumentalBreak = value;
                OnPropertyChanged();
            }
        }
    }

    public string? IdleLyricsTooltip => ShowIdleLyricsBar && _currentLyrics.HasSyncedLyrics && !string.IsNullOrWhiteSpace(_currentLyrics.SourceName)
        ? string.Format(LocalizationService.GetString("LyricsSourceTooltipFormat"), _currentLyrics.SourceName)
        : null;

    public double MediaProgress
    {
        get => _mediaProgress;
        private set
        {
            if (Math.Abs(_mediaProgress - value) > 0.001)
            {
                _mediaProgress = value;
                OnPropertyChanged();
            }
        }
    }

    public string MediaTimeText
    {
        get => _mediaTimeText;
        private set
        {
            if (_mediaTimeText != value)
            {
                _mediaTimeText = value;
                OnPropertyChanged();
            }
        }
    }

    public string MediaElapsedText
    {
        get => _mediaElapsedText;
        private set
        {
            if (_mediaElapsedText != value)
            {
                _mediaElapsedText = value;
                OnPropertyChanged();
            }
        }
    }

    public string MediaDurationText
    {
        get => _mediaDurationText;
        private set
        {
            if (_mediaDurationText != value)
            {
                _mediaDurationText = value;
                OnPropertyChanged();
            }
        }
    }

    public bool IsTrackPopup => _activePopup?.Kind == NotificationKind.Track;
    public bool IsBatteryPopup => _activePopup?.Kind == NotificationKind.Battery;
    public bool IsVolumePopup => _activePopup?.Kind == NotificationKind.Volume;
    public bool IsEventPopup => _activePopup?.Kind == NotificationKind.Event;
    public bool IsTimerPopup => _activePopup?.Kind == NotificationKind.Timer;
    public bool IsPrayerPopup => _activePopup?.Kind == NotificationKind.Prayer;

    public string PopupTimerTitle => _activePopup?.Kind == NotificationKind.Timer
        ? _activePopup.Title
        : string.Empty;

    public string PopupTimerDurationText => _activePopup?.Kind == NotificationKind.Timer
        ? _activePopup.Subtitle
        : string.Empty;

    public bool ShowTimer => _settingsService.Current.ShowTimer;
    public bool TimerSound => _settingsService.Current.TimerSound;
    public bool ShowPrayer => _settingsService.Current.ShowPrayer;
    public bool NotifyPrayer => _settingsService.Current.NotifyPrayer;
    public bool PrayerSound => _settingsService.Current.PrayerSound;
    public bool IsTimerRunning => _timerService.IsRunning;

    // Pill idle: timer & lirik dapat tampil berdampingan
    public bool ShowIdleTimerChip => IsIslandVisible && ShowTimer && _timerService.IsRunning;
    public bool ShowIdleTimerBesideLyrics => ShowIdleTimerChip && ShowIdleLyricsBar;
    public bool ShowIdleTimerBar => ShowIdleTimerChip && !ShowIdleLyricsBar;

    public string TimerDisplayText
    {
        get => _timerDisplayText;
        private set
        {
            if (_timerDisplayText != value)
            {
                _timerDisplayText = value;
                OnPropertyChanged();
            }
        }
    }

    public string TimerStartPauseLabel => _timerService.IsRunning
        ? LocalizationService.GetString("TimerPauseBtn")
        : LocalizationService.GetString("TimerStartBtn");

    public string TimerCustomMinutesInput
    {
        get => _timerCustomMinutesInput;
        set
        {
            if (_timerCustomMinutesInput != value)
            {
                _timerCustomMinutesInput = value;
                OnPropertyChanged();
            }
        }
    }

    public string PopupEventTitle => _activePopup?.Kind == NotificationKind.Event
        ? _activePopup.Title
        : string.Empty;

    public string PopupEventTimeText => _activePopup?.Kind == NotificationKind.Event
        ? _activePopup.Subtitle
        : string.Empty;

    public string PopupPrayerTitle => _activePopup?.Kind == NotificationKind.Prayer
        ? _activePopup.Title
        : string.Empty;

    public string PopupPrayerTimeText => _activePopup?.Kind == NotificationKind.Prayer
        ? _activePopup.Subtitle
        : string.Empty;

    public string PopupBatteryTitle => _activePopup?.Kind == NotificationKind.Battery
        ? LocalizationService.GetString(_activePopup.Title)
        : string.Empty;

    public string PopupBatteryPercentText => _activePopup?.Kind == NotificationKind.Battery
        ? $"{_activePopup.Percent}%"
        : string.Empty;

    public double PopupBatteryFillWidth => _activePopup?.Kind == NotificationKind.Battery
        ? Math.Max(2.0, 20.0 * Math.Clamp(_activePopup.Percent, 0, 100) / 100.0)
        : 0.0;

    public bool PopupBatteryIsCharging => _activePopup?.Kind == NotificationKind.Battery && _activePopup.IsCharging;

    public Brush PopupBatteryBrush
    {
        get => _popupBatteryBrush;
        private set
        {
            _popupBatteryBrush = value;
            OnPropertyChanged();
        }
    }

    public string PopupVolumeTitle => _activePopup?.Kind == NotificationKind.Volume
        ? LocalizationService.GetString(_activePopup.IsMuted ? "VolumeMuted" : "VolumeLabel")
        : string.Empty;

    public string PopupVolumePercentText => _activePopup?.Kind == NotificationKind.Volume
        ? $"{_activePopup.Percent}%"
        : string.Empty;

    public double PopupVolumeLevel => _activePopup?.Kind == NotificationKind.Volume && !_activePopup.IsMuted
        ? Math.Clamp(_activePopup.Percent, 0, 100) / 100.0
        : 0.0;

    public bool PopupVolumeIsMuted => _activePopup?.Kind == NotificationKind.Volume && _activePopup.IsMuted;

    public Brush PopupVolumeBrush
    {
        get => _popupVolumeBrush;
        private set
        {
            _popupVolumeBrush = value;
            OnPropertyChanged();
        }
    }

    public bool IsMicActive => NotifyMicCamera && _privacyService.IsMicActive;
    public bool IsCamActive => NotifyMicCamera && _privacyService.IsCamActive;
    public bool HasPrivacyIndicator => IsMicActive || IsCamActive;

    public string PrivacyStatusText => (IsMicActive, IsCamActive) switch
    {
        (true, true) => LocalizationService.GetString("PrivacyMicAndCam"),
        (true, false) => LocalizationService.GetString("PrivacyMicActive"),
        (false, true) => LocalizationService.GetString("PrivacyCamActive"),
        _ => LocalizationService.GetString("ExpandedStatusReady")
    };

    public bool IsIslandVisible => !(_settingsService.Current.HideOnFullscreen && _isHiddenByFullscreen);
    public bool IsStartWithWindows => _settingsService.Current.StartWithWindows;
    public bool IsPrimaryMonitor => _settingsService.Current.MonitorMode == "primary";
    public bool IsCursorMonitor => _settingsService.Current.MonitorMode == "cursor";
    public bool NotifyBattery => _settingsService.Current.NotifyBattery;
    public bool NotifyVolume => _settingsService.Current.NotifyVolume;
    public bool NotifyMicCamera => _settingsService.Current.NotifyMicCamera;
    public bool ShowCalendar => _settingsService.Current.ShowCalendar;
    public bool NotifyEvents => _settingsService.Current.NotifyEvents;
    public bool PowerSaver => _settingsService.Current.PowerSaver;
    public int AnimationDurationMs => _settingsService.Current.AnimationDurationMs;
    public bool ShowClockWhenIdle => _settingsService.Current.ShowClockWhenIdle;
    public string IslandSize => _settingsService.Current.Size;

    public void Expand()
    {
        _collapseTimer.Stop();
        _popupTimer.Stop();
        _activePopup = null;
        NotifyPopupPropertiesChanged();
        State = IslandState.Expanded;
        UpdateClockText(forceExpanded: true);
    }

    public void ScheduleCollapse()
    {
        _popupTimer.Stop();
        _collapseTimer.Interval = TimeSpan.FromMilliseconds(_settingsService.Current.CollapseDelayMs);
        _collapseTimer.Stop();
        _collapseTimer.Start();
    }

    public void CancelCollapse()
    {
        _collapseTimer.Stop();
    }

    public void SetMusicTabActive(bool active)
    {
        if (_isMusicTabActive == active)
        {
            return;
        }

        _isMusicTabActive = active;
        if (!active)
        {
            ReleaseThumbnail();
            SyncLyricDisplayAndSchedule();
            return;
        }

        if (State == IslandState.Expanded && HasMedia)
        {
            LoadThumbnailIfNeeded();
            UpdateMediaProgress();
            SyncLyricDisplayAndSchedule();
        }
    }

    public void SetFullscreenHidden(bool hidden)
    {
        if (_isHiddenByFullscreen == hidden)
        {
            return;
        }

        _isHiddenByFullscreen = hidden;
        UpdateTimerAndVisibility();
    }

    private void OnMediaChanged(object? sender, MediaInfo info)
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

            _currentMedia = info;
            UpdatePositionAnchor(info);

            OnPropertyChanged(nameof(HasMedia));
            OnPropertyChanged(nameof(IsMusicPlaying));
            OnPropertyChanged(nameof(ShowIdleLyricsBar));
            OnPropertyChanged(nameof(ShowIdleTimerChip));
        OnPropertyChanged(nameof(ShowIdleTimerBesideLyrics));
        OnPropertyChanged(nameof(ShowIdleTimerBar));
            SyncTimerUiTimer();
            OnPropertyChanged(nameof(MediaTitle));
            OnPropertyChanged(nameof(MediaArtist));
            OnPropertyChanged(nameof(MediaStatusText));
            OnPropertyChanged(nameof(MediaPlayPauseTooltip));
            OnPropertyChanged(nameof(CanMediaPrevious));
            OnPropertyChanged(nameof(CanMediaTogglePlayPause));
            OnPropertyChanged(nameof(CanMediaNext));
            OnPropertyChanged(nameof(CanMediaSeek));
            CommandManager.InvalidateRequerySuggested();

            if (!_settingsService.Current.EnableMusic || !info.HasMedia)
            {
                if (State == IslandState.Popup && _activePopup?.Kind == NotificationKind.Track)
                {
                    _popupTimer.Stop();
                    ShowNextNotificationOrIdle();
                }

                ReleaseThumbnail();
                ResetLyricsAndIdleThumbnail();
                MediaProgress = 0;
                MediaTimeText = string.Empty;
                return;
            }

            HandleTrackLyricsAndIdleThumbnail(info);
            SyncLyricDisplayAndSchedule();

            if (State == IslandState.Expanded)
            {
                if (_isMusicTabActive)
                {
                    LoadThumbnailIfNeeded();
                }

                UpdateMediaProgress();
            }
        });
    }

    private void OnTrackChanged(object? sender, MediaInfo info)
    {
        if (_disposed)
        {
            return;
        }

        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (_disposed || !IsIslandVisible || !_settingsService.Current.EnableMusic || !_settingsService.Current.ShowTrackPopup || !info.HasMedia)
            {
                return;
            }

            if (State == IslandState.Expanded && _isMusicTabActive)
            {
                LoadThumbnailIfNeeded(forceReload: true);
            }

            EnqueueNotification(new NotificationItem
            {
                Kind = NotificationKind.Track,
                Duration = TimeSpan.FromSeconds(3)
            });
        });
    }

    private void OnBatteryNotified(object? sender, NotificationItem item)
    {
        if (_disposed)
        {
            return;
        }

        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (!_disposed && NotifyBattery)
            {
                EnqueueNotification(item);
            }
        });
    }

    private void OnVolumeNotified(object? sender, NotificationItem item)
    {
        if (_disposed)
        {
            return;
        }

        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (!_disposed && NotifyVolume)
            {
                EnqueueNotification(item);
            }
        });
    }

    private void OnPrivacyChanged(object? sender, (bool MicActive, bool CamActive) state)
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

            OnPropertyChanged(nameof(IsMicActive));
            OnPropertyChanged(nameof(IsCamActive));
            OnPropertyChanged(nameof(HasPrivacyIndicator));
            OnPropertyChanged(nameof(PrivacyStatusText));
        });
    }

    private void OnEventReminderTriggered(object? sender, CalendarEvent ev)
    {
        if (_disposed)
        {
            return;
        }

        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (_disposed || !NotifyEvents)
            {
                return;
            }

            EnqueueNotification(new NotificationItem
            {
                Kind = NotificationKind.Event,
                Duration = TimeSpan.FromSeconds(4),
                Title = ev.Title,
                Subtitle = string.IsNullOrWhiteSpace(ev.Time)
                    ? LocalizationService.GetString("CalendarReminderLabel")
                    : ev.Time
            });
        });
    }

    private void OnPrayerNotificationTriggered(object? sender, PrayerNotificationEventArgs args)
    {
        if (_disposed)
        {
            return;
        }

        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (_disposed || !NotifyPrayer)
            {
                return;
            }

            if (PrayerSound)
            {
                try
                {
                    SystemSounds.Asterisk.Play();
                }
                catch (Exception ex)
                {
                    _logger.Error("Gagal memutar bunyi pengingat ibadah", ex);
                }
            }

            string prayerSuffix = args.PrayerKey switch
            {
                "fajr" => "Fajr",
                "dhuhr" => "Dhuhr",
                "asr" => "Asr",
                "maghrib" => "Maghrib",
                "isha" => "Isha",
                _ => throw new ArgumentOutOfRangeException(nameof(args), args.PrayerKey, "Nama waktu salat tidak dikenal.")
            };
            string prayerName = LocalizationService.GetString($"PrayerName{prayerSuffix}");
            EnqueueNotification(new NotificationItem
            {
                Kind = NotificationKind.Prayer,
                Duration = TimeSpan.FromSeconds(6),
                Title = string.Format(
                    LocalizationService.GetString(args.IsReminder ? "PrayerReminderTitleFormat" : "PrayerNotificationTitleFormat"),
                    prayerName),
                Subtitle = args.PrayerTime.ToString("HH:mm")
            });
        });
    }

    private void EnqueueNotification(NotificationItem item)
    {
        if (!IsIslandVisible)
        {
            return;
        }

        // Jika pop-up sejenis sedang tampil, langsung perbarui dan reset durasinya
        if (State == IslandState.Popup && _activePopup?.Kind == item.Kind)
        {
            RemoveQueuedByKind(item.Kind);
            ShowPopup(item);
            return;
        }

        // Jika masih idle, langsung tampilkan
        if (State == IslandState.Idle)
        {
            ShowPopup(item);
            return;
        }

        // Jika sedang Expanded atau ada pop-up jenis lain, antrekan (gantikan jenis yang sama)
        int existingIdx = _notificationQueue.FindIndex(n => n.Kind == item.Kind);
        if (existingIdx >= 0)
        {
            _notificationQueue[existingIdx] = item;
            return;
        }

        if (_notificationQueue.Count >= MaxNotificationQueueSize)
        {
            _notificationQueue.RemoveAt(0);
        }

        _notificationQueue.Add(item);
    }

    private void RemoveQueuedByKind(NotificationKind kind)
    {
        for (int i = _notificationQueue.Count - 1; i >= 0; i--)
        {
            if (_notificationQueue[i].Kind == kind)
            {
                _notificationQueue.RemoveAt(i);
            }
        }
    }

    private void ShowPopup(NotificationItem item)
    {
        _activePopup = item;
        UpdatePopupBrushes(item);
        NotifyPopupPropertiesChanged();

        State = IslandState.Popup;
        _popupTimer.Interval = item.Duration;
        _popupTimer.Stop();
        _popupTimer.Start();
    }

    private void ShowNextNotificationOrIdle()
    {
        while (_notificationQueue.Count > 0)
        {
            NotificationItem next = _notificationQueue[0];
            _notificationQueue.RemoveAt(0);

            if (next.Kind == NotificationKind.Battery && !NotifyBattery)
            {
                continue;
            }

            if (next.Kind == NotificationKind.Volume && !NotifyVolume)
            {
                continue;
            }

            if (next.Kind == NotificationKind.Track && !HasMedia)
            {
                continue;
            }

            if (next.Kind == NotificationKind.Event && !NotifyEvents)
            {
                continue;
            }

            if (next.Kind == NotificationKind.Prayer && !NotifyPrayer)
            {
                continue;
            }

            ShowPopup(next);
            return;
        }

        _activePopup = null;
        NotifyPopupPropertiesChanged();
        State = IslandState.Idle;
    }

    private void UpdatePopupBrushes(NotificationItem item)
    {
        if (item.Kind == NotificationKind.Battery)
        {
            if (item.IsLowWarning)
            {
                Color color = item.Percent <= 10
                    ? Color.FromRgb(0xFF, 0x52, 0x52)
                    : Color.FromRgb(0xFF, 0xB3, 0x00);
                PopupBatteryBrush = CreateFrozenBrush(color);
            }
            else if (item.IsCharging || item.IsFull)
            {
                PopupBatteryBrush = CreateFrozenBrush(Color.FromRgb(0x00, 0xE6, 0x76));
            }
            else
            {
                PopupBatteryBrush = AccentBrush;
            }
        }
        else if (item.Kind == NotificationKind.Volume)
        {
            PopupVolumeBrush = item.IsMuted
                ? CreateFrozenBrush(Color.FromRgb(0x8E, 0x92, 0x99))
                : AccentBrush;
        }
    }

    private static Brush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private void NotifyPopupPropertiesChanged()
    {
        OnPropertyChanged(nameof(IsTrackPopup));
        OnPropertyChanged(nameof(IsBatteryPopup));
        OnPropertyChanged(nameof(IsVolumePopup));
        OnPropertyChanged(nameof(IsEventPopup));
        OnPropertyChanged(nameof(IsTimerPopup));
        OnPropertyChanged(nameof(IsPrayerPopup));
        OnPropertyChanged(nameof(PopupEventTitle));
        OnPropertyChanged(nameof(PopupEventTimeText));
        OnPropertyChanged(nameof(PopupPrayerTitle));
        OnPropertyChanged(nameof(PopupPrayerTimeText));
        OnPropertyChanged(nameof(PopupTimerTitle));
        OnPropertyChanged(nameof(PopupTimerDurationText));
        OnPropertyChanged(nameof(PopupBatteryTitle));
        OnPropertyChanged(nameof(PopupBatteryPercentText));
        OnPropertyChanged(nameof(PopupBatteryFillWidth));
        OnPropertyChanged(nameof(PopupBatteryIsCharging));
        OnPropertyChanged(nameof(PopupVolumeTitle));
        OnPropertyChanged(nameof(PopupVolumePercentText));
        OnPropertyChanged(nameof(PopupVolumeLevel));
        OnPropertyChanged(nameof(PopupVolumeIsMuted));
    }

    private void LoadThumbnailIfNeeded(bool forceReload = false)
    {
        if (!_isMusicTabActive || !HasMedia || _currentMedia.ThumbnailRef is null)
        {
            ReleaseThumbnail();
            return;
        }

        string trackKey = $"{_currentMedia.Title}|{_currentMedia.Artist}";
        if (!forceReload && MediaThumbnail is not null && string.Equals(trackKey, _loadedThumbnailTrackKey, StringComparison.Ordinal))
        {
            return;
        }

        _ = LoadThumbnailCoreAsync(_currentMedia.ThumbnailRef, trackKey);
    }

    private async Task LoadThumbnailCoreAsync(IRandomAccessStreamReference thumbnailRef, string trackKey)
    {
        _thumbnailCts?.Cancel();
        _thumbnailCts?.Dispose();
        var cts = new CancellationTokenSource();
        _thumbnailCts = cts;

        BitmapImage? bitmap = await _mediaService.LoadThumbnailAsync(thumbnailRef);
        if (_disposed || cts.IsCancellationRequested || State != IslandState.Expanded || !_isMusicTabActive)
        {
            return;
        }

        _loadedThumbnailTrackKey = trackKey;
        MediaThumbnail = bitmap;
    }

    private void ReleaseThumbnail()
    {
        _thumbnailCts?.Cancel();
        _thumbnailCts?.Dispose();
        _thumbnailCts = null;
        _loadedThumbnailTrackKey = string.Empty;
        MediaThumbnail = null;
    }

    public void SeekToProgress(double ratio)
    {
        if (!CanMediaSeek)
        {
            return;
        }

        double clamped = Math.Clamp(ratio, 0.0, 1.0);
        TimeSpan target = TimeSpan.FromSeconds(_currentMedia.Duration.TotalSeconds * clamped);
        _positionAnchor = target;
        if (_currentMedia.IsPlaying)
        {
            _positionStopwatch.Restart();
        }

        MediaProgress = clamped;
        MediaElapsedText = FormatDuration(target);
        MediaTimeText = $"{MediaElapsedText} / {MediaDurationText}";
        SyncLyricDisplayAndSchedule();
        _ = _mediaService.SeekAsync(target);
    }

    private void UpdateMediaProgress()
    {
        if (!HasMedia || _currentMedia.Duration <= TimeSpan.Zero)
        {
            MediaProgress = 0;
            MediaTimeText = string.Empty;
            MediaElapsedText = "00:00";
            MediaDurationText = "00:00";
            return;
        }

        TimeSpan effectivePos = GetCurrentMediaPosition();
        if (effectivePos > _currentMedia.Duration)
        {
            effectivePos = _currentMedia.Duration;
        }

        MediaProgress = effectivePos.TotalSeconds / _currentMedia.Duration.TotalSeconds;
        MediaElapsedText = FormatDuration(effectivePos);
        MediaDurationText = FormatDuration(_currentMedia.Duration);
        MediaTimeText = $"{MediaElapsedText} / {MediaDurationText}";
    }

    private static string FormatDuration(TimeSpan span)
        => span.TotalHours >= 1 ? span.ToString(@"h\:mm\:ss") : span.ToString(@"mm\:ss");

    private void UpdateTimerAndVisibility()
    {
        bool visible = IsIslandVisible;
        if (visible)
        {
            UpdateClockText();
            if (!_clockTimer.IsEnabled)
            {
                _clockTimer.Start();
            }
        }
        else
        {
            _collapseTimer.Stop();
            _popupTimer.Stop();
            _notificationQueue.Clear();
            _activePopup = null;
            NotifyPopupPropertiesChanged();

            if (State != IslandState.Idle)
            {
                State = IslandState.Idle;
            }

            if (_clockTimer.IsEnabled)
            {
                _clockTimer.Stop();
            }
        }

        OnPropertyChanged(nameof(IsIslandVisible));
        OnPropertyChanged(nameof(ShowIdleLyricsBar));
        SyncLyricDisplayAndSchedule();
        VisibilityChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnClockTick(object? sender, EventArgs e)
    {
        UpdateClockText();

        if (State == IslandState.Expanded && HasMedia && _isMusicTabActive && IsMusicPlaying)
        {
            UpdateMediaProgress();
        }

        // Hanya cek monitor kursor tiap 1 detik saat idle dan mode "cursor" aktif
        if (IsCursorMonitor && State == IslandState.Idle)
        {
            MonitorCheckRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnCollapseTimerTick(object? sender, EventArgs e)
    {
        _collapseTimer.Stop();

        if (_notificationQueue.Count > 0 && IsIslandVisible)
        {
            ShowNextNotificationOrIdle();
            return;
        }

        State = IslandState.Idle;
    }

    private void OnPopupTimerTick(object? sender, EventArgs e)
    {
        _popupTimer.Stop();
        if (State == IslandState.Popup)
        {
            ShowNextNotificationOrIdle();
        }
    }

    private void OnLyricTimerTick(object? sender, EventArgs e)
    {
        // Timer sekali jalan: langsung hentikan lalu jadwalkan ke baris berikutnya
        _lyricTimer.Stop();
        SyncLyricDisplayAndSchedule();
    }

    private void UpdatePositionAnchor(MediaInfo info)
    {
        if (!info.HasMedia)
        {
            _positionAnchor = TimeSpan.Zero;
            _positionStopwatch.Reset();
            return;
        }

        TimeSpan effectivePos = info.Position;
        if (info.IsPlaying && info.LastUpdatedTime != default)
        {
            TimeSpan drift = DateTimeOffset.UtcNow - info.LastUpdatedTime;
            if (drift > TimeSpan.Zero && drift < TimeSpan.FromHours(12))
            {
                effectivePos += drift;
            }
        }

        if (effectivePos < TimeSpan.Zero)
        {
            effectivePos = TimeSpan.Zero;
        }
        else if (info.Duration > TimeSpan.Zero && effectivePos > info.Duration)
        {
            effectivePos = info.Duration;
        }

        _positionAnchor = effectivePos;
        if (info.IsPlaying)
        {
            _positionStopwatch.Restart();
        }
        else
        {
            _positionStopwatch.Stop();
        }
    }

    private TimeSpan GetCurrentMediaPosition()
    {
        TimeSpan pos = _positionAnchor + (_currentMedia.IsPlaying ? _positionStopwatch.Elapsed : TimeSpan.Zero);
        if (_currentMedia.Duration > TimeSpan.Zero && pos > _currentMedia.Duration)
        {
            return _currentMedia.Duration;
        }

        return pos < TimeSpan.Zero ? TimeSpan.Zero : pos;
    }

    private void HandleTrackLyricsAndIdleThumbnail(MediaInfo info)
    {
        string trackKey = $"{info.Title}|{info.Artist}";

        if (ShowLyricsOnIdle && info.ThumbnailRef is not null)
        {
            if (IdleThumbnail is null || !string.Equals(trackKey, _loadedIdleTrackKey, StringComparison.Ordinal))
            {
                _ = LoadIdleThumbnailCoreAsync(info.ThumbnailRef, trackKey);
            }
        }
        else
        {
            ReleaseIdleThumbnail();
        }

        if (!string.Equals(trackKey, _lyricsTrackKey, StringComparison.Ordinal))
        {
            _lyricsTrackKey = trackKey;
            _currentLyrics = LyricsResult.Empty;
            _activeLyricIndex = -2;
            IsLoadingLyrics = true;
            OnPropertyChanged(nameof(HasSyncedLyrics));
            OnPropertyChanged(nameof(ShowLyricsUnavailable));
            OnPropertyChanged(nameof(MusicLyricsTooltip));
            PrevLyricText = string.Empty;
            CurrentLyricText = string.Empty;
            NextLyricText = string.Empty;
            IsMusicTabInstrumental = false;

            _lyricsCts?.Cancel();
            _lyricsCts?.Dispose();
            var cts = new CancellationTokenSource();
            _lyricsCts = cts;
            _ = FetchLyricsForCurrentTrackAsync(info, trackKey, cts.Token);
        }
    }

    private async Task FetchLyricsForCurrentTrackAsync(MediaInfo info, string trackKey, CancellationToken ct)
    {
        LyricsResult result = await _lyricsService.GetLyricsAsync(info.Title, info.Artist, info.Duration, ct);
        if (_disposed || ct.IsCancellationRequested)
        {
            return;
        }

        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (_disposed || ct.IsCancellationRequested || !string.Equals(_lyricsTrackKey, trackKey, StringComparison.Ordinal))
            {
                return;
            }

            _currentLyrics = result;
            _activeLyricIndex = -2;
            IsLoadingLyrics = false;
            OnPropertyChanged(nameof(HasSyncedLyrics));
            OnPropertyChanged(nameof(ShowLyricsUnavailable));
            OnPropertyChanged(nameof(IdleLyricsTooltip));
            OnPropertyChanged(nameof(MusicLyricsTooltip));
            SyncLyricDisplayAndSchedule();
        });
    }

    private async Task LoadIdleThumbnailCoreAsync(IRandomAccessStreamReference thumbnailRef, string trackKey)
    {
        _idleThumbnailCts?.Cancel();
        _idleThumbnailCts?.Dispose();
        var cts = new CancellationTokenSource();
        _idleThumbnailCts = cts;

        BitmapImage? bitmap = await _mediaService.LoadThumbnailAsync(thumbnailRef, decodePixelWidth: 48);
        if (_disposed || cts.IsCancellationRequested || !ShowIdleLyricsBar)
        {
            return;
        }

        string currentKey = $"{_currentMedia.Title}|{_currentMedia.Artist}";
        if (!string.Equals(currentKey, trackKey, StringComparison.Ordinal))
        {
            return;
        }

        _loadedIdleTrackKey = trackKey;
        IdleThumbnail = bitmap;
    }

    private void ReleaseIdleThumbnail()
    {
        _idleThumbnailCts?.Cancel();
        _idleThumbnailCts?.Dispose();
        _idleThumbnailCts = null;
        _loadedIdleTrackKey = string.Empty;
        IdleThumbnail = null;
    }

    private void ResetLyricsAndIdleThumbnail()
    {
        _lyricTimer.Stop();
        _lyricsCts?.Cancel();
        _lyricsCts?.Dispose();
        _lyricsCts = null;
        _lyricsTrackKey = string.Empty;
        _currentLyrics = LyricsResult.Empty;
        _activeLyricIndex = -2;
        IsLoadingLyrics = false;
        OnPropertyChanged(nameof(HasSyncedLyrics));
        OnPropertyChanged(nameof(ShowLyricsUnavailable));
        OnPropertyChanged(nameof(IdleLyricsTooltip));
        OnPropertyChanged(nameof(MusicLyricsTooltip));
        IsInstrumentalBreak = false;
        IdleLyricText = string.Empty;
        PrevLyricText = string.Empty;
        CurrentLyricText = string.Empty;
        NextLyricText = string.Empty;
        IsMusicTabInstrumental = false;
        ReleaseIdleThumbnail();
    }

    private void SyncLyricDisplayAndSchedule()
    {
        _lyricTimer.Stop();

        bool showIdle = ShowIdleLyricsBar;
        bool showMusicTab = State == IslandState.Expanded && _isMusicTabActive && HasMedia;

        if (!showIdle)
        {
            IsInstrumentalBreak = false;
            IdleLyricText = string.Empty;
        }
        else if (!IsMusicPlaying)
        {
            IsInstrumentalBreak = false;
            IdleLyricText = FormatFallbackTitleArtist();
        }

        if (!IsIslandVisible || (!showIdle && !showMusicTab))
        {
            return;
        }

        if (!_currentLyrics.HasSyncedLyrics)
        {
            if (showIdle)
            {
                IsInstrumentalBreak = false;
                IdleLyricText = FormatFallbackTitleArtist();
            }

            if (showMusicTab)
            {
                _activeLyricIndex = -2;
                IsMusicTabInstrumental = false;
                PrevLyricText = string.Empty;
                CurrentLyricText = string.Empty;
                NextLyricText = string.Empty;
            }

            return;
        }

        if (!IsMusicPlaying && !showMusicTab)
        {
            return;
        }

        TimeSpan pos = GetCurrentMediaPosition();
        IReadOnlyList<LyricLine> lines = _currentLyrics.Lines;
        int activeIdx = FindActiveLyricIndex(lines, pos);

        if (showIdle && State == IslandState.Idle && IsMusicPlaying)
        {
            if (activeIdx >= 0)
            {
                string lineText = lines[activeIdx].Text;
                if (string.IsNullOrWhiteSpace(lineText))
                {
                    IsInstrumentalBreak = true;
                    IdleLyricText = string.Empty;
                }
                else
                {
                    IsInstrumentalBreak = false;
                    IdleLyricText = lineText;
                }
            }
            else
            {
                IsInstrumentalBreak = false;
                IdleLyricText = FormatFallbackTitleArtist();
            }
        }

        if (showMusicTab && _activeLyricIndex != activeIdx)
        {
            _activeLyricIndex = activeIdx;
            if (activeIdx >= 0)
            {
                PrevLyricText = activeIdx > 0 ? lines[activeIdx - 1].Text : string.Empty;
                string curr = lines[activeIdx].Text;
                IsMusicTabInstrumental = string.IsNullOrWhiteSpace(curr);
                CurrentLyricText = curr;
                NextLyricText = activeIdx + 1 < lines.Count ? lines[activeIdx + 1].Text : string.Empty;
            }
            else
            {
                PrevLyricText = string.Empty;
                IsMusicTabInstrumental = true;
                CurrentLyricText = string.Empty;
                NextLyricText = lines.Count > 0 ? lines[0].Text : string.Empty;
            }

            MusicLyricLineChanged?.Invoke(this, EventArgs.Empty);
        }

        bool shouldScheduleTimer = IsMusicPlaying &&
            ((State == IslandState.Idle && showIdle) || showMusicTab);

        if (shouldScheduleTimer)
        {
            int nextIdx = activeIdx + 1;
            if (nextIdx < lines.Count)
            {
                TimeSpan delay = lines[nextIdx].Time - pos;
                if (delay < TimeSpan.FromMilliseconds(50))
                {
                    delay = TimeSpan.FromMilliseconds(50);
                }

                _lyricTimer.Interval = delay;
                _lyricTimer.Start();
            }
        }
    }

    private static int FindActiveLyricIndex(IReadOnlyList<LyricLine> lines, TimeSpan pos)
    {
        int low = 0;
        int high = lines.Count - 1;
        int result = -1;

        while (low <= high)
        {
            int mid = low + (high - low) / 2;
            if (lines[mid].Time <= pos)
            {
                result = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        return result;
    }

    private string FormatFallbackTitleArtist()
    {
        string title = MediaTitle;
        string artist = _currentMedia.Artist?.Trim() ?? string.Empty;
        return string.IsNullOrWhiteSpace(artist) ? title : $"{title} - {artist}";
    }

    private void UpdateClockText(bool forceExpanded = false)
    {
        DateTime now = DateTime.Now;
        if (now.Minute != _lastClockMinute)
        {
            _lastClockMinute = now.Minute;
            TimeText = now.ToString("HH:mm");
            DateText = now.ToString("dddd, dd MMM yyyy", _localizationService.CurrentCulture);
        }

        // Hanya perbarui detik saat pill sedang mengembang agar tidak memicu render ulang tiap detik saat idle
        if (forceExpanded || (State == IslandState.Expanded && _isClockTabActive))
        {
            ExpandedTimeText = now.ToString("HH:mm:ss");
        }
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (_disposed)
            {
                return;
            }

            ApplySettings(settings);
            _lastClockMinute = -1;
            UpdateClockText(forceExpanded: State == IslandState.Expanded);
            UpdateTimerAndVisibility();
            MonitorModeChanged?.Invoke(this, EventArgs.Empty);

            if (!settings.EnableMusic)
            {
                ReleaseThumbnail();
                ResetLyricsAndIdleThumbnail();
                if (State == IslandState.Popup && _activePopup?.Kind == NotificationKind.Track)
                {
                    _popupTimer.Stop();
                    ShowNextNotificationOrIdle();
                }
            }
            else
            {
                if (HasMedia)
                {
                    HandleTrackLyricsAndIdleThumbnail(_currentMedia);
                }

                if (State == IslandState.Expanded && HasMedia)
                {
                    LoadThumbnailIfNeeded();
                    UpdateMediaProgress();
                }
            }

            SyncLyricDisplayAndSchedule();
        });
    }

    private void ApplySettings(AppSettings settings)
    {
        try
        {
            var color = (Color)ColorConverter.ConvertFromString(settings.AccentColor);
            AccentBrush = CreateFrozenBrush(color);
        }
        catch
        {
            AccentBrush = CreateFrozenBrush(Color.FromRgb(0x00, 0xE5, 0xFF));
        }

        _themeService.ApplyTheme(settings.Theme, settings.AccentColor);
        _calendarService.SetNotificationsEnabled(settings.NotifyEvents);
        OnPropertyChanged(nameof(IsStartWithWindows));
        OnPropertyChanged(nameof(IsPrimaryMonitor));
        OnPropertyChanged(nameof(IsCursorMonitor));
        OnPropertyChanged(nameof(NotifyBattery));
        OnPropertyChanged(nameof(NotifyVolume));
        OnPropertyChanged(nameof(NotifyMicCamera));
        OnPropertyChanged(nameof(ShowCalendar));
        OnPropertyChanged(nameof(NotifyEvents));
        OnPropertyChanged(nameof(ShowTimer));
        OnPropertyChanged(nameof(TimerSound));
        OnPropertyChanged(nameof(ShowPrayer));
        OnPropertyChanged(nameof(NotifyPrayer));
        OnPropertyChanged(nameof(PrayerSound));
        OnPropertyChanged(nameof(ShowIdleTimerChip));
        OnPropertyChanged(nameof(ShowIdleTimerBesideLyrics));
        OnPropertyChanged(nameof(ShowIdleTimerBar));
        OnPropertyChanged(nameof(TimerStartPauseLabel));
        SyncTimerUiTimer();
        OnPropertyChanged(nameof(IsMicActive));
        OnPropertyChanged(nameof(IsCamActive));
        OnPropertyChanged(nameof(HasPrivacyIndicator));
        OnPropertyChanged(nameof(PrivacyStatusText));
        OnPropertyChanged(nameof(HasMedia));
        OnPropertyChanged(nameof(IsMusicPlaying));
        OnPropertyChanged(nameof(ShowLyricsOnIdle));
        OnPropertyChanged(nameof(ShowIdleLyricsBar));
        OnPropertyChanged(nameof(MediaTitle));
        OnPropertyChanged(nameof(MediaArtist));
        OnPropertyChanged(nameof(MediaStatusText));
        OnPropertyChanged(nameof(MediaPlayPauseTooltip));
        OnPropertyChanged(nameof(CanMediaPrevious));
        OnPropertyChanged(nameof(CanMediaTogglePlayPause));
        OnPropertyChanged(nameof(CanMediaNext));
        OnPropertyChanged(nameof(PowerSaver));
        OnPropertyChanged(nameof(AnimationDurationMs));
        OnPropertyChanged(nameof(ShowClockWhenIdle));
        OnPropertyChanged(nameof(IslandSize));
        NotifyPopupPropertiesChanged();
    }

    private void ToggleNotifyMicCamera()
    {
        bool next = !NotifyMicCamera;
        _settingsService.Update(s => s.NotifyMicCamera = next);
        _privacyService.SetEnabled(next);
    }

    private void ToggleNotifyEvents()
    {
        bool next = !NotifyEvents;
        _settingsService.Update(s => s.NotifyEvents = next);
        _calendarService.SetNotificationsEnabled(next);
    }

    private void ToggleStartup()
    {
        bool target = !IsStartWithWindows;
        if (_startupService.SetEnabled(target))
        {
            _settingsService.Update(s => s.StartWithWindows = target);
            _logger.Info($"Mulai bersama Windows diubah menjadi: {target}");
        }
        else
        {
            OnPropertyChanged(nameof(IsStartWithWindows));
            MessageBox.Show(
                LocalizationService.GetString("StartupErrorMessage"),
                LocalizationService.GetString("AppTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void SetMonitorMode(string mode)
    {
        if (_settingsService.Current.MonitorMode == mode)
        {
            return;
        }

        _settingsService.Update(s => s.MonitorMode = mode);
        MonitorModeChanged?.Invoke(this, EventArgs.Empty);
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
        ReleaseThumbnail();
        ResetLyricsAndIdleThumbnail();

        _clockTimer.Stop();
        _clockTimer.Tick -= OnClockTick;
        _collapseTimer.Stop();
        _collapseTimer.Tick -= OnCollapseTimerTick;
        _popupTimer.Stop();
        _popupTimer.Tick -= OnPopupTimerTick;
        _lyricTimer.Stop();
        _lyricTimer.Tick -= OnLyricTimerTick;
        _timerUiTimer.Stop();
        _timerUiTimer.Tick -= OnTimerUiTick;

        _mediaService.MediaChanged -= OnMediaChanged;
        _mediaService.TrackChanged -= OnTrackChanged;
        _batteryService.BatteryNotified -= OnBatteryNotified;
        _volumeService.VolumeNotified -= OnVolumeNotified;
        _privacyService.PrivacyChanged -= OnPrivacyChanged;
        _calendarService.EventReminderTriggered -= OnEventReminderTriggered;
        _prayerService.PrayerNotificationTriggered -= OnPrayerNotificationTriggered;
        _timerService.StateChanged -= OnTimerStateChanged;
        _timerService.Completed -= OnTimerCompleted;
        _settingsService.SettingsChanged -= OnSettingsChanged;
    }

    public void SetClockTabActive(bool active)
    {
        if (_isClockTabActive == active)
        {
            return;
        }

        _isClockTabActive = active;
        if (active)
        {
            UpdateClockText(forceExpanded: true);
        }
    }

    public void SetTimerTabActive(bool active)
    {
        if (_isTimerTabActive == active)
        {
            return;
        }

        _isTimerTabActive = active;
        if (active)
        {
            UpdateTimerDisplayText();
        }

        SyncTimerUiTimer();
    }

    private void OnTimerStartPause()
    {
        _timerService.StartOrPause();
    }

    private void OnTimerPreset(object? parameter)
    {
        if (parameter is string s && int.TryParse(s, out int minutes) && minutes > 0)
        {
            _timerService.SetDuration(TimeSpan.FromMinutes(minutes));
        }
    }

    private void OnTimerSetCustom()
    {
        if (double.TryParse(TimerCustomMinutesInput, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out double minutes)
            && minutes > 0 && minutes <= 1440)
        {
            _timerService.SetDuration(TimeSpan.FromMinutes(minutes));
        }
    }

    private void OnTimerStateChanged(object? sender, EventArgs e)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (_disposed)
            {
                return;
            }

            UpdateTimerDisplayText();
            OnPropertyChanged(nameof(IsTimerRunning));
            OnPropertyChanged(nameof(ShowIdleTimerChip));
        OnPropertyChanged(nameof(ShowIdleTimerBesideLyrics));
        OnPropertyChanged(nameof(ShowIdleTimerBar));
            OnPropertyChanged(nameof(TimerStartPauseLabel));
            SyncTimerUiTimer();
        });
    }

    private void OnTimerCompleted(object? sender, EventArgs e)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (_disposed)
            {
                return;
            }

            if (TimerSound)
            {
                try
                {
                    SystemSounds.Asterisk.Play();
                }
                catch
                {
                    // Abaikan bila audio sistem gagal
                }
            }

            EnqueueNotification(new NotificationItem
            {
                Kind = NotificationKind.Timer,
                Duration = TimeSpan.FromSeconds(5),
                Title = LocalizationService.GetString("TimerDoneTitle"),
                Subtitle = string.Format(
                    LocalizationService.GetString("TimerDoneDurationFormat"),
                    TimerService.FormatRemaining(_timerService.DefaultDuration))
            });
        });
    }

    private void OnTimerUiTick(object? sender, EventArgs e)
    {
        UpdateTimerDisplayText();
    }

    private void UpdateTimerDisplayText()
    {
        TimerDisplayText = TimerService.FormatRemaining(_timerService.GetRemaining());
    }

    private void SyncTimerUiTimer()
    {
        bool showingInTab = State == IslandState.Expanded && _isTimerTabActive;
        bool showingInIdle = State == IslandState.Idle && ShowIdleTimerChip;
        bool shouldTick = _timerService.IsRunning && IsIslandVisible && (showingInTab || showingInIdle);

        if (!shouldTick)
        {
            _timerUiTimer.Stop();
            return;
        }

        TimeSpan desiredInterval = (showingInIdle && !showingInTab && PowerSaver)
            ? TimeSpan.FromSeconds(5)
            : TimeSpan.FromSeconds(1);

        if (_timerUiTimer.Interval != desiredInterval)
        {
            _timerUiTimer.Interval = desiredInterval;
        }

        UpdateTimerDisplayText();
        if (!_timerUiTimer.IsEnabled)
        {
            _timerUiTimer.Start();
        }
    }
}
