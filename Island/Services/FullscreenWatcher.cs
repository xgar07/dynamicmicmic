using System.Runtime.InteropServices;
using System.Text;
using Island.Helpers;

namespace Island.Services;

/// <summary>
/// Mendeteksi aplikasi fullscreen secara event-driven (WinEventHook + AppBar notification).
/// </summary>
public sealed class FullscreenWatcher : IDisposable
{
    private static readonly HashSet<string> IgnoredShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd"
    };

    private readonly LoggerService _logger;
    private readonly uint _ownProcessId;
    private readonly Win32Helper.WinEventDelegate _winEventDelegate;
    private IntPtr _foregroundHook;
    private IntPtr _moveSizeHook;
    private IntPtr _registeredHwnd;
    private bool _appBarRegistered;
    private bool _isFullscreen;
    private bool _disposed;

    public FullscreenWatcher(LoggerService logger)
    {
        _logger = logger;
        _ownProcessId = (uint)Environment.ProcessId;
        // Simpan referensi delegate agar tidak dikumpulkan GC selama hook aktif
        _winEventDelegate = OnWinEvent;
    }

    public event EventHandler<bool>? FullscreenChanged;

    public bool IsFullscreen => _isFullscreen;

    public void Start(IntPtr windowHandle)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _foregroundHook = Win32Helper.SetWinEventHook(
                Win32Helper.EVENT_SYSTEM_FOREGROUND,
                Win32Helper.EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero,
                _winEventDelegate,
                0,
                0,
                Win32Helper.WINEVENT_OUTOFCONTEXT);

            _moveSizeHook = Win32Helper.SetWinEventHook(
                Win32Helper.EVENT_SYSTEM_MOVESIZEEND,
                Win32Helper.EVENT_SYSTEM_MOVESIZEEND,
                IntPtr.Zero,
                _winEventDelegate,
                0,
                0,
                Win32Helper.WINEVENT_OUTOFCONTEXT);

            RegisterAppBar(windowHandle);
            EvaluateForeground();
        }
        catch (Exception ex)
        {
            _logger.Error("FullscreenWatcher gagal dimulai, fitur disembunyikan saat fullscreen dinonaktifkan", ex);
        }
    }

    /// <summary>
    /// Dipanggil dari WndProc window utama untuk menangkap sinyal ABN_FULLSCREENAPP dari Windows Shell.
    /// </summary>
    public void HandleAppBarMessage(IntPtr wParam, IntPtr lParam)
    {
        if (wParam.ToInt32() != Win32Helper.ABN_FULLSCREENAPP)
        {
            return;
        }

        bool shellSaysFullscreen = lParam != IntPtr.Zero;
        if (!shellSaysFullscreen)
        {
            UpdateFullscreenState(false);
            return;
        }

        // Validasi ulang window aktif agar desktop/shell tidak salah dianggap fullscreen
        EvaluateForeground();
    }

    public void EvaluateForeground()
    {
        try
        {
            bool detected = IsForegroundWindowFullscreen();
            UpdateFullscreenState(detected);
        }
        catch (Exception ex)
        {
            _logger.Error("Gagal mengevaluasi status fullscreen", ex);
        }
    }

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (idObject != 0 || idChild != 0)
        {
            return;
        }

        EvaluateForeground();
    }

    private bool IsForegroundWindowFullscreen()
    {
        IntPtr hwnd = Win32Helper.GetForegroundWindow();
        if (hwnd == IntPtr.Zero || !Win32Helper.IsWindowVisible(hwnd) || Win32Helper.IsIconic(hwnd))
        {
            return false;
        }

        _ = Win32Helper.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == _ownProcessId)
        {
            return false;
        }

        var className = new StringBuilder(64);
        if (Win32Helper.GetClassName(hwnd, className, className.Capacity) > 0 &&
            IgnoredShellClasses.Contains(className.ToString()))
        {
            return false;
        }

        if (!Win32Helper.GetWindowRect(hwnd, out Win32Helper.RECT winRect))
        {
            return false;
        }

        IntPtr hMonitor = Win32Helper.MonitorFromWindow(hwnd, Win32Helper.MONITOR_DEFAULTTONEAREST);
        if (hMonitor == IntPtr.Zero)
        {
            return false;
        }

        var monitorInfo = new Win32Helper.MONITORINFO { cbSize = Marshal.SizeOf<Win32Helper.MONITORINFO>() };
        if (!Win32Helper.GetMonitorInfo(hMonitor, ref monitorInfo))
        {
            return false;
        }

        Win32Helper.RECT mon = monitorInfo.rcMonitor;
        return winRect.Left <= mon.Left &&
               winRect.Top <= mon.Top &&
               winRect.Right >= mon.Right &&
               winRect.Bottom >= mon.Bottom;
    }

    private void UpdateFullscreenState(bool value)
    {
        if (_isFullscreen == value)
        {
            return;
        }

        _isFullscreen = value;
        FullscreenChanged?.Invoke(this, _isFullscreen);
    }

    private void RegisterAppBar(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || _appBarRegistered)
        {
            return;
        }

        _registeredHwnd = hwnd;
        var abd = new Win32Helper.APPBARDATA
        {
            cbSize = Marshal.SizeOf<Win32Helper.APPBARDATA>(),
            hWnd = hwnd,
            uCallbackMessage = Win32Helper.WM_APPBAR_NOTIFY
        };

        _appBarRegistered = Win32Helper.SHAppBarMessage(Win32Helper.ABM_NEW, ref abd) != 0;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_foregroundHook != IntPtr.Zero)
        {
            Win32Helper.UnhookWinEvent(_foregroundHook);
            _foregroundHook = IntPtr.Zero;
        }

        if (_moveSizeHook != IntPtr.Zero)
        {
            Win32Helper.UnhookWinEvent(_moveSizeHook);
            _moveSizeHook = IntPtr.Zero;
        }

        if (_appBarRegistered && _registeredHwnd != IntPtr.Zero)
        {
            var abd = new Win32Helper.APPBARDATA
            {
                cbSize = Marshal.SizeOf<Win32Helper.APPBARDATA>(),
                hWnd = _registeredHwnd
            };
            Win32Helper.SHAppBarMessage(Win32Helper.ABM_REMOVE, ref abd);
            _appBarRegistered = false;
        }
    }
}
