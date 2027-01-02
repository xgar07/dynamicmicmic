using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Island.Helpers;
using Island.Models;
using Island.Services;
using Island.ViewModels;
using Microsoft.Win32;

namespace Island.Views;

/// <summary>
/// Window overlay transparan Dynamic Island di tengah atas layar.
/// </summary>
public partial class IslandWindow : Window
{
    private const double IdleWidth = 120;
    private const double IdleHeight = 32;
    private const double IdleLyricsMinWidth = 140;
    private const double IdleLyricsDefaultWidth = 220;
    private const double IdleLyricsHeight = 34;
    private const double IdleLyricsTextSafetyMargin = 12;
    private const double WidthJitterThreshold = 24;
    private const double PopupWidth = 300;
    private const double PopupHeight = 56;
    private const double ExpandedWidth = 340;
    private const double ExpandedHeight = 90;
    private const double CalendarExpandedHeight = 216;
    private const double MusicExpandedWidth = 380;
    private const double MusicExpandedHeight = 228;

    private readonly IslandViewModel _viewModel;
    private readonly CalendarService _calendarService;
    private readonly PrayerService _prayerService;
    private readonly SettingsService _settingsService;
    private readonly LocalizationService _localizationService;
    private readonly FullscreenWatcher _fullscreenWatcher;
    private readonly BatteryService _batteryService;

    private IntPtr _hwnd;
    private IntPtr _currentMonitor;
    private double _currentMonitorLeftDip;
    private double _currentMonitorTopDip;
    private double _currentMonitorWidthDip = 1280;
    private double _currentIdleLyricsWidth;
    private double _lastMeasuredTextWidth;
    private string? _lastMeasuredLyricsText;
    private string _lastFontStyle = string.Empty;
    private bool _adaptiveLyricsUpdateQueued;
    private Storyboard? _activeStoryboard;
    private Storyboard? _marqueeStoryboard;
    private Storyboard? _tabFadeStoryboard;
    private CalendarViewModel? _calendarViewModel;
    private PrayerViewModel? _prayerViewModel;
    private string? _activeTabKey;
    private double _currentMonitorHeightDip = 800;
    private IntPtr _previousForegroundWindow;
    private bool _isTextInputActive;

    public IslandWindow(
        IslandViewModel viewModel,
        CalendarService calendarService,
        PrayerService prayerService,
        SettingsService settingsService,
        LocalizationService localizationService,
        FullscreenWatcher fullscreenWatcher,
        BatteryService batteryService)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _calendarService = calendarService;
        _prayerService = prayerService;
        _settingsService = settingsService;
        _lastFontStyle = settingsService.Current.FontStyle;
        _localizationService = localizationService;
        _fullscreenWatcher = fullscreenWatcher;
        _batteryService = batteryService;
        TabItems = new ObservableCollection<IslandTabItemViewModel>
        {
            new("clock", LocalizationService.GetString("IslandTabClock"), "◷"),
            new("calendar", LocalizationService.GetString("IslandTabCalendar"), "▦"),
            new("music", LocalizationService.GetString("IslandTabMusic"), "♫"),
            new("timer", LocalizationService.GetString("IslandTabTimer"), "⏱"),
            new("prayer", LocalizationService.GetString("IslandTabPrayer"), "☾")
        };
        DataContext = _viewModel;

        _viewModel.StateChanged += OnViewModelStateChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.MonitorCheckRequested += OnMonitorCheckRequested;
        _viewModel.MonitorModeChanged += OnMonitorModeChanged;
        _viewModel.VisibilityChanged += OnVisibilityChanged;
        _settingsService.SettingsChanged += OnSettingsChanged;
        Loaded += OnWindowLoaded;

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        AddHandler(PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(OnWindowPreviewMouseLeftButtonDown), true);
        AddHandler(LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnWindowLostKeyboardFocus), true);
    }

    public ObservableCollection<IslandTabItemViewModel> TabItems { get; }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _hwnd = new WindowInteropHelper(this).Handle;
        Win32Helper.ApplyToolWindowStyle(_hwnd);

        HwndSource? source = HwndSource.FromHwnd(_hwnd);
        source?.AddHook(WndProc);

        PositionOnTargetMonitor(force: true);
        AnimatePill(_viewModel.State);
        _fullscreenWatcher.Start(_hwnd);
        _batteryService.Start(_hwnd);
    }

    protected override void OnClosed(EventArgs e)
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        RemoveHandler(PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(OnWindowPreviewMouseLeftButtonDown));
        RemoveHandler(LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnWindowLostKeyboardFocus));
        _viewModel.StateChanged -= OnViewModelStateChanged;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.MonitorCheckRequested -= OnMonitorCheckRequested;
        _viewModel.MonitorModeChanged -= OnMonitorModeChanged;
        _viewModel.VisibilityChanged -= OnVisibilityChanged;
        _settingsService.SettingsChanged -= OnSettingsChanged;
        Loaded -= OnWindowLoaded;

        if (_hwnd != IntPtr.Zero)
        {
            HwndSource.FromHwnd(_hwnd)?.RemoveHook(WndProc);
        }

        StopMarquee();
        ClearExpandedTabContent();
        _activeStoryboard?.Stop();
        base.OnClosed(e);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32Helper.WM_APPBAR_NOTIFY)
        {
            _fullscreenWatcher.HandleAppBarMessage(wParam, lParam);
        }
        else if (msg == Win32Helper.WM_POWERBROADCAST)
        {
            _batteryService.HandlePowerBroadcast(wParam, lParam);
        }

        return IntPtr.Zero;
    }

    private void PillBorder_MouseEnter(object sender, MouseEventArgs e)
    {
        StopMarquee();
        _viewModel.Expand();
    }

    private void PillBorder_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_isTextInputActive)
        {
            return;
        }

        _viewModel.ScheduleCollapse();
    }

    public void BeginTextInputFocus(TextBox textBox)
    {
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        if (!_isTextInputActive)
        {
            IntPtr fg = Win32Helper.GetForegroundWindow();
            if (fg != IntPtr.Zero && fg != _hwnd)
            {
                _previousForegroundWindow = fg;
            }

            _isTextInputActive = true;
            Win32Helper.SetNoActivate(_hwnd, noActivate: false);
            Activate();
        }

        _viewModel.CancelCollapse();
        Keyboard.Focus(textBox);
    }

    public void EndTextInputFocus(bool restorePreviousForeground = true)
    {
        if (!_isTextInputActive)
        {
            return;
        }

        _isTextInputActive = false;
        Keyboard.ClearFocus();

        if (_hwnd != IntPtr.Zero)
        {
            Win32Helper.SetNoActivate(_hwnd, noActivate: true);
        }

        if (restorePreviousForeground && _previousForegroundWindow != IntPtr.Zero && Win32Helper.IsWindow(_previousForegroundWindow))
        {
            Win32Helper.SetForegroundWindow(_previousForegroundWindow);
        }

        _previousForegroundWindow = IntPtr.Zero;

        if (!PillBorder.IsMouseOver && _viewModel.State == IslandState.Expanded)
        {
            _viewModel.ScheduleCollapse();
        }
    }

    private void OnWindowPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d)
        {
            TextBox? tb = FindAncestorTextBox(d);
            if (tb is not null)
            {
                BeginTextInputFocus(tb);
            }
        }
    }

    private void OnWindowLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_isTextInputActive && e.NewFocus is not TextBox)
        {
            EndTextInputFocus(restorePreviousForeground: true);
        }
    }

    private static TextBox? FindAncestorTextBox(DependencyObject current)
    {
        while (current is not null)
        {
            if (current is TextBox tb)
            {
                return tb;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }

    private void PillBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        StopMarquee();
        _viewModel.Expand();
    }

    private void OnViewModelStateChanged(object? sender, IslandState state)
    {
        if (state != IslandState.Idle)
        {
            StopMarquee();
        }

        if (state == IslandState.Expanded)
        {
            ActivateDefaultTab();
        }
        else
        {
            EndTextInputFocus(restorePreviousForeground: true);
            ClearExpandedTabContent();
        }

        AnimatePill(state);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IslandViewModel.HasMedia)
            or nameof(IslandViewModel.IsMusicPlaying)
            or nameof(IslandViewModel.ShowCalendar)
            or nameof(IslandViewModel.ShowPrayer))
        {
            UpdateTabItems();
            if (_activeTabKey == "music" && !_viewModel.HasMedia)
            {
                SelectTab("clock", animate: false);
            }
            else if (_activeTabKey == "calendar" && !_viewModel.ShowCalendar)
            {
                SelectTab("clock", animate: false);
            }
            else if (_activeTabKey == "timer" && !_viewModel.ShowTimer)
            {
                SelectTab("clock", animate: false);
            }
            else if (_activeTabKey == "prayer" && !_viewModel.ShowPrayer)
            {
                SelectTab("clock", animate: false);
            }
        }
        if (e.PropertyName is nameof(IslandViewModel.IslandSize)
            or nameof(IslandViewModel.ShowClockWhenIdle)
            or nameof(IslandViewModel.ShowIdleLyricsBar)
            or nameof(IslandViewModel.ShowIdleTimerBesideLyrics)
            or nameof(IslandViewModel.PowerSaver))
        {
            if (e.PropertyName == nameof(IslandViewModel.PowerSaver) && _viewModel.PowerSaver)
            {
                _tabFadeStoryboard?.Stop();
                _tabFadeStoryboard = null;
                ExpandedTabContent.Opacity = 1;
            }

            if (!_viewModel.ShowIdleLyricsBar)
            {
                _currentIdleLyricsWidth = 0;
                StopMarquee();
            }

            if (_viewModel.State == IslandState.Idle || e.PropertyName == nameof(IslandViewModel.IslandSize))
            {
                QueueAdaptiveLyricsUpdate();
            }
            else if (e.PropertyName == nameof(IslandViewModel.PowerSaver))
            {
                AnimatePill(_viewModel.State);
            }
        }
        else if (e.PropertyName is nameof(IslandViewModel.IdleLyricText)
            or nameof(IslandViewModel.IsInstrumentalBreak)
            or nameof(IslandViewModel.IsMusicPlaying)
            or nameof(IslandViewModel.IsMicActive)
            or nameof(IslandViewModel.IsCamActive))
        {
            if (_viewModel.State == IslandState.Idle && _viewModel.ShowIdleLyricsBar)
            {
                QueueAdaptiveLyricsUpdate();
            }
        }
    }

    private void UpdateTabItems()
    {
        TabItems[0].Label = LocalizationService.GetString("IslandTabClock");
        TabItems[1].Label = LocalizationService.GetString("IslandTabCalendar");
        TabItems[2].Label = LocalizationService.GetString("IslandTabMusic");
        TabItems[3].Label = LocalizationService.GetString("IslandTabTimer");
        TabItems[4].Label = LocalizationService.GetString("IslandTabPrayer");
        TabItems[1].IsVisible = _viewModel.ShowCalendar;
        TabItems[2].IsVisible = _viewModel.HasMedia;
        TabItems[3].IsVisible = _viewModel.ShowTimer;
        TabItems[4].IsVisible = _viewModel.ShowPrayer;
    }

    private void OnSettingsChanged(object? sender, AppSettings e)
    {
        Dispatcher.BeginInvoke(UpdateTabItems);
        if (!string.Equals(_lastFontStyle, e.FontStyle, StringComparison.Ordinal))
        {
            _lastFontStyle = e.FontStyle;
            _lastMeasuredLyricsText = null;
            if (_viewModel.State == IslandState.Idle && _viewModel.ShowIdleLyricsBar)
            {
                QueueAdaptiveLyricsUpdate();
            }
        }
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnWindowLoaded;
        QueueAdaptiveLyricsUpdate();
    }

    private void QueueAdaptiveLyricsUpdate()
    {
        if (_adaptiveLyricsUpdateQueued)
        {
            return;
        }

        _adaptiveLyricsUpdateQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() =>
        {
            _adaptiveLyricsUpdateQueued = false;
            UpdateAdaptiveLyricsAndWidth();
        }));
    }

    private void ActivateDefaultTab()
    {
        UpdateTabItems();
        SelectTab(_viewModel.IsMusicPlaying ? "music" : "clock", animate: false);
    }

    private void TabButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string key })
        {
            SelectTab(key, animate: true);
            e.Handled = true;
        }
    }

    private void SelectTab(string key, bool animate)
    {
        IslandTabItemViewModel? tab = TabItems.FirstOrDefault(item => item.Key == key && item.IsVisible);
        if (tab is null || _viewModel.State != IslandState.Expanded)
        {
            return;
        }

        _viewModel.CancelCollapse();
        if (_activeTabKey == key)
        {
            return;
        }

        _tabFadeStoryboard?.Stop();
        _tabFadeStoryboard = null;
        _viewModel.SetMusicTabActive(false);
        _viewModel.SetClockTabActive(false);
        _viewModel.SetTimerTabActive(false);
        _prayerViewModel?.Dispose();
        _prayerViewModel = null;
        ExpandedTabContent.Content = null;
        ExpandedTabContent.ContentTemplate = null;
        _calendarViewModel?.Dispose();
        _calendarViewModel = null;

        foreach (IslandTabItemViewModel item in TabItems)
        {
            item.IsSelected = item.Key == key;
        }

        _activeTabKey = key;
        switch (key)
        {
            case "calendar":
                _calendarViewModel = new CalendarViewModel(
                    _calendarService,
                    _settingsService,
                    _localizationService);
                ExpandedTabContent.Content = _calendarViewModel;
                ExpandedTabContent.ContentTemplate = (DataTemplate)FindResource("CalendarTabTemplate");
                break;
            case "music":
                ExpandedTabContent.Content = _viewModel;
                ExpandedTabContent.ContentTemplate = (DataTemplate)FindResource("MusicTabTemplate");
                _viewModel.SetMusicTabActive(true);
                break;
            case "timer":
                ExpandedTabContent.Content = _viewModel;
                ExpandedTabContent.ContentTemplate = (DataTemplate)FindResource("TimerTabTemplate");
                _viewModel.SetTimerTabActive(true);
                break;
            case "prayer":
                _prayerViewModel = new PrayerViewModel(_prayerService, _settingsService);
                _prayerViewModel.SetActive(true);
                ExpandedTabContent.Content = _prayerViewModel;
                ExpandedTabContent.ContentTemplate = (DataTemplate)FindResource("PrayerTabTemplate");
                break;
            default:
                _activeTabKey = "clock";
                ExpandedTabContent.Content = _viewModel;
                ExpandedTabContent.ContentTemplate = (DataTemplate)FindResource("ClockTabTemplate");
                _viewModel.SetClockTabActive(true);
                break;
        }

        ExpandedTabContent.Opacity = 1;
        AnimatePill(IslandState.Expanded);
        if (animate && !_viewModel.PowerSaver)
        {
            var fade = new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(150)));
            var storyboard = new Storyboard();
            Storyboard.SetTarget(fade, ExpandedTabContent);
            Storyboard.SetTargetProperty(fade, new PropertyPath(OpacityProperty));
            storyboard.Children.Add(fade);
            storyboard.Completed += (_, _) =>
            {
                ExpandedTabContent.Opacity = 1;
                _tabFadeStoryboard = null;
            };
            _tabFadeStoryboard = storyboard;
            storyboard.Begin();
        }
    }

    private void ClearExpandedTabContent()
    {
        _tabFadeStoryboard?.Stop();
        _tabFadeStoryboard = null;
        _viewModel.SetMusicTabActive(false);
        _viewModel.SetClockTabActive(false);
        _viewModel.SetTimerTabActive(false);
        _prayerViewModel?.Dispose();
        _prayerViewModel = null;
        ExpandedTabContent.Content = null;
        ExpandedTabContent.ContentTemplate = null;
        ExpandedTabContent.Opacity = 1;
        _calendarViewModel?.Dispose();
        _calendarViewModel = null;
        _activeTabKey = null;
        foreach (IslandTabItemViewModel item in TabItems)
        {
            item.IsSelected = false;
        }
    }

    private void UpdateAdaptiveLyricsAndWidth()
    {
        if (_viewModel.State != IslandState.Idle)
        {
            AnimatePill(_viewModel.State);
            return;
        }

        if (!_viewModel.ShowIdleLyricsBar)
        {
            StopMarquee();
            AnimatePill(IslandState.Idle);
            return;
        }

        // Baris jeda instrumental: tampilkan ikon musik saja tanpa menyempitkan pill
        if (_viewModel.IsInstrumentalBreak)
        {
            StopMarquee();
            if (_currentIdleLyricsWidth <= 0)
            {
                _currentIdleLyricsWidth = Math.Round(IdleLyricsDefaultWidth * GetSizeScale());
            }

            AnimatePill(IslandState.Idle);
            return;
        }

        StopMarquee();

        double scale = GetSizeScale();
        double maxWidth = Math.Max(1, Math.Round(_currentMonitorWidthDip * 0.50));
        double minWidth = Math.Min(Math.Round(IdleLyricsMinWidth * scale), maxWidth);
        double chromeWidth = GetIdleLyricsChromeWidth();

        string currentLyricsText = IdleLyricTextBlock.Text;
        bool lyricsChanged = !string.Equals(currentLyricsText, _lastMeasuredLyricsText, StringComparison.Ordinal);
        _lastMeasuredTextWidth = MeasureLyricTextWidth();
        double desiredWidth = Math.Clamp(
            Math.Ceiling(chromeWidth + _lastMeasuredTextWidth + IdleLyricsTextSafetyMargin),
            minWidth,
            maxWidth);

        if (_currentIdleLyricsWidth <= 0 ||
            lyricsChanged ||
            Math.Abs(desiredWidth - _currentIdleLyricsWidth) >= WidthJitterThreshold)
        {
            _currentIdleLyricsWidth = desiredWidth;
        }

        _lastMeasuredLyricsText = currentLyricsText;
        // Pastikan lebar tidak melebihi batas maksimum monitor saat pindah layar
        _currentIdleLyricsWidth = Math.Clamp(_currentIdleLyricsWidth, minWidth, maxWidth);

        AnimatePill(IslandState.Idle);
        UpdateMarqueeForCurrentText(_currentIdleLyricsWidth - chromeWidth);
    }

    private double GetIdleLyricsChromeWidth()
    {
        // Border (2) + Grid margin (6+10=16) + thumbnail (24+8=32) + buffer (8)
        double chrome = 58.0;
        if (_viewModel.ShowIdleTimerBesideLyrics)
        {
            IdleTimerChip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            chrome += IdleTimerChip.DesiredSize.Width;
        }
        if (_viewModel.IsMicActive)
        {
            chrome += 12.0;
        }

        if (_viewModel.IsCamActive)
        {
            chrome += 10.0;
        }

        return chrome;
    }

    private double MeasureLyricTextWidth()
    {
        if (string.IsNullOrEmpty(IdleLyricTextBlock.Text))
        {
            return 0;
        }

        double previousMaxWidth = IdleLyricTextBlock.MaxWidth;
        IdleLyricTextBlock.SetCurrentValue(FrameworkElement.MaxWidthProperty, double.PositiveInfinity);
        try
        {
            IdleLyricTextBlock.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return IdleLyricTextBlock.DesiredSize.Width;
        }
        finally
        {
            IdleLyricTextBlock.SetCurrentValue(FrameworkElement.MaxWidthProperty, previousMaxWidth);
        }
    }

    private void UpdateMarqueeForCurrentText(double availableTextWidth)
    {
        StopMarquee();

        if (_viewModel.PowerSaver ||
            !_viewModel.IsIslandVisible ||
            _viewModel.State != IslandState.Idle ||
            !_viewModel.ShowIdleLyricsBar ||
            !_viewModel.IsMusicPlaying ||
            _viewModel.IsInstrumentalBreak)
        {
            IdleLyricTextBlock.TextTrimming = TextTrimming.CharacterEllipsis;
            IdleLyricTextBlock.MaxWidth = Math.Max(40, availableTextWidth);
            return;
        }

        double overflow = _lastMeasuredTextWidth - availableTextWidth;
        if (overflow <= 4)
        {
            IdleLyricTextBlock.TextTrimming = TextTrimming.CharacterEllipsis;
            IdleLyricTextBlock.MaxWidth = Math.Max(40, availableTextWidth);
            return;
        }

        // Teks melebihi lebar maksimum: aktifkan marquee pelan dengan jeda awal 0,8 detik
        IdleLyricTextBlock.TextTrimming = TextTrimming.None;
        IdleLyricTextBlock.ClearValue(MaxWidthProperty);
        Canvas.SetLeft(IdleLyricTextBlock, 0);

        double durationSec = Math.Clamp(overflow / 35.0, 2.0, 10.0);
        var anim = new DoubleAnimation(0, -overflow, new Duration(TimeSpan.FromSeconds(durationSec)))
        {
            BeginTime = TimeSpan.FromSeconds(0.8),
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            FillBehavior = FillBehavior.HoldEnd
        };

        Storyboard.SetTarget(anim, IdleLyricTextBlock);
        Storyboard.SetTargetProperty(anim, new PropertyPath("(Canvas.Left)"));

        var sb = new Storyboard();
        sb.Children.Add(anim);
        _marqueeStoryboard = sb;
        sb.Begin();
    }

    private void StopMarquee()
    {
        if (_marqueeStoryboard is not null)
        {
            _marqueeStoryboard.Stop();
            _marqueeStoryboard = null;
        }

        Canvas.SetLeft(IdleLyricTextBlock, 0);
    }

    private double GetSizeScale() => _viewModel.IslandSize switch
    {
        "small" => 0.90,
        "large" => 1.12,
        _ => 1.0
    };

    private (double Width, double Height, double CornerRadius) ResolveTargetDimensions(IslandState state)
    {
        double scale = GetSizeScale();

        if (state == IslandState.Expanded && _activeTabKey == "calendar")
        {
            double height = Math.Max(1, Math.Min(
                CalendarExpandedHeight - 8,
                Math.Floor(_currentMonitorHeightDip * 0.25) - 8));
            return (ExpandedWidth, height, 24.0);
        }

        if (state == IslandState.Expanded && _activeTabKey == "music")
        {
            double height = Math.Max(1, Math.Min(
                MusicExpandedHeight,
                Math.Floor(_currentMonitorHeightDip * 0.25) - 8));
            return (MusicExpandedWidth, height, 24.0);
        }

        if (state == IslandState.Expanded)
        {
            return (ExpandedWidth, ExpandedHeight, 24.0);
        }

        if (state == IslandState.Idle && _viewModel.ShowIdleLyricsBar)
        {
            double width = _currentIdleLyricsWidth > 0
                ? _currentIdleLyricsWidth
                : Math.Round(IdleLyricsDefaultWidth * scale);
            return (width, Math.Round(IdleLyricsHeight * scale), Math.Round(17.0 * scale));
        }

        if (state == IslandState.Idle && !_viewModel.ShowClockWhenIdle)
        {
            double minimalW = Math.Round(68 * scale);
            double minimalH = Math.Round(20 * scale);
            return (minimalW, minimalH, minimalH / 2.0);
        }

        (double baseW, double baseH, double baseR) = state switch
        {
            IslandState.Expanded => (ExpandedWidth, ExpandedHeight, 24.0),
            IslandState.Popup => (PopupWidth, PopupHeight, 22.0),
            _ => (IdleWidth, IdleHeight, 16.0)
        };

        return (Math.Round(baseW * scale), Math.Round(baseH * scale), Math.Round(baseR * scale));
    }

    private void AnimatePill(IslandState state)
    {
        (double targetWidth, double targetHeight, double cornerRadius) = ResolveTargetDimensions(state);

        double targetIdleOpacity = state == IslandState.Idle ? 1.0 : 0.0;
        double targetPopupOpacity = state == IslandState.Popup ? 1.0 : 0.0;
        double targetExpandedOpacity = state == IslandState.Expanded ? 1.0 : 0.0;

        PillBorder.CornerRadius = new CornerRadius(cornerRadius);
        IdleContent.IsHitTestVisible = state == IslandState.Idle;
        PopupContent.IsHitTestVisible = state == IslandState.Popup;
        ExpandedContent.IsHitTestVisible = state == IslandState.Expanded;

        if (state == IslandState.Idle)
        {
            IdleContent.Visibility = Visibility.Visible;
        }
        else if (state == IslandState.Popup)
        {
            PopupContent.Visibility = Visibility.Visible;
        }
        else
        {
            ExpandedContent.Visibility = Visibility.Visible;
        }

        _activeStoryboard?.Stop();

        if (_viewModel.PowerSaver)
        {
            PillBorder.Width = targetWidth;
            PillBorder.Height = targetHeight;
            IdleContent.Opacity = targetIdleOpacity;
            PopupContent.Opacity = targetPopupOpacity;
            ExpandedContent.Opacity = targetExpandedOpacity;
            ApplyPostAnimationVisibility(state);
            return;
        }

        var duration = new Duration(TimeSpan.FromMilliseconds(_viewModel.AnimationDurationMs));
        var ease = new CubicEase { EasingMode = state == IslandState.Idle ? EasingMode.EaseInOut : EasingMode.EaseOut };

        var widthAnim = new DoubleAnimation(targetWidth, duration) { EasingFunction = ease };
        var heightAnim = new DoubleAnimation(targetHeight, duration) { EasingFunction = ease };
        var idleOpacityAnim = new DoubleAnimation(targetIdleOpacity, duration);
        var popupOpacityAnim = new DoubleAnimation(targetPopupOpacity, duration);
        var expandedOpacityAnim = new DoubleAnimation(targetExpandedOpacity, duration);

        Storyboard.SetTarget(widthAnim, PillBorder);
        Storyboard.SetTargetProperty(widthAnim, new PropertyPath(WidthProperty));

        Storyboard.SetTarget(heightAnim, PillBorder);
        Storyboard.SetTargetProperty(heightAnim, new PropertyPath(HeightProperty));

        Storyboard.SetTarget(idleOpacityAnim, IdleContent);
        Storyboard.SetTargetProperty(idleOpacityAnim, new PropertyPath(OpacityProperty));

        Storyboard.SetTarget(popupOpacityAnim, PopupContent);
        Storyboard.SetTargetProperty(popupOpacityAnim, new PropertyPath(OpacityProperty));

        Storyboard.SetTarget(expandedOpacityAnim, ExpandedContent);
        Storyboard.SetTargetProperty(expandedOpacityAnim, new PropertyPath(OpacityProperty));

        var sb = new Storyboard();
        sb.Children.Add(widthAnim);
        sb.Children.Add(heightAnim);
        sb.Children.Add(idleOpacityAnim);
        sb.Children.Add(popupOpacityAnim);
        sb.Children.Add(expandedOpacityAnim);
        sb.Completed += (_, _) => ApplyPostAnimationVisibility(_viewModel.State);

        _activeStoryboard = sb;
        sb.Begin();
    }

    private void ApplyPostAnimationVisibility(IslandState currentState)
    {
        IdleContent.Visibility = currentState == IslandState.Idle ? Visibility.Visible : Visibility.Collapsed;
        PopupContent.Visibility = currentState == IslandState.Popup ? Visibility.Visible : Visibility.Collapsed;
        ExpandedContent.Visibility = currentState == IslandState.Expanded ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnMonitorCheckRequested(object? sender, EventArgs e)
    {
        PositionOnTargetMonitor(force: false);
    }

    private void OnMonitorModeChanged(object? sender, EventArgs e)
    {
        PositionOnTargetMonitor(force: true);
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(() => PositionOnTargetMonitor(force: true));
    }

    private void OnVisibilityChanged(object? sender, EventArgs e)
    {
        if (!_viewModel.IsIslandVisible)
        {
            StopMarquee();
            ClearExpandedTabContent();
        }
        else if (_viewModel.State == IslandState.Expanded)
        {
            ActivateDefaultTab();
        }

        Visibility = _viewModel.IsIslandVisible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PositionOnTargetMonitor(bool force)
    {
        IntPtr targetMonitor = Win32Helper.ResolveTargetMonitor(_viewModel.IsCursorMonitor);
        if (targetMonitor == IntPtr.Zero)
        {
            return;
        }

        if (!force && targetMonitor == _currentMonitor)
        {
            return;
        }

        var monitorInfo = new Win32Helper.MONITORINFO
        {
            cbSize = Marshal.SizeOf<Win32Helper.MONITORINFO>()
        };
        if (!Win32Helper.GetMonitorInfo(targetMonitor, ref monitorInfo))
        {
            return;
        }

        _currentMonitor = targetMonitor;
        double scale = Win32Helper.GetMonitorScale(targetMonitor);
        Win32Helper.RECT mon = monitorInfo.rcMonitor;

        // Konversi koordinat piksel fisik monitor ke DIP WPF agar posisi & batas 50% lebar tetap presisi di semua skala DPI
        double monitorLeftDip = mon.Left / scale;
        double monitorTopDip = mon.Top / scale;
        double monitorWidthDip = mon.Width / scale;
        _currentMonitorHeightDip = mon.Height / scale;
        _currentMonitorLeftDip = monitorLeftDip;
        _currentMonitorTopDip = monitorTopDip;
        _currentMonitorWidthDip = monitorWidthDip;

        double requiredWindowWidth = Math.Max(ExpandedWidth * 1.15 + 48, Math.Round(monitorWidthDip * 0.50) + 32);
        if (Math.Abs(Width - requiredWindowWidth) > 1)
        {
            Width = requiredWindowWidth;
        }

        Left = monitorLeftDip + (monitorWidthDip - Width) / 2.0;
        Top = monitorTopDip;

        if (_viewModel.State == IslandState.Idle && _viewModel.ShowIdleLyricsBar)
        {
            QueueAdaptiveLyricsUpdate();
        }
        else if (_viewModel.State == IslandState.Expanded)
        {
            AnimatePill(_viewModel.State);
        }
    }

}
