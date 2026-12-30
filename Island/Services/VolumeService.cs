using System.Runtime.InteropServices;
using Island.Models;

namespace Island.Services;

/// <summary>
/// Memantau perubahan volume dan mute melalui Core Audio API (event-driven, tanpa NuGet tambahan).
/// </summary>
public sealed class VolumeService : IDisposable
{
    private const int DataFlowRender = 0;
    private const int RoleMultimedia = 1;
    private const int ClsCtxAll = 23;

    private readonly LoggerService _logger;
    private readonly object _lock = new();
    private readonly DeviceNotificationClient _deviceClient;
    private readonly EndpointVolumeCallback _volumeCallback;

    private IMMDeviceEnumerator? _enumerator;
    private IMMDevice? _currentDevice;
    private IAudioEndpointVolume? _endpointVolume;
    private string _currentDeviceId = string.Empty;
    private int _lastPercent = -1;
    private bool _lastMuted;
    private bool _callbackRegistered;
    private bool _disposed;

    public VolumeService(LoggerService logger)
    {
        _logger = logger;
        _deviceClient = new DeviceNotificationClient(this);
        _volumeCallback = new EndpointVolumeCallback(this);
    }

    public event EventHandler<NotificationItem>? VolumeNotified;

    public void Start()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            Type? enumeratorType = Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"));
            if (enumeratorType is null)
            {
                return;
            }

            _enumerator = (IMMDeviceEnumerator?)Activator.CreateInstance(enumeratorType);
            if (_enumerator is null)
            {
                return;
            }

            _enumerator.RegisterEndpointNotificationCallback(_deviceClient);
            AttachDefaultEndpoint(notifyInitial: false);
        }
        catch (Exception ex)
        {
            _logger.Error("VolumeService gagal dimulai, notifikasi volume dinonaktifkan", ex);
        }
    }

    private void AttachDefaultEndpoint(bool notifyInitial)
    {
        lock (_lock)
        {
            if (_disposed || _enumerator is null)
            {
                return;
            }

            try
            {
                int hr = _enumerator.GetDefaultAudioEndpoint(DataFlowRender, RoleMultimedia, out IMMDevice? newDevice);
                if (hr != 0 || newDevice is null)
                {
                    DetachCurrentEndpoint();
                    return;
                }

                string newId = string.Empty;
                try
                {
                    newDevice.GetId(out newId);
                }
                catch
                {
                    // Abaikan jika ID gagal dibaca
                }

                if (!string.IsNullOrEmpty(newId) && string.Equals(newId, _currentDeviceId, StringComparison.Ordinal))
                {
                    Marshal.ReleaseComObject(newDevice);
                    return;
                }

                DetachCurrentEndpoint();

                Guid iidEndpointVolume = typeof(IAudioEndpointVolume).GUID;
                newDevice.Activate(ref iidEndpointVolume, ClsCtxAll, IntPtr.Zero, out object activatedObj);
                var endpoint = (IAudioEndpointVolume)activatedObj;

                endpoint.GetMasterVolumeLevelScalar(out float scalar);
                endpoint.GetMute(out bool muted);
                endpoint.RegisterControlChangeNotify(_volumeCallback);

                _currentDevice = newDevice;
                _endpointVolume = endpoint;
                _currentDeviceId = newId;
                _callbackRegistered = true;

                int percent = Math.Clamp((int)Math.Round(scalar * 100f), 0, 100);
                bool changed = percent != _lastPercent || muted != _lastMuted;
                _lastPercent = percent;
                _lastMuted = muted;

                if (notifyInitial && changed)
                {
                    RaiseVolumeNotification(percent, muted);
                }
            }
            catch (Exception ex)
            {
                _logger.Warn($"Perangkat audio output tidak tersedia: {ex.Message}");
                DetachCurrentEndpoint();
            }
        }
    }

    private void DetachCurrentEndpoint()
    {
        if (_endpointVolume is not null)
        {
            if (_callbackRegistered)
            {
                try
                {
                    _endpointVolume.UnregisterControlChangeNotify(_volumeCallback);
                }
                catch
                {
                    // Abaikan jika device sudah dicabut
                }

                _callbackRegistered = false;
            }

            Marshal.ReleaseComObject(_endpointVolume);
            _endpointVolume = null;
        }

        if (_currentDevice is not null)
        {
            Marshal.ReleaseComObject(_currentDevice);
            _currentDevice = null;
        }

        _currentDeviceId = string.Empty;
    }

    private void OnEndpointVolumeNotify(IntPtr pNotifyData)
    {
        if (_disposed || pNotifyData == IntPtr.Zero)
        {
            return;
        }

        try
        {
            var data = Marshal.PtrToStructure<AUDIO_VOLUME_NOTIFICATION_DATA>(pNotifyData);
            int percent = Math.Clamp((int)Math.Round(data.fMasterVolume * 100f), 0, 100);
            bool muted = data.bMuted;

            lock (_lock)
            {
                if (percent == _lastPercent && muted == _lastMuted)
                {
                    return;
                }

                _lastPercent = percent;
                _lastMuted = muted;
            }

            RaiseVolumeNotification(percent, muted);
        }
        catch (Exception ex)
        {
            _logger.Warn($"Gagal membaca notifikasi volume: {ex.Message}");
        }
    }

    private void OnDefaultRenderDeviceChanged()
    {
        if (_disposed)
        {
            return;
        }

        // Re-bind di threadpool agar tidak memanggil IMMDeviceEnumerator langsung dari RPC callback
        _ = Task.Run(() => AttachDefaultEndpoint(notifyInitial: true));
    }

    private void RaiseVolumeNotification(int percent, bool muted)
    {
        VolumeNotified?.Invoke(this, new NotificationItem
        {
            Kind = NotificationKind.Volume,
            Duration = TimeSpan.FromMilliseconds(1500),
            Percent = percent,
            IsMuted = muted
        });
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
            DetachCurrentEndpoint();

            if (_enumerator is not null)
            {
                try
                {
                    _enumerator.UnregisterEndpointNotificationCallback(_deviceClient);
                }
                catch
                {
                    // Abaikan error saat shutdown
                }

                Marshal.ReleaseComObject(_enumerator);
                _enumerator = null;
            }
        }
    }

    private sealed class DeviceNotificationClient : IMMNotificationClient
    {
        private readonly VolumeService _owner;

        public DeviceNotificationClient(VolumeService owner) => _owner = owner;

        public int OnDeviceStateChanged(string pwstrDeviceId, int dwNewState) => 0;
        public int OnDeviceAdded(string pwstrDeviceId) => 0;
        public int OnDeviceRemoved(string pwstrDeviceId) => 0;

        public int OnDefaultDeviceChanged(int flow, int role, string pwstrDefaultDeviceId)
        {
            if (flow == DataFlowRender && role == RoleMultimedia)
            {
                _owner.OnDefaultRenderDeviceChanged();
            }

            return 0;
        }

        public int OnPropertyValueChanged(string pwstrDeviceId, PROPERTYKEY key) => 0;
    }

    private sealed class EndpointVolumeCallback : IAudioEndpointVolumeCallback
    {
        private readonly VolumeService _owner;

        public EndpointVolumeCallback(VolumeService owner) => _owner = owner;

        public int OnNotify(IntPtr pNotifyData)
        {
            _owner.OnEndpointVolumeNotify(pNotifyData);
            return 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPERTYKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AUDIO_VOLUME_NOTIFICATION_DATA
    {
        public Guid guidEventContext;
        [MarshalAs(UnmanagedType.Bool)]
        public bool bMuted;
        public float fMasterVolume;
        public uint nChannels;
        public float afChannelVolumes;
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IntPtr ppDevices);
        [PreserveSig]
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? ppEndpoint);
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);
        int RegisterEndpointNotificationCallback(IMMNotificationClient pClient);
        int UnregisterEndpointNotificationCallback(IMMNotificationClient pClient);
    }

    [ComImport]
    [Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMNotificationClient
    {
        [PreserveSig]
        int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId, int dwNewState);
        [PreserveSig]
        int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId);
        [PreserveSig]
        int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId);
        [PreserveSig]
        int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string pwstrDefaultDeviceId);
        [PreserveSig]
        int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId, PROPERTYKEY key);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        int OpenPropertyStore(int stgmAccess, out IntPtr ppProperties);
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
        int GetState(out int pdwState);
    }

    [ComImport]
    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        int RegisterControlChangeNotify(IAudioEndpointVolumeCallback pNotify);
        int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback pNotify);
        int GetChannelCount(out uint pnChannelCount);
        int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
        int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
        int GetMasterVolumeLevel(out float pfLevelDB);
        int GetMasterVolumeLevelScalar(out float pfLevel);
        int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
        int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
        int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
        int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
    }

    [ComImport]
    [Guid("657804FA-D6AD-4496-8A60-352752AF4F89")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolumeCallback
    {
        [PreserveSig]
        int OnNotify(IntPtr pNotifyData);
    }
}
