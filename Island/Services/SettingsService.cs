using System.IO;
using System.Text.Json;
using System.Windows.Media;
using Island.Models;

namespace Island.Services;

/// <summary>
/// Memuat, memvalidasi, dan menyimpan pengaturan ke %AppData%\Island\settings.json dengan debounce.
/// </summary>
public sealed class SettingsService : IDisposable
{
    private const int SaveDebounceMs = 450;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly LoggerService _logger;
    private readonly string _settingsDir;
    private readonly object _saveLock = new();
    private readonly Timer _debounceTimer;
    private bool _hasPendingSave;
    private bool _disposed;

    public SettingsService(LoggerService logger)
    {
        _logger = logger;
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        _settingsDir = Path.Combine(appData, "Island");
        SettingsFilePath = Path.Combine(_settingsDir, "settings.json");
        Current = new AppSettings();
        _debounceTimer = new Timer(_ => FlushSave(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public string SettingsFilePath { get; }

    public AppSettings Current { get; private set; }

    public event EventHandler<AppSettings>? SettingsChanged;

    public void Load()
    {
        try
        {
            if (!File.Exists(SettingsFilePath))
            {
                Current = new AppSettings();
                Save();
                return;
            }

            string json = File.ReadAllText(SettingsFilePath);
            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException("Root JSON bukan objek.");
            }

            AppSettings? loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            Current = loaded ?? new AppSettings();
            Normalize(Current);
        }
        catch (Exception ex)
        {
            _logger.Error("Gagal membaca settings.json, kembali ke pengaturan default", ex);
            Current = new AppSettings();
            Save();
        }
    }

    public void Save()
    {
        try
        {
            lock (_saveLock)
            {
                _hasPendingSave = false;
                Directory.CreateDirectory(_settingsDir);
                string json = JsonSerializer.Serialize(Current, JsonOptions);
                File.WriteAllText(SettingsFilePath, json);
            }
        }
        catch (Exception ex)
        {
            _logger.Error("Gagal menyimpan settings.json", ex);
        }
    }

    public void Update(Action<AppSettings> applyChanges, bool immediateSave = false)
    {
        applyChanges(Current);
        Normalize(Current);

        if (immediateSave)
        {
            _debounceTimer.Change(Timeout.Infinite, Timeout.Infinite);
            Save();
        }
        else
        {
            ScheduleDebouncedSave();
        }

        SettingsChanged?.Invoke(this, Current);
    }

    public void ExportToFile(string filePath)
    {
        FlushSave();
        string json = JsonSerializer.Serialize(Current, JsonOptions);
        File.WriteAllText(filePath, json);
    }

    public bool TryImportFromFile(string filePath)
    {
        try
        {
            if (!File.Exists(filePath))
            {
                return false;
            }

            string json = File.ReadAllText(filePath);
            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            AppSettings? imported = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            if (imported is null)
            {
                return false;
            }

            Normalize(imported);
            Current = imported;
            _debounceTimer.Change(Timeout.Infinite, Timeout.Infinite);
            Save();
            SettingsChanged?.Invoke(this, Current);
            return true;
        }
        catch (Exception ex)
        {
            _logger.Error("Gagal mengimpor file pengaturan JSON", ex);
            return false;
        }
    }

    public void ResetToDefaults()
    {
        Current = new AppSettings();
        _debounceTimer.Change(Timeout.Infinite, Timeout.Infinite);
        Save();
        SettingsChanged?.Invoke(this, Current);
    }

    public void FlushSave()
    {
        bool shouldSave;
        lock (_saveLock)
        {
            shouldSave = _hasPendingSave;
        }

        if (shouldSave)
        {
            Save();
        }
    }

    private void ScheduleDebouncedSave()
    {
        lock (_saveLock)
        {
            if (_disposed)
            {
                return;
            }

            _hasPendingSave = true;
            _debounceTimer.Change(SaveDebounceMs, Timeout.Infinite);
        }
    }

    private static void Normalize(AppSettings settings)
    {
        settings.Language = settings.Language == "en" ? "en" : "id";
        settings.MonitorMode = settings.MonitorMode == "cursor" ? "cursor" : "primary";
        settings.Theme = settings.Theme switch
        {
            "light" => "light",
            "system" => "system",
            _ => "dark"
        };
        settings.Size = settings.Size switch
        {
            "small" => "small",
            "large" => "large",
            _ => "medium"
        };
        settings.AnimationDurationMs = Math.Clamp(settings.AnimationDurationMs, 150, 400);
        settings.CollapseDelayMs = Math.Clamp(settings.CollapseDelayMs, 150, 1000);

        if (string.IsNullOrWhiteSpace(settings.AccentColor))
        {
            settings.AccentColor = "#00E5FF";
        }
        else
        {
            try
            {
                _ = (Color)ColorConverter.ConvertFromString(settings.AccentColor);
            }
            catch
            {
                settings.AccentColor = "#00E5FF";
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _debounceTimer.Change(Timeout.Infinite, Timeout.Infinite);
        FlushSave();
        _debounceTimer.Dispose();
    }
}
