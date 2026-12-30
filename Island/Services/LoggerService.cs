using System.IO;

namespace Island.Services;

/// <summary>
/// Pencatat log sederhana ke %AppData%\Island\logs\ dengan rotasi otomatis 1 MB.
/// </summary>
public sealed class LoggerService
{
    private const long MaxLogSizeBytes = 1024 * 1024; // 1 MB per file
    private readonly string _logDirectory;
    private readonly string _logFilePath;
    private readonly object _lock = new();

    public LoggerService()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        _logDirectory = Path.Combine(appData, "Island", "logs");
        _logFilePath = Path.Combine(_logDirectory, "island.log");
    }

    public string LogDirectory => _logDirectory;

    public void Info(string message) => Write("INFO", message);

    public void Warn(string message) => Write("WARN", message);

    public void Error(string message, Exception? ex = null)
    {
        string full = ex is null ? message : $"{message} | {ex.GetType().Name}: {ex.Message}";
        Write("ERROR", full);
    }

    private void Write(string level, string message)
    {
        try
        {
            lock (_lock)
            {
                Directory.CreateDirectory(_logDirectory);
                RotateIfNeeded();

                string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{level}] {message}{Environment.NewLine}";
                File.AppendAllText(_logFilePath, line);
            }
        }
        catch
        {
            // Logging tidak boleh menjatuhkan aplikasi
        }
    }

    private void RotateIfNeeded()
    {
        if (!File.Exists(_logFilePath))
        {
            return;
        }

        var info = new FileInfo(_logFilePath);
        if (info.Length < MaxLogSizeBytes)
        {
            return;
        }

        string backupPath = Path.Combine(_logDirectory, "island.1.log");
        File.Move(_logFilePath, backupPath, overwrite: true);
    }
}
