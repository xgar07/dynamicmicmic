using Island.Helpers;
using Microsoft.Win32;

namespace Island.Services;

/// <summary>
/// Memantau penggunaan mikrofon dan kamera lewat registry ConsentStore menggunakan RegNotifyChangeKeyValue (0% CPU saat idle).
/// </summary>
public sealed class PrivacyIndicatorService : IDisposable
{
    private const string MicConsentPath = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";
    private const string CamConsentPath = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam";

    private readonly LoggerService _logger;
    private readonly object _lock = new();
    private KeyWatcher? _micWatcher;
    private KeyWatcher? _camWatcher;
    private bool _isMicActive;
    private bool _isCamActive;
    private bool _enabled;
    private bool _disposed;

    public PrivacyIndicatorService(LoggerService logger)
    {
        _logger = logger;
    }

    public event EventHandler<(bool MicActive, bool CamActive)>? PrivacyChanged;

    public bool IsMicActive => _isMicActive;
    public bool IsCamActive => _isCamActive;

    public void SetEnabled(bool enabled)
    {
        lock (_lock)
        {
            if (_disposed || _enabled == enabled)
            {
                return;
            }

            _enabled = enabled;
            if (_enabled)
            {
                StartWatchers();
            }
            else
            {
                StopWatchers();
                UpdateState(micActive: false, camActive: false);
            }
        }
    }

    private void StartWatchers()
    {
        try
        {
            _micWatcher = new KeyWatcher(MicConsentPath, OnRegistryChanged);
            _camWatcher = new KeyWatcher(CamConsentPath, OnRegistryChanged);
            Evaluate();
        }
        catch (Exception ex)
        {
            _logger.Error("PrivacyIndicatorService gagal dimulai", ex);
            StopWatchers();
        }
    }

    private void StopWatchers()
    {
        _micWatcher?.Dispose();
        _micWatcher = null;
        _camWatcher?.Dispose();
        _camWatcher = null;
    }

    private void OnRegistryChanged()
    {
        lock (_lock)
        {
            if (!_disposed && _enabled)
            {
                Evaluate();
            }
        }
    }

    private void Evaluate()
    {
        bool mic = IsDeviceInUse(MicConsentPath);
        bool cam = IsDeviceInUse(CamConsentPath);
        UpdateState(mic, cam);
    }

    private void UpdateState(bool micActive, bool camActive)
    {
        if (_isMicActive == micActive && _isCamActive == camActive)
        {
            return;
        }

        _isMicActive = micActive;
        _isCamActive = camActive;
        PrivacyChanged?.Invoke(this, (_isMicActive, _isCamActive));
    }

    private bool IsDeviceInUse(string subKeyPath)
    {
        try
        {
            using RegistryKey? root = Registry.CurrentUser.OpenSubKey(subKeyPath, writable: false);
            if (root is null)
            {
                return false;
            }

            foreach (string name in root.GetSubKeyNames())
            {
                using RegistryKey? sub = root.OpenSubKey(name, writable: false);
                if (sub is null)
                {
                    continue;
                }

                if (string.Equals(name, "NonPackaged", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (string nonPackagedName in sub.GetSubKeyNames())
                    {
                        using RegistryKey? npSub = sub.OpenSubKey(nonPackagedName, writable: false);
                        if (IsSubKeyActive(npSub))
                        {
                            return true;
                        }
                    }
                }
                else if (IsSubKeyActive(sub))
                {
                    return true;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Warn($"Gagal memeriksa status privasi ({subKeyPath}): {ex.Message}");
        }

        return false;
    }

    private static bool IsSubKeyActive(RegistryKey? key)
    {
        if (key is null)
        {
            return false;
        }

        object? startObj = key.GetValue("LastUsedTimeStart");
        object? stopObj = key.GetValue("LastUsedTimeStop");
        if (startObj is null || stopObj is null)
        {
            return false;
        }

        long start = Convert.ToInt64(startObj);
        long stop = Convert.ToInt64(stopObj);
        return start > 0 && stop == 0;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _enabled = false;
            StopWatchers();
        }
    }

    private sealed class KeyWatcher : IDisposable
    {
        private readonly IntPtr _hKey;
        private readonly AutoResetEvent _event;
        private readonly Action _callback;
        private RegisteredWaitHandle? _waitHandle;
        private bool _disposed;

        public KeyWatcher(string subKeyPath, Action callback)
        {
            _callback = callback;
            _event = new AutoResetEvent(false);

            int result = Win32Helper.RegOpenKeyEx(
                Win32Helper.HKEY_CURRENT_USER,
                subKeyPath,
                0,
                Win32Helper.KEY_NOTIFY | Win32Helper.KEY_READ,
                out _hKey);

            if (result != 0 || _hKey == IntPtr.Zero)
            {
                _disposed = true;
                _event.Dispose();
                return;
            }

            ArmNotification();
        }

        private void ArmNotification()
        {
            if (_disposed || _hKey == IntPtr.Zero)
            {
                return;
            }

            int res = Win32Helper.RegNotifyChangeKeyValue(
                _hKey,
                true,
                Win32Helper.REG_NOTIFY_CHANGE_NAME | Win32Helper.REG_NOTIFY_CHANGE_LAST_SET,
                _event.SafeWaitHandle.DangerousGetHandle(),
                true);

            if (res == 0)
            {
                _waitHandle = ThreadPool.RegisterWaitForSingleObject(
                    _event,
                    OnSignaled,
                    null,
                    Timeout.Infinite,
                    executeOnlyOnce: true);
            }
        }

        private void OnSignaled(object? state, bool timedOut)
        {
            _waitHandle?.Unregister(null);
            _waitHandle = null;

            if (_disposed)
            {
                return;
            }

            _callback();
            ArmNotification();
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _waitHandle?.Unregister(null);
            _waitHandle = null;

            if (_hKey != IntPtr.Zero)
            {
                Win32Helper.RegCloseKey(_hKey);
            }

            _event.Dispose();
        }
    }
}
