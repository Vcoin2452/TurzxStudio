using System.Security.Cryptography;
using TurzxStudio.Models;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace TurzxStudio.Services;

public sealed class MediaSessionService
{
    private readonly object _sync = new();
    private GlobalSystemMediaTransportControlsSessionManager? _manager;

    private string _lastTrackKey = string.Empty;
    private byte[]? _cachedThumbBytes;
    private string _cachedThumbHash = string.Empty;

    // Real-time timeline interpolation state (fixes 5s lag on Spotify & frozen clock on YouTube/Chrome)
    private MediaSnapshot _latestBase = new();
    private TimeSpan _lastRawPosition = TimeSpan.Zero;
    private DateTimeOffset _lastRawUpdatedTime = DateTimeOffset.MinValue;
    private TimeSpan _anchorPosition = TimeSpan.Zero;
    private DateTimeOffset _anchorUtc = DateTimeOffset.UtcNow;
    private double _playbackRate = 1.0;
    private bool _wasPlaying;

    public async Task<MediaSnapshot> PollAsync()
    {
        var snap = new MediaSnapshot();

        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (_manager == null)
            {
                lock (_sync) _latestBase = snap;
                return snap;
            }

            // Prefer currently playing session, otherwise current default session
            var session = _manager.GetSessions()
                              .FirstOrDefault(s => s.GetPlaybackInfo()?.PlaybackStatus ==
                                                   GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                          ?? _manager.GetCurrentSession();

            if (session == null)
            {
                lock (_sync)
                {
                    _latestBase = snap;
                    _wasPlaying = false;
                }
                return snap;
            }

            var props = await session.TryGetMediaPropertiesAsync();
            if (props == null)
            {
                lock (_sync) _latestBase = snap;
                return snap;
            }

            var playback = session.GetPlaybackInfo();
            var timeline = session.GetTimelineProperties();

            snap.HasSession = !string.IsNullOrWhiteSpace(props.Title) || !string.IsNullOrWhiteSpace(props.Artist);
            snap.IsPlaying = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            snap.Title = props.Title ?? string.Empty;
            snap.Artist = props.Artist ?? string.Empty;
            snap.Album = props.AlbumTitle ?? string.Empty;
            snap.AppName = FormatAppName(session.SourceAppUserModelId);

            double rate = playback?.PlaybackRate is > 0.1 and <= 4.0 ? playback.PlaybackRate.Value : 1.0;
            TimeSpan rawPos = timeline?.Position ?? TimeSpan.Zero;
            TimeSpan rawDur = timeline?.EndTime ?? TimeSpan.Zero;
            DateTimeOffset rawUpdated = timeline?.LastUpdatedTime ?? DateTimeOffset.MinValue;
            if (rawPos < TimeSpan.Zero) rawPos = TimeSpan.Zero;
            if (rawDur < TimeSpan.Zero) rawDur = TimeSpan.Zero;

            string trackKey = $"{snap.Title}|{snap.Artist}|{snap.Album}|{snap.AppName}";
            bool trackChanged = !string.Equals(trackKey, _lastTrackKey, StringComparison.Ordinal);

            if (trackChanged)
            {
                _lastTrackKey = trackKey;
                _cachedThumbBytes = await ReadThumbnailAsync(props.Thumbnail);
                _cachedThumbHash = _cachedThumbBytes is { Length: > 0 }
                    ? Convert.ToHexString(SHA256.HashData(_cachedThumbBytes))[..16]
                    : string.Empty;
            }

            snap.ThumbnailBytes = _cachedThumbBytes;
            snap.ThumbnailHash = _cachedThumbHash;
            snap.Duration = rawDur;

            var nowUtc = DateTimeOffset.UtcNow;

            lock (_sync)
            {
                _playbackRate = rate;

                // Did SMTC give us a brand-new timeline measurement?
                bool timelineUpdated = rawPos != _lastRawPosition
                                       || (rawUpdated != DateTimeOffset.MinValue && rawUpdated != _lastRawUpdatedTime);

                if (trackChanged)
                {
                    _lastRawPosition = rawPos;
                    _lastRawUpdatedTime = rawUpdated;

                    // Compute starting position immediately on track switch
                    TimeSpan startPos = rawPos;
                    if (snap.IsPlaying && rawUpdated != DateTimeOffset.MinValue)
                    {
                        var age = nowUtc - rawUpdated;
                        // Only extrapolate from rawUpdated if it's fresh (e.g. < 15 min) and not stale from previous song
                        if (age > TimeSpan.Zero && age < TimeSpan.FromMinutes(15) && (rawDur == TimeSpan.Zero || rawPos + age <= rawDur + TimeSpan.FromSeconds(5)))
                        {
                            startPos = rawPos + TimeSpan.FromSeconds(age.TotalSeconds * rate);
                        }
                    }

                    _anchorPosition = ClampPosition(startPos, rawDur);
                    _anchorUtc = nowUtc;
                }
                else if (timelineUpdated)
                {
                    _lastRawPosition = rawPos;
                    _lastRawUpdatedTime = rawUpdated;

                    TimeSpan syncedPos = rawPos;
                    if (snap.IsPlaying && rawUpdated != DateTimeOffset.MinValue)
                    {
                        var age = nowUtc - rawUpdated;
                        if (age > TimeSpan.Zero && age < TimeSpan.FromHours(6))
                        {
                            syncedPos = rawPos + TimeSpan.FromSeconds(age.TotalSeconds * rate);
                        }
                    }

                    _anchorPosition = ClampPosition(syncedPos, rawDur);
                    _anchorUtc = nowUtc;
                }
                else
                {
                    // Same raw timeline: handle play/pause transitions cleanly
                    if (_wasPlaying && !snap.IsPlaying)
                    {
                        // Just paused: freeze accumulated position
                        _anchorPosition = ComputeLivePositionLocked(nowUtc, rawDur, isPlaying: true);
                        _anchorUtc = nowUtc;
                    }
                    else if (!_wasPlaying && snap.IsPlaying)
                    {
                        // Just resumed: continue smoothly from frozen anchor
                        _anchorUtc = nowUtc;
                    }
                }

                _wasPlaying = snap.IsPlaying;
                snap.Position = ComputeLivePositionLocked(nowUtc, rawDur, snap.IsPlaying);
                _latestBase = snap;
            }
        }
        catch { }

        return GetInterpolatedSnapshot();
    }

    /// <summary>
    /// Returns a fresh snapshot with real-time interpolated Position (safe to call at 5-15 FPS between SMTC polls).
    /// </summary>
    public MediaSnapshot GetInterpolatedSnapshot()
    {
        lock (_sync)
        {
            var b = _latestBase;
            return new MediaSnapshot
            {
                HasSession = b.HasSession,
                IsPlaying = b.IsPlaying,
                Title = b.Title,
                Artist = b.Artist,
                Album = b.Album,
                AppName = b.AppName,
                ThumbnailBytes = b.ThumbnailBytes,
                ThumbnailHash = b.ThumbnailHash,
                Duration = b.Duration,
                Position = ComputeLivePositionLocked(DateTimeOffset.UtcNow, b.Duration, b.IsPlaying)
            };
        }
    }

    private TimeSpan ComputeLivePositionLocked(DateTimeOffset nowUtc, TimeSpan duration, bool isPlaying)
    {
        TimeSpan pos = _anchorPosition;
        if (isPlaying)
        {
            var elapsed = nowUtc - _anchorUtc;
            if (elapsed > TimeSpan.Zero)
                pos += TimeSpan.FromSeconds(elapsed.TotalSeconds * _playbackRate);
        }
        return ClampPosition(pos, duration);
    }

    private static TimeSpan ClampPosition(TimeSpan pos, TimeSpan duration)
    {
        if (pos < TimeSpan.Zero) return TimeSpan.Zero;
        if (duration > TimeSpan.Zero && pos > duration) return duration;
        return pos;
    }

    public async Task TogglePlayPauseAsync()
    {
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = _manager?.GetCurrentSession();
            if (session != null) await session.TryTogglePlayPauseAsync();
        }
        catch { }
    }

    public async Task NextTrackAsync()
    {
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = _manager?.GetCurrentSession();
            if (session != null) await session.TrySkipNextAsync();
        }
        catch { }
    }

    public async Task PreviousTrackAsync()
    {
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = _manager?.GetCurrentSession();
            if (session != null) await session.TrySkipPreviousAsync();
        }
        catch { }
    }

    private static async Task<byte[]?> ReadThumbnailAsync(IRandomAccessStreamReference? thumbRef)
    {
        if (thumbRef == null) return null;
        try
        {
            using var stream = await thumbRef.OpenReadAsync();
            if (stream == null || stream.Size == 0 || stream.Size > 8 * 1024 * 1024)
                return null;

            uint size = (uint)stream.Size;
            using var reader = new DataReader(stream.GetInputStreamAt(0));
            await reader.LoadAsync(size);
            byte[] bytes = new byte[size];
            reader.ReadBytes(bytes);
            return bytes;
        }
        catch
        {
            return null;
        }
    }

    private static string FormatAppName(string? appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return "Media";
        string lower = appId.ToLowerInvariant();
        if (lower.Contains("spotify")) return "Spotify";
        if (lower.Contains("chrome")) return "Chrome";
        if (lower.Contains("msedge") || lower.Contains("edge")) return "Edge";
        if (lower.Contains("firefox")) return "Firefox";
        if (lower.Contains("brave")) return "Brave";
        if (lower.Contains("opera")) return "Opera";
        if (lower.Contains("tidal")) return "TIDAL";
        if (lower.Contains("applemusic")) return "Apple Music";
        if (lower.Contains("vlc")) return "VLC";
        if (lower.Contains("foobar")) return "foobar2000";
        if (lower.Contains("zune") || lower.Contains("mediaplayer")) return "Media Player";

        string trimmed = appId.Split('!')[0];
        int dot = trimmed.LastIndexOf('.');
        if (dot >= 0 && dot < trimmed.Length - 1)
            trimmed = trimmed[(dot + 1)..];
        return trimmed.Replace(".exe", "", StringComparison.OrdinalIgnoreCase);
    }
}
