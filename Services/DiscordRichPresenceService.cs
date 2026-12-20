using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using Mystral.Configuration;
using Mystral.Models;

namespace Mystral.Services;

/// <summary>
/// Manages Mystral's Discord Rich Presence lifecycle: validates that the
/// configured Application ID is alive on Discord (pausing Rich Presence until
/// the next periodic recheck if Discord is down or the ID is invalid), filters
/// active tracks, builds Discord <c>Listening</c> (<c>type: 2</c>) activities
/// with online cover art and live progress-bar timestamps, optionally resolves
/// classical composers via MusicBrainz, clears immediately on pause/idle/exit,
/// and reconnects automatically when Discord opens or restarts.
/// </summary>
public sealed class DiscordRichPresenceService : IDisposable
{
    public const int ActivityTypeListening = 2;
    public const int StatusDisplayTypeName = 0;
    public const int StatusDisplayTypeState = 1;
    public const int StatusDisplayTypeDetails = 2;
    internal static string InvalidApplicationIdMessage =>
        Loc.Get("DiscordCouldNotFindThatApplicationID");
    internal static string DiscordUnavailableMessage =>
        Loc.Get("DiscordMightBeOfflineRichPresenceIs");

    private const int MinDiscordTextLength = 2;
    private const int MaxDiscordTextLength = 128;
    private const int MaxDiscordImageUrlLength = 256;
    private const int MaxApplicationNameLength = 100;
    private const int MaxCacheEntries = 64;
    private const int MaxValidationResponseBytes = 256 * 1024;
    private const long TimestampDriftThresholdSeconds = 3;

    private static readonly TimeSpan DefaultEnrichmentSettleDelay = TimeSpan.FromMilliseconds(600);
    private static readonly TimeSpan DefaultReconnectInitialDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaxReconnectDelay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan DefaultHealthCheckInterval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ValidationHttpTimeout = TimeSpan.FromSeconds(10);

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
    private readonly Func<string, CancellationToken, Task<DiscordApplicationValidationResult>> _applicationIdValidator;
    private readonly HttpClient? _validationHttpClient;
    private readonly Func<DateTimeOffset> _clock;
    private readonly TimeSpan _enrichmentSettleDelay;
    private readonly TimeSpan _reconnectInitialDelay;
    private readonly TimeSpan _healthCheckInterval;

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
    private bool _started;
    private bool _syncRequested;
    private bool _isSyncRunning;
    private bool _disposed;

    private string _connectedUsername = string.Empty;
    private DiscordActivity? _lastPublishedActivity;
    private bool _isActivityActive;
    private int _reconnectAttempts;
    private CancellationTokenSource? _reconnectCts;
    private string _validatedApplicationId = string.Empty;
    private DiscordApplicationValidationStatus? _lastValidationStatus;
    private string _validatedApplicationName = string.Empty;
    private DateTimeOffset _nextHealthCheckAt = DateTimeOffset.MinValue;
    private bool _forceHealthCheckRequested;
    private bool _unavailableWarningRaised;
    private bool _invalidAppWarningRaised;
    private CancellationTokenSource? _healthCheckCts;
    private string _activeEnrichmentKey = string.Empty;
    private CancellationTokenSource? _enrichmentCts;
    private readonly CancellationTokenSource _lifetimeCts = new();

    private DiscordPresenceState _state = DiscordPresenceState.Disabled;

    public void ClearMemoryCache()
    {
        lock (_stateLock)
        {
            _coverUrlCache.Clear();
            _coverUrlCacheOrder.Clear();
            _composerCache.Clear();
            _composerCacheOrder.Clear();
        }
    }

    public DiscordRichPresenceService(
        DiscordRichPresenceSettings initialSettings,
        Func<MediaSnapshot, CancellationToken, Task<string?>>? onlineCoverArtUrlProvider = null,
        Func<MediaSnapshot, CancellationToken, Task<string?>>? classicalComposerResolver = null,
        Func<IDiscordIpcTransport>? transportFactory = null,
        Func<DateTimeOffset>? clock = null,
        TimeSpan? enrichmentSettleDelay = null,
        TimeSpan? reconnectInitialDelay = null,
        int? processId = null,
        Func<string, CancellationToken, Task<DiscordApplicationValidationResult>>? applicationIdValidator = null,
        TimeSpan? healthCheckInterval = null,
        bool deferStart = false)
    {
        _settings = NormalizeSettings(initialSettings);
        _onlineCoverArtUrlProvider = onlineCoverArtUrlProvider;
        _classicalComposerResolver = classicalComposerResolver;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _enrichmentSettleDelay = enrichmentSettleDelay ?? DefaultEnrichmentSettleDelay;
        _reconnectInitialDelay = reconnectInitialDelay ?? DefaultReconnectInitialDelay;
        _healthCheckInterval = healthCheckInterval is { } interval && interval > TimeSpan.Zero
            ? interval
            : DefaultHealthCheckInterval;
        if (applicationIdValidator is null)
        {
            _validationHttpClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            {
                Timeout = ValidationHttpTimeout,
                MaxResponseContentBufferSize = MaxValidationResponseBytes
            };
            _validationHttpClient.DefaultRequestHeaders.UserAgent.ParseAdd(AppMetadata.UserAgent);
            _applicationIdValidator = (appId, ct) => ValidateApplicationIdWithHttpAsync(_validationHttpClient, appId, ct);
        }
        else
        {
            _applicationIdValidator = applicationIdValidator;
        }

        _ipcClient = new DiscordIpcClient(transportFactory, processId);

        _state = CreateInitialState(_settings);
        if (!deferStart)
        {
            _started = true;
            if (_settings.Enabled && _settings.HasValidApplicationId)
            {
                RequestSyncLocked();
            }
        }
    }

    public event EventHandler? StateChanged;
    internal event EventHandler? BackOnline;

    /// <summary>
    /// Raised once when the configured Discord Application ID is rejected or
    /// Discord cannot be reached to verify it. Resets after a successful check
    /// or settings update.
    /// </summary>
    public event EventHandler<DiscordPresenceUnavailableEventArgs>? PresenceUnavailable;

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

    /// <summary>Starts initial validation and Rich Presence syncing when constructed with <c>deferStart: true</c>.</summary>
    public void Start()
    {
        lock (_stateLock)
        {
            if (_disposed || _started)
            {
                return;
            }

            _started = true;
            if (_settings.Enabled && _settings.HasValidApplicationId)
            {
                RequestSyncLocked();
            }
        }
    }

    /// <summary>
    /// Requests an immediate Application ID recheck without clearing the
    /// once-per-outage warning latch.
    /// </summary>
    public void RequestRecheck()
    {
        lock (_stateLock)
        {
            if (_disposed || !_started || !_settings.Enabled || !_settings.HasValidApplicationId)
            {
                return;
            }

            _forceHealthCheckRequested = true;
            RequestSyncLocked();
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

            var previous = _settings;
            var changed = previous != normalized;
            _settings = normalized;
            if (!changed)
            {
                return;
            }

            _reconnectAttempts = 0;
            CancelReconnectLocked();

            if (!_settings.Enabled || !_settings.HasValidApplicationId)
            {
                CancelHealthCheckLocked();
                CancelEnrichmentLocked();
                ResetHealthValidationLocked(resetWarnings: true);
            }
            else
            {
                var appIdChanged = !string.Equals(previous.ApplicationId, _settings.ApplicationId, StringComparison.Ordinal);
                var enabledJustTurnedOn = !previous.Enabled && _settings.Enabled;
                if (appIdChanged
                    || enabledJustTurnedOn
                    || _lastValidationStatus != DiscordApplicationValidationStatus.Valid)
                {
                    CancelHealthCheckLocked();
                    CancelEnrichmentLocked();
                    ResetHealthValidationLocked(resetWarnings: true);
                    _forceHealthCheckRequested = true;
                }
                else if (_hasLatestPlayback)
                {
                    MaybeStartEnrichmentLocked(_latestSnapshot);
                }
            }

            if (_started)
            {
                RequestSyncLocked();
            }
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

            if (!_started || !_settings.Enabled || !_settings.HasValidApplicationId)
            {
                return;
            }

            var isPausedByHealthCheck = _lastValidationStatus is DiscordApplicationValidationStatus.Invalid
                or DiscordApplicationValidationStatus.Unavailable;
            if (isPausedByHealthCheck && !_forceHealthCheckRequested && _clock() < _nextHealthCheckAt)
            {
                return;
            }

            if (_lastValidationStatus == DiscordApplicationValidationStatus.Valid)
            {
                if (IsBroadcastableTrack(snapshot, out _))
                {
                    MaybeStartEnrichmentLocked(snapshot);
                }
                else
                {
                    CancelEnrichmentLocked();
                }
            }

            RequestSyncLocked();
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
            CancelHealthCheckLocked();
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

    internal static async Task<DiscordApplicationValidationResult> ValidateApplicationIdWithHttpAsync(
        HttpClient httpClient,
        string applicationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        var cleanId = DiscordRichPresenceSettings.NormalizeApplicationId(applicationId);
        if (!DiscordRichPresenceSettings.IsValidApplicationId(cleanId))
        {
            return DiscordApplicationValidationResult.Invalid(InvalidApplicationIdMessage);
        }

        var endpoint = new Uri($"https://discord.com/api/v10/applications/{cleanId}/rpc", UriKind.Absolute);
        using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
        request.Headers.CacheControl = new CacheControlHeaderValue
        {
            NoCache = true,
            NoStore = true
        };
        request.Headers.Pragma.ParseAdd("no-cache");

        HttpResponseMessage response;
        try
        {
            response = await httpClient.SendAsync(request, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return DiscordApplicationValidationResult.Unavailable(DiscordUnavailableMessage);
        }

        using (response)
        {
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest)
            {
                return DiscordApplicationValidationResult.Invalid(InvalidApplicationIdMessage);
            }

            if (!response.IsSuccessStatusCode)
            {
                return DiscordApplicationValidationResult.Unavailable(DiscordUnavailableMessage);
            }

            try
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                using var document = JsonDocument.Parse(body);
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object
                    || !root.TryGetProperty("id", out var idProp)
                    || idProp.ValueKind != JsonValueKind.String
                    || !string.Equals(idProp.GetString()?.Trim(), cleanId, StringComparison.Ordinal))
                {
                    return DiscordApplicationValidationResult.Unavailable(DiscordUnavailableMessage);
                }

                var appName = string.Empty;
                if (root.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String)
                {
                    var cleaned = new string((nameProp.GetString() ?? string.Empty)
                        .Where(c => !char.IsControl(c))
                        .ToArray()).Trim();
                    appName = cleaned.Length > MaxApplicationNameLength
                        ? cleaned[..MaxApplicationNameLength]
                        : cleaned;
                }

                return DiscordApplicationValidationResult.Valid(appName);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                return DiscordApplicationValidationResult.Unavailable(DiscordUnavailableMessage);
            }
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
        // 1. Disabled or syntactically invalid configuration: clear and disconnect cleanly.
        if (!settings.Enabled || !settings.HasValidApplicationId)
        {
            lock (_stateLock)
            {
                CancelReconnectLocked();
                CancelHealthCheckLocked();
                CancelEnrichmentLocked();
            }

            await ClearAndDisconnectCoreAsync(cancellationToken);
            PublishState(CreateInitialState(settings));
            return;
        }

        // 2. Verify that the Discord Application ID is alive and Discord is reachable.
        if (!await EnsureApplicationHealthyCoreAsync(settings.ApplicationId, cancellationToken))
        {
            return;
        }

        // 3. If Application ID changed, clear and disconnect old pipe before reconnecting.
        if (_ipcClient.IsConnected
            && !string.Equals(_ipcClient.ConnectedApplicationId, settings.ApplicationId, StringComparison.Ordinal))
        {
            await ClearAndDisconnectCoreAsync(cancellationToken);
        }

        // 4. Ensure IPC connection to Discord desktop client.
        if (!_ipcClient.IsConnected)
        {
            var connected = await TryConnectCoreAsync(settings.ApplicationId, cancellationToken);
            if (!connected)
            {
                return;
            }
        }

        // 5. Not playing or non-song: clear Rich Presence immediately so it disappears on pause.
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
                IsActivityActive: false,
                ApplicationName: GetValidatedApplicationName()));
            return;
        }

        // 6. Playing: project live position forward from observedAt and build activity.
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
            IsActivityActive: true,
            ApplicationName: GetValidatedApplicationName()));
    }

    private async Task<bool> EnsureApplicationHealthyCoreAsync(
        string applicationId,
        CancellationToken cancellationToken)
    {
        bool needsCheck;
        bool isFirstCheckForId;
        DiscordApplicationValidationStatus? currentStatus;
        lock (_stateLock)
        {
            var sameId = string.Equals(_validatedApplicationId, applicationId, StringComparison.Ordinal);
            isFirstCheckForId = !sameId || _lastValidationStatus is null;
            needsCheck = isFirstCheckForId
                || _forceHealthCheckRequested
                || _clock() >= _nextHealthCheckAt;
            currentStatus = sameId ? _lastValidationStatus : null;
            if (needsCheck)
            {
                _forceHealthCheckRequested = false;
            }
        }

        if (!needsCheck)
        {
            if (currentStatus == DiscordApplicationValidationStatus.Valid)
            {
                return true;
            }

            if (_ipcClient.IsConnected || _isActivityActive)
            {
                await ClearAndDisconnectCoreAsync(cancellationToken);
            }

            ScheduleHealthCheck(resetExisting: false);
            return false;
        }

        if (isFirstCheckForId)
        {
            PublishState(new DiscordPresenceState(
                DiscordPresenceConnectionStatus.Validating,
                string.Empty,
                Loc.Get("CheckingDiscordApplicationID"),
                IsActivityActive: false));
        }

        DiscordApplicationValidationResult validation;
        try
        {
            validation = await _applicationIdValidator(applicationId, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            validation = DiscordApplicationValidationResult.Unavailable(DiscordUnavailableMessage);
        }

        DiscordPresenceUnavailableEventArgs? warningToRaise = null;
        var shouldContinue = false;
        bool recovered;
        lock (_stateLock)
        {
            // Settings may have changed while the validation request was in flight.
            if (_disposed
                || !_settings.Enabled
                || !string.Equals(_settings.ApplicationId, applicationId, StringComparison.Ordinal))
            {
                return false;
            }

            _validatedApplicationId = applicationId;
            recovered = _lastValidationStatus == DiscordApplicationValidationStatus.Unavailable
                && validation.Status == DiscordApplicationValidationStatus.Valid;
            _lastValidationStatus = validation.Status;
            _nextHealthCheckAt = _clock() + _healthCheckInterval;

            if (validation.Status == DiscordApplicationValidationStatus.Valid)
            {
                _validatedApplicationName = validation.ApplicationName;
                _unavailableWarningRaised = false;
                _invalidAppWarningRaised = false;
                shouldContinue = true;
                if (_hasLatestPlayback && IsBroadcastableTrack(_latestSnapshot, out _))
                {
                    MaybeStartEnrichmentLocked(_latestSnapshot);
                }
            }
            else
            {
                _validatedApplicationName = string.Empty;
                CancelReconnectLocked();
                CancelEnrichmentLocked();
                var isInvalid = validation.Status == DiscordApplicationValidationStatus.Invalid;
                var message = string.IsNullOrWhiteSpace(validation.Message)
                    ? (isInvalid ? InvalidApplicationIdMessage : DiscordUnavailableMessage)
                    : validation.Message;
                if (isInvalid)
                {
                    if (!_invalidAppWarningRaised)
                    {
                        _invalidAppWarningRaised = true;
                        warningToRaise = new DiscordPresenceUnavailableEventArgs(
                            Loc.Get("InvalidDiscordApplicationID"),
                            message,
                            isInvalidApplicationId: true);
                    }
                }
                else if (!_unavailableWarningRaised)
                {
                    _unavailableWarningRaised = true;
                    warningToRaise = new DiscordPresenceUnavailableEventArgs(
                        Loc.Get("DiscordConnectionUnavailable"),
                        message,
                        isInvalidApplicationId: false);
                }
            }
        }

        ScheduleHealthCheck(resetExisting: true);

        if (shouldContinue)
        {
            if (recovered) BackOnline?.Invoke(this, EventArgs.Empty);
            return true;
        }

        await ClearAndDisconnectCoreAsync(cancellationToken);
        var failedStatus = validation.Status == DiscordApplicationValidationStatus.Invalid
            ? DiscordPresenceConnectionStatus.InvalidApplicationId
            : DiscordPresenceConnectionStatus.Unavailable;
        var failedMessage = string.IsNullOrWhiteSpace(validation.Message)
            ? (failedStatus == DiscordPresenceConnectionStatus.InvalidApplicationId
                ? InvalidApplicationIdMessage
                : DiscordUnavailableMessage)
            : validation.Message;
        PublishState(new DiscordPresenceState(
            failedStatus,
            string.Empty,
            failedMessage,
            IsActivityActive: false));
        if (warningToRaise is not null)
        {
            RaisePresenceUnavailable(warningToRaise);
        }

        return false;
    }

    private async Task<bool> TryConnectCoreAsync(string applicationId, CancellationToken cancellationToken)
    {
        PublishState(new DiscordPresenceState(
            DiscordPresenceConnectionStatus.Connecting,
            string.Empty,
            Loc.Get("ConnectingToDiscord"),
            IsActivityActive: false,
            ApplicationName: GetValidatedApplicationName()));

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
                IsActivityActive: false,
                ApplicationName: GetValidatedApplicationName()));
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
                Loc.Get("WaitingForDiscordDesktopApp"),
                IsActivityActive: false,
                ApplicationName: GetValidatedApplicationName()));
            ScheduleReconnect();
            return false;
        }
        catch (DiscordIpcException ex)
        {
            _connectedUsername = string.Empty;
            _isActivityActive = false;
            _lastPublishedActivity = null;
            var message = string.IsNullOrWhiteSpace(ex.Message)
                ? InvalidApplicationIdMessage
                : Loc.Get("RichPresenceIsPausedUntilTheNext", ex.Message);

            DiscordPresenceUnavailableEventArgs? warningToRaise = null;
            lock (_stateLock)
            {
                CancelReconnectLocked();
                CancelEnrichmentLocked();
                if (string.Equals(_settings.ApplicationId, applicationId, StringComparison.Ordinal))
                {
                    _validatedApplicationId = applicationId;
                    _lastValidationStatus = DiscordApplicationValidationStatus.Invalid;
                    _validatedApplicationName = string.Empty;
                    _nextHealthCheckAt = _clock() + _healthCheckInterval;
                    if (!_invalidAppWarningRaised)
                    {
                        _invalidAppWarningRaised = true;
                        warningToRaise = new DiscordPresenceUnavailableEventArgs(
                            Loc.Get("InvalidDiscordApplicationID"),
                            message,
                            isInvalidApplicationId: true);
                    }
                }
            }

            ScheduleHealthCheck(resetExisting: true);
            PublishState(new DiscordPresenceState(
                DiscordPresenceConnectionStatus.InvalidApplicationId,
                string.Empty,
                message,
                IsActivityActive: false));
            if (warningToRaise is not null)
            {
                RaisePresenceUnavailable(warningToRaise);
            }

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
                Loc.Get("CouldNotConnectToDiscord", ex.Message),
                IsActivityActive: false,
                ApplicationName: GetValidatedApplicationName()));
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
            if (_disposed
                || !_started
                || !_settings.Enabled
                || !_settings.HasValidApplicationId
                || _lastValidationStatus != DiscordApplicationValidationStatus.Valid)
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
                    if (!_disposed
                        && _started
                        && _settings.Enabled
                        && _settings.HasValidApplicationId
                        && _lastValidationStatus == DiscordApplicationValidationStatus.Valid)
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

    private void ScheduleHealthCheck(bool resetExisting)
    {
        lock (_stateLock)
        {
            if (_disposed || !_started || !_settings.Enabled || !_settings.HasValidApplicationId)
            {
                return;
            }

            if (!resetExisting && _healthCheckCts is not null)
            {
                return;
            }

            CancelHealthCheckLocked();
            var delay = _healthCheckInterval;
            var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
            _healthCheckCts = cts;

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
                    if (!ReferenceEquals(_healthCheckCts, cts))
                    {
                        return;
                    }

                    _healthCheckCts = null;
                    cts.Dispose();
                    if (!_disposed && _started && _settings.Enabled && _settings.HasValidApplicationId)
                    {
                        _forceHealthCheckRequested = true;
                        RequestSyncLocked();
                    }
                }
            });
        }
    }

    private void CancelHealthCheckLocked()
    {
        var cts = _healthCheckCts;
        _healthCheckCts = null;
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

    private void ResetHealthValidationLocked(bool resetWarnings)
    {
        _validatedApplicationId = string.Empty;
        _lastValidationStatus = null;
        _validatedApplicationName = string.Empty;
        _nextHealthCheckAt = DateTimeOffset.MinValue;
        _forceHealthCheckRequested = false;
        if (resetWarnings)
        {
            _unavailableWarningRaised = false;
            _invalidAppWarningRaised = false;
        }
    }

    private string GetValidatedApplicationName()
    {
        lock (_stateLock)
        {
            return _validatedApplicationName;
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
            foreach (EventHandler handler in StateChanged?.GetInvocationList() ?? [])
            {
                try
                {
                    handler(this, EventArgs.Empty);
                }
                catch
                {
                }
            }
        }
    }

    private void RaisePresenceUnavailable(DiscordPresenceUnavailableEventArgs args)
    {
        foreach (EventHandler<DiscordPresenceUnavailableEventArgs> handler
                 in PresenceUnavailable?.GetInvocationList() ?? [])
        {
            try
            {
                handler(this, args);
            }
            catch
            {
            }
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
                Loc.Get("InvalidDiscordId"),
                IsActivityActive: false);
        }

        return new DiscordPresenceState(
            DiscordPresenceConnectionStatus.WaitingForDiscord,
            string.Empty,
            Loc.Get("WaitingForDiscordDesktopApp"),
            IsActivityActive: false);
    }

    private static string FormatConnectedStatus(string username, bool isActivityActive)
    {
        var who = string.IsNullOrWhiteSpace(username) ? "Discord" : Loc.Get("DiscordAs", username);
        return isActivityActive
            ? Loc.Get("ConnectedToShowingCurrentTrack", who)
            : Loc.Get("ConnectedToIdleWhilePaused", who);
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
            CancelHealthCheckLocked();
            CancelEnrichmentLocked();
        }

        _lifetimeCts.Cancel();
        ClearAndDisconnectForExit();
        _lifetimeCts.Dispose();
        _ipcClient.Dispose();
        _validationHttpClient?.Dispose();
    }

    public readonly record struct BroadcastTrackMetadata(
        string Title,
        string Artist,
        string Album);
}
