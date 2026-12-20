using System.IO;
using System.Text.Json;
using Mystral.Configuration;
using Mystral.Models;

namespace Mystral.Services;

/// <summary>
/// Mystral's connections to one or more ListenBrainz-compatible scrobbling
/// servers (Settings → Scrobbling): listenbrainz.org, or any server that speaks
/// its API, such as a personal website. Each server keeps its own protected
/// token in DPAPI, its own avatar cache, its own offline queue, and its own
/// sending toggle; only this class and <see cref="ListenBrainzClient"/> see the
/// tokens, while the UI reads token-free <see cref="ListenBrainzConnectionState"/>
/// snapshots. Connection metadata lives in <c>listenbrainz-connection.json</c>
/// (never settings.json), so sending plays never rewrites settings.
/// It is independent of the globe link.
/// </summary>
public sealed class ListenBrainzConnectionService : IDisposable, IAsyncDisposable
{
    internal const string TokenCredentialKey = "listenbrainz.token.v1";
    internal const string AvatarCacheCredentialKey = "listenbrainz.avatar-cache.v1";
    internal const string LegacyConnectionId = "default";
    internal const int MaximumConnections = 10;
    internal const int MaximumCachedAvatarBytes = ListenBrainzClient.MaximumAvatarBytes;
    public static string RefusedTokenMessage => Loc.Get("DisconnectedTheServerRefusedTheToken");

    private const int CurrentFileVersion = 2;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly ISecureCredentialStore _credentialStore;
    private readonly ListenBrainzClient _client;
    private readonly bool _ownsClient;
    private readonly ListenBrainzQueueService _defaultQueue;
    private readonly string _queueDirectory;
    private readonly string _connectionPath;
    private readonly ListenBrainzConnectionOptions _options;
    private readonly object _lock = new();
    private readonly SemaphoreSlim _validationGate = new(1, 1);
    private readonly CancellationTokenSource _lifetimeCancellation = new();
    private CancellationTokenSource? _monitorCancellation;
    private Task? _monitorTask;
    private readonly List<ConnectionEntry> _entries = [];
    private string _lastServerUrl = string.Empty;
    private string _disconnectedMessage = string.Empty;
    private Uri? _connectingServer;
    private bool _isConnecting;
    private bool _disposed;

    public ListenBrainzConnectionService(
        AppSettingsService settingsService,
        ListenBrainzConnectionOptions? options = null)
        : this(
            settingsService?.CredentialStore ?? throw new ArgumentNullException(nameof(settingsService)),
            new ListenBrainzClient(),
            new ListenBrainzQueueService(),
            Path.Combine(AppMetadata.LocalApplicationDataDirectory, "listenbrainz-connection.json"),
            ownsClient: true,
            options: options,
            legacyInitialSendPlays: settingsService.Settings.ListenBrainz.SendPlays)
    {
    }

    internal ListenBrainzConnectionService(
        ISecureCredentialStore credentialStore,
        ListenBrainzClient client,
        ListenBrainzQueueService queue,
        string connectionPath,
        bool ownsClient = false,
        ListenBrainzConnectionOptions? options = null,
        bool legacyInitialSendPlays = true)
    {
        ArgumentNullException.ThrowIfNull(credentialStore);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(queue);
        _credentialStore = credentialStore;
        _client = client;
        _defaultQueue = queue;
        _connectionPath = connectionPath;
        _queueDirectory = Path.GetDirectoryName(connectionPath) ?? AppMetadata.LocalApplicationDataDirectory;
        _ownsClient = ownsClient;
        _options = options ?? new ListenBrainzConnectionOptions();
        ValidateOptions(_options);

        LoadStoredConnections(legacyInitialSendPlays);
    }

    /// <summary>Raised on whichever thread changed any connection state.</summary>
    public event EventHandler? StateChanged;
    internal event Action<string>? BackOnline;

    /// <summary>
    /// Raised once when a stored token is rejected by its server. Manual
    /// disconnecting does not raise this event.
    /// </summary>
    public event EventHandler<ListenBrainzTokenRevokedEventArgs>? TokenRevoked;

    /// <summary>
    /// Raised once per outage per server. A successful validation or submission
    /// resets the warning so a later, distinct outage can be surfaced.
    /// </summary>
    public event EventHandler<ListenBrainzServerUnavailableEventArgs>? ServerUnavailable;

    /// <summary>Snapshot of all active (connected, validating, or offline) servers.</summary>
    public IReadOnlyList<ListenBrainzConnectionState> Connections
    {
        get
        {
            lock (_lock)
            {
                return _entries.Select(BuildStateLocked).ToArray();
            }
        }
    }

    /// <summary>
    /// Primary connection state (first active server, connecting indicator, or
    /// disconnected summary). Preserved for single-server callers and tests.
    /// </summary>
    public ListenBrainzConnectionState State
    {
        get
        {
            lock (_lock)
            {
                if (_entries.Count > 0)
                {
                    return BuildStateLocked(_entries[0]);
                }

                if (_isConnecting)
                {
                    return new ListenBrainzConnectionState(
                        ListenBrainzConnectionStatus.Connecting,
                        _connectingServer,
                        IsChecking: true);
                }

                return new ListenBrainzConnectionState(
                    ListenBrainzConnectionStatus.Disconnected,
                    TryParseServer(_lastServerUrl, out var last) ? last : null,
                    Message: _disconnectedMessage);
            }
        }
    }

    public bool IsConnected
    {
        get
        {
            lock (_lock)
            {
                return _entries.Any(static entry => entry.IsConnectedStatus);
            }
        }
    }

    /// <summary>True when at least one connected server has sending enabled.</summary>
    public bool HasSendingConnection
    {
        get
        {
            lock (_lock)
            {
                return _entries.Any(static entry => entry.IsConnectedStatus && entry.SendPlays);
            }
        }
    }

    /// <summary>True when at least one server is currently reachable (online) for sending/flushing.</summary>
    public bool HasAnySendableConnection
    {
        get
        {
            lock (_lock)
            {
                return _entries.Any(static entry => entry.Status == ListenBrainzConnectionStatus.Connected);
            }
        }
    }

    public bool HasStoredToken
    {
        get
        {
            lock (_lock)
            {
                return _entries.Count > 0;
            }
        }
    }

    /// <summary>The address last used, to fill the box in with (listenbrainz.org's when there's none).</summary>
    public string LastServerText
    {
        get
        {
            lock (_lock)
            {
                return TryParseServer(_lastServerUrl, out var server)
                    ? server.ToString()
                    : "https://api.listenbrainz.org/";
            }
        }
    }

    /// <summary>Total plays sent across all currently connected servers.</summary>
    public int PlaysSent
    {
        get
        {
            lock (_lock)
            {
                return _entries.Sum(static entry => entry.PlaysSent);
            }
        }
    }

    /// <summary>Total plays waiting across all connected servers' queues.</summary>
    public int WaitingCount
    {
        get
        {
            List<ListenBrainzQueueService> queues;
            lock (_lock)
            {
                queues = _entries.Select(static entry => entry.Queue).ToList();
            }

            return queues.Sum(static queue => queue.Count);
        }
    }

    public ListenBrainzConnectionState? GetConnection(string connectionId)
    {
        if (string.IsNullOrWhiteSpace(connectionId))
        {
            return null;
        }

        lock (_lock)
        {
            var entry = FindEntryLocked(connectionId);
            return entry is null ? null : BuildStateLocked(entry);
        }
    }

    /// <summary>
    /// Returns a defensive copy of the last safely decoded avatar for the primary
    /// server (single-server compatibility overload).
    /// </summary>
    public byte[]? GetCachedAvatar(Uri? avatarUri)
    {
        string? primaryId;
        lock (_lock)
        {
            primaryId = _entries.Count > 0 ? _entries[0].Id : null;
        }

        return primaryId is null ? null : GetCachedAvatar(primaryId, avatarUri);
    }

    /// <summary>
    /// Returns a defensive copy of the last safely decoded avatar for the
    /// specified connection and URL.
    /// </summary>
    public byte[]? GetCachedAvatar(string connectionId, Uri? avatarUri)
    {
        if (string.IsNullOrWhiteSpace(connectionId) || avatarUri is null)
        {
            return null;
        }

        lock (_lock)
        {
            var entry = FindEntryLocked(connectionId);
            return entry?.AvatarCache is { AvatarBytes.Length: > 0 } cache
                   && string.Equals(cache.ServerUrl, entry.ServerUrl, StringComparison.OrdinalIgnoreCase)
                   && string.Equals(cache.AvatarUrl, avatarUri.AbsoluteUri, StringComparison.Ordinal)
                ? cache.AvatarBytes.ToArray()
                : null;
        }
    }

    public void CacheAvatar(Uri avatarUri, byte[] avatarBytes)
    {
        string? primaryId;
        lock (_lock)
        {
            primaryId = _entries.Count > 0 ? _entries[0].Id : null;
        }

        if (primaryId is not null)
        {
            CacheAvatar(primaryId, avatarUri, avatarBytes);
        }
    }

    public void CacheAvatar(string connectionId, Uri avatarUri, byte[] avatarBytes)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(avatarUri);
        ArgumentNullException.ThrowIfNull(avatarBytes);
        if (string.IsNullOrWhiteSpace(connectionId) || avatarBytes.Length is 0 or > MaximumCachedAvatarBytes)
        {
            return;
        }

        CachedListenBrainzAvatar cache;
        string credentialKey;
        lock (_lock)
        {
            var entry = FindEntryLocked(connectionId);
            if (entry is null
                || entry.AvatarUri is not { } currentAvatar
                || !string.Equals(currentAvatar.AbsoluteUri, avatarUri.AbsoluteUri, StringComparison.Ordinal))
            {
                return;
            }

            cache = new CachedListenBrainzAvatar(
                entry.ServerUrl,
                currentAvatar.AbsoluteUri,
                avatarBytes.ToArray());
            entry.AvatarCache = cache;
            credentialKey = GetAvatarCacheCredentialKey(entry.Id);
        }

        TryWriteAvatarCache(credentialKey, cache);
    }

    /// <summary>
    /// Enables or pauses sending plays for one connected server immediately.
    /// </summary>
    public void SetSendPlays(string connectionId, bool enabled)
    {
        ThrowIfDisposed();
        if (string.IsNullOrWhiteSpace(connectionId))
        {
            return;
        }

        var changed = false;
        lock (_lock)
        {
            var entry = FindEntryLocked(connectionId);
            if (entry is not null && entry.SendPlays != enabled)
            {
                entry.SendPlays = enabled;
                PersistStoreLocked();
                changed = true;
            }
        }

        if (changed)
        {
            RaiseStateChanged();
        }
    }

    /// <summary>
    /// Starts an immediate validation check for all connected servers and then
    /// periodic rechecks. Calling this more than once does not create duplicate
    /// monitor loops.
    /// </summary>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await ValidateAsync(cancellationToken);

        lock (_lock)
        {
            if (_monitorTask is not null)
            {
                return;
            }

            _monitorCancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCancellation.Token);
            _monitorTask = MonitorAsync(_monitorCancellation.Token);
        }
    }

    public async Task StopAsync()
    {
        CancellationTokenSource? cancellation;
        Task? monitor;
        lock (_lock)
        {
            cancellation = _monitorCancellation;
            monitor = _monitorTask;
            _monitorCancellation = null;
            _monitorTask = null;
        }

        if (cancellation is null)
        {
            return;
        }

        cancellation.Cancel();
        try
        {
            if (monitor is not null)
            {
                await monitor;
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            cancellation.Dispose();
        }
    }

    /// <summary>
    /// Checks every stored token and refreshes account details (user name, site
    /// name, avatar URL) from each server independently. Outages keep that
    /// server's connection and queued plays in an offline state; a refused token
    /// disconnects only that server and raises <see cref="TokenRevoked"/> once.
    /// </summary>
    public async Task<bool> ValidateAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _validationGate.WaitAsync(cancellationToken);
        try
        {
            List<(string Id, Uri Server, string Token)> targets;
            lock (_lock)
            {
                targets = _entries
                    .Select(static entry => (entry.Id, entry.Server, entry.Token))
                    .ToList();
            }

            if (targets.Count == 0)
            {
                return false;
            }

            var allSucceeded = true;
            foreach (var target in targets)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var ok = await ValidateEntryLockedGateAsync(target.Id, target.Server, target.Token, cancellationToken);
                if (!ok)
                {
                    allSucceeded = false;
                }
            }

            return allSucceeded;
        }
        finally
        {
            _validationGate.Release();
        }
    }

    /// <summary>
    /// Checks the token with the server and keeps it if the server accepts it.
    /// If the same server and user are already connected, updates that connection
    /// in place; otherwise adds a new independent connection alongside any
    /// existing ones. Throws with a message to show when it fails.
    /// </summary>
    public async Task<ListenBrainzAccount> ConnectAsync(string serverText, string token, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (!ListenBrainzClient.TryNormalizeServer(serverText, out var server, out var error))
        {
            throw new ListenBrainzRefusedException(error);
        }

        var cleanToken = NormalizeToken(token)
            ?? throw new ListenBrainzRefusedException(Loc.Get("PasteTheTokenTheServerGaveYou"));

        await _validationGate.WaitAsync(cancellationToken);
        try
        {
            lock (_lock)
            {
                _isConnecting = true;
                _connectingServer = server;
                _lastServerUrl = server.ToString();
                _disconnectedMessage = string.Empty;
            }

            RaiseStateChanged();

            try
            {
                var account = await _client.ValidateTokenAsync(server, cleanToken, cancellationToken);
                var serverUrl = server.ToString();
                var nextAvatarUrl = account.AvatarUri?.ToString() ?? string.Empty;

                string targetId;
                string tokenKey;
                string? avatarKeyToDelete = null;
                lock (_lock)
                {
                    var existing = _entries.FirstOrDefault(entry =>
                        string.Equals(entry.ServerUrl, serverUrl, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(entry.UserName, account.UserName, StringComparison.OrdinalIgnoreCase));

                    if (existing is null && _entries.Count >= MaximumConnections)
                    {
                        throw new ListenBrainzRefusedException(
                            Loc.Get("YouCanConnectAtMostScrobblingServers", MaximumConnections));
                    }

                    targetId = existing?.Id ?? AllocateConnectionIdLocked();
                    tokenKey = GetTokenCredentialKey(targetId);
                }

                _credentialStore.Write(tokenKey, cleanToken);

                lock (_lock)
                {
                    var existing = FindEntryLocked(targetId);
                    if (existing is not null)
                    {
                        var sameServer = string.Equals(existing.ServerUrl, serverUrl, StringComparison.OrdinalIgnoreCase);
                        existing.Server = server;
                        existing.ServerUrl = serverUrl;
                        existing.Token = cleanToken;
                        existing.UserName = account.UserName;
                        existing.SiteName = account.SiteName ?? string.Empty;
                        existing.AvatarUrl = nextAvatarUrl;
                        existing.Status = ListenBrainzConnectionStatus.Connected;
                        existing.Message = string.Empty;
                        existing.IsChecking = false;
                        existing.ServerUnavailableRaised = false;
                        if (!sameServer)
                        {
                            existing.PlaysSent = 0;
                        }

                        if (existing.AvatarCache is not null
                            && (!sameServer
                                || string.IsNullOrEmpty(nextAvatarUrl)
                                || !string.Equals(existing.AvatarCache.AvatarUrl, nextAvatarUrl, StringComparison.Ordinal)))
                        {
                            existing.AvatarCache = null;
                            avatarKeyToDelete = GetAvatarCacheCredentialKey(existing.Id);
                        }
                    }
                    else
                    {
                        var entry = new ConnectionEntry(
                            targetId,
                            server,
                            serverUrl,
                            cleanToken,
                            account.UserName,
                            account.SiteName ?? string.Empty,
                            nextAvatarUrl,
                            playsSent: 0,
                            sendPlays: true,
                            CreateQueueForConnection(targetId))
                        {
                            Status = ListenBrainzConnectionStatus.Connected,
                            IsChecking = false
                        };
                        _entries.Add(entry);
                    }

                    _isConnecting = false;
                    _connectingServer = null;
                    _lastServerUrl = serverUrl;
                    _disconnectedMessage = string.Empty;
                    PersistStoreLocked();
                }

                if (avatarKeyToDelete is not null)
                {
                    TryDeleteAvatarCache(avatarKeyToDelete);
                }

                RaiseStateChanged();
                return account;
            }
            catch (Exception ex)
            {
                lock (_lock)
                {
                    _isConnecting = false;
                    _connectingServer = null;
                    if (_entries.Count == 0)
                    {
                        _disconnectedMessage = ex is OperationCanceledException ? string.Empty : ex.Message;
                    }
                }

                RaiseStateChanged();
                throw;
            }
        }
        finally
        {
            _validationGate.Release();
        }
    }

    /// <summary>Forgets all tokens and waiting plays (single-server compatibility overload).</summary>
    public void Disconnect(string message = "")
    {
        List<string> ids;
        lock (_lock)
        {
            ids = _entries.Select(static entry => entry.Id).ToList();
            if (ids.Count == 0)
            {
                _disconnectedMessage = message;
            }
        }

        if (ids.Count == 0)
        {
            RaiseStateChanged();
            return;
        }

        foreach (var id in ids)
        {
            DisconnectEntryCore(id, message, notifyRevoked: false);
        }
    }

    /// <summary>Forgets one server's token and its waiting plays, leaving other servers intact.</summary>
    public void Disconnect(string connectionId, string message = "")
    {
        if (string.IsNullOrWhiteSpace(connectionId))
        {
            return;
        }

        DisconnectEntryCore(connectionId, message, notifyRevoked: false);
    }

    /// <summary>
    /// Keeps a finished play for one specific connected server whose sending
    /// toggle is enabled.
    /// </summary>
    public bool EnqueueFor(string connectionId, ListenBrainzListen listen)
    {
        ArgumentNullException.ThrowIfNull(listen);
        if (string.IsNullOrWhiteSpace(connectionId))
        {
            return false;
        }

        ListenBrainzQueueService? queue;
        lock (_lock)
        {
            var entry = FindEntryLocked(connectionId);
            queue = entry is { IsConnectedStatus: true, SendPlays: true } ? entry.Queue : null;
        }

        if (queue is null)
        {
            return false;
        }

        queue.Enqueue(listen);
        return true;
    }

    /// <summary>
    /// Keeps a finished play for every connected server whose sending toggle is
    /// enabled (see <see cref="FlushAsync"/>).
    /// </summary>
    public void Enqueue(ListenBrainzListen listen)
    {
        ArgumentNullException.ThrowIfNull(listen);
        List<ListenBrainzQueueService> queues;
        lock (_lock)
        {
            queues = _entries
                .Where(static entry => entry.IsConnectedStatus && entry.SendPlays)
                .Select(static entry => entry.Queue)
                .ToList();
        }

        foreach (var queue in queues)
        {
            queue.Enqueue(listen);
        }
    }

    /// <summary>Sends waiting plays to every reachable server. Returns total plays accepted.</summary>
    public async Task<int> FlushAsync(CancellationToken cancellationToken = default)
    {
        List<(string Id, Uri Server, string Token, ListenBrainzQueueService Queue)> targets;
        lock (_lock)
        {
            targets = _entries
                .Where(static entry => entry.Status != ListenBrainzConnectionStatus.Offline)
                .Select(static entry => (entry.Id, entry.Server, entry.Token, entry.Queue))
                .ToList();
        }

        var totalSent = 0;
        foreach (var target in targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sent = await target.Queue.FlushAsync(async (batch, ct) =>
            {
                try
                {
                    await _client.SubmitListensAsync(target.Server, target.Token, batch, ct);
                }
                catch (ListenBrainzUnauthorizedException)
                {
                    if (IsActiveToken(target.Id, target.Server, target.Token))
                    {
                        DisconnectEntryCore(target.Id, RefusedTokenMessage, notifyRevoked: true);
                    }

                    throw;
                }
                catch (ListenBrainzUnavailableException)
                {
                    if (IsActiveToken(target.Id, target.Server, target.Token))
                    {
                        MarkEntryUnavailable(target.Id, notifyUser: true);
                    }

                    throw;
                }
            }, cancellationToken);

            if (sent > 0)
            {
                CountSent(target.Id, sent);
                totalSent += sent;
            }
        }

        return totalSent;
    }

    /// <summary>Shows the song on one specific reachable, enabled server while it plays.</summary>
    public async Task SetPlayingNowForAsync(string connectionId, ListenBrainzNowPlaying track, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(track);
        if (string.IsNullOrWhiteSpace(connectionId))
        {
            return;
        }

        Uri server;
        string token;
        lock (_lock)
        {
            var entry = FindEntryLocked(connectionId);
            if (entry is null || !entry.SendPlays || entry.Status == ListenBrainzConnectionStatus.Offline)
            {
                return;
            }

            server = entry.Server;
            token = entry.Token;
        }

        await SetPlayingNowSingleAsync(connectionId, server, token, track, cancellationToken);
    }

    /// <summary>Shows the song on every reachable, enabled server while it plays.</summary>
    public async Task SetPlayingNowAsync(ListenBrainzNowPlaying track, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(track);
        List<(string Id, Uri Server, string Token)> targets;
        lock (_lock)
        {
            targets = _entries
                .Where(static entry => entry.SendPlays && entry.Status != ListenBrainzConnectionStatus.Offline)
                .Select(static entry => (entry.Id, entry.Server, entry.Token))
                .ToList();
        }

        foreach (var target in targets)
        {
            await SetPlayingNowSingleAsync(target.Id, target.Server, target.Token, track, cancellationToken);
        }
    }

    private async Task SetPlayingNowSingleAsync(
        string connectionId,
        Uri server,
        string token,
        ListenBrainzNowPlaying track,
        CancellationToken cancellationToken)
    {
        try
        {
            await _client.SetPlayingNowAsync(server, token, track, cancellationToken);
        }
        catch (ListenBrainzUnauthorizedException)
        {
            if (IsActiveToken(connectionId, server, token))
            {
                DisconnectEntryCore(connectionId, RefusedTokenMessage, notifyRevoked: true);
            }
        }
        catch (ListenBrainzUnavailableException)
        {
            if (IsActiveToken(connectionId, server, token))
            {
                MarkEntryUnavailable(connectionId, notifyUser: true);
            }
        }
        catch (Exception ex) when (ex is ListenBrainzRefusedException or OperationCanceledException)
        {
        }
    }

    /// <summary>The primary server's picture (single-server compatibility overload).</summary>
    public Task<byte[]?> DownloadAvatarAsync(CancellationToken cancellationToken = default)
    {
        string? primaryId;
        lock (_lock)
        {
            primaryId = _entries.Count > 0 ? _entries[0].Id : null;
        }

        return primaryId is null
            ? Task.FromResult<byte[]?>(null)
            : DownloadAvatarAsync(primaryId, cancellationToken);
    }

    /// <summary>The account's picture from one connected server, or null when it has none Mystral may show.</summary>
    public async Task<byte[]?> DownloadAvatarAsync(string connectionId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(connectionId))
        {
            return null;
        }

        Uri? avatarUri;
        Uri server;
        string token;
        lock (_lock)
        {
            var entry = FindEntryLocked(connectionId);
            if (entry is null
                || entry.Status is not (ListenBrainzConnectionStatus.Connected or ListenBrainzConnectionStatus.Validating)
                || entry.AvatarUri is null)
            {
                return null;
            }

            avatarUri = entry.AvatarUri;
            server = entry.Server;
            token = entry.Token;
        }

        try
        {
            return await _client.DownloadAvatarAsync(avatarUri, server, token, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _lifetimeCancellation.Cancel();
        _monitorCancellation?.Cancel();
        try
        {
            _monitorTask?.GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
        }

        _monitorCancellation?.Dispose();
        _lifetimeCancellation.Dispose();
        if (_ownsClient)
        {
            _client.Dispose();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        await StopAsync();
        Dispose();
    }

    internal static string FormatOfflineMessage(string host)
    {
        var label = string.IsNullOrWhiteSpace(host) ? Loc.Get("TheScrobblingServer") : host.Trim();
        return Loc.Get("MightBeOfflineMystralKeptYourConnection", label);
    }

    internal static string GetTokenCredentialKey(string connectionId) =>
        string.Equals(connectionId, LegacyConnectionId, StringComparison.Ordinal)
            ? TokenCredentialKey
            : $"listenbrainz.token.v2.{connectionId}";

    internal static string GetAvatarCacheCredentialKey(string connectionId) =>
        string.Equals(connectionId, LegacyConnectionId, StringComparison.Ordinal)
            ? AvatarCacheCredentialKey
            : $"listenbrainz.avatar-cache.v2.{connectionId}";

    private async Task<bool> ValidateEntryLockedGateAsync(
        string connectionId,
        Uri server,
        string token,
        CancellationToken cancellationToken)
    {
        ListenBrainzConnectionStatus previousStatus;
        string previousMessage;
        lock (_lock)
        {
            var entry = FindEntryLocked(connectionId);
            if (entry is null || !IsActiveTokenLocked(entry, server, token))
            {
                return false;
            }

            previousStatus = entry.Status;
            previousMessage = entry.Message;
            entry.IsChecking = true;
            if (entry.IsConnectedStatus)
            {
                entry.Message = string.Empty;
            }
            else
            {
                entry.Status = ListenBrainzConnectionStatus.Validating;
            }
        }

        RaiseStateChanged();

        try
        {
            var account = await _client.ValidateTokenAsync(server, token, cancellationToken);
            string? recoveredHost = null;
            string? avatarKeyToDelete = null;
            lock (_lock)
            {
                var entry = FindEntryLocked(connectionId);
                if (entry is null || !IsActiveTokenLocked(entry, server, token))
                {
                    return false;
                }

                var nextSiteName = account.SiteName ?? string.Empty;
                var nextAvatarUrl = account.AvatarUri?.ToString() ?? string.Empty;
                var changed = !string.Equals(entry.UserName, account.UserName, StringComparison.Ordinal)
                    || !string.Equals(entry.SiteName, nextSiteName, StringComparison.Ordinal)
                    || !string.Equals(entry.AvatarUrl, nextAvatarUrl, StringComparison.Ordinal);
                if (changed)
                {
                    entry.UserName = account.UserName;
                    entry.SiteName = nextSiteName;
                    entry.AvatarUrl = nextAvatarUrl;
                    PersistStoreLocked();
                }

                if (entry.AvatarCache is not null
                    && (string.IsNullOrEmpty(nextAvatarUrl)
                        || !string.Equals(entry.AvatarCache.AvatarUrl, nextAvatarUrl, StringComparison.Ordinal)
                        || !string.Equals(entry.AvatarCache.ServerUrl, entry.ServerUrl, StringComparison.OrdinalIgnoreCase)))
                {
                    entry.AvatarCache = null;
                    avatarKeyToDelete = GetAvatarCacheCredentialKey(entry.Id);
                }

                if (entry.Status == ListenBrainzConnectionStatus.Offline) recoveredHost = entry.Host;
                entry.Status = ListenBrainzConnectionStatus.Connected;
                entry.Message = string.Empty;
                entry.IsChecking = false;
                entry.ServerUnavailableRaised = false;
            }

            if (avatarKeyToDelete is not null)
            {
                TryDeleteAvatarCache(avatarKeyToDelete);
            }

            RaiseStateChanged();
            if (recoveredHost != null) BackOnline?.Invoke(recoveredHost);
            return true;
        }
        catch (ListenBrainzUnauthorizedException)
        {
            if (IsActiveToken(connectionId, server, token))
            {
                DisconnectEntryCore(connectionId, RefusedTokenMessage, notifyRevoked: true);
            }

            return false;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            lock (_lock)
            {
                var entry = FindEntryLocked(connectionId);
                if (entry is not null && IsActiveTokenLocked(entry, server, token))
                {
                    entry.Status = previousStatus;
                    entry.Message = previousMessage;
                    entry.IsChecking = false;
                }
            }

            RaiseStateChanged();
            throw;
        }
        catch (Exception)
        {
            if (IsActiveToken(connectionId, server, token))
            {
                MarkEntryUnavailable(connectionId, notifyUser: true);
            }

            return false;
        }
    }

    private async Task MonitorAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(_options.StatusPollInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                if (HasStoredToken)
                {
                    await ValidateAsync(cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void DisconnectEntryCore(string connectionId, string message, bool notifyRevoked)
    {
        string host;
        string tokenKey;
        string avatarKey;
        ListenBrainzQueueService? queue;
        bool removed;
        lock (_lock)
        {
            var index = _entries.FindIndex(entry =>
                string.Equals(entry.Id, connectionId, StringComparison.Ordinal));
            if (index < 0)
            {
                return;
            }

            var entry = _entries[index];
            removed = true;
            host = entry.Host;
            tokenKey = GetTokenCredentialKey(entry.Id);
            avatarKey = GetAvatarCacheCredentialKey(entry.Id);
            queue = entry.Queue;
            _lastServerUrl = entry.ServerUrl;
            _entries.RemoveAt(index);
            if (_entries.Count == 0)
            {
                _disconnectedMessage = message;
            }

            PersistStoreLocked();
        }

        if (!removed)
        {
            return;
        }

        try
        {
            _credentialStore.Delete(tokenKey);
        }
        catch
        {
        }

        TryDeleteAvatarCache(avatarKey);
        queue?.Clear();
        RaiseStateChanged();

        if (notifyRevoked)
        {
            RaiseTokenRevoked(new ListenBrainzTokenRevokedEventArgs(
                host,
                string.IsNullOrWhiteSpace(message) ? RefusedTokenMessage : message,
                connectionId));
        }
    }

    private void MarkEntryUnavailable(string connectionId, bool notifyUser)
    {
        string host;
        string offlineMessage;
        var raiseUnavailable = false;
        lock (_lock)
        {
            var entry = FindEntryLocked(connectionId);
            if (entry is null)
            {
                return;
            }

            host = entry.Host;
            offlineMessage = FormatOfflineMessage(host);
            entry.Status = ListenBrainzConnectionStatus.Offline;
            entry.Message = offlineMessage;
            entry.IsChecking = false;

            if (notifyUser && !entry.ServerUnavailableRaised)
            {
                entry.ServerUnavailableRaised = true;
                raiseUnavailable = true;
            }
        }

        RaiseStateChanged();
        if (raiseUnavailable)
        {
            RaiseServerUnavailable(new ListenBrainzServerUnavailableEventArgs(host, offlineMessage, connectionId));
        }
    }

    private void CountSent(string connectionId, int sent)
    {
        if (sent <= 0)
        {
            return;
        }

        var updated = false;
        lock (_lock)
        {
            var entry = FindEntryLocked(connectionId);
            if (entry is null)
            {
                return;
            }

            entry.PlaysSent += sent;
            entry.ServerUnavailableRaised = false;
            PersistStoreLocked();
            updated = true;
        }

        if (updated)
        {
            RaiseStateChanged();
        }
    }

    private bool IsActiveToken(string connectionId, Uri server, string token)
    {
        lock (_lock)
        {
            var entry = FindEntryLocked(connectionId);
            return entry is not null && IsActiveTokenLocked(entry, server, token);
        }
    }

    private static bool IsActiveTokenLocked(ConnectionEntry entry, Uri server, string token)
    {
        return string.Equals(entry.Token, token, StringComparison.Ordinal)
               && string.Equals(entry.ServerUrl, server.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    private ConnectionEntry? FindEntryLocked(string connectionId)
    {
        return _entries.FirstOrDefault(entry =>
            string.Equals(entry.Id, connectionId, StringComparison.Ordinal));
    }

    private string AllocateConnectionIdLocked()
    {
        if (_entries.All(static entry => !string.Equals(entry.Id, LegacyConnectionId, StringComparison.Ordinal)))
        {
            return LegacyConnectionId;
        }

        while (true)
        {
            var candidate = Guid.NewGuid().ToString("N")[..12];
            if (_entries.All(entry => !string.Equals(entry.Id, candidate, StringComparison.Ordinal)))
            {
                return candidate;
            }
        }
    }

    private ListenBrainzQueueService CreateQueueForConnection(string connectionId)
    {
        if (string.Equals(connectionId, LegacyConnectionId, StringComparison.Ordinal))
        {
            return _defaultQueue;
        }

        return new ListenBrainzQueueService(
            Path.Combine(_queueDirectory, $"listenbrainz-listens-{connectionId}.json"));
    }

    private static ListenBrainzConnectionState BuildStateLocked(ConnectionEntry entry)
    {
        return new ListenBrainzConnectionState(
            entry.Status,
            entry.Server,
            entry.UserName,
            NullIfEmpty(entry.SiteName),
            entry.AvatarUri,
            entry.Message,
            entry.IsChecking,
            entry.Id,
            entry.PlaysSent,
            entry.Queue.Count,
            entry.SendPlays);
    }

    private void LoadStoredConnections(bool legacyInitialSendPlays)
    {
        var store = ReadStoreFile();
        _lastServerUrl = store.LastServerUrl;

        var recordsToLoad = new List<(StoredConnectionRecord Record, bool IsLegacy)>();
        if (store.Version >= CurrentFileVersion && store.Connections is not null)
        {
            foreach (var record in store.Connections)
            {
                if (record is not null)
                {
                    recordsToLoad.Add((record, false));
                }
            }
        }
        else if (!string.IsNullOrWhiteSpace(store.ServerUrl))
        {
            recordsToLoad.Add((new StoredConnectionRecord
            {
                Id = LegacyConnectionId,
                ServerUrl = store.ServerUrl,
                UserName = store.UserName,
                SiteName = store.SiteName,
                AvatarUrl = store.AvatarUrl,
                PlaysSent = store.PlaysSent,
                SendPlays = legacyInitialSendPlays
            }, true));
            if (string.IsNullOrWhiteSpace(_lastServerUrl))
            {
                _lastServerUrl = store.ServerUrl;
            }
        }

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (record, _) in recordsToLoad)
        {
            var id = string.IsNullOrWhiteSpace(record.Id) ? LegacyConnectionId : record.Id.Trim();
            if (!IsValidConnectionId(id) || !seenIds.Add(id))
            {
                continue;
            }

            if (!TryParseServer(record.ServerUrl, out var server))
            {
                continue;
            }

            string? token;
            try
            {
                token = NormalizeToken(_credentialStore.Read(GetTokenCredentialKey(id)));
            }
            catch
            {
                token = null;
            }

            if (token is null)
            {
                continue;
            }

            CachedListenBrainzAvatar? avatarCache = null;
            var avatarKey = GetAvatarCacheCredentialKey(id);
            try
            {
                avatarCache = TryReadAvatarCache(avatarKey);
            }
            catch
            {
                TryDeleteAvatarCache(avatarKey);
            }

            var entry = new ConnectionEntry(
                id,
                server,
                server.ToString(),
                token,
                record.UserName ?? string.Empty,
                record.SiteName ?? string.Empty,
                record.AvatarUrl ?? string.Empty,
                Math.Max(0, record.PlaysSent),
                record.SendPlays,
                CreateQueueForConnection(id))
            {
                AvatarCache = avatarCache,
                Status = ListenBrainzConnectionStatus.Validating,
                IsChecking = true
            };
            _entries.Add(entry);
            if (string.IsNullOrWhiteSpace(_lastServerUrl))
            {
                _lastServerUrl = entry.ServerUrl;
            }
        }
    }

    private static bool IsValidConnectionId(string id)
    {
        return id.Length is > 0 and <= 32
               && id.All(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    }

    private static bool TryParseServer(string? serverUrl, out Uri server)
    {
        return ListenBrainzClient.TryNormalizeServer(serverUrl, out server, out _)
               && !string.IsNullOrWhiteSpace(serverUrl);
    }

    private void RaiseStateChanged()
    {
        foreach (EventHandler handler in StateChanged?.GetInvocationList() ?? [])
        {
            try
            {
                handler(this, EventArgs.Empty);
            }
            catch
            {
                // A presentation subscriber must not corrupt connection state.
            }
        }
    }

    private void RaiseTokenRevoked(ListenBrainzTokenRevokedEventArgs args)
    {
        foreach (EventHandler<ListenBrainzTokenRevokedEventArgs> handler
                 in TokenRevoked?.GetInvocationList() ?? [])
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

    private void RaiseServerUnavailable(ListenBrainzServerUnavailableEventArgs args)
    {
        foreach (EventHandler<ListenBrainzServerUnavailableEventArgs> handler
                 in ServerUnavailable?.GetInvocationList() ?? [])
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

    private CachedListenBrainzAvatar? TryReadAvatarCache(string credentialKey)
    {
        var json = _credentialStore.Read(credentialKey);
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        if (json.Length > (MaximumCachedAvatarBytes * 2) + 16_384)
        {
            throw new InvalidDataException("The protected scrobbling avatar cache is too large.");
        }

        var value = JsonSerializer.Deserialize<CachedAvatarData>(json)
            ?? throw new InvalidDataException("The protected scrobbling avatar cache is invalid.");
        if (value.ServerUrl.Length > 2048
            || value.AvatarUrl.Length > 2048
            || value.AvatarBytes.Length > MaximumCachedAvatarBytes)
        {
            throw new InvalidDataException("The protected scrobbling avatar cache is invalid.");
        }

        return new CachedListenBrainzAvatar(
            value.ServerUrl,
            value.AvatarUrl,
            value.AvatarBytes.ToArray());
    }

    private void TryWriteAvatarCache(string credentialKey, CachedListenBrainzAvatar cache)
    {
        try
        {
            _credentialStore.Write(
                credentialKey,
                JsonSerializer.Serialize(new CachedAvatarData
                {
                    ServerUrl = cache.ServerUrl,
                    AvatarUrl = cache.AvatarUrl,
                    AvatarBytes = cache.AvatarBytes
                }));
        }
        catch
        {
            // Presentation cache failures never affect the token or queue.
        }
    }

    private void TryDeleteAvatarCache(string credentialKey)
    {
        try
        {
            _credentialStore.Delete(credentialKey);
        }
        catch
        {
        }
    }

    private static void ValidateOptions(ListenBrainzConnectionOptions options)
    {
        if (options.StatusPollInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Status poll interval must be positive.");
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    private static string? NormalizeToken(string? token)
    {
        var value = token?.Trim();
        return string.IsNullOrEmpty(value) || value.Length > 1024 || value.Any(char.IsWhiteSpace) ? null : value;
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private ConnectionStoreFile ReadStoreFile()
    {
        try
        {
            return File.Exists(_connectionPath)
                ? JsonSerializer.Deserialize<ConnectionStoreFile>(File.ReadAllText(_connectionPath), JsonOptions) ?? new ConnectionStoreFile()
                : new ConnectionStoreFile();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new ConnectionStoreFile();
        }
    }

    private void PersistStoreLocked()
    {
        var store = new ConnectionStoreFile
        {
            Version = CurrentFileVersion,
            LastServerUrl = _lastServerUrl,
            Connections = _entries.Select(static entry => new StoredConnectionRecord
            {
                Id = entry.Id,
                ServerUrl = entry.ServerUrl,
                UserName = entry.UserName,
                SiteName = entry.SiteName,
                AvatarUrl = entry.AvatarUrl,
                PlaysSent = entry.PlaysSent,
                SendPlays = entry.SendPlays
            }).ToList()
        };

        try
        {
            var directory = Path.GetDirectoryName(_connectionPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var temporaryPath = _connectionPath + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(store, JsonOptions));
            File.Move(temporaryPath, _connectionPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Only presentation and sent counts are lost; tokens are safe.
        }
    }

    private sealed class ConnectionEntry(
        string id,
        Uri server,
        string serverUrl,
        string token,
        string userName,
        string siteName,
        string avatarUrl,
        int playsSent,
        bool sendPlays,
        ListenBrainzQueueService queue)
    {
        public string Id { get; } = id;
        public Uri Server { get; set; } = server;
        public string ServerUrl { get; set; } = serverUrl;
        public string Token { get; set; } = token;
        public string UserName { get; set; } = userName;
        public string SiteName { get; set; } = siteName;
        public string AvatarUrl { get; set; } = avatarUrl;
        public int PlaysSent { get; set; } = playsSent;
        public bool SendPlays { get; set; } = sendPlays;
        public ListenBrainzQueueService Queue { get; } = queue;
        public CachedListenBrainzAvatar? AvatarCache { get; set; }
        public ListenBrainzConnectionStatus Status { get; set; } = ListenBrainzConnectionStatus.Connected;
        public string Message { get; set; } = string.Empty;
        public bool IsChecking { get; set; }
        public bool ServerUnavailableRaised { get; set; }

        public bool IsConnectedStatus => Status is ListenBrainzConnectionStatus.Connected
            or ListenBrainzConnectionStatus.Offline
            or ListenBrainzConnectionStatus.Validating;

        public string Host => !string.IsNullOrWhiteSpace(SiteName)
            ? SiteName
            : Server.IsDefaultPort ? Server.Host : $"{Server.Host}:{Server.Port}";

        public Uri? AvatarUri => Uri.TryCreate(AvatarUrl, UriKind.Absolute, out var avatar)
                                 && ListenBrainzClient.IsSafeAvatarUri(avatar, Server)
            ? avatar
            : null;
    }

    private sealed record ConnectionStoreFile
    {
        public int Version { get; init; }
        public string LastServerUrl { get; init; } = string.Empty;
        public List<StoredConnectionRecord>? Connections { get; init; }

        // Legacy v1 single-connection fields kept for automatic read migration.
        public string ServerUrl { get; init; } = string.Empty;
        public string UserName { get; init; } = string.Empty;
        public string SiteName { get; init; } = string.Empty;
        public string AvatarUrl { get; init; } = string.Empty;
        public int PlaysSent { get; init; }
    }

    private sealed record StoredConnectionRecord
    {
        public string Id { get; init; } = string.Empty;
        public string ServerUrl { get; init; } = string.Empty;
        public string UserName { get; init; } = string.Empty;
        public string SiteName { get; init; } = string.Empty;
        public string AvatarUrl { get; init; } = string.Empty;
        public int PlaysSent { get; init; }
        public bool SendPlays { get; init; } = true;
    }

    private sealed record CachedListenBrainzAvatar(string ServerUrl, string AvatarUrl, byte[] AvatarBytes);

    private sealed class CachedAvatarData
    {
        public string ServerUrl { get; init; } = string.Empty;
        public string AvatarUrl { get; init; } = string.Empty;
        public byte[] AvatarBytes { get; init; } = [];
    }
}
