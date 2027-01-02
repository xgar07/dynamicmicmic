using System.Globalization;
using System.Windows;

namespace Island.Services;

/// <summary>
/// Mengelola ResourceDictionary bahasa (Indonesia / English) secara dinamis.
/// </summary>
public sealed class LocalizationService
{
    private ResourceDictionary? _currentDictionary;

    public CultureInfo CurrentCulture { get; private set; } = new("id-ID");

    public void ApplyLanguage(string languageCode)
    {
        string normalized = languageCode == "en" ? "en" : "id";
        CurrentCulture = normalized == "en" ? new CultureInfo("en-US") : new CultureInfo("id-ID");

        var uri = new Uri($"Resources/Fonts/Strings.{normalized}.xaml", UriKind.Relative);
        var newDict = new ResourceDictionary { Source = uri };

        var merged = Application.Current.Resources.MergedDictionaries;
        if (_currentDictionary is not null)
        {
            merged.Remove(_currentDictionary);
        }

        merged.Add(newDict);
        _currentDictionary = newDict;
    }

    public static string GetString(string key)
    {
        if (Application.Current?.TryFindResource(key) is string value)
        {
            return value;
        }

        return key;
    }
}
