using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Island.Services;

public sealed class FontService : IDisposable
{
    private const string SerifFontFamilyName = "Newsreader 9pt";
    private const string FontCollectionUri = "pack://application:,,,/Resources/Fonts/static/";
    private readonly SettingsService _settingsService;
    private readonly LoggerService _logger;
    private readonly FontFamily _serifFontFamily;
    private bool _startupVerificationLogged;
    private bool _disposed;

    public FontService(SettingsService settingsService, LoggerService logger)
    {
        _settingsService = settingsService;
        _logger = logger;
        _serifFontFamily = ResolveSerifFontFamily();
        _settingsService.SettingsChanged += OnSettingsChanged;
        ApplyFontStyle(_settingsService.Current.FontStyle);
    }

    private void OnSettingsChanged(object? sender, Models.AppSettings settings)
        => ApplyFontStyle(settings.FontStyle);

    private void ApplyFontStyle(string fontStyle)
    {
        Application.Current.Resources["AppFontFamily"] =
            fontStyle == "system" ? new FontFamily("Segoe UI") : _serifFontFamily;
    }

    private FontFamily ResolveSerifFontFamily()
    {
        FontFamily? family = Fonts.GetFontFamilies(new Uri(FontCollectionUri, UriKind.Absolute))
            .FirstOrDefault(candidate =>
                candidate.FamilyNames.Values.Contains(SerifFontFamilyName, StringComparer.OrdinalIgnoreCase));
        if (family is null)
        {
            _logger.Error($"Font {SerifFontFamilyName} tidak ditemukan di {FontCollectionUri}");
            return new FontFamily("Segoe UI");
        }

        Typeface typeface = new(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        if (!typeface.TryGetGlyphTypeface(out GlyphTypeface glyphTypeface) ||
            !glyphTypeface.FamilyNames.Values.Contains(SerifFontFamilyName, StringComparer.OrdinalIgnoreCase))
        {
            _logger.Error($"Font {SerifFontFamilyName} gagal di-resolve dari {FontCollectionUri}");
            return new FontFamily("Segoe UI");
        }

        return family;
    }

    public void LogStartupVerification(DependencyObject pillRoot)
    {
        if (_startupVerificationLogged)
        {
            return;
        }

        _startupVerificationLogged = true;
        FontFamily requestedFamily = (FontFamily)Application.Current.Resources["AppFontFamily"];
        Typeface requestedTypeface = new(
            requestedFamily,
            FontStyles.Normal,
            FontWeights.Normal,
            FontStretches.Normal);
        bool glyphCreated = requestedTypeface.TryGetGlyphTypeface(out GlyphTypeface glyphTypeface);

        TextBlock? sample = FindTextBlocks(pillRoot)
            .FirstOrDefault(textBlock =>
                textBlock.IsVisible &&
                !string.IsNullOrWhiteSpace(textBlock.Text) &&
                string.Equals(textBlock.FontFamily.Source, requestedFamily.Source, StringComparison.OrdinalIgnoreCase));
        GlyphTypeface? sampleGlyphTypeface = null;
        bool sampleGlyphCreated = false;
        if (sample is not null)
        {
            Typeface sampleTypeface = new(sample.FontFamily, sample.FontStyle, sample.FontWeight, sample.FontStretch);
            sampleGlyphCreated = sampleTypeface.TryGetGlyphTypeface(out GlyphTypeface resolvedSample);
            if (sampleGlyphCreated)
            {
                sampleGlyphTypeface = resolvedSample;
            }
        }

        _logger.Info(
            $"Font verification | resourceUri={FontCollectionUri} | familySource={requestedFamily.Source} | requestedFamily={GetRequestedFamilyName(requestedFamily)} | glyphTypefaceCreated={glyphCreated} | fontUri={GetFontUri(glyphCreated, glyphTypeface)} | FamilyNames={FormatNames(glyphCreated ? glyphTypeface.FamilyNames : null)} | Win32FamilyNames={FormatNames(glyphCreated ? glyphTypeface.Win32FamilyNames : null)} | sampleFontFamily={sample?.FontFamily.Source ?? "<none>"} | sampleGlyphTypefaceCreated={sampleGlyphCreated} | sampleFontUri={GetFontUri(sampleGlyphCreated, sampleGlyphTypeface)} | sampleFamilyNames={FormatNames(sampleGlyphTypeface?.FamilyNames)} | sampleWin32FamilyNames={FormatNames(sampleGlyphTypeface?.Win32FamilyNames)}");
    }

    private static IEnumerable<TextBlock> FindTextBlocks(DependencyObject root)
    {
        if (root is not Visual && root is not Visual3D)
        {
            yield break;
        }

        if (root is TextBlock textBlock)
        {
            yield return textBlock;
        }

        int childCount = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < childCount; i++)
        {
            foreach (TextBlock child in FindTextBlocks(VisualTreeHelper.GetChild(root, i)))
            {
                yield return child;
            }
        }
    }

    private static string GetRequestedFamilyName(FontFamily fontFamily)
    {
        int markerIndex = fontFamily.Source.LastIndexOf('#');
        return markerIndex >= 0 ? fontFamily.Source[(markerIndex + 1)..] : fontFamily.Source;
    }

    private static string GetFontUri(bool created, GlyphTypeface? glyphTypeface)
        => created && glyphTypeface is not null ? glyphTypeface.FontUri.ToString() : "<unavailable>";

    private static string FormatNames(IDictionary<System.Globalization.CultureInfo, string>? names)
        => names is null
            ? "<unavailable>"
            : string.Join(";", names.Select(pair => $"{pair.Key.Name}:{pair.Value}"));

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
