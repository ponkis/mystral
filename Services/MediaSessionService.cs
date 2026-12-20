using System.IO;
using System.Security.Cryptography;
using System.Windows.Media.Imaging;
using Mystral.Infrastructure.Audio;
using Mystral.Models;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Mystral.Services;

public sealed class MediaSessionService : IDisposable
{
    private const int MaxArtworkDecodePixelWidth = 1536;
    private const int MaxOnlineCoverArtCacheEntries = 64;
    private const int MaxCachedOnlineCoverArtBytes = 20 * 1024 * 1024;
    private static readonly TimeSpan OnlineCoverArtSettleDelay = TimeSpan.FromMilliseconds(600);

    private readonly AssetCacheService? _assetCache;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly object _sourceFilterSync = new();
    private readonly Dictionary<string, (string DisplayName, string TargetPath)> _resolvedAppInfo =
        new(StringComparer.OrdinalIgnoreCase);
    private MediaSourceSettings _sourceFilter = new();
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private string _coverArtCacheKey = string.Empty;
    private BitmapImage? _coverArtCache;
    private string _coverArtCacheFingerprint = string.Empty;
    private CancellationTokenSource? _delayedArtworkRefreshCts;
    private readonly object _onlineCoverArtSync = new();
    private readonly Dictionary<string, CoverArtResult> _onlineCoverArtCache = new(StringComparer.Ordinal);
    private readonly Queue<string> _onlineCoverArtCacheOrder = new();
    private string _onlineCoverArtPendingKey = string.Empty;
    private CancellationTokenSource? _onlineCoverArtCts;
    private bool _disposed;

    public MediaSessionService(AssetCacheService? assetCache = null)
    {
        _assetCache = assetCache;
        if (_assetCache is not null)
        {
            _assetCache.CacheCleared += AssetCache_CacheCleared;
        }
    }

    public void ClearOnlineCoverArtCache()
    {
        lock (_onlineCoverArtSync)
        {
            _onlineCoverArtCache.Clear();
            _onlineCoverArtCacheOrder.Clear();
            _onlineCoverArtPendingKey = string.Empty;
            _onlineCoverArtCts?.Cancel();
            _onlineCoverArtCts?.Dispose();
            _onlineCoverArtCts = null;
        }
    }

    /// <summary>
    /// Returns a previously cached online cover URL for the given snapshot, if any.
    /// </summary>
    public string? TryGetCachedOnlineCoverArtUrl(MediaSnapshot snapshot)
    {
        if (_assetCache is not { IsEnabled: true })
        {
            return null;
        }

        var lookup = AppleMusicMediaMetadata.NormalizeLyricsLookup(snapshot);
        var key = CreateOnlineCoverArtKey(lookup);
        if (key.Length == 0)
        {
            return null;
        }

        var entry = _assetCache.TryGetIndexJson<CachedOnlineCoverRef>(
            AssetCacheCategory.AlbumCovers,
            BuildOnlineCoverRefKey(key));
        return entry is not null && !string.IsNullOrWhiteSpace(entry.ImageUrl)
            ? entry.ImageUrl
            : null;
    }

    private void AssetCache_CacheCleared(object? sender, AssetCacheClearedEventArgs e)
    {
        if (e.Contains(AssetCacheCategory.AlbumCovers))
        {
            ClearOnlineCoverArtCache();
        }
    }

    public event EventHandler<MediaSnapshot>? SnapshotChanged;

    /// <summary>
    /// Looks up the now-playing track's cover online and returns both its encoded
    /// bytes and resolved HTTPS URL, or null when none is found.
    /// </summary>
    public Func<MediaSnapshot, CancellationToken, Task<OnlineCoverArtLookupResult?>>? OnlineCoverArtProvider { get; set; }

    /// <summary>
    /// When set, snapshots carry the online cover once it resolves; the media
    /// session thumbnail is used until then and whenever no online cover exists.
    /// </summary>
    public bool PreferOnlineCoverArt { get; set; }

    /// <summary>
    /// Updates which media apps Mystral is allowed to follow. Returns true when
    /// the filter actually changed.
    /// </summary>
    public bool SetSourceFilter(MediaSourceSettings? settings)
    {
        var normalized = new MediaSourceSettings
        {
            LockToSelectedApps = settings?.LockToSelectedApps == true,
            AllowedApps = MediaSourceSettings.NormalizeAllowedApps(settings?.AllowedApps)
        };

        lock (_sourceFilterSync)
        {
            if (_sourceFilter.Equals(normalized))
            {
                return false;
            }

            _sourceFilter = normalized;
            return true;
        }
    }

    public IReadOnlyList<ActiveMediaSessionInfo> GetActiveSessionInfos()
    {
        var manager = _manager;
        if (manager is null || _disposed)
        {
            return [];
        }

        IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions;
        try
        {
            sessions = manager.GetSessions();
        }
        catch
        {
            return [];
        }

        var results = new List<ActiveMediaSessionInfo>(sessions.Count);
        foreach (var session in sessions)
        {
            try
            {
                var aumid = (session.SourceAppUserModelId ?? string.Empty).Trim();
                if (aumid.Length == 0)
                {
                    continue;
                }

                var (displayName, targetPath) = GetAppInfo(aumid);
                if (string.IsNullOrWhiteSpace(displayName) && !string.IsNullOrWhiteSpace(targetPath))
                {
                    displayName = MediaAppDiscoveryService.ResolveExecutableDisplayName(targetPath);
                }

                var playback = ReadPlaybackKind(session);
                results.Add(new ActiveMediaSessionInfo(aumid, targetPath, displayName, playback));
            }
            catch
            {
            }
        }

        return results;
    }

    public async Task StartAsync()
    {
        _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        _manager.SessionsChanged += Manager_SessionsChanged;
        _manager.CurrentSessionChanged += Manager_CurrentSessionChanged;
        await RefreshAsync();
    }

    public Task TogglePlayPauseAsync() => RunPlaybackCommandAsync(session => session.TryTogglePlayPauseAsync());

    public Task NextAsync() => RunPlaybackCommandAsync(session => session.TrySkipNextAsync());

    public Task PreviousAsync() => RunPlaybackCommandAsync(session => session.TrySkipPreviousAsync());

    public Task StopAsync() => RunPlaybackCommandAsync(session => session.TryStopAsync());

    private async Task RunPlaybackCommandAsync(
        Func<GlobalSystemMediaTransportControlsSession, Windows.Foundation.IAsyncOperation<bool>> command)
    {
        if (_session is not { } session) return;

        try
        {
            await command(session);
        }
        catch (Exception ex)
        {
            // A provider can disappear or withdraw a command between snapshot and click.
            System.Diagnostics.Debug.WriteLine($"Playback command failed: {ex.Message}");
        }

        await RefreshAsync();
    }

    public async Task<bool> SeekAsync(TimeSpan position)
    {
        var session = _session;
        if (session is null)
        {
            return false;
        }

        var accepted = await session.TryChangePlaybackPositionAsync(position.Ticks);
        await RefreshAsync();
        return accepted;
    }

    private async void Manager_SessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args)
    {
        await RefreshAsync();
    }

    private async void Manager_CurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args)
    {
        await RefreshAsync();
    }

    private async void Session_MediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args)
    {
        if (!IsSameSession(_session, sender))
        {
            return;
        }

        InvalidateCoverArtCache();
        await RefreshAsync();
        ScheduleDelayedArtworkRefresh();
    }

    private async void Session_PlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args)
    {
        if (!IsSameSession(_session, sender))
        {
            return;
        }

        await RefreshAsync();
    }

    private async void Session_TimelinePropertiesChanged(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args)
    {
        if (!IsSameSession(_session, sender))
        {
            return;
        }

        await RefreshAsync();
    }

    private void AttachSession(GlobalSystemMediaTransportControlsSession? session)
    {
        if (IsSameSession(_session, session))
        {
            return;
        }

        if (_session is not null)
        {
            _session.MediaPropertiesChanged -= Session_MediaPropertiesChanged;
            _session.PlaybackInfoChanged -= Session_PlaybackInfoChanged;
            _session.TimelinePropertiesChanged -= Session_TimelinePropertiesChanged;
        }

        _session = session;
        InvalidateCoverArtCache();

        if (_session is not null)
        {
            _session.MediaPropertiesChanged += Session_MediaPropertiesChanged;
            _session.PlaybackInfoChanged += Session_PlaybackInfoChanged;
            _session.TimelinePropertiesChanged += Session_TimelinePropertiesChanged;
        }
    }

    public async Task RefreshAsync()
    {
        if (_disposed)
        {
            return;
        }

        await _refreshLock.WaitAsync();
        try
        {
            if (_manager is not null)
            {
                AttachSession(ResolveSession(_manager));
            }

            MediaSnapshot snapshot;
            if (_session is null)
            {
                snapshot = CreateEmptySnapshot();
            }
            else
            {
                try
                {
                    snapshot = await CreateSnapshotAsync(_session);
                }
                catch
                {
                    AttachSession(null);
                    snapshot = CreateEmptySnapshot();
                }
            }

            SnapshotChanged?.Invoke(this, snapshot);
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private GlobalSystemMediaTransportControlsSession? ResolveSession(
        GlobalSystemMediaTransportControlsSessionManager manager)
    {
        var filter = GetSourceFilterSnapshot();
        GlobalSystemMediaTransportControlsSession? currentSession;
        try
        {
            currentSession = manager.GetCurrentSession();
        }
        catch
        {
            currentSession = null;
        }

        if (!filter.LockToSelectedApps)
        {
            return currentSession;
        }

        IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions;
        try
        {
            sessions = manager.GetSessions();
        }
        catch
        {
            return null;
        }

        var candidates = new List<MediaSessionCandidate<GlobalSystemMediaTransportControlsSession>>(sessions.Count);
        foreach (var session in sessions)
        {
            try
            {
                var aumid = (session.SourceAppUserModelId ?? string.Empty).Trim();
                if (aumid.Length == 0)
                {
                    continue;
                }

                var targetPath = ResolveTargetPathIfNeeded(aumid);
                var playback = ReadPlaybackKind(session);
                candidates.Add(new MediaSessionCandidate<GlobalSystemMediaTransportControlsSession>(
                    Session: session,
                    SourceAppUserModelId: aumid,
                    ResolvedExecutablePath: targetPath,
                    Playback: playback,
                    IsCurrentWindowsSession: IsSameSession(session, currentSession),
                    IsCurrentlyAttached: IsSameSession(session, _session)));
            }
            catch
            {
            }
        }

        return MediaSourceFilter.SelectSession(filter, candidates);
    }

    private MediaSourceSettings GetSourceFilterSnapshot()
    {
        lock (_sourceFilterSync)
        {
            return _sourceFilter;
        }
    }

    private MediaSnapshot CreateEmptySnapshot()
    {
        var filter = GetSourceFilterSnapshot();
        if (!filter.LockToSelectedApps)
        {
            return MediaSnapshot.Empty;
        }

        return MediaSnapshot.Empty with
        {
            Description = MediaSourceFilter.CreateIdleDescription(filter)
        };
    }

    private string ResolveTargetPathIfNeeded(string aumid)
    {
        if (aumid.Length == 0
            || aumid.Contains('!')
            || aumid.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        return GetAppInfo(aumid).TargetPath;
    }

    private (string DisplayName, string TargetPath) GetAppInfo(string aumid)
    {
        lock (_sourceFilterSync)
        {
            if (_resolvedAppInfo.TryGetValue(aumid, out var cached))
            {
                return cached;
            }
        }

        var info = AppUserModelInterop.TryGetAppInfo(aumid);
        lock (_sourceFilterSync)
        {
            _resolvedAppInfo[aumid] = info;
        }

        return info;
    }

    private static MediaSessionPlaybackKind ReadPlaybackKind(GlobalSystemMediaTransportControlsSession session)
    {
        try
        {
            return session.GetPlaybackInfo().PlaybackStatus switch
            {
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing => MediaSessionPlaybackKind.Playing,
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused => MediaSessionPlaybackKind.Paused,
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped => MediaSessionPlaybackKind.Stopped,
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed => MediaSessionPlaybackKind.Closed,
                _ => MediaSessionPlaybackKind.Unknown
            };
        }
        catch
        {
            return MediaSessionPlaybackKind.Unknown;
        }
    }

    private static bool IsSameSession(
        GlobalSystemMediaTransportControlsSession? left,
        GlobalSystemMediaTransportControlsSession? right)
    {
        return ReferenceEquals(left, right)
            || (left is not null && right is not null && left.Equals(right));
    }

    private async Task<MediaSnapshot> CreateSnapshotAsync(GlobalSystemMediaTransportControlsSession session)
    {
        var properties = await session.TryGetMediaPropertiesAsync();
        var app = Clean(session.SourceAppUserModelId, Loc.Get("MediaApp"));
        var title = Clean(properties.Title, "Unknown track");
        var artist = AppleMusicMediaMetadata.ResolveArtist(
            properties.Artist,
            properties.AlbumArtist,
            app);
        var album = Clean(properties.AlbumTitle, string.Empty);
        var genres = ReadGenres(properties.Genres);
        var description = BuildDescription(artist, album, app);
        var coverArtKey = $"{app}|{title}|{artist}|{album}";
        var coverArt = await GetCoverArtAsync(properties.Thumbnail, coverArtKey);

        // Read playback and timeline state after thumbnail decoding so the
        // observation timestamp matches the live playhead without decode lag.
        var playback = session.GetPlaybackInfo();
        var timeline = session.GetTimelineProperties();
        var timelineObservedAt = DateTimeOffset.Now;
        var controls = playback.Controls;
        var status = playback.PlaybackStatus;
        var isPlaying = status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        var playbackRate = playback.PlaybackRate is > 0.05 and <= 4.0
            ? playback.PlaybackRate.Value
            : 1.0;

        var duration = timeline.EndTime > timeline.StartTime
            ? timeline.EndTime - timeline.StartTime
            : TimeSpan.Zero;
        var timelineUpdatedAt = PlaybackTimelineStabilizer.ResolveSourceAnchorTimestamp(
            timeline.LastUpdatedTime,
            timelineObservedAt,
            duration,
            out var hasReliableTimelineUpdatedAt);
        var position = PlaybackTimelineStabilizer.ProjectSourcePosition(
            timeline.Position - timeline.StartTime,
            duration,
            isPlaying: false,
            sourceUpdatedAt: timelineUpdatedAt,
            observedAt: timelineObservedAt,
            playbackRate: playbackRate);

        var snapshot = new MediaSnapshot(
            HasSession: true,
            Title: title,
            Artist: artist,
            Album: album,
            SourceApp: app,
            Description: description,
            StatusText: isPlaying ? Loc.Get("Playing") : StatusToText(status),
            Position: position,
            Duration: duration,
            IsPlaying: isPlaying,
            CanPlay: controls.IsPlayEnabled,
            CanPause: controls.IsPauseEnabled,
            CanNext: controls.IsNextEnabled,
            CanPrevious: controls.IsPreviousEnabled,
            CanSeek: controls.IsPlaybackPositionEnabled,
            CoverArt: coverArt.Image)
        {
            TimelineUpdatedAt = timelineUpdatedAt,
            HasReliableTimelineUpdatedAt = hasReliableTimelineUpdatedAt,
            PlaybackRate = playbackRate,
            CanStop = controls.IsStopEnabled,
            CoverArtFingerprint = coverArt.Fingerprint,
            SessionCoverArtFingerprint = coverArt.Fingerprint,
            Genres = genres
        };

        return ApplyOnlineCoverArt(snapshot);
    }

    private MediaSnapshot ApplyOnlineCoverArt(MediaSnapshot snapshot)
    {
        if (!PreferOnlineCoverArt || OnlineCoverArtProvider is null)
        {
            return snapshot;
        }

        var lookup = AppleMusicMediaMetadata.NormalizeLyricsLookup(snapshot);
        var key = CreateOnlineCoverArtKey(lookup);
        if (key.Length == 0)
        {
            return snapshot;
        }

        lock (_onlineCoverArtSync)
        {
            if (_onlineCoverArtCache.TryGetValue(key, out var cached))
            {
                return cached.Image is null
                    ? snapshot with
                    {
                        OnlineCoverArtUrl = cached.OnlineUrl,
                        OnlineCoverArtResolved = true,
                        CoverArtFailureIcon = cached.FailureIcon
                    }
                    : snapshot with
                    {
                        CoverArt = cached.Image,
                        CoverArtFingerprint = cached.Fingerprint,
                        OnlineCoverArtUrl = cached.OnlineUrl,
                        OnlineCoverArtResolved = true,
                        CoverArtFailureIcon = LoadingStatusIcon.None
                    };
            }

            if (key != _onlineCoverArtPendingKey)
            {
                // Track changes publish metadata in pieces; the settle delay lets
                // partial keys be superseded before they reach MusicBrainz.
                _onlineCoverArtCts?.Cancel();
                _onlineCoverArtCts?.Dispose();
                _onlineCoverArtCts = new CancellationTokenSource();
                _onlineCoverArtPendingKey = key;
                _ = FetchOnlineCoverArtAsync(key, lookup, _onlineCoverArtCts.Token);
            }
        }

        // The player keeps showing the outgoing cover while this is set, so the
        // fetch below refreshes on a miss too, not only on a hit.
        return snapshot with { IsCoverArtPending = true };
    }

    private static string CreateOnlineCoverArtKey(MediaSnapshot snapshot)
    {
        if (!snapshot.HasSession
            || string.IsNullOrWhiteSpace(snapshot.Artist)
            || string.IsNullOrWhiteSpace(snapshot.Title)
            || snapshot.Title == "Unknown track")
        {
            return string.Empty;
        }

        return $"{snapshot.Title.Trim()}|{snapshot.Artist.Trim()}|{snapshot.Album.Trim()}"
            .ToUpperInvariant();
    }

    private async Task FetchOnlineCoverArtAsync(
        string key,
        MediaSnapshot lookup,
        CancellationToken cancellationToken)
    {
        var provider = OnlineCoverArtProvider;
        if (provider is null)
        {
            return;
        }

        CoverArtResult result;
        try
        {
            var diskCached = TryReadDiskOnlineCoverArt(key);
            if (diskCached is { } hit)
            {
                result = hit;
            }
            else
            {
                await Task.Delay(OnlineCoverArtSettleDelay, cancellationToken);
                var lookupResult = await provider(lookup, cancellationToken);
                if (lookupResult is { HasImageBytes: true })
                {
                    var decoded = DecodeCoverArt(lookupResult.Data!);
                    result = decoded with
                    {
                        OnlineUrl = lookupResult.ImageUrl ?? string.Empty,
                        FailureIcon = decoded.Image is null ? LoadingStatusIcon.Error : LoadingStatusIcon.None
                    };
                    if (decoded.Image is not null)
                    {
                        WriteDiskOnlineCoverArt(key, lookupResult);
                    }
                }
                else if (lookupResult is { HasImageUrl: true })
                {
                    result = new CoverArtResult(null, string.Empty, lookupResult.ImageUrl);
                }
                else
                {
                    result = CoverArtResult.Empty;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            // Online art is optional; remember the miss so polling does not retry
            // the lookup, and keep showing the media session thumbnail.
            result = new CoverArtResult(
                null,
                string.Empty,
                string.Empty,
                LoadingFailureClassifier.ClassifyException(ex));
        }

        lock (_onlineCoverArtSync)
        {
            if (_onlineCoverArtCache.TryAdd(key, result))
            {
                _onlineCoverArtCacheOrder.Enqueue(key);
                while (_onlineCoverArtCacheOrder.Count > MaxOnlineCoverArtCacheEntries)
                {
                    _onlineCoverArtCache.Remove(_onlineCoverArtCacheOrder.Dequeue());
                }
            }

            if (_onlineCoverArtPendingKey == key)
            {
                _onlineCoverArtPendingKey = string.Empty;
            }
        }

        if (!cancellationToken.IsCancellationRequested)
        {
            await RefreshAsync();
        }
    }

    private async Task<CoverArtResult> GetCoverArtAsync(
        IRandomAccessStreamReference? thumbnail,
        string cacheKey)
    {
        if (thumbnail is null)
        {
            _coverArtCacheKey = cacheKey;
            _coverArtCache = null;
            _coverArtCacheFingerprint = string.Empty;
            return CoverArtResult.Empty;
        }

        if (cacheKey == _coverArtCacheKey)
        {
            return new CoverArtResult(_coverArtCache, _coverArtCacheFingerprint);
        }

        _coverArtCacheKey = cacheKey;
        var result = await LoadCoverArtAsync(thumbnail);
        _coverArtCache = result.Image;
        _coverArtCacheFingerprint = result.Fingerprint;
        return result;
    }

    private void InvalidateCoverArtCache()
    {
        _coverArtCacheKey = string.Empty;
        _coverArtCache = null;
        _coverArtCacheFingerprint = string.Empty;
    }

    private void ScheduleDelayedArtworkRefresh()
    {
        _delayedArtworkRefreshCts?.Cancel();
        _delayedArtworkRefreshCts?.Dispose();
        _delayedArtworkRefreshCts = new CancellationTokenSource();
        _ = RefreshArtworkAfterMediaSettlesAsync(_delayedArtworkRefreshCts.Token);
    }

    private async Task RefreshArtworkAfterMediaSettlesAsync(CancellationToken cancellationToken)
    {
        foreach (var delay in new[] { 350, 1000 })
        {
            try
            {
                await Task.Delay(delay, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (cancellationToken.IsCancellationRequested || _disposed)
            {
                return;
            }

            InvalidateCoverArtCache();
            await RefreshAsync();
        }
    }

    private static string BuildDescription(string artist, string album, string app)
    {
        if (!string.IsNullOrWhiteSpace(artist) && !string.IsNullOrWhiteSpace(album))
        {
            return $"{artist} - {album}";
        }

        if (!string.IsNullOrWhiteSpace(artist))
        {
            return artist;
        }

        if (!string.IsNullOrWhiteSpace(album))
        {
            return album;
        }

        return app;
    }

    private static string StatusToText(GlobalSystemMediaTransportControlsSessionPlaybackStatus status)
    {
        return status switch
        {
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused => Loc.Get("Paused"),
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped => Loc.Get("Stopped"),
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed => Loc.Get("Closed"),
            _ => Loc.Get("Ready")
        };
    }

    private static IReadOnlyList<string> ReadGenres(IReadOnlyList<string>? rawGenres)
    {
        if (rawGenres is null || rawGenres.Count == 0)
        {
            return [];
        }

        var result = new List<string>(rawGenres.Count);
        foreach (var genre in rawGenres)
        {
            var trimmed = genre?.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed)
                && !result.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
            {
                result.Add(trimmed);
            }
        }

        return result.Count == 0 ? [] : result.ToArray();
    }

    private static string Clean(string? value, string fallback)
    {
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }

    private static async Task<CoverArtResult> LoadCoverArtAsync(IRandomAccessStreamReference? thumbnail)
    {
        if (thumbnail is null)
        {
            return CoverArtResult.Empty;
        }

        try
        {
            using var stream = await thumbnail.OpenReadAsync();
            if (stream.Size == 0 || stream.Size > int.MaxValue)
            {
                return CoverArtResult.Empty;
            }

            var bytes = new byte[stream.Size];
            using var reader = new DataReader(stream);
            await reader.LoadAsync((uint)stream.Size);
            reader.ReadBytes(bytes);
            return DecodeCoverArt(bytes);
        }
        catch
        {
            return CoverArtResult.Empty;
        }
    }

    private static CoverArtResult DecodeCoverArt(byte[] bytes)
    {
        try
        {
            using var memory = new MemoryStream(bytes);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = MaxArtworkDecodePixelWidth;
            bitmap.StreamSource = memory;
            bitmap.EndInit();
            bitmap.Freeze();
            return new CoverArtResult(
                bitmap,
                Convert.ToHexString(SHA256.HashData(bytes)));
        }
        catch
        {
            return CoverArtResult.Empty;
        }
    }

    private CoverArtResult? TryReadDiskOnlineCoverArt(string key)
    {
        if (_assetCache is not { IsEnabled: true } || string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        var coverRef = _assetCache.TryGetIndexJson<CachedOnlineCoverRef>(
            AssetCacheCategory.AlbumCovers,
            BuildOnlineCoverRefKey(key));
        if (coverRef is null || string.IsNullOrWhiteSpace(coverRef.BlobKey))
        {
            return null;
        }

        var bytes = _assetCache.TryGetBytes(
            AssetCacheCategory.AlbumCovers,
            coverRef.BlobKey,
            MaxCachedOnlineCoverArtBytes);
        if (bytes is not { Length: > 0 })
        {
            return null;
        }

        var decoded = DecodeCoverArt(bytes);
        if (decoded.Image is null)
        {
            return null;
        }

        return decoded with { OnlineUrl = coverRef.ImageUrl ?? string.Empty };
    }

    private void WriteDiskOnlineCoverArt(string key, OnlineCoverArtLookupResult lookupResult)
    {
        if (_assetCache is not { IsEnabled: true }
            || string.IsNullOrWhiteSpace(key)
            || lookupResult.Data is not { Length: > 0 }
            || lookupResult.Data.Length > MaxCachedOnlineCoverArtBytes)
        {
            return;
        }

        var imageUrl = lookupResult.ImageUrl?.Trim() ?? string.Empty;
        var blobKey = imageUrl.Length > 0
            ? $"cover-blob:{imageUrl}"
            : $"cover-blob:track:{key}";

        _assetCache.SetBytes(
            AssetCacheCategory.AlbumCovers,
            blobKey,
            lookupResult.Data,
            AssetCacheService.AlbumCoverTtl);
        _assetCache.SetIndexJson(
            AssetCacheCategory.AlbumCovers,
            BuildOnlineCoverRefKey(key),
            new CachedOnlineCoverRef(blobKey, imageUrl, lookupResult.Source ?? string.Empty),
            AssetCacheService.AlbumCoverTtl);
    }

    private static string BuildOnlineCoverRefKey(string key) =>
        $"online-cover:{key}";

    private sealed record CachedOnlineCoverRef(string BlobKey, string ImageUrl, string Source);

    private readonly record struct CoverArtResult(
        BitmapImage? Image,
        string Fingerprint,
        string OnlineUrl = "",
        LoadingStatusIcon FailureIcon = LoadingStatusIcon.None)
    {
        public static CoverArtResult Empty { get; } = new(null, string.Empty, string.Empty, LoadingStatusIcon.None);
    }

    public void Dispose()
    {
        _disposed = true;

        if (_assetCache is not null)
        {
            _assetCache.CacheCleared -= AssetCache_CacheCleared;
        }

        if (_manager is not null)
        {
            _manager.SessionsChanged -= Manager_SessionsChanged;
            _manager.CurrentSessionChanged -= Manager_CurrentSessionChanged;
        }

        AttachSession(null);
        _delayedArtworkRefreshCts?.Cancel();
        _delayedArtworkRefreshCts?.Dispose();
        lock (_onlineCoverArtSync)
        {
            _onlineCoverArtCts?.Cancel();
            _onlineCoverArtCts?.Dispose();
            _onlineCoverArtCts = null;
        }

        _refreshLock.Dispose();
    }
}
