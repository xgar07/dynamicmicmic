using System.Windows;
using System.Windows.Media;

namespace Island.Services;

public sealed class FontService : IDisposable
{
    private const string SerifFontFamily = "pack://application:,,,/Island;component/Resources/Fonts/static/#Newsreader 14pt";
    private readonly SettingsService _settingsService;
    private bool _disposed;

    public FontService(SettingsService settingsService)
    {
        _settingsService = settingsService;
        _settingsService.SettingsChanged += OnSettingsChanged;
        ApplyFontStyle(_settingsService.Current.FontStyle);
    }

    private void OnSettingsChanged(object? sender, Models.AppSettings settings)
        => ApplyFontStyle(settings.FontStyle);

    private static void ApplyFontStyle(string fontStyle)
    {
        Application.Current.Resources["AppFontFamily"] = new FontFamily(
            fontStyle == "system" ? "Segoe UI" : SerifFontFamily);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _settingsService.SettingsChanged -= OnSettingsChanged;
    }
}
