using System.IO;
using System.Text.Json;
using Mystral.Configuration;
using Mystral.Models;

namespace Mystral.Services;

/// <summary>
/// Mystral's connection to a ListenBrainz-compatible scrobbling server
/// (Settings → Scrobbling): listenbrainz.org, or any server that speaks its
/// API, such as a personal website. Someone pastes the server's address and a
/// token the server gave them; once the server accepts it, finished plays and
/// the song playing now go there until they disconnect.
///
/// The token is kept only in the DPAPI store (<see cref="TokenCredentialKey"/>)
/// and only this class and <see cref="ListenBrainzClient"/> see it; the UI
/// reads the token-free <see cref="State"/>. The rest of the connection (the
/// server, whose account it is, how many plays were sent) is in
/// <c>listenbrainz-connection.json</c> in the local app data folder, not in
/// settings.json, so sending a play never rewrites the settings.
/// It is independent of the globe link.
/// </summary>
public sealed class ListenBrainzConnectionService : IDisposable, IAsyncDisposable
{
    internal const string TokenCredentialKey = "listenbrainz.token.v1";
    internal const string AvatarCacheCredentialKey = "listenbrainz.avatar-cache.v1";
    internal const int MaximumCachedAvatarBytes = ListenBrainzClient.MaximumAvatarBytes;
    public const string RefusedTokenMessage = "Disconnected: the server refused the token.";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly ISecureCredentialStore _credentialStore;
    private readonly ListenBrainzClient _client;
    private readonly bool _ownsClient;
    private readonly ListenBrainzQueueService _queue;
    private readonly string _connectionPath;
    private readonly ListenBrainzConnectionOptions _options;
    private readonly object _lock = new();
    private readonly SemaphoreSlim _validationGate = new(1, 1);
    private readonly CancellationTokenSource _lifetimeCancellation = new();
    private CancellationTokenSource? _monitorCancellation;
    private Task? _monitorTask;
    private string? _token;
    private ConnectionFile _connection;
    private CachedListenBrainzAvatar? _avatarCache;
    private ListenBrainzConnectionState _state;
    private bool _serverUnavailableRaised;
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
            options: options)
    {
    }

    internal ListenBrainzConnectionService(
        ISecureCredentialStore credentialStore,
        ListenBrainzClient client,
        ListenBrainzQueueService queue,
        string connectionPath,
        bool ownsClient = false,
        ListenBrainzConnectionOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(credentialStore);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(queue);
        _credentialStore = credentialStore;
        _client = client;
        _queue = queue;
        _connectionPath = connectionPath;
        _ownsClient = ownsClient;
        _options = options ?? new ListenBrainzConnectionOptions();
        ValidateOptions(_options);
        _connection = ReadConnectionFile();

        try
        {
            _token = NormalizeToken(_credentialStore.Read(TokenCredentialKey));
        }
        catch
        {
            _token = null;
        }

        if (_token is not null && TryServer(out var server))
        {
            try
            {
                _avatarCache = TryReadAvatarCache();
            }
            catch
            {
                _avatarCache = null;
                TryDeleteAvatarCache();
            }

            _state = new ListenBrainzConnectionState(
                ListenBrainzConnectionStatus.Validating,
                server,
                _connection.UserName,
                NullIfEmpty(_connection.SiteName),
                AvatarOf(server),
                IsChecking: true);
        }
        else
        {
            _state = new ListenBrainzConnectionState(
                ListenBrainzConnectionStatus.Disconnected,
                TryServer(out var last) ? last : null);
        }
    }

    /// <summary>Raised on whichever thread changed the state.</summary>
    public event EventHandler? StateChanged;

    /// <summary>
    /// Raised once when a stored token is rejected by the server. Manual
    /// disconnecting does not raise this event.
    /// </summary>
    public event EventHandler<ListenBrainzTokenRevokedEventArgs>? TokenRevoked;

    /// <summary>
    /// Raised once per outage. A successful validation or submission resets the
    /// warning so a later, distinct outage can be surfaced.
    /// </summary>
    public event EventHandler<ListenBrainzServerUnavailableEventArgs>? ServerUnavailable;

    public ListenBrainzConnectionState State
    {
        get
        {
            lock (_lock)
            {
                return _state;
            }
        }
    }

    public bool IsConnected => State.IsConnected;

    public bool HasStoredToken
    {
        get
        {
            lock (_lock)
            {
                return _token is not null && TryServer(out _);
            }
        }
    }

    /// <summary>The address last used, to fill the box in with (listenbrainz.org's when there's none).</summary>
    public string LastServerText => TryServer(out var server) ? server.ToString() : "https://api.listenbrainz.org/";

    /// <summary>Plays the server has taken since connecting.</summary>
    public int PlaysSent
    {
        get
        {
            lock (_lock)
            {
                return _connection.PlaysSent;
            }
        }
    }

    public int WaitingCount => _queue.Count;

    /// <summary>
    /// Returns a defensive copy of the last safely decoded avatar for this exact
    /// server and URL. The cache lives in the same current-user DPAPI store as
    /// the token so it stays available while offline.
    /// </summary>
    public byte[]? GetCachedAvatar(Uri? avatarUri)
    {
        if (avatarUri is null)
        {
            return null;
        }

        lock (_lock)
        {
            return _avatarCache is { AvatarBytes.Length: > 0 } cache
                   && string.Equals(cache.ServerUrl, _connection.ServerUrl, StringComparison.OrdinalIgnoreCase)
                   && string.Equals(cache.AvatarUrl, avatarUri.AbsoluteUri, StringComparison.Ordinal)
                ? cache.AvatarBytes.ToArray()
                : null;
        }
    }

    public void CacheAvatar(Uri avatarUri, byte[] avatarBytes)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(avatarUri);
        ArgumentNullException.ThrowIfNull(avatarBytes);
        if (avatarBytes.Length is 0 or > MaximumCachedAvatarBytes)
        {
            return;
        }

        CachedListenBrainzAvatar cache;
        lock (_lock)
        {
            if (_token is null
                || _state.AvatarUri is not { } currentAvatar
                || !string.Equals(currentAvatar.AbsoluteUri, avatarUri.AbsoluteUri, StringComparison.Ordinal))
            {
                return;
            }

            cache = new CachedListenBrainzAvatar(
                _connection.ServerUrl,
                currentAvatar.AbsoluteUri,
                avatarBytes.ToArray());
            _avatarCache = cache;
        }

        TryWriteAvatarCache(cache);
    }

    /// <summary>
    /// Starts an immediate validation check and then periodic rechecks. Calling
    /// this more than once does not create duplicate monitor loops.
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
    /// Checks the stored token and refreshes account details (user name, site
    /// name, avatar URL) from the server. Outages keep the connection and queued
    /// plays in an offline state; a refused token disconnects and raises
    /// <see cref="TokenRevoked"/> once.
    /// </summary>
    public async Task<bool> ValidateAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _validationGate.WaitAsync(cancellationToken);
        try
        {
            if (!TryConnection(out var server, out var token))
            {
                var lastServer = TryServer(out var last) ? last : null;
                if (State.Status != ListenBrainzConnectionStatus.Disconnected)
                {
                    SetState(new ListenBrainzConnectionState(ListenBrainzConnectionStatus.Disconnected, lastServer));
                }

                return false;
            }

            var previous = State;
            SetState(previous.IsConnected
                ? previous with { IsChecking = true, Message = string.Empty }
                : new ListenBrainzConnectionState(
                    ListenBrainzConnectionStatus.Validating,
                    server,
                    previous.UserName,
                    previous.SiteName,
                    previous.AvatarUri,
                    IsChecking: true));

            try
            {
                var account = await _client.ValidateTokenAsync(server, token, cancellationToken);
                var clearAvatarCache = false;
                lock (_lock)
                {
                    if (!IsActiveTokenLocked(server, token))
                    {
                        return false;
                    }

                    var nextSiteName = account.SiteName ?? string.Empty;
                    var nextAvatarUrl = account.AvatarUri?.ToString() ?? string.Empty;
                    var changed = !string.Equals(_connection.UserName, account.UserName, StringComparison.Ordinal)
                        || !string.Equals(_connection.SiteName, nextSiteName, StringComparison.Ordinal)
                        || !string.Equals(_connection.AvatarUrl, nextAvatarUrl, StringComparison.Ordinal);
                    if (changed)
                    {
                        _connection = _connection with
                        {
                            UserName = account.UserName,
                            SiteName = nextSiteName,
                            AvatarUrl = nextAvatarUrl
                        };
                        WriteConnectionFile(_connection);
                    }

                    if (_avatarCache is not null
                        && (string.IsNullOrEmpty(nextAvatarUrl)
                            || !string.Equals(_avatarCache.AvatarUrl, nextAvatarUrl, StringComparison.Ordinal)
                            || !string.Equals(_avatarCache.ServerUrl, _connection.ServerUrl, StringComparison.OrdinalIgnoreCase)))
                    {
                        _avatarCache = null;
                        clearAvatarCache = true;
                    }

                    _serverUnavailableRaised = false;
                }

                if (clearAvatarCache)
                {
                    TryDeleteAvatarCache();
                }

                SetState(new ListenBrainzConnectionState(
                    ListenBrainzConnectionStatus.Connected,
                    server,
                    account.UserName,
                    account.SiteName,
                    account.AvatarUri,
                    IsChecking: false));
                return true;
            }
            catch (ListenBrainzUnauthorizedException)
            {
                if (IsActiveToken(server, token))
                {
                    DisconnectCore(RefusedTokenMessage, notifyRevoked: true);
                }

                return false;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                if (IsActiveToken(server, token))
                {
                    SetState(previous with { IsChecking = false });
                }

                throw;
            }
            catch (Exception)
            {
                if (IsActiveToken(server, token))
                {
                    MarkServerUnavailable(notifyUser: true);
                }

                return false;
            }
        }
        finally
        {
            _validationGate.Release();
        }
    }

    /// <summary>
    /// Checks the token with the server and keeps it if the server accepts it.
    /// Throws with a message to show when it doesn't (the state goes back to
    /// disconnected).
    /// </summary>
    public async Task<ListenBrainzAccount> ConnectAsync(string serverText, string token, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (!ListenBrainzClient.TryNormalizeServer(serverText, out var server, out var error))
        {
            throw new ListenBrainzRefusedException(error);
        }

        var cleanToken = NormalizeToken(token)
            ?? throw new ListenBrainzRefusedException("Paste the token the server gave you.");

        await _validationGate.WaitAsync(cancellationToken);
        try
        {
            SetState(new ListenBrainzConnectionState(ListenBrainzConnectionStatus.Connecting, server, IsChecking: true));
            try
            {
                var account = await _client.ValidateTokenAsync(server, cleanToken, cancellationToken);
                _credentialStore.Write(TokenCredentialKey, cleanToken);
                var clearAvatarCache = false;
                lock (_lock)
                {
                    var sameServer = string.Equals(_connection.ServerUrl, server.ToString(), StringComparison.OrdinalIgnoreCase);
                    var nextAvatarUrl = account.AvatarUri?.ToString() ?? string.Empty;
                    _token = cleanToken;
                    _serverUnavailableRaised = false;
                    _connection = new ConnectionFile
                    {
                        ServerUrl = server.ToString(),
                        UserName = account.UserName,
                        SiteName = account.SiteName ?? string.Empty,
                        AvatarUrl = nextAvatarUrl,
                        PlaysSent = sameServer ? _connection.PlaysSent : 0
                    };
                    if (_avatarCache is not null
                        && (!sameServer
                            || string.IsNullOrEmpty(nextAvatarUrl)
                            || !string.Equals(_avatarCache.AvatarUrl, nextAvatarUrl, StringComparison.Ordinal)))
                    {
                        _avatarCache = null;
                        clearAvatarCache = true;
                    }

                    WriteConnectionFile(_connection);
                }

                if (clearAvatarCache)
                {
                    TryDeleteAvatarCache();
                }

                SetState(new ListenBrainzConnectionState(
                    ListenBrainzConnectionStatus.Connected,
                    server,
                    account.UserName,
                    account.SiteName,
                    account.AvatarUri,
                    IsChecking: false));
                return account;
            }
            catch (Exception ex)
            {
                SetState(new ListenBrainzConnectionState(
                    ListenBrainzConnectionStatus.Disconnected,
                    server,
                    Message: ex is OperationCanceledException ? string.Empty : ex.Message,
                    IsChecking: false));
                throw;
            }
        }
        finally
        {
            _validationGate.Release();
        }
    }

    /// <summary>Forgets the token and the plays still waiting for the server.</summary>
    public void Disconnect(string message = "")
    {
        DisconnectCore(message, notifyRevoked: false);
    }

    /// <summary>Keeps a finished play until the server has it (see <see cref="FlushAsync"/>).</summary>
    public void Enqueue(ListenBrainzListen listen)
    {
        if (IsConnected)
        {
            _queue.Enqueue(listen);
        }
    }

    /// <summary>Sends the waiting plays. Returns how many the server took.</summary>
    public async Task<int> FlushAsync(CancellationToken cancellationToken = default)
    {
        if (!TryConnection(out var server, out var token) || State.IsOffline)
        {
            return 0;
        }

        var sent = await _queue.FlushAsync(async (batch, ct) =>
        {
            try
            {
                await _client.SubmitListensAsync(server, token, batch, ct);
            }
            catch (ListenBrainzUnauthorizedException)
            {
                if (IsActiveToken(server, token))
                {
                    DisconnectCore(RefusedTokenMessage, notifyRevoked: true);
                }

                throw;
            }
            catch (ListenBrainzUnavailableException)
            {
                if (IsActiveToken(server, token))
                {
                    MarkServerUnavailable(notifyUser: true);
                }

                throw;
            }
        }, cancellationToken);
        CountSent(sent);
        return sent;
    }

    /// <summary>Shows the song on the server while it plays. Failures are ignored: it lapses there on its own.</summary>
    public async Task SetPlayingNowAsync(ListenBrainzNowPlaying track, CancellationToken cancellationToken = default)
    {
        if (!TryConnection(out var server, out var token) || State.IsOffline)
        {
            return;
        }

        try
        {
            await _client.SetPlayingNowAsync(server, token, track, cancellationToken);
        }
        catch (ListenBrainzUnauthorizedException)
        {
            if (IsActiveToken(server, token))
            {
                DisconnectCore(RefusedTokenMessage, notifyRevoked: true);
            }
        }
        catch (ListenBrainzUnavailableException)
        {
            if (IsActiveToken(server, token))
            {
                MarkServerUnavailable(notifyUser: true);
            }
        }
        catch (Exception ex) when (ex is ListenBrainzRefusedException or OperationCanceledException)
        {
        }
    }

    /// <summary>The account's picture from the server, or null when it has none Mystral may show.</summary>
    public async Task<byte[]?> DownloadAvatarAsync(CancellationToken cancellationToken = default)
    {
        var state = State;
        if (state.Status is not (ListenBrainzConnectionStatus.Connected or ListenBrainzConnectionStatus.Validating)
            || state.AvatarUri is null
            || !TryConnection(out var server, out var token))
        {
            return null;
        }

        try
        {
            return await _client.DownloadAvatarAsync(state.AvatarUri, server, token, cancellationToken);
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
        var label = string.IsNullOrWhiteSpace(host) ? "The scrobbling server" : host.Trim();
        return $"{label} might be offline. Mystral kept your connection and will check again automatically. Plays will be queued until it returns.";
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

    private void DisconnectCore(string message, bool notifyRevoked)
    {
        Uri? server;
        string host;
        bool hadToken;
        lock (_lock)
        {
            hadToken = _token is not null;
            host = _state.Host;
            _token = null;
            _avatarCache = null;
            _serverUnavailableRaised = false;
            TryServer(out server);
            if (string.IsNullOrWhiteSpace(host) && server is not null)
            {
                host = server.IsDefaultPort ? server.Host : $"{server.Host}:{server.Port}";
            }

            _connection = new ConnectionFile { ServerUrl = _connection.ServerUrl };
            WriteConnectionFile(_connection);
        }

        try
        {
            _credentialStore.Delete(TokenCredentialKey);
        }
        catch
        {
            // The token is already forgotten in memory; a stale protected copy
            // is replaced on the next connect.
        }

        TryDeleteAvatarCache();
        _queue.Clear();
        SetState(new ListenBrainzConnectionState(ListenBrainzConnectionStatus.Disconnected, server, Message: message));

        if (notifyRevoked && hadToken)
        {
            RaiseTokenRevoked(new ListenBrainzTokenRevokedEventArgs(
                host,
                string.IsNullOrWhiteSpace(message) ? RefusedTokenMessage : message));
        }
    }

    private void MarkServerUnavailable(bool notifyUser)
    {
        ListenBrainzConnectionState offlineState;
        string host;
        string offlineMessage;
        var raiseUnavailable = false;
        lock (_lock)
        {
            if (_token is null || !TryServer(out var server))
            {
                return;
            }

            var siteName = NullIfEmpty(_connection.SiteName);
            host = siteName is { Length: > 0 }
                ? siteName
                : server.IsDefaultPort ? server.Host : $"{server.Host}:{server.Port}";
            offlineMessage = FormatOfflineMessage(host);
            offlineState = new ListenBrainzConnectionState(
                ListenBrainzConnectionStatus.Offline,
                server,
                _connection.UserName,
                siteName,
                AvatarOf(server),
                Message: offlineMessage,
                IsChecking: false);

            if (notifyUser && !_serverUnavailableRaised)
            {
                _serverUnavailableRaised = true;
                raiseUnavailable = true;
            }
        }

        SetState(offlineState);
        if (raiseUnavailable)
        {
            RaiseServerUnavailable(new ListenBrainzServerUnavailableEventArgs(host, offlineMessage));
        }
    }

    private bool TryConnection(out Uri server, out string token)
    {
        lock (_lock)
        {
            token = _token ?? string.Empty;
            if (_token is null || !TryServer(out server))
            {
                server = null!;
                return false;
            }

            return true;
        }
    }

    private bool IsActiveToken(Uri server, string token)
    {
        lock (_lock)
        {
            return IsActiveTokenLocked(server, token);
        }
    }

    private bool IsActiveTokenLocked(Uri server, string token)
    {
        return string.Equals(_token, token, StringComparison.Ordinal)
               && TryServer(out var currentServer)
               && string.Equals(currentServer.ToString(), server.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    private void CountSent(int sent)
    {
        if (sent <= 0)
        {
            return;
        }

        lock (_lock)
        {
            if (_token is null)
            {
                return;
            }

            _connection = _connection with { PlaysSent = _connection.PlaysSent + sent };
            _serverUnavailableRaised = false;
            WriteConnectionFile(_connection);
        }

        RaiseStateChanged();
    }

    private bool TryServer(out Uri server)
    {
        return ListenBrainzClient.TryNormalizeServer(_connection.ServerUrl, out server, out _)
               && !string.IsNullOrWhiteSpace(_connection.ServerUrl);
    }

    private Uri? AvatarOf(Uri server)
    {
        return Uri.TryCreate(_connection.AvatarUrl, UriKind.Absolute, out var avatar)
               && ListenBrainzClient.IsSafeAvatarUri(avatar, server)
            ? avatar
            : null;
    }

    private void SetState(ListenBrainzConnectionState state)
    {
        bool changed;
        lock (_lock)
        {
            changed = _state != state;
            _state = state;
        }

        if (changed)
        {
            RaiseStateChanged();
        }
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

    private CachedListenBrainzAvatar? TryReadAvatarCache()
    {
        var json = _credentialStore.Read(AvatarCacheCredentialKey);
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

    private void TryWriteAvatarCache(CachedListenBrainzAvatar cache)
    {
        try
        {
            _credentialStore.Write(
                AvatarCacheCredentialKey,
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

    private void TryDeleteAvatarCache()
    {
        try
        {
            _credentialStore.Delete(AvatarCacheCredentialKey);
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

    private ConnectionFile ReadConnectionFile()
    {
        try
        {
            return File.Exists(_connectionPath)
                ? JsonSerializer.Deserialize<ConnectionFile>(File.ReadAllText(_connectionPath), JsonOptions) ?? new ConnectionFile()
                : new ConnectionFile();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new ConnectionFile();
        }
    }

    private void WriteConnectionFile(ConnectionFile connection)
    {
        try
        {
            var directory = Path.GetDirectoryName(_connectionPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var temporaryPath = _connectionPath + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(connection, JsonOptions));
            File.Move(temporaryPath, _connectionPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Only presentation and the sent count are lost; the token is safe.
        }
    }

    private sealed record ConnectionFile
    {
        public string ServerUrl { get; init; } = string.Empty;
        public string UserName { get; init; } = string.Empty;
        public string SiteName { get; init; } = string.Empty;
        public string AvatarUrl { get; init; } = string.Empty;
        public int PlaysSent { get; init; }
    }

    private sealed record CachedListenBrainzAvatar(string ServerUrl, string AvatarUrl, byte[] AvatarBytes);

    private sealed class CachedAvatarData
    {
        public string ServerUrl { get; init; } = string.Empty;
        public string AvatarUrl { get; init; } = string.Empty;
        public byte[] AvatarBytes { get; init; } = [];
    }
}
