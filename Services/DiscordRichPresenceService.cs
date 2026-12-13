using Mystral.Models;

namespace Mystral.Services;

/// <summary>
/// Manages Mystral's Discord Rich Presence lifecycle: filters active tracks,
/// builds Discord <c>Listening</c> (<c>type: 2</c>) activities with online cover
/// art and live progress-bar timestamps, optionally resolves classical composers
/// via MusicBrainz, clears immediately on pause/idle/exit, and reconnects
/// automatically when Discord opens or restarts.
/// </summary>
public sealed class DiscordRichPresenceService : IDisposable
{
    public const int ActivityTypeListening = 2;
    public const int StatusDisplayTypeName = 0;
    public const int StatusDisplayTypeState = 1;
    public const int StatusDisplayTypeDetails = 2;

    private const int MinDiscordTextLength = 2;
    private const int MaxDiscordTextLength = 128;
    private const int MaxDiscordImageUrlLength = 256;
    private const int MaxCacheEntries = 64;
    private const long TimestampDriftThresholdSeconds = 3;

    private static readonly TimeSpan DefaultEnrichmentSettleDelay = TimeSpan.FromMilliseconds(600);
    private static readonly TimeSpan DefaultReconnectInitialDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaxReconnectDelay = TimeSpan.FromSeconds(30);

    private static readonly string[] NonSongTitles =
    [
        "advertisement",
        "advertisements",
        "ad",
        "ads",
        "podcast",
        "episode",
        "livestream",
        "live stream",
        "news",
        "audiobook",
        "unknown track",
        "no active track"
    ];

    private readonly DiscordIpcClient _ipcClient;
    private readonly Func<MediaSnapshot, CancellationToken, Task<string?>>? _onlineCoverArtUrlProvider;
    private readonly Func<MediaSnapshot, CancellationToken, Task<string?>>? _classicalComposerResolver;
    private readonly Func<DateTimeOffset> _clock;
    private readonly TimeSpan _enrichmentSettleDelay;
    private readonly TimeSpan _reconnectInitialDelay;

    private readonly object _stateLock = new();
    private readonly Dictionary<string, string?> _coverUrlCache = new(StringComparer.Ordinal);
    private readonly Queue<string> _coverUrlCacheOrder = new();
    private readonly Dictionary<string, string?> _composerCache = new(StringComparer.Ordinal);
    private readonly Queue<string> _composerCacheOrder = new();

    private DiscordRichPresenceSettings _settings;
    private MediaSnapshot _latestSnapshot = MediaSnapshot.Empty;
    private TimeSpan _latestPosition = TimeSpan.Zero;
    private DateTimeOffset _latestObservedAt;
    private bool _hasLatestPlayback;
    private bool _syncRequested;
    private bool _isSyncRunning;
    private bool _disposed;

    private string _connectedUsername = string.Empty;
    private DiscordActivity? _lastPublishedActivity;
    private bool _isActivityActive;
    private int _reconnectAttempts;
    private CancellationTokenSource? _reconnectCts;
    private string _activeEnrichmentKey = string.Empty;
    private CancellationTokenSource? _enrichmentCts;
    private readonly CancellationTokenSource _lifetimeCts = new();

    private DiscordPresenceState _state = DiscordPresenceState.Disabled;

    public DiscordRichPresenceService(
        DiscordRichPresenceSettings initialSettings,
        Func<MediaSnapshot, CancellationToken, Task<string?>>? onlineCoverArtUrlProvider = null,
        Func<MediaSnapshot, CancellationToken, Task<string?>>? classicalComposerResolver = null,
        Func<IDiscordIpcTransport>? transportFactory = null,
        Func<DateTimeOffset>? clock = null,
        TimeSpan? enrichmentSettleDelay = null,
        TimeSpan? reconnectInitialDelay = null,
        int? processId = null)
    {
        _settings = NormalizeSettings(initialSettings);
        _onlineCoverArtUrlProvider = onlineCoverArtUrlProvider;
        _classicalComposerResolver = classicalComposerResolver;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _enrichmentSettleDelay = enrichmentSettleDelay ?? DefaultEnrichmentSettleDelay;
        _reconnectInitialDelay = reconnectInitialDelay ?? DefaultReconnectInitialDelay;
        _ipcClient = new DiscordIpcClient(transportFactory, processId);

        _state = CreateInitialState(_settings);
        if (_settings.Enabled && _settings.HasValidApplicationId)
        {
            RequestSyncLocked();
        }
    }

    public event EventHandler? StateChanged;

    public DiscordPresenceState State
    {
        get
        {
            lock (_stateLock)
            {
                return _state;
            }
        }
    }

    public void UpdateSettings(DiscordRichPresenceSettings settings)
    {
        var normalized = NormalizeSettings(settings);
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            var changed = _settings != normalized;
            _settings = normalized;
            if (!changed)
            {
                return;
            }

            _reconnectAttempts = 0;
            CancelReconnectLocked();

            if (!_settings.Enabled || !_settings.HasValidApplicationId)
            {
                CancelEnrichmentLocked();
            }
            else if (_hasLatestPlayback)
            {
                MaybeStartEnrichmentLocked(_latestSnapshot);
            }

            RequestSyncLocked();
        }
    }

    public void UpdatePlayback(
        MediaSnapshot snapshot,
        TimeSpan stabilizedPosition,
        DateTimeOffset observedAt)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _latestSnapshot = snapshot;
            _latestPosition = stabilizedPosition < TimeSpan.Zero ? TimeSpan.Zero : stabilizedPosition;
            _latestObservedAt = observedAt;
            _hasLatestPlayback = true;

            if (_settings.Enabled && _settings.HasValidApplicationId)
            {
                if (IsBroadcastableTrack(snapshot, out _))
                {
                    MaybeStartEnrichmentLocked(snapshot);
                }
                else
                {
                    CancelEnrichmentLocked();
                }

                RequestSyncLocked();
            }
        }
    }

    /// <summary>
    /// Synchronously clears any active Discord presence and closes the IPC pipe.
    /// Bounded so app exit never hangs.
    /// </summary>
    public void ClearAndDisconnectForExit()
    {
        lock (_stateLock)
        {
            CancelReconnectLocked();
            CancelEnrichmentLocked();
            _syncRequested = false;
        }

        try
        {
            using var shutdownCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
            if (_ipcClient.IsConnected && _isActivityActive)
            {
                _ipcClient.SetActivityAsync(null, shutdownCts.Token).GetAwaiter().GetResult();
                _isActivityActive = false;
                _lastPublishedActivity = null;
            }

            if (_ipcClient.IsConnected)
            {
                _ipcClient.DisconnectAsync(shutdownCts.Token).GetAwaiter().GetResult();
            }
        }
        catch
        {
        }
    }

    public static bool IsBroadcastableTrack(MediaSnapshot snapshot, out BroadcastTrackMetadata metadata)
    {
        metadata = default;
        if (snapshot is null || !snapshot.HasSession || !snapshot.IsPlaying)
        {
            return false;
        }

        var normalized = AppleMusicMediaMetadata.NormalizeLyricsLookup(snapshot);
        var title = LastFmMetadataCleaner.CleanTrackName(normalized.Title);
        var album = LastFmMetadataCleaner.CleanAlbumName(normalized.Album);
        var artist = LastFmMetadataCleaner.CleanArtistName(normalized.Artist, album);

        if (string.IsNullOrWhiteSpace(title))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(artist))
        {
            var query = LastFmMetadataCleaner.CreateQuery(normalized);
            if (!string.IsNullOrWhiteSpace(query.TrackName))
            {
                title = query.TrackName;
                artist = query.ArtistName;
            }
        }

        var loweredTitle = title.Trim().ToLowerInvariant();
        foreach (var nonSong in NonSongTitles)
        {
            if (loweredTitle.Equals(nonSong, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        metadata = new BroadcastTrackMetadata(
            title.Trim(),
            artist.Trim(),
            album.Trim());
        return true;
    }

    public static DiscordActivity BuildActivity(
        BroadcastTrackMetadata track,
        string? composerOverride,
        string? onlineCoverArtUrl,
        TimeSpan position,
        TimeSpan duration,
        DateTimeOffset now,
        DiscordStatusDisplayMode statusDisplayMode = DiscordStatusDisplayMode.Artist)
    {
        var details = FormatDiscordText(track.Title) ?? "Listening";
        var effectiveArtist = !string.IsNullOrWhiteSpace(composerOverride)
            ? composerOverride.Trim()
            : track.Artist;
        var state = FormatDiscordText(effectiveArtist);

        var clampedPosition = position < TimeSpan.Zero ? TimeSpan.Zero : position;
        if (duration > TimeSpan.Zero && clampedPosition > duration)
        {
            clampedPosition = duration;
        }

        var startAt = now - clampedPosition;
        var startUnix = startAt.ToUnixTimeSeconds();
        long? endUnix = null;
        if (duration > TimeSpan.Zero)
        {
            var computedEnd = (startAt + duration).ToUnixTimeSeconds();
            if (computedEnd > startUnix)
            {
                endUnix = computedEnd;
            }
        }

        var validImageUrl = NormalizeDiscordImageUrl(onlineCoverArtUrl);
        var largeText = FormatDiscordText(track.Album);
        DiscordActivityAssets? assets = validImageUrl is not null || largeText is not null
            ? new DiscordActivityAssets(validImageUrl, largeText)
            : null;

        var statusDisplayType = statusDisplayMode switch
        {
            DiscordStatusDisplayMode.TrackTitle => StatusDisplayTypeDetails,
            DiscordStatusDisplayMode.AppName => StatusDisplayTypeName,
            _ => !string.IsNullOrEmpty(state)
                ? StatusDisplayTypeState
                : StatusDisplayTypeName
        };

        return new DiscordActivity(
            Type: ActivityTypeListening,
            StatusDisplayType: statusDisplayType,
            Details: details,
            State: state,
            Timestamps: new DiscordActivityTimestamps(startUnix, endUnix),
            Assets: assets);
    }

    internal static bool IsEquivalentActivity(DiscordActivity? left, DiscordActivity? right)
    {
        if (left is null || right is null)
        {
            return left is null && right is null;
        }

        if (left.Type != right.Type
            || left.StatusDisplayType != right.StatusDisplayType
            || !string.Equals(left.Details, right.Details, StringComparison.Ordinal)
            || !string.Equals(left.State, right.State, StringComparison.Ordinal)
            || !string.Equals(left.Assets?.LargeImage, right.Assets?.LargeImage, StringComparison.Ordinal)
            || !string.Equals(left.Assets?.LargeText, right.Assets?.LargeText, StringComparison.Ordinal))
        {
            return false;
        }

        if (left.Timestamps is null || right.Timestamps is null)
        {
            return left.Timestamps is null && right.Timestamps is null;
        }

        if (Math.Abs(left.Timestamps.StartUnixSeconds - right.Timestamps.StartUnixSeconds) > TimestampDriftThresholdSeconds)
        {
            return false;
        }

        if (left.Timestamps.EndUnixSeconds.HasValue != right.Timestamps.EndUnixSeconds.HasValue)
        {
            return false;
        }

        if (left.Timestamps.EndUnixSeconds is { } leftEnd
            && right.Timestamps.EndUnixSeconds is { } rightEnd
            && Math.Abs(leftEnd - rightEnd) > TimestampDriftThresholdSeconds)
        {
            return false;
        }

        return true;
    }

    internal static string? FormatDiscordText(string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return null;
        }

        if (trimmed.Length < MinDiscordTextLength)
        {
            return trimmed + " ";
        }

        if (trimmed.Length > MaxDiscordTextLength)
        {
            return trimmed[..(MaxDiscordTextLength - 1)].TrimEnd() + "\u2026";
        }

        return trimmed;
    }

    internal static string? NormalizeDiscordImageUrl(string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)
            || trimmed.Length > MaxDiscordImageUrlLength
            || !Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return null;
        }

        foreach (var ch in trimmed)
        {
            if (char.IsControl(ch))
            {
                return null;
            }
        }

        return uri.AbsoluteUri.Length <= MaxDiscordImageUrlLength
            ? uri.AbsoluteUri
            : null;
    }

    private void RequestSyncLocked()
    {
        _syncRequested = true;
        if (_isSyncRunning || _disposed)
        {
            return;
        }

        _isSyncRunning = true;
        _ = Task.Run(ProcessSyncLoopAsync);
    }

    private async Task ProcessSyncLoopAsync()
    {
        while (true)
        {
            DiscordRichPresenceSettings settings;
            MediaSnapshot snapshot;
            TimeSpan position;
            DateTimeOffset observedAt;
            bool hasPlayback;

            lock (_stateLock)
            {
                if (_disposed || !_syncRequested)
                {
                    _isSyncRunning = false;
                    return;
                }

                _syncRequested = false;
                settings = _settings;
                snapshot = _latestSnapshot;
                position = _latestPosition;
                observedAt = _latestObservedAt;
                hasPlayback = _hasLatestPlayback;
            }

            try
            {
                await SyncOnceAsync(settings, snapshot, position, observedAt, hasPlayback, _lifetimeCts.Token);
            }
            catch (OperationCanceledException) when (_lifetimeCts.IsCancellationRequested)
            {
                lock (_stateLock)
                {
                    _isSyncRunning = false;
                }

                return;
            }
            catch
            {
                // Unexpected errors must not kill the sync loop.
            }
        }
    }

    private async Task SyncOnceAsync(
        DiscordRichPresenceSettings settings,
        MediaSnapshot snapshot,
        TimeSpan position,
        DateTimeOffset observedAt,
        bool hasPlayback,
        CancellationToken cancellationToken)
    {
        // 1. Disabled or invalid configuration: clear and disconnect cleanly.
        if (!settings.Enabled || !settings.HasValidApplicationId)
        {
            await ClearAndDisconnectCoreAsync(cancellationToken);
            PublishState(CreateInitialState(settings));
            return;
        }

        // 2. If Application ID changed, clear and disconnect old pipe before reconnecting.
        if (_ipcClient.IsConnected
            && !string.Equals(_ipcClient.ConnectedApplicationId, settings.ApplicationId, StringComparison.Ordinal))
        {
            await ClearAndDisconnectCoreAsync(cancellationToken);
        }

        // 3. Ensure IPC connection to Discord desktop client.
        if (!_ipcClient.IsConnected)
        {
            var connected = await TryConnectCoreAsync(settings.ApplicationId, cancellationToken);
            if (!connected)
            {
                return;
            }
        }

        // 4. Not playing or non-song: clear Rich Presence immediately so it disappears on pause.
        if (!hasPlayback || !IsBroadcastableTrack(snapshot, out var metadata))
        {
            if (_isActivityActive)
            {
                if (!await TrySendActivityCoreAsync(null, settings.ApplicationId, cancellationToken))
                {
                    return;
                }

                _isActivityActive = false;
                _lastPublishedActivity = null;
            }

            PublishState(new DiscordPresenceState(
                DiscordPresenceConnectionStatus.Connected,
                _connectedUsername,
                FormatConnectedStatus(_connectedUsername, isActivityActive: false),
                IsActivityActive: false));
            return;
        }

        // 5. Playing: project live position forward from observedAt and build activity.
        var now = _clock();
        var elapsed = now > observedAt ? now - observedAt : TimeSpan.Zero;
        var projectedPosition = position + elapsed;
        if (snapshot.Duration > TimeSpan.Zero && projectedPosition > snapshot.Duration)
        {
            projectedPosition = snapshot.Duration;
        }

        var trackKey = CreateTrackKey(metadata);
        var coverUrl = ResolveCoverUrlForActivity(snapshot, trackKey);
        var composerOverride = settings.TreatComposerAsArtist
            ? GetCachedComposer(trackKey, ClassicalComposerResolver.HasClassicalGenre(snapshot.Genres))
            : null;

        var activity = BuildActivity(
            metadata,
            composerOverride,
            coverUrl,
            projectedPosition,
            snapshot.Duration,
            now,
            settings.StatusDisplayMode);

        if (_isActivityActive && IsEquivalentActivity(_lastPublishedActivity, activity))
        {
            return;
        }

        if (!await TrySendActivityCoreAsync(activity, settings.ApplicationId, cancellationToken))
        {
            return;
        }

        _isActivityActive = true;
        _lastPublishedActivity = activity;
        PublishState(new DiscordPresenceState(
            DiscordPresenceConnectionStatus.Connected,
            _connectedUsername,
            FormatConnectedStatus(_connectedUsername, isActivityActive: true),
            IsActivityActive: true));
    }

    private async Task<bool> TryConnectCoreAsync(string applicationId, CancellationToken cancellationToken)
    {
        PublishState(new DiscordPresenceState(
            DiscordPresenceConnectionStatus.Connecting,
            string.Empty,
            "Connecting to Discord...",
            IsActivityActive: false));

        try
        {
            var username = await _ipcClient.ConnectAsync(applicationId, cancellationToken);
            _connectedUsername = username;
            _isActivityActive = false;
            _lastPublishedActivity = null;
            lock (_stateLock)
            {
                _reconnectAttempts = 0;
                CancelReconnectLocked();
            }

            PublishState(new DiscordPresenceState(
                DiscordPresenceConnectionStatus.Connected,
                username,
                FormatConnectedStatus(username, isActivityActive: false),
                IsActivityActive: false));
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (DiscordNotRunningException)
        {
            _connectedUsername = string.Empty;
            _isActivityActive = false;
            _lastPublishedActivity = null;
            PublishState(new DiscordPresenceState(
                DiscordPresenceConnectionStatus.WaitingForDiscord,
                string.Empty,
                "Waiting for Discord desktop app...",
                IsActivityActive: false));
            ScheduleReconnect();
            return false;
        }
        catch (DiscordIpcException ex)
        {
            _connectedUsername = string.Empty;
            _isActivityActive = false;
            _lastPublishedActivity = null;
            PublishState(new DiscordPresenceState(
                DiscordPresenceConnectionStatus.Error,
                string.Empty,
                ex.Message,
                IsActivityActive: false));
            ScheduleReconnect();
            return false;
        }
        catch (Exception ex)
        {
            _connectedUsername = string.Empty;
            _isActivityActive = false;
            _lastPublishedActivity = null;
            PublishState(new DiscordPresenceState(
                DiscordPresenceConnectionStatus.WaitingForDiscord,
                string.Empty,
                $"Could not connect to Discord: {ex.Message}",
                IsActivityActive: false));
            ScheduleReconnect();
            return false;
        }
    }

    private async Task<bool> TrySendActivityCoreAsync(
        DiscordActivity? activity,
        string applicationId,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                await _ipcClient.SetActivityAsync(activity, cancellationToken);
                return true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (DiscordDisconnectedException)
            {
                _connectedUsername = string.Empty;
                _isActivityActive = false;
                _lastPublishedActivity = null;
                if (attempt == 0 && await TryConnectCoreAsync(applicationId, cancellationToken))
                {
                    continue;
                }

                return false;
            }
            catch (DiscordIpcException ex)
            {
                PublishState(new DiscordPresenceState(
                    DiscordPresenceConnectionStatus.Error,
                    _connectedUsername,
                    ex.Message,
                    IsActivityActive: _isActivityActive));
                return false;
            }
        }

        return false;
    }

    private async Task ClearAndDisconnectCoreAsync(CancellationToken cancellationToken)
    {
        if (_ipcClient.IsConnected && _isActivityActive)
        {
            try
            {
                await _ipcClient.SetActivityAsync(null, cancellationToken);
            }
            catch
            {
            }
        }

        _isActivityActive = false;
        _lastPublishedActivity = null;
        _connectedUsername = string.Empty;

        if (_ipcClient.IsConnected)
        {
            try
            {
                await _ipcClient.DisconnectAsync(cancellationToken);
            }
            catch
            {
            }
        }
    }

    private void ScheduleReconnect()
    {
        lock (_stateLock)
        {
            if (_disposed || !_settings.Enabled || !_settings.HasValidApplicationId)
            {
                return;
            }

            if (_reconnectCts is not null)
            {
                return;
            }

            var attempt = Math.Min(_reconnectAttempts++, 4);
            var delayMs = Math.Min(
                _reconnectInitialDelay.TotalMilliseconds * (1 << attempt),
                MaxReconnectDelay.TotalMilliseconds);
            var delay = TimeSpan.FromMilliseconds(Math.Max(50, delayMs));
            var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
            _reconnectCts = cts;

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(delay, cts.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                lock (_stateLock)
                {
                    if (!ReferenceEquals(_reconnectCts, cts))
                    {
                        return;
                    }

                    _reconnectCts = null;
                    cts.Dispose();
                    if (!_disposed && _settings.Enabled && _settings.HasValidApplicationId)
                    {
                        RequestSyncLocked();
                    }
                }
            });
        }
    }

    private void CancelReconnectLocked()
    {
        var cts = _reconnectCts;
        _reconnectCts = null;
        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch
            {
            }

            cts.Dispose();
        }
    }

    private void MaybeStartEnrichmentLocked(MediaSnapshot snapshot)
    {
        if (!IsBroadcastableTrack(snapshot, out var metadata))
        {
            CancelEnrichmentLocked();
            return;
        }

        var trackKey = CreateTrackKey(metadata);
        var hasClassicalSessionGenre = ClassicalComposerResolver.HasClassicalGenre(snapshot.Genres);
        var composerKey = CreateComposerCacheKey(trackKey, hasClassicalSessionGenre);

        // Reuse MediaSessionService's online cover lookup when it is active or already finished.
        var needCoverUrl = _onlineCoverArtUrlProvider is not null
            && string.IsNullOrWhiteSpace(snapshot.OnlineCoverArtUrl)
            && !snapshot.IsCoverArtPending
            && !snapshot.OnlineCoverArtResolved
            && !_coverUrlCache.ContainsKey(trackKey);

        var needComposer = _settings.TreatComposerAsArtist
            && _classicalComposerResolver is not null
            && !_composerCache.ContainsKey(composerKey);

        if (!needCoverUrl && !needComposer)
        {
            return;
        }

        var enrichmentKey = $"{trackKey}|{(needCoverUrl ? '1' : '0')}|{(needComposer ? '1' : '0')}|{(hasClassicalSessionGenre ? '1' : '0')}";
        if (string.Equals(_activeEnrichmentKey, enrichmentKey, StringComparison.Ordinal))
        {
            return;
        }

        CancelEnrichmentLocked();
        _activeEnrichmentKey = enrichmentKey;
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
        _enrichmentCts = cts;
        var lookupSnapshot = AppleMusicMediaMetadata.NormalizeLyricsLookup(snapshot);

        _ = Task.Run(async () =>
        {
            await RunEnrichmentAsync(
                enrichmentKey,
                trackKey,
                composerKey,
                lookupSnapshot,
                needCoverUrl,
                needComposer,
                cts.Token);
        });
    }

    private async Task RunEnrichmentAsync(
        string enrichmentKey,
        string trackKey,
        string composerKey,
        MediaSnapshot lookupSnapshot,
        bool needCoverUrl,
        bool needComposer,
        CancellationToken cancellationToken)
    {
        try
        {
            if (_enrichmentSettleDelay > TimeSpan.Zero)
            {
                await Task.Delay(_enrichmentSettleDelay, cancellationToken);
            }

            var updated = false;
            if (needCoverUrl && _onlineCoverArtUrlProvider is not null)
            {
                try
                {
                    var url = await _onlineCoverArtUrlProvider(lookupSnapshot, cancellationToken);
                    var normalizedUrl = NormalizeDiscordImageUrl(url);
                    CacheCoverUrl(trackKey, normalizedUrl);
                    updated = true;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                catch
                {
                }
            }

            if (needComposer && _classicalComposerResolver is not null)
            {
                try
                {
                    var composer = await _classicalComposerResolver(lookupSnapshot, cancellationToken);
                    CacheComposer(composerKey, string.IsNullOrWhiteSpace(composer) ? null : composer.Trim());
                    updated = true;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                catch
                {
                }
            }

            lock (_stateLock)
            {
                if (string.Equals(_activeEnrichmentKey, enrichmentKey, StringComparison.Ordinal))
                {
                    _activeEnrichmentKey = string.Empty;
                }

                if (updated && !_disposed && !cancellationToken.IsCancellationRequested)
                {
                    RequestSyncLocked();
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void CancelEnrichmentLocked()
    {
        _activeEnrichmentKey = string.Empty;
        var cts = _enrichmentCts;
        _enrichmentCts = null;
        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch
            {
            }

            cts.Dispose();
        }
    }

    private string? ResolveCoverUrlForActivity(MediaSnapshot snapshot, string trackKey)
    {
        var fromSnapshot = NormalizeDiscordImageUrl(snapshot.OnlineCoverArtUrl);
        if (fromSnapshot is not null)
        {
            return fromSnapshot;
        }

        lock (_stateLock)
        {
            return _coverUrlCache.TryGetValue(trackKey, out var cached) ? cached : null;
        }
    }

    private string? GetCachedComposer(string trackKey, bool hasClassicalSessionGenre)
    {
        var composerKey = CreateComposerCacheKey(trackKey, hasClassicalSessionGenre);
        lock (_stateLock)
        {
            return _composerCache.TryGetValue(composerKey, out var cached) ? cached : null;
        }
    }

    private void CacheCoverUrl(string key, string? url)
    {
        lock (_stateLock)
        {
            if (_coverUrlCache.TryAdd(key, url))
            {
                _coverUrlCacheOrder.Enqueue(key);
                while (_coverUrlCacheOrder.Count > MaxCacheEntries)
                {
                    _coverUrlCache.Remove(_coverUrlCacheOrder.Dequeue());
                }
            }
            else
            {
                _coverUrlCache[key] = url;
            }
        }
    }

    private void CacheComposer(string key, string? composer)
    {
        lock (_stateLock)
        {
            if (_composerCache.TryAdd(key, composer))
            {
                _composerCacheOrder.Enqueue(key);
                while (_composerCacheOrder.Count > MaxCacheEntries)
                {
                    _composerCache.Remove(_composerCacheOrder.Dequeue());
                }
            }
            else
            {
                _composerCache[key] = composer;
            }
        }
    }

    private void PublishState(DiscordPresenceState nextState)
    {
        bool changed;
        lock (_stateLock)
        {
            changed = _state != nextState;
            _state = nextState;
        }

        if (changed)
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private static DiscordRichPresenceSettings NormalizeSettings(DiscordRichPresenceSettings? settings)
    {
        var displayMode = settings is not null && Enum.IsDefined(settings.StatusDisplayMode)
            ? settings.StatusDisplayMode
            : DiscordStatusDisplayMode.Artist;
        return new DiscordRichPresenceSettings
        {
            Enabled = settings?.Enabled == true,
            ApplicationId = DiscordRichPresenceSettings.NormalizeApplicationId(settings?.ApplicationId),
            StatusDisplayMode = displayMode,
            TreatComposerAsArtist = settings?.TreatComposerAsArtist == true
        };
    }

    private static DiscordPresenceState CreateInitialState(DiscordRichPresenceSettings settings)
    {
        if (!settings.Enabled)
        {
            return DiscordPresenceState.Disabled;
        }

        if (!settings.HasValidApplicationId)
        {
            return new DiscordPresenceState(
                DiscordPresenceConnectionStatus.InvalidConfiguration,
                string.Empty,
                "Enter a valid Discord Application ID (17\u201320 digits).",
                IsActivityActive: false);
        }

        return new DiscordPresenceState(
            DiscordPresenceConnectionStatus.WaitingForDiscord,
            string.Empty,
            "Waiting for Discord desktop app...",
            IsActivityActive: false);
    }

    private static string FormatConnectedStatus(string username, bool isActivityActive)
    {
        var who = string.IsNullOrWhiteSpace(username) ? "Discord" : $"Discord as {username}";
        return isActivityActive
            ? $"Connected to {who} (showing current track)."
            : $"Connected to {who} (idle while paused).";
    }

    private static string CreateTrackKey(BroadcastTrackMetadata track)
    {
        return $"{track.Title}|{track.Artist}|{track.Album}".ToUpperInvariant();
    }

    private static string CreateComposerCacheKey(string trackKey, bool hasClassicalSessionGenre)
    {
        return $"{trackKey}|{(hasClassicalSessionGenre ? '1' : '0')}";
    }

    public void Dispose()
    {
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            CancelReconnectLocked();
            CancelEnrichmentLocked();
        }

        _lifetimeCts.Cancel();
        ClearAndDisconnectForExit();
        _lifetimeCts.Dispose();
        _ipcClient.Dispose();
    }

    public readonly record struct BroadcastTrackMetadata(
        string Title,
        string Artist,
        string Album);
}
