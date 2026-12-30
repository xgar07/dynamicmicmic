using System.Runtime.InteropServices;
using Island.Helpers;
using Island.Models;
using Microsoft.Win32;

namespace Island.Services;

/// <summary>
/// Memantau status baterai dan charger berbasis event Windows (tanpa WMI dan tanpa polling).
/// </summary>
public sealed class BatteryService : IDisposable
{
    private readonly LoggerService _logger;
    private IntPtr _acdcHandle;
    private IntPtr _percentHandle;
    private bool _initialized;
    private bool _lastCharging;
    private bool _notifiedLow20;
    private bool _notifiedLow10;
    private bool _notifiedFull;
    private bool _disposed;

    public BatteryService(LoggerService logger)
    {
        _logger = logger;
    }

    public event EventHandler<NotificationItem>? BatteryNotified;

    public void Start(IntPtr windowHandle)
    {
        if (_disposed || windowHandle == IntPtr.Zero)
        {
            return;
        }

        try
        {
            Guid acdcGuid = Win32Helper.GUID_ACDC_POWER_SOURCE;
            Guid percentGuid = Win32Helper.GUID_BATTERY_PERCENTAGE_REMAINING;

            _acdcHandle = Win32Helper.RegisterPowerSettingNotification(
                windowHandle,
                ref acdcGuid,
                Win32Helper.DEVICE_NOTIFY_WINDOW_HANDLE);

            _percentHandle = Win32Helper.RegisterPowerSettingNotification(
                windowHandle,
                ref percentGuid,
                Win32Helper.DEVICE_NOTIFY_WINDOW_HANDLE);

            SystemEvents.PowerModeChanged += OnPowerModeChanged;

            // Baca status awal tanpa memunculkan pop-up saat startup
            InitializeBaseline();
        }
        catch (Exception ex)
        {
            _logger.Error("BatteryService gagal dimulai, notifikasi baterai dinonaktifkan", ex);
        }
    }

    public void HandlePowerBroadcast(IntPtr wParam, IntPtr lParam)
    {
        if (_disposed || wParam.ToInt32() != Win32Helper.PBT_POWERSETTINGCHANGE || lParam == IntPtr.Zero)
        {
            return;
        }

        try
        {
            Guid settingGuid = Marshal.PtrToStructure<Guid>(lParam);
            if (settingGuid == Win32Helper.GUID_ACDC_POWER_SOURCE ||
                settingGuid == Win32Helper.GUID_BATTERY_PERCENTAGE_REMAINING)
            {
                EvaluateStatus();
            }
        }
        catch (Exception ex)
        {
            _logger.Warn($"Gagal memproses pesan daya Windows: {ex.Message}");
        }
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (!_disposed && e.Mode == PowerModes.StatusChange)
        {
            EvaluateStatus();
        }
    }

    private void InitializeBaseline()
    {
        if (!TryReadPowerStatus(out bool isCharging, out int percent))
        {
            return;
        }

        _lastCharging = isCharging;
        _notifiedFull = isCharging && percent >= 100;
        _notifiedLow20 = !isCharging && percent <= 20;
        _notifiedLow10 = !isCharging && percent <= 10;
        _initialized = true;
    }

    private void EvaluateStatus()
    {
        if (!TryReadPowerStatus(out bool isCharging, out int percent))
        {
            return;
        }

        if (!_initialized)
        {
            InitializeBaseline();
            return;
        }

        bool chargerChanged = isCharging != _lastCharging;
        _lastCharging = isCharging;

        if (chargerChanged)
        {
            if (isCharging)
            {
                _notifiedLow20 = false;
                _notifiedLow10 = false;
                _notifiedFull = percent >= 100;

                RaiseNotification(percent, isCharging: true, isLowWarning: false, isFull: percent >= 100);
            }
            else
            {
                _notifiedFull = false;
                _notifiedLow20 = percent <= 20;
                _notifiedLow10 = percent <= 10;

                RaiseNotification(percent, isCharging: false, isLowWarning: percent <= 20, isFull: false);
            }

            return;
        }

        if (isCharging)
        {
            if (percent >= 100 && !_notifiedFull)
            {
                _notifiedFull = true;
                RaiseNotification(100, isCharging: true, isLowWarning: false, isFull: true);
            }
            else if (percent < 100)
            {
                _notifiedFull = false;
            }

            return;
        }

        // Sedang memakai baterai: beri peringatan saat menyentuh 20% dan 10%
        if (percent > 20)
        {
            _notifiedLow20 = false;
            _notifiedLow10 = false;
        }
        else if (percent > 10)
        {
            _notifiedLow10 = false;
        }

        if (percent <= 10 && !_notifiedLow10)
        {
            _notifiedLow10 = true;
            _notifiedLow20 = true;
            RaiseNotification(percent, isCharging: false, isLowWarning: true, isFull: false);
        }
        else if (percent <= 20 && !_notifiedLow20)
        {
            _notifiedLow20 = true;
            RaiseNotification(percent, isCharging: false, isLowWarning: true, isFull: false);
        }
    }

    private void RaiseNotification(int percent, bool isCharging, bool isLowWarning, bool isFull)
    {
        string titleKey = isFull
            ? "BatteryFull"
            : isCharging
                ? "BatteryCharging"
                : isLowWarning
                    ? (percent <= 10 ? "BatteryCriticalWarning" : "BatteryLowWarning")
                    : "BatteryDischarging";

        BatteryNotified?.Invoke(this, new NotificationItem
        {
            Kind = NotificationKind.Battery,
            Duration = TimeSpan.FromSeconds(3),
            Title = titleKey,
            Percent = percent,
            IsCharging = isCharging,
            IsLowWarning = isLowWarning,
            IsFull = isFull
        });
    }

    private static bool TryReadPowerStatus(out bool isCharging, out int percent)
    {
        isCharging = false;
        percent = 0;

        if (!Win32Helper.GetSystemPowerStatus(out Win32Helper.SYSTEM_POWER_STATUS status))
        {
            return false;
        }

        // Abaikan PC desktop yang tidak memiliki baterai (BatteryFlag bit 128 = NoSystemBattery)
        if ((status.BatteryFlag & 128) != 0 || status.BatteryLifePercent > 100)
        {
            return false;
        }

        isCharging = status.ACLineStatus == 1;
        percent = status.BatteryLifePercent;
        return true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;

        if (_acdcHandle != IntPtr.Zero)
        {
            Win32Helper.UnregisterPowerSettingNotification(_acdcHandle);
            _acdcHandle = IntPtr.Zero;
        }

        if (_percentHandle != IntPtr.Zero)
        {
            Win32Helper.UnregisterPowerSettingNotification(_percentHandle);
            _percentHandle = IntPtr.Zero;
        }
    }
}
