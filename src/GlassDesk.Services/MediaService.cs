using System.IO;
using GlassDesk.Core.Models;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace GlassDesk.Services;

/// <summary>
/// Event-driven + resilient wrapper over Windows 11 GSMTC supporting Spotify, Chrome, Edge, and background browser tabs.
/// </summary>
public sealed class MediaService : IDisposable
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _currentSession;
    private readonly System.Timers.Timer _reconcileTimer;
    private readonly SemaphoreSlim _updateLock = new(1, 1);

    private string _lastTrackKey = string.Empty;
    private byte[]? _cachedThumbnail;
    private TimeSpan _basePosition;
    private TimeSpan _duration;
    private DateTimeOffset _lastTimelineUpdate;
    private bool _isPlaying;
    private string _sourceApp = string.Empty;
    private string _title = string.Empty;
    private string _artist = string.Empty;

    public event Action<MediaSessionSnapshot>? MediaChanged;

    public MediaService()
    {
        // Periodic lightweight reconciliation ensures browser tabs that start/change late stay synced.
        _reconcileTimer = new System.Timers.Timer(1500);
        _reconcileTimer.Elapsed += (_, _) => ReconcileSession();
        _reconcileTimer.AutoReset = true;
    }

    public async Task InitializeAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.CurrentSessionChanged += OnSessionsUpdated;
            _manager.SessionsChanged += OnSessionsUpdated;
            AttachSession(SelectBestSession());
            await RefreshSessionAsync();
            _reconcileTimer.Start();
        }
        catch
        {
            EmitEmpty();
        }
    }

    public MediaSessionSnapshot GetCurrentSnapshot()
    {
        if (_currentSession is null || string.IsNullOrWhiteSpace(_title))
        {
            return new MediaSessionSnapshot(false, string.Empty, string.Empty, string.Empty, false, TimeSpan.Zero, TimeSpan.Zero, null, string.Empty);
        }

        return new MediaSessionSnapshot(
            HasSession: true,
            SourceApp: _sourceApp,
            Title: _title,
            Artist: _artist,
            IsPlaying: _isPlaying,
            Position: ComputeInterpolatedPosition(),
            Duration: _duration,
            ThumbnailBytes: _cachedThumbnail,
            TrackKey: _lastTrackKey);
    }

    public async Task TogglePlayPauseAsync()
    {
        var session = _currentSession ?? SelectBestSession();
        if (session is not null)
        {
            try { await session.TryTogglePlayPauseAsync(); } catch { }
        }
    }

    public async Task NextAsync()
    {
        var session = _currentSession ?? SelectBestSession();
        if (session is not null)
        {
            try { await session.TrySkipNextAsync(); } catch { }
        }
    }

    public async Task PreviousAsync()
    {
        var session = _currentSession ?? SelectBestSession();
        if (session is not null)
        {
            try { await session.TrySkipPreviousAsync(); } catch { }
        }
    }

    public async Task SeekAsync(TimeSpan position)
    {
        var session = _currentSession ?? SelectBestSession();
        if (session is not null)
        {
            try { await session.TryChangePlaybackPositionAsync(position.Ticks); } catch { }
        }
    }

    private GlobalSystemMediaTransportControlsSession? SelectBestSession()
    {
        if (_manager is null)
        {
            return null;
        }

        try
        {
            var sessions = _manager.GetSessions();
            GlobalSystemMediaTransportControlsSession? playingSession = null;
            GlobalSystemMediaTransportControlsSession? pausedWithContent = null;

            foreach (var s in sessions)
            {
                var status = s.GetPlaybackInfo()?.PlaybackStatus;
                if (status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                {
                    playingSession = s;
                    break;
                }

                pausedWithContent ??= s;
            }

            if (playingSession is not null)
            {
                return playingSession;
            }

            return _manager.GetCurrentSession() ?? pausedWithContent;
        }
        catch
        {
            return _manager.GetCurrentSession();
        }
    }

    private void ReconcileSession()
    {
        var best = SelectBestSession();
        if (best is null && _currentSession is null)
        {
            return;
        }

        bool bestPlaying = best?.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        bool sessionSwitched = best is not null &&
                               (_currentSession is null ||
                                !string.Equals(best.SourceAppUserModelId, _currentSession.SourceAppUserModelId, StringComparison.OrdinalIgnoreCase) ||
                                (bestPlaying && !_isPlaying));

        if (sessionSwitched || best is null)
        {
            AttachSession(best);
            _ = RefreshSessionAsync();
        }
        else if (_cachedThumbnail is null || string.IsNullOrWhiteSpace(_title) || bestPlaying != _isPlaying)
        {
            // Browser sessions often populate Title/Thumbnail slightly after playback starts.
            _ = RefreshSessionAsync();
        }
    }

    private TimeSpan ComputeInterpolatedPosition()
    {
        if (!_isPlaying || _lastTimelineUpdate == default)
        {
            return ClampPosition(_basePosition);
        }

        var elapsed = DateTimeOffset.UtcNow - _lastTimelineUpdate;
        return ClampPosition(_basePosition + (elapsed > TimeSpan.Zero ? elapsed : TimeSpan.Zero));
    }

    private TimeSpan ClampPosition(TimeSpan pos)
    {
        if (pos < TimeSpan.Zero) return TimeSpan.Zero;
        if (_duration > TimeSpan.Zero && pos > _duration) return _duration;
        return pos;
    }

    private void OnSessionsUpdated(GlobalSystemMediaTransportControlsSessionManager sender, object args)
    {
        AttachSession(SelectBestSession());
        _ = RefreshSessionAsync();
    }

    private void AttachSession(GlobalSystemMediaTransportControlsSession? session)
    {
        if (_currentSession is not null)
        {
            _currentSession.MediaPropertiesChanged -= OnSessionChanged;
            _currentSession.PlaybackInfoChanged -= OnSessionChanged;
            _currentSession.TimelinePropertiesChanged -= OnSessionChanged;
        }

        _currentSession = session;
        if (_currentSession is not null)
        {
            _currentSession.MediaPropertiesChanged += OnSessionChanged;
            _currentSession.PlaybackInfoChanged += OnSessionChanged;
            _currentSession.TimelinePropertiesChanged += OnSessionChanged;
        }
    }

    private void OnSessionChanged(GlobalSystemMediaTransportControlsSession sender, object args)
    {
        _ = RefreshSessionAsync();
    }

    private async Task RefreshSessionAsync()
    {
        await _updateLock.WaitAsync();
        try
        {
            var session = _currentSession;
            if (session is null)
            {
                _lastTrackKey = string.Empty;
                _cachedThumbnail = null;
                _title = string.Empty;
                _artist = string.Empty;
                EmitEmpty();
                return;
            }

            var props = await session.TryGetMediaPropertiesAsync();
            var playback = session.GetPlaybackInfo();
            var timeline = session.GetTimelineProperties();

            string newApp = FormatSourceApp(session.SourceAppUserModelId);
            string newTitle = props?.Title ?? string.Empty;
            string newArtist = props?.Artist ?? string.Empty;
            bool newPlaying = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            TimeSpan newDuration = timeline.EndTime > timeline.StartTime ? timeline.EndTime - timeline.StartTime : TimeSpan.Zero;
            TimeSpan newBasePos = timeline.Position - timeline.StartTime;
            DateTimeOffset newTimelineUpdate = timeline.LastUpdatedTime != default ? timeline.LastUpdatedTime : DateTimeOffset.UtcNow;

            string trackKey = $"{newApp}|{newArtist.Trim()}|{newTitle.Trim()}";
            bool trackChanged = !string.Equals(trackKey, _lastTrackKey, StringComparison.Ordinal);

            if (trackChanged)
            {
                _lastTrackKey = trackKey;
                _cachedThumbnail = await ReadThumbnailAsync(props?.Thumbnail);
            }
            else if (_cachedThumbnail is null && props?.Thumbnail is not null)
            {
                // Browsers often deliver thumbnail in a delayed second MediaPropertiesChanged event.
                _cachedThumbnail = await ReadThumbnailAsync(props.Thumbnail);
            }

            _sourceApp = newApp;
            _title = newTitle;
            _artist = newArtist;
            _isPlaying = newPlaying;
            _duration = newDuration;
            _basePosition = newBasePos;
            _lastTimelineUpdate = newTimelineUpdate;

            MediaChanged?.Invoke(GetCurrentSnapshot());
        }
        catch
        {
            // Session can close mid-query.
        }
        finally
        {
            _updateLock.Release();
        }
    }

    private static async Task<byte[]?> ReadThumbnailAsync(IRandomAccessStreamReference? thumbRef)
    {
        if (thumbRef is null)
        {
            return null;
        }

        try
        {
            using var winrtStream = await thumbRef.OpenReadAsync();
            using var netStream = winrtStream.AsStreamForRead();
            using var ms = new MemoryStream();
            await netStream.CopyToAsync(ms);
            if (ms.Length == 0 || ms.Length > 4 * 1024 * 1024)
            {
                return null;
            }
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
    }

    private static string FormatSourceApp(string? appId)
    {
        if (string.IsNullOrWhiteSpace(appId))
        {
            return "MEDIA";
        }

        if (appId.Contains("Spotify", StringComparison.OrdinalIgnoreCase)) return "SPOTIFY";
        if (appId.Contains("Chrome", StringComparison.OrdinalIgnoreCase)) return "CHROME";
        if (appId.Contains("Edge", StringComparison.OrdinalIgnoreCase)) return "EDGE";
        if (appId.Contains("CocCoc", StringComparison.OrdinalIgnoreCase)) return "CỐC CỐC";
        if (appId.Contains("Brave", StringComparison.OrdinalIgnoreCase)) return "BRAVE";
        if (appId.Contains("Firefox", StringComparison.OrdinalIgnoreCase)) return "FIREFOX";
        if (appId.Contains("Zing", StringComparison.OrdinalIgnoreCase)) return "ZING MP3";

        var clean = appId.Split('!').FirstOrDefault() ?? appId;
        int dot = clean.LastIndexOf('.');
        if (dot >= 0 && dot < clean.Length - 1)
        {
            clean = clean[(dot + 1)..];
        }

        return clean.Replace(".exe", "", StringComparison.OrdinalIgnoreCase).ToUpperInvariant();
    }

    private void EmitEmpty()
    {
        MediaChanged?.Invoke(new MediaSessionSnapshot(false, string.Empty, string.Empty, string.Empty, false, TimeSpan.Zero, TimeSpan.Zero, null, string.Empty));
    }

    public void Dispose()
    {
        _reconcileTimer.Stop();
        _reconcileTimer.Dispose();
        if (_manager is not null)
        {
            _manager.CurrentSessionChanged -= OnSessionsUpdated;
            _manager.SessionsChanged -= OnSessionsUpdated;
        }

        AttachSession(null);
        _updateLock.Dispose();
    }
}
