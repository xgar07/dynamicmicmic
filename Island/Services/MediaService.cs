using System.IO;
using System.Windows.Media.Imaging;
using Island.Models;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Island.Services;

/// <summary>
/// Membaca dan mengontrol media Windows lewat GlobalSystemMediaTransportControlsSessionManager (berbasis event).
/// </summary>
public sealed class MediaService : IDisposable
{
    private readonly LoggerService _logger;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    private GlobalSystemMediaTransportControlsSessionManager? _sessionManager;
    private GlobalSystemMediaTransportControlsSession? _currentSession;
    private string _lastTrackKey = string.Empty;
    private bool _hasInitializedTrack;
    private bool _disposed;

    public MediaService(LoggerService logger)
    {
        _logger = logger;
    }

    public event EventHandler<MediaInfo>? MediaChanged;
    public event EventHandler<MediaInfo>? TrackChanged;

    public MediaInfo CurrentMedia { get; private set; } = MediaInfo.Empty;

    public async Task InitializeAsync()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _sessionManager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (_disposed)
            {
                return;
            }

            _sessionManager.CurrentSessionChanged += OnCurrentSessionChanged;
            AttachSession(_sessionManager.GetCurrentSession());
            await RefreshCurrentMediaAsync(allowTrackPopup: false);
            _hasInitializedTrack = true;
        }
        catch (Exception ex)
        {
            _logger.Error("MediaService gagal diinisialisasi, fitur musik dinonaktifkan", ex);
        }
    }

    public async Task PreviousAsync()
    {
        try
        {
            if (_currentSession is not null)
            {
                await _currentSession.TrySkipPreviousAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.Warn($"Gagal skip previous: {ex.Message}");
        }
    }

    public async Task TogglePlayPauseAsync()
    {
        try
        {
            if (_currentSession is not null)
            {
                await _currentSession.TryTogglePlayPauseAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.Warn($"Gagal toggle play/pause: {ex.Message}");
        }
    }

    public async Task NextAsync()
    {
        try
        {
            if (_currentSession is not null)
            {
                await _currentSession.TrySkipNextAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.Warn($"Gagal skip next: {ex.Message}");
        }
    }

    public async Task SeekAsync(TimeSpan position)
    {
        try
        {
            if (_currentSession is not null)
            {
                await _currentSession.TryChangePlaybackPositionAsync(position.Ticks);
            }
        }
        catch (Exception ex)
        {
            _logger.Warn($"Gagal seek media: {ex.Message}");
        }
    }

    /// <summary>
    /// Memuat thumbnail terkompresi sesuai ukuran target lalu di-Freeze agar hemat memori.
    /// </summary>
    public async Task<BitmapImage?> LoadThumbnailAsync(IRandomAccessStreamReference? thumbnailRef, int decodePixelWidth = 96)
    {
        if (_disposed || thumbnailRef is null)
        {
            return null;
        }

        try
        {
            using IRandomAccessStreamWithContentType winRtStream = await thumbnailRef.OpenReadAsync();
            using Stream sourceStream = winRtStream.AsStreamForRead();
            using var memoryStream = new MemoryStream();
            await sourceStream.CopyToAsync(memoryStream);
            memoryStream.Position = 0;

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = decodePixelWidth;
            bitmap.StreamSource = memoryStream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex)
        {
            _logger.Warn($"Gagal memuat thumbnail album: {ex.Message}");
            return null;
        }
    }

    private void OnCurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args)
    {
        if (_disposed)
        {
            return;
        }

        AttachSession(sender.GetCurrentSession());
        _ = RefreshCurrentMediaAsync(allowTrackPopup: true);
    }

    private void AttachSession(GlobalSystemMediaTransportControlsSession? session)
    {
        if (_currentSession is not null)
        {
            _currentSession.MediaPropertiesChanged -= OnMediaPropertiesChanged;
            _currentSession.PlaybackInfoChanged -= OnPlaybackInfoChanged;
            _currentSession.TimelinePropertiesChanged -= OnTimelinePropertiesChanged;
        }

        _currentSession = session;

        if (_currentSession is not null)
        {
            _currentSession.MediaPropertiesChanged += OnMediaPropertiesChanged;
            _currentSession.PlaybackInfoChanged += OnPlaybackInfoChanged;
            _currentSession.TimelinePropertiesChanged += OnTimelinePropertiesChanged;
        }
    }

    private void OnMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args)
    {
        if (!_disposed)
        {
            _ = RefreshCurrentMediaAsync(allowTrackPopup: true);
        }
    }

    private void OnPlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args)
    {
        if (!_disposed)
        {
            _ = RefreshCurrentMediaAsync(allowTrackPopup: false);
        }
    }

    private void OnTimelinePropertiesChanged(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args)
    {
        if (!_disposed)
        {
            _ = RefreshCurrentMediaAsync(allowTrackPopup: false);
        }
    }

    private async Task RefreshCurrentMediaAsync(bool allowTrackPopup)
    {
        if (_disposed)
        {
            return;
        }

        await _refreshLock.WaitAsync();
        try
        {
            if (_disposed)
            {
                return;
            }

            GlobalSystemMediaTransportControlsSession? session = _currentSession;
            if (session is null)
            {
                CurrentMedia = MediaInfo.Empty;
                _lastTrackKey = string.Empty;
                MediaChanged?.Invoke(this, CurrentMedia);
                return;
            }

            GlobalSystemMediaTransportControlsSessionMediaProperties? props = null;
            try
            {
                props = await session.TryGetMediaPropertiesAsync();
            }
            catch (Exception ex)
            {
                _logger.Warn($"Gagal membaca properti media: {ex.Message}");
            }

            GlobalSystemMediaTransportControlsSessionPlaybackInfo playback = session.GetPlaybackInfo();
            GlobalSystemMediaTransportControlsSessionTimelineProperties timeline = session.GetTimelineProperties();

            string title = props?.Title?.Trim() ?? string.Empty;
            string artist = props?.Artist?.Trim() ?? string.Empty;
            bool isPlaying = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            // Jika sesi ada tapi belum ada metadata judul & statusnya Closed/Opened kosong, anggap tidak ada media
            bool hasMedia = !string.IsNullOrWhiteSpace(title) ||
                            playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing ||
                            playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused;

            if (!hasMedia)
            {
                CurrentMedia = MediaInfo.Empty;
                _lastTrackKey = string.Empty;
                MediaChanged?.Invoke(this, CurrentMedia);
                return;
            }

            TimeSpan duration = timeline.EndTime > timeline.StartTime
                ? timeline.EndTime - timeline.StartTime
                : TimeSpan.Zero;
            TimeSpan position = timeline.Position >= timeline.StartTime
                ? timeline.Position - timeline.StartTime
                : TimeSpan.Zero;
            if (duration > TimeSpan.Zero && position > duration)
            {
                position = duration;
            }

            var info = new MediaInfo
            {
                HasMedia = true,
                Title = title,
                Artist = artist,
                IsPlaying = isPlaying,
                CanPrevious = playback.Controls.IsPreviousEnabled,
                CanNext = playback.Controls.IsNextEnabled,
                CanTogglePlayPause = playback.Controls.IsPlayEnabled || playback.Controls.IsPauseEnabled || playback.Controls.IsPlayPauseToggleEnabled || isPlaying,
                CanSeek = playback.Controls.IsPlaybackPositionEnabled,
                Position = position,
                Duration = duration,
                LastUpdatedTime = timeline.LastUpdatedTime,
                ThumbnailRef = props?.Thumbnail
            };

            string trackKey = $"{info.Title}|{info.Artist}";
            bool isNewTrack = !string.IsNullOrWhiteSpace(info.Title) &&
                              !string.Equals(trackKey, _lastTrackKey, StringComparison.Ordinal);

            CurrentMedia = info;
            MediaChanged?.Invoke(this, info);

            if (isNewTrack)
            {
                _lastTrackKey = trackKey;
                // Hanya tampilkan pop-up otomatis setelah inisialisasi awal atau saat lagu aktif diputar
                if (_hasInitializedTrack && allowTrackPopup)
                {
                    TrackChanged?.Invoke(this, info);
                }
            }

            _hasInitializedTrack = true;
        }
        catch (Exception ex)
        {
            _logger.Warn($"Gagal memperbarui sesi media: {ex.Message}");
            CurrentMedia = MediaInfo.Empty;
            MediaChanged?.Invoke(this, CurrentMedia);
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        AttachSession(null);

        if (_sessionManager is not null)
        {
            _sessionManager.CurrentSessionChanged -= OnCurrentSessionChanged;
            _sessionManager = null;
        }

        _refreshLock.Dispose();
    }
}
