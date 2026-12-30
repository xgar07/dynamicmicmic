using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Island.Helpers;
using Island.Models;

namespace Island.Services;

/// <summary>
/// Mengambil lirik secara berurutan sesuai prioritas provider (4s/provider, 12s total) + cache negatif & disk.
/// </summary>
public sealed class LyricsService : IDisposable
{
    private const int MaxDiskCacheFiles = 50;
    private static readonly TimeSpan PerProviderTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan TotalTimeout = TimeSpan.FromSeconds(12);

    private static readonly HttpClient Http = new()
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    private readonly SettingsService _settingsService;
    private readonly LoggerService _logger;
    private readonly string _cacheDirectory;
    private readonly Dictionary<string, ILyricsProvider> _providers;

    private string _lastTrackKey = string.Empty;
    private LyricsResult _lastResult = LyricsResult.Empty;
    private bool _disposed;

    static LyricsService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("Island/1.0 (https://github.com/xgar07/dynamicmicmic)");
    }

    public LyricsService(SettingsService settingsService, LoggerService logger)
    {
        _settingsService = settingsService;
        _logger = logger;

        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        _cacheDirectory = Path.Combine(appData, "Island", "lyrics");

        var list = new ILyricsProvider[]
        {
            new LrcLibProvider(Http, _logger),
            new LyricsPlusProvider(Http),
            new LrcApiProvider(Http)
        };
        _providers = list.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
    }

    public async Task<LyricsResult> GetLyricsAsync(
        string rawTitle,
        string rawArtist,
        TimeSpan duration,
        CancellationToken ct = default)
    {
        if (_disposed || string.IsNullOrWhiteSpace(rawTitle))
        {
            return LyricsResult.Empty;
        }

        string cleanTitle = LyricsHelper.CleanTrackTitle(rawTitle);
        string cleanArtist = LyricsHelper.CleanArtistName(rawArtist);
        int durationSec = duration > TimeSpan.Zero ? (int)Math.Round(duration.TotalSeconds) : 0;
        string trackKey = $"{cleanTitle.ToLowerInvariant()}|{cleanArtist.ToLowerInvariant()}|{durationSec}";

        // Cache memori (termasuk cache negatif bila semua sumber gagal pada lagu ini)
        if (string.Equals(trackKey, _lastTrackKey, StringComparison.Ordinal))
        {
            return _lastResult;
        }

        if (TryLoadFromDiskCache(trackKey, out LyricsResult cached))
        {
            _lastTrackKey = trackKey;
            _lastResult = cached;
            LogLyricsSummary(cleanTitle, cleanArtist, durationSec, $"DISK_CACHE ({cached.SourceName})", cached);
            return cached;
        }

        using var totalCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        totalCts.CancelAfter(TotalTimeout);

        foreach (LyricsSourceSetting sourceCfg in _settingsService.Current.LyricsSources)
        {
            if (totalCts.IsCancellationRequested)
            {
                break;
            }

            if (!sourceCfg.Enabled || !_providers.TryGetValue(sourceCfg.Name, out ILyricsProvider? provider))
            {
                continue;
            }

            try
            {
                using var providerCts = CancellationTokenSource.CreateLinkedTokenSource(totalCts.Token);
                providerCts.CancelAfter(PerProviderTimeout);

                IReadOnlyList<LyricLine>? lines = await provider.SearchAsync(cleanTitle, cleanArtist, duration, providerCts.Token);
                if (lines is { Count: > 0 })
                {
                    var result = new LyricsResult(lines, provider.Name);
                    _lastTrackKey = trackKey;
                    _lastResult = result;
                    SaveToDiskCache(trackKey, result);
                    LogLyricsSummary(cleanTitle, cleanArtist, durationSec, provider.Name, result);
                    return result;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return LyricsResult.Empty;
            }
            catch (OperationCanceledException)
            {
                _logger.Warn($"Provider lirik '{provider.Name}' timeout untuk '{cleanTitle}' - '{cleanArtist}'");
            }
            catch (Exception ex)
            {
                _logger.Warn($"Provider lirik '{provider.Name}' gagal: {ex.Message}");
            }
        }

        if (!ct.IsCancellationRequested)
        {
            // Cache negatif di memori agar tidak mengulang query sampai lagu berganti
            _lastTrackKey = trackKey;
            _lastResult = LyricsResult.Empty;
            _logger.Info($"Lirik tidak ditemukan di semua sumber aktif untuk '{cleanTitle}' - '{cleanArtist}' ({durationSec}s)");
        }

        return LyricsResult.Empty;
    }

    private void LogLyricsSummary(string title, string artist, int durationSec, string sourceStatus, LyricsResult result)
    {
        string firstTime = result.HasSyncedLyrics
            ? result.Lines[0].Time.ToString(@"mm\:ss\.ff", CultureInfo.InvariantCulture)
            : "-";
        _logger.Info($"Lirik [{sourceStatus}] '{title}' - '{artist}' ({durationSec}s): {result.Lines.Count} baris, baris pertama @ {firstTime}");
    }

    private string GetCacheFilePath(string trackKey)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(trackKey));
        string hex = Convert.ToHexString(hash)[..16].ToLowerInvariant();
        return Path.Combine(_cacheDirectory, $"{hex}.lrc");
    }

    private bool TryLoadFromDiskCache(string trackKey, out LyricsResult result)
    {
        result = LyricsResult.Empty;
        try
        {
            string path = GetCacheFilePath(trackKey);
            if (!File.Exists(path))
            {
                return false;
            }

            string content = File.ReadAllText(path);
            string sourceName = "Cache";
            using (var reader = new StringReader(content))
            {
                string? firstLine = reader.ReadLine();
                if (firstLine is not null && firstLine.StartsWith("# Source:", StringComparison.OrdinalIgnoreCase))
                {
                    string parsedSource = firstLine["# Source:".Length..].Trim();
                    if (!string.IsNullOrEmpty(parsedSource))
                    {
                        sourceName = parsedSource;
                    }
                }
            }

            IReadOnlyList<LyricLine> lines = LyricsHelper.ParseLrc(content);
            if (lines.Count > 0)
            {
                result = new LyricsResult(lines, sourceName);
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
                return true;
            }
        }
        catch
        {
            // Abaikan error baca cache disk
        }

        return false;
    }

    private void SaveToDiskCache(string trackKey, LyricsResult result)
    {
        try
        {
            Directory.CreateDirectory(_cacheDirectory);
            string path = GetCacheFilePath(trackKey);
            string serialized = LyricsHelper.SerializeLrc(result.Lines, result.SourceName);
            File.WriteAllText(path, serialized);
            TrimDiskCache();
        }
        catch (Exception ex)
        {
            _logger.Warn($"Gagal menyimpan cache lirik: {ex.Message}");
        }
    }

    private void TrimDiskCache()
    {
        try
        {
            var files = new DirectoryInfo(_cacheDirectory).GetFiles("*.lrc");
            if (files.Length <= MaxDiskCacheFiles)
            {
                return;
            }

            Array.Sort(files, (a, b) => a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc));
            int toDelete = files.Length - MaxDiskCacheFiles;
            for (int i = 0; i < toDelete; i++)
            {
                files[i].Delete();
            }
        }
        catch
        {
            // Abaikan error trim cache
        }
    }

    public void Dispose()
    {
        _disposed = true;
    }
}
