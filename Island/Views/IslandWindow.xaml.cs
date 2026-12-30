using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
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
    private const double IdleLyricsWidth = 260;
    private const double IdleLyricsHeight = 34;
    private const double PopupWidth = 300;
    private const double PopupHeight = 56;
    private const double ExpandedWidth = 380;
    private const double ExpandedHeight = 90;

    private readonly IslandViewModel _viewModel;
    private readonly FullscreenWatcher _fullscreenWatcher;
    private readonly BatteryService _batteryService;
    private IntPtr _hwnd;
    private IntPtr _currentMonitor;
    private Storyboard? _activeStoryboard;

    public IslandWindow(
        IslandViewModel viewModel,
        FullscreenWatcher fullscreenWatcher,
        BatteryService batteryService)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _fullscreenWatcher = fullscreenWatcher;
        _batteryService = batteryService;
        DataContext = _viewModel;

        _viewModel.StateChanged += OnViewModelStateChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.MonitorCheckRequested += OnMonitorCheckRequested;
        _viewModel.MonitorModeChanged += OnMonitorModeChanged;
        _viewModel.VisibilityChanged += OnVisibilityChanged;

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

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
        _viewModel.StateChanged -= OnViewModelStateChanged;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.MonitorCheckRequested -= OnMonitorCheckRequested;
        _viewModel.MonitorModeChanged -= OnMonitorModeChanged;
        _viewModel.VisibilityChanged -= OnVisibilityChanged;

        if (_hwnd != IntPtr.Zero)
        {
            HwndSource.FromHwnd(_hwnd)?.RemoveHook(WndProc);
        }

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
        _viewModel.Expand();
    }

    private void PillBorder_MouseLeave(object sender, MouseEventArgs e)
    {
        _viewModel.ScheduleCollapse();
    }

    private void PillBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _viewModel.Expand();
    }

    private void OnViewModelStateChanged(object? sender, IslandState state)
    {
        AnimatePill(state);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IslandViewModel.HasMedia))
        {
            UpdateExpandedSubPanel();
        }
        else if (e.PropertyName is nameof(IslandViewModel.IslandSize) or nameof(IslandViewModel.ShowClockWhenIdle) or nameof(IslandViewModel.ShowIdleLyricsBar))
        {
            AnimatePill(_viewModel.State);
        }
    }

    private void UpdateExpandedSubPanel()
    {
        bool hasMedia = _viewModel.HasMedia;
        ExpandedMusicContent.Visibility = hasMedia ? Visibility.Visible : Visibility.Collapsed;
        ExpandedClockContent.Visibility = hasMedia ? Visibility.Collapsed : Visibility.Visible;
    }

    private (double Width, double Height, double CornerRadius) ResolveTargetDimensions(IslandState state)
    {
        double scale = _viewModel.IslandSize switch
        {
            "small" => 0.90,
            "large" => 1.12,
            _ => 1.0
        };

        if (state == IslandState.Idle && _viewModel.ShowIdleLyricsBar)
        {
            return (Math.Round(IdleLyricsWidth * scale), Math.Round(IdleLyricsHeight * scale), Math.Round(17.0 * scale));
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

        UpdateExpandedSubPanel();

        // Pastikan panel tujuan terlihat sebelum animasi opacity dimulai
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

        // Konversi koordinat piksel fisik monitor ke DIP WPF agar posisi tetap presisi di semua skala DPI
        double monitorLeftDip = mon.Left / scale;
        double monitorTopDip = mon.Top / scale;
        double monitorWidthDip = mon.Width / scale;

        Left = monitorLeftDip + (monitorWidthDip - Width) / 2.0;
        Top = monitorTopDip;
    }
}
