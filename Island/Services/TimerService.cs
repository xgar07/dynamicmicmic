using Microsoft.Win32;

namespace Island.Services;

/// <summary>
/// Layanan countdown timer tunggal berbasis waktu absolut (DateTime.UtcNow) dengan satu timer sekali jalan.
/// </summary>
public sealed class TimerService : IDisposable
{
    private readonly object _lock = new();
    private readonly LoggerService _logger;
    private readonly System.Threading.Timer _completionTimer;

    private TimeSpan _defaultDuration = TimeSpan.FromMinutes(5);
    private TimeSpan _remaining = TimeSpan.FromMinutes(5);
    private DateTime? _targetUtc;
    private bool _isRunning;
    private bool _disposed;

    public TimerService(LoggerService logger)
    {
        _logger = logger;
        _completionTimer = new System.Threading.Timer(OnCompletionTimerCallback, null, Timeout.Infinite, Timeout.Infinite);
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    public event EventHandler? StateChanged;
    public event EventHandler? Completed;

    public bool IsRunning
    {
        get { lock (_lock) { return _isRunning; } }
    }

    public bool IsPaused
    {
        get { lock (_lock) { return !_isRunning && _remaining > TimeSpan.Zero && _remaining < _defaultDuration; } }
    }

    public bool HasActiveTimer
    {
        get { lock (_lock) { return _isRunning || (_remaining > TimeSpan.Zero && _remaining < _defaultDuration); } }
    }

    public TimeSpan DefaultDuration
    {
        get { lock (_lock) { return _defaultDuration; } }
    }

    public TimeSpan GetRemaining()
    {
        lock (_lock)
        {
            if (_isRunning && _targetUtc.HasValue)
            {
                TimeSpan left = _targetUtc.Value - DateTime.UtcNow;
                return left > TimeSpan.Zero ? left : TimeSpan.Zero;
            }

            return _remaining;
        }
    }

    public void SetDuration(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            return;
        }

        lock (_lock)
        {
            _defaultDuration = duration;
            _remaining = duration;
            _targetUtc = null;
            _isRunning = false;
            _completionTimer.Change(Timeout.Infinite, Timeout.Infinite);
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void StartOrPause()
    {
        bool shouldTriggerComplete = false;
        lock (_lock)
        {
            if (_isRunning)
            {
                if (_targetUtc.HasValue)
                {
                    TimeSpan left = _targetUtc.Value - DateTime.UtcNow;
                    _remaining = left > TimeSpan.Zero ? left : TimeSpan.Zero;
                }

                _targetUtc = null;
                _isRunning = false;
                _completionTimer.Change(Timeout.Infinite, Timeout.Infinite);
            }
            else
            {
                if (_remaining <= TimeSpan.Zero)
                {
                    _remaining = _defaultDuration;
                }

                _targetUtc = DateTime.UtcNow + _remaining;
                _isRunning = true;
                shouldTriggerComplete = !ScheduleCompletionTimerLocked();
            }
        }

        if (shouldTriggerComplete)
        {
            HandleCompleted();
            return;
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Reset()
    {
        lock (_lock)
        {
            _isRunning = false;
            _targetUtc = null;
            _remaining = _defaultDuration;
            _completionTimer.Change(Timeout.Infinite, Timeout.Infinite);
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool ScheduleCompletionTimerLocked()
    {
        if (!_isRunning || !_targetUtc.HasValue)
        {
            _completionTimer.Change(Timeout.Infinite, Timeout.Infinite);
            return true;
        }

        TimeSpan due = _targetUtc.Value - DateTime.UtcNow;
        if (due <= TimeSpan.Zero)
        {
            _completionTimer.Change(Timeout.Infinite, Timeout.Infinite);
            return false;
        }

        // Batas aman System.Threading.Timer adalah ~49.7 hari
        long dueMs = (long)Math.Min(due.TotalMilliseconds, int.MaxValue - 1);
        _completionTimer.Change(dueMs, Timeout.Infinite);
        return true;
    }

    private void OnCompletionTimerCallback(object? state)
    {
        bool completeNow = false;
        lock (_lock)
        {
            if (!_isRunning || !_targetUtc.HasValue)
            {
                return;
            }

            if (DateTime.UtcNow >= _targetUtc.Value - TimeSpan.FromMilliseconds(50))
            {
                completeNow = true;
            }
            else
            {
                ScheduleCompletionTimerLocked();
            }
        }

        if (completeNow)
        {
            HandleCompleted();
        }
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (_disposed || e.Mode != PowerModes.Resume)
        {
            return;
        }

        bool completeNow = false;
        lock (_lock)
        {
            if (!_isRunning || !_targetUtc.HasValue)
            {
                return;
            }

            completeNow = !ScheduleCompletionTimerLocked();
        }

        if (completeNow)
        {
            _logger.Info("Timer melewati waktu selesai saat komputer bangun dari sleep.");
            HandleCompleted();
        }
        else
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void HandleCompleted()
    {
        lock (_lock)
        {
            _isRunning = false;
            _targetUtc = null;
            _remaining = _defaultDuration;
            _completionTimer.Change(Timeout.Infinite, Timeout.Infinite);
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
        Completed?.Invoke(this, EventArgs.Empty);
    }

    public static string FormatRemaining(TimeSpan span)
    {
        if (span < TimeSpan.Zero)
        {
            span = TimeSpan.Zero;
        }

        // Bulatkan ke atas agar 00:00.2 tetap terlihat 00:01 hingga benar-benar selesai
        int totalSeconds = (int)Math.Ceiling(span.TotalSeconds);
        TimeSpan rounded = TimeSpan.FromSeconds(totalSeconds);
        return rounded.TotalHours >= 1
            ? $"{(int)rounded.TotalHours}:{rounded.Minutes:D2}:{rounded.Seconds:D2}"
            : $"{rounded.Minutes:D2}:{rounded.Seconds:D2}";
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _completionTimer.Dispose();
    }
}
