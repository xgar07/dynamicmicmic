using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Island.Services;

/// <summary>
/// Mengelola ResourceDictionary tema (Gelap / Terang / Ikuti sistem) dan warna aksen secara dinamis.
/// </summary>
public sealed class ThemeService : IDisposable
{
    private const string PersonalizeKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private readonly LoggerService _logger;
    private ResourceDictionary? _currentThemeDict;
    private string _themeMode = "dark";
    private string _appliedEffectiveTheme = string.Empty;
    private bool _disposed;

    public ThemeService(LoggerService logger)
    {
        _logger = logger;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    public void ApplyTheme(string themeMode, string accentHex)
    {
        _themeMode = themeMode is "light" or "system" ? themeMode : "dark";
        string effective = ResolveEffectiveTheme(_themeMode);

        if (!string.Equals(effective, _appliedEffectiveTheme, StringComparison.Ordinal))
        {
            var uri = new Uri(
                effective == "light" ? "Resources/Fonts/Theme.Light.xaml" : "Resources/Fonts/Theme.Dark.xaml",
                UriKind.Relative);
            var newDict = new ResourceDictionary { Source = uri };

            var merged = Application.Current.Resources.MergedDictionaries;
            if (_currentThemeDict is not null)
            {
                merged.Remove(_currentThemeDict);
            }

            merged.Add(newDict);
            _currentThemeDict = newDict;
            _appliedEffectiveTheme = effective;
        }

        ApplyAccentBrush(accentHex);
    }

    private static void ApplyAccentBrush(string accentHex)
    {
        Color color;
        try
        {
            color = (Color)ColorConverter.ConvertFromString(accentHex);
        }
        catch
        {
            color = Color.FromRgb(0x00, 0xE5, 0xFF);
        }

        var brush = new SolidColorBrush(color);
        brush.Freeze();
        Application.Current.Resources["AppAccentBrush"] = brush;
    }

    private string ResolveEffectiveTheme(string mode)
    {
        if (mode is "light" or "dark")
        {
            return mode;
        }

        return IsSystemLightTheme() ? "light" : "dark";
    }

    private bool IsSystemLightTheme()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(PersonalizeKeyPath, writable: false);
            object? value = key?.GetValue("AppsUseLightTheme");
            if (value is int intVal)
            {
                return intVal == 1;
            }
        }
        catch (Exception ex)
        {
            _logger.Warn($"Gagal membaca tema sistem Windows: {ex.Message}");
        }

        return false;
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (_disposed || _themeMode != "system")
        {
            return;
        }

        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.VisualStyle)
        {
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (!_disposed && _themeMode == "system")
                {
                    ApplyTheme("system", Application.Current.Resources["AppAccentBrush"] is SolidColorBrush b
                        ? b.Color.ToString()
                        : "#00E5FF");
                }
            });
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
    }
}
