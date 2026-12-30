using System.Diagnostics;
using Microsoft.Win32;

namespace Island.Services;

/// <summary>
/// Mengatur opsi "Mulai bersama Windows" melalui registry pengguna (HKCU).
/// </summary>
public sealed class StartupService
{
    private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppValueName = "Island";
    private readonly LoggerService _logger;

    public StartupService(LoggerService logger)
    {
        _logger = logger;
    }

    public bool IsEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: false);
            return key?.GetValue(AppValueName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch (Exception ex)
        {
            _logger.Error("Gagal membaca status autostart registry", ex);
            return false;
        }
    }

    public bool SetEnabled(bool enable)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true);
            if (key is null)
            {
                return false;
            }

            if (enable)
            {
                string? exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
                if (string.IsNullOrWhiteSpace(exePath))
                {
                    return false;
                }

                key.SetValue(AppValueName, $"\"{exePath}\"");
            }
            else
            {
                key.DeleteValue(AppValueName, throwOnMissingValue: false);
            }

            return true;
        }
        catch (Exception ex)
        {
            _logger.Error("Gagal mengubah pengaturan autostart registry", ex);
            return false;
        }
    }
}
