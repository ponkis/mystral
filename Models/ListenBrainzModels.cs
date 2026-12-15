namespace Mystral.Models;

/// <summary>
/// One finished play for a ListenBrainz-compatible scrobbling server
/// (listenbrainz.org, or any server that speaks its API).
/// </summary>
public sealed record ListenBrainzListen(
    string Artist,
    string Track,
    string Album,
    long ListenedAt,
    int DurationSeconds);

/// <summary>The song playing right now, for a ListenBrainz-compatible server.</summary>
public sealed record ListenBrainzNowPlaying(
    string Artist,
    string Track,
    string Album,
    int DurationSeconds);

/// <summary>
/// What a server says about a token: whose it is, and (from servers that send
/// them, not listenbrainz.org itself) a picture and a name for the site.
/// </summary>
public sealed record ListenBrainzAccount(
    string UserName,
    string? SiteName,
    Uri? AvatarUri);

public enum ListenBrainzConnectionStatus
{
    Disconnected,
    Connecting,
    Validating,
    Offline,
    Connected
}

/// <summary>A token-free view of one scrobbling server connection, for the UI.</summary>
public sealed record ListenBrainzConnectionState(
    ListenBrainzConnectionStatus Status,
    Uri? Server = null,
    string UserName = "",
    string? SiteName = null,
    Uri? AvatarUri = null,
    string Message = "",
    bool IsChecking = false,
    string ConnectionId = "",
    int PlaysSent = 0,
    int WaitingCount = 0,
    bool SendPlays = true)
{
    /// <summary>
    /// True when Mystral has a stored connection. An offline server stays
    /// connected locally so finished plays wait in the queue until it returns.
    /// </summary>
    public bool IsConnected => Status is ListenBrainzConnectionStatus.Connected
        or ListenBrainzConnectionStatus.Offline
        || (Server is not null && Status == ListenBrainzConnectionStatus.Validating);

    public bool IsOffline => Status == ListenBrainzConnectionStatus.Offline;

    /// <summary>True when the server is reachable and ready to take plays now.</summary>
    public bool CanSend => Status == ListenBrainzConnectionStatus.Connected;

    public bool IsBusy => Status is ListenBrainzConnectionStatus.Connecting or ListenBrainzConnectionStatus.Validating
                          || IsChecking;

    /// <summary>The server's host, as the settings show it ("listenbrainz.org").</summary>
    public string Host => SiteName is { Length: > 0 } siteName
        ? siteName
        : Server is null
            ? string.Empty
            : Server.IsDefaultPort ? Server.Host : $"{Server.Host}:{Server.Port}";

    /// <summary>
    /// A profile page URL when the server uses a standard ListenBrainz web
    /// address (listenbrainz.org); null for arbitrary custom servers.
    /// </summary>
    public Uri? ProfileUri
    {
        get
        {
            if (Server is null || string.IsNullOrWhiteSpace(UserName))
            {
                return null;
            }

            if (string.Equals(Server.Host, "api.listenbrainz.org", StringComparison.OrdinalIgnoreCase)
                || string.Equals(Server.Host, "listenbrainz.org", StringComparison.OrdinalIgnoreCase))
            {
                return new Uri($"https://listenbrainz.org/user/{Uri.EscapeDataString(UserName.Trim())}/");
            }

            return null;
        }
    }
}

public sealed record class ListenBrainzConnectionOptions
{
    public TimeSpan StatusPollInterval { get; init; } = TimeSpan.FromMinutes(5);
}

public sealed class ListenBrainzTokenRevokedEventArgs(string host, string message, string connectionId = "") : EventArgs
{
    public string Host { get; } = host;

    public string Message { get; } = message;

    public string ConnectionId { get; } = connectionId;
}

public sealed class ListenBrainzServerUnavailableEventArgs(string host, string message, string connectionId = "") : EventArgs
{
    public string Host { get; } = host;

    public string Message { get; } = message;

    public string ConnectionId { get; } = connectionId;
}
