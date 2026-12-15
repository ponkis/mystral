using System.Globalization;

namespace Mystral.Models;

public sealed record GlobePostVisibilityOption(
    string Value,
    string Label)
{
    public override string ToString() => Label;
}

public sealed record GlobeSongPostConfig(
    int MaxLength,
    string DefaultVisibility,
    IReadOnlyList<GlobePostVisibilityOption> Visibilities,
    bool CanPost = true,
    string RestrictionCode = "");

public sealed record GlobeProfile(
    string Username,
    string Name,
    string AvatarUrl,
    int CdCount = 0,
    GlobeSongPostConfig? SongPostConfig = null)
{
    public string UsernameWithoutAt => Username.Trim().TrimStart('@');

    public string DisplayUsername => string.IsNullOrWhiteSpace(UsernameWithoutAt)
        ? string.Empty
        : "@" + UsernameWithoutAt;

    public string DisplayName => string.IsNullOrWhiteSpace(Name)
        ? UsernameWithoutAt
        : Name.Trim();
}

public enum GlobeConnectionStatus
{
    Unlinked,
    Linking,
    Validating,
    Offline,
    Linked
}

public sealed record GlobeConnectionState(
    GlobeConnectionStatus Status,
    GlobeProfile? Profile = null,
    bool IsChecking = false,
    string ErrorMessage = "")
{
    /// <summary>
    /// True when Mystral has a validated or cached account identity. An
    /// offline account remains linked locally, but cannot share until the
    /// server is reachable again.
    /// </summary>
    public bool IsLinked => Status is GlobeConnectionStatus.Linked
        or GlobeConnectionStatus.Offline
        || (Profile is not null && Status == GlobeConnectionStatus.Validating);

    public bool CanShare => Status == GlobeConnectionStatus.Linked;

    public bool IsOffline => Status == GlobeConnectionStatus.Offline;

    public bool IsBusy => Status is GlobeConnectionStatus.Linking or GlobeConnectionStatus.Validating
                          || IsChecking;
}

public sealed class GlobeConnectionStateChangedEventArgs(GlobeConnectionState state) : EventArgs
{
    public GlobeConnectionState State { get; } = state;
}

public sealed class GlobeServerUnavailableEventArgs(string message) : EventArgs
{
    public string Message { get; } = message;
}

public enum GlobeLinkRevocationSource
{
    StatusCheck,
    BurnRequest,
    ListeningRequest,
    PostRequest,
    RatingRequest
}

public sealed class GlobeLinkRevokedEventArgs(
    GlobeLinkRevocationSource source,
    string message) : EventArgs
{
    public GlobeLinkRevocationSource Source { get; } = source;

    public string Message { get; } = message;
}

public sealed record class GlobeBurnShareRequest
{
    public const int MaximumTrackCount = 999;

    public GlobeBurnShareRequest(
        string album,
        string artist,
        DateTimeOffset burnedAt,
        int trackCount,
        byte[]? cover = null,
        string? burnId = null)
    {
        if (trackCount is < 0 or > MaximumTrackCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(trackCount),
                $"Track count must be from 0 to {MaximumTrackCount}.");
        }

        Album = string.IsNullOrWhiteSpace(album) ? "Unknown album" : album.Trim();
        Artist = string.IsNullOrWhiteSpace(artist) ? "Unknown artist" : artist.Trim();
        BurnedAt = burnedAt;
        TrackCount = trackCount;
        Cover = cover?.ToArray();
        BurnId = string.IsNullOrWhiteSpace(burnId)
            ? Guid.NewGuid().ToString("N")
            : burnId.Trim();
        if (BurnId.Length is < 8 or > 128
            || BurnId.Any(character =>
                !char.IsAsciiLetterOrDigit(character)
                && character is not ('.' or '_' or ':' or '-')))
        {
            throw new ArgumentException(
                "Burn id must be 8-128 ASCII letters, digits, dots, underscores, colons, or hyphens.",
                nameof(burnId));
        }
    }

    public string Album { get; init; }

    public string Artist { get; init; }

    public DateTimeOffset BurnedAt { get; init; }

    public int TrackCount { get; init; }

    public byte[]? Cover { get; init; }

    /// <summary>
    /// Stable idempotency key. Reuse this request instance when retrying.
    /// </summary>
    public string BurnId { get; init; }

    public static GlobeBurnShareRequest FromDraft(
        BurnTrackDraft draft,
        DateTimeOffset? burnedAt = null)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var trackCount = int.TryParse(
            draft.TrackTotal,
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out var parsedTrackCount)
            ? parsedTrackCount
            : 0;
        return new GlobeBurnShareRequest(
            draft.Album,
            draft.Artist,
            burnedAt ?? DateTimeOffset.UtcNow,
            Math.Clamp(trackCount, 0, MaximumTrackCount),
            draft.CoverArtwork?.Data);
    }
}

public sealed record GlobeBurnShareResult(
    string PostId,
    string CollectionEntryId,
    string Message,
    bool Created = false);

public sealed record class GlobeSongPostRequest
{
    public GlobeSongPostRequest(
        string track,
        string artist,
        string visibility,
        string? album = null,
        string? text = null,
        string? trackUrl = null,
        byte[]? cover = null)
    {
        if (string.IsNullOrWhiteSpace(track))
        {
            throw new ArgumentException("Track title is required.", nameof(track));
        }

        if (string.IsNullOrWhiteSpace(artist))
        {
            throw new ArgumentException("Artist name is required.", nameof(artist));
        }

        if (string.IsNullOrWhiteSpace(visibility))
        {
            throw new ArgumentException("Post privacy visibility is required.", nameof(visibility));
        }

        Track = track.Trim();
        Artist = artist.Trim();
        Album = string.IsNullOrWhiteSpace(album) ? string.Empty : album.Trim();
        Text = NormalizeCaption(text);
        Visibility = visibility.Trim();
        TrackUrl = string.IsNullOrWhiteSpace(trackUrl) ? string.Empty : trackUrl.Trim();
        Cover = cover?.ToArray();
    }

    public string Track { get; init; }

    public string Artist { get; init; }

    public string Album { get; init; }

    public string Text { get; init; }

    public string Visibility { get; init; }

    public string TrackUrl { get; init; }

    public byte[]? Cover { get; init; }

    public static string NormalizeCaption(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        return text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Trim();
    }
}

public sealed record GlobeSongPostResult(
    string PostId,
    string Message);

public sealed record class GlobeConnectionOptions
{
    public TimeSpan LinkPollInterval { get; init; } = TimeSpan.FromSeconds(2);

    public TimeSpan LinkTimeout { get; init; } = TimeSpan.FromMinutes(5);

    public TimeSpan StatusPollInterval { get; init; } = TimeSpan.FromMinutes(5);
}

internal enum GlobeLinkClaimStatus
{
    Pending,
    Claimed,
    Cancelled,
    Expired
}

internal sealed record GlobeLinkClaimResult(
    GlobeLinkClaimStatus Status,
    string Token = "",
    GlobeProfile? Profile = null,
    string Message = "");

/// <summary>
/// A finished play for globe's listening history: when it started (Unix
/// seconds) and how long the song is, 0 when unknown. globe keeps one play per
/// moment, artist and song, so sending the same one again is safe.
/// </summary>
public sealed record class GlobeListen(
    string Artist,
    string Track,
    string Album,
    long ListenedAt,
    int DurationSeconds);

/// <summary>The song playing now, as globe shows it until it ends.</summary>
public sealed record class GlobeNowPlaying(
    string Artist,
    string Track,
    string Album,
    int DurationSeconds);

public sealed record GlobeRatingSummary(
    double Average,
    int Count,
    int Mine,
    IReadOnlyList<int> Distribution)
{
    public const int MaxStars = 5;

    public static GlobeRatingSummary Empty { get; } = new(0, 0, 0, [0, 0, 0, 0, 0]);

    public int CountForStars(int stars) =>
        stars is >= 1 and <= MaxStars && Distribution.Count >= stars
            ? Math.Max(0, Distribution[stars - 1])
            : 0;
}

public sealed record GlobeTrackStats(
    long Plays,
    long Listeners,
    long UserPlays)
{
    public static GlobeTrackStats Empty { get; } = new(0, 0, 0);
}

public sealed record GlobeTrackFan(
    string Username,
    string Name,
    string AvatarUrl,
    long Plays,
    bool IsOnline = false,
    string Status = "offline")
{
    public string UsernameWithoutAt => Username.Trim().TrimStart('@');

    public string DisplayName => string.IsNullOrWhiteSpace(Name)
        ? UsernameWithoutAt
        : Name.Trim();
}

public sealed record GlobeTrackPost(
    string PostId,
    string Username,
    string TrackName,
    string CreatedAt)
{
    public string UsernameWithoutAt => Username.Trim().TrimStart('@');
}

public sealed record GlobeTrackInfo(
    string Artist,
    string Track,
    string RatingKey,
    GlobeRatingSummary Rating,
    GlobeTrackStats Stats,
    IReadOnlyList<GlobeTrackFan> Fans,
    IReadOnlyList<GlobeTrackPost> Posts,
    bool CanRate = true,
    string RestrictionCode = "");

public sealed record GlobeTrackRatingResult(
    string Artist,
    string Track,
    string RatingKey,
    GlobeRatingSummary Rating);

public enum GlobeMusicEntityType
{
    Artist,
    Album,
    Track
}

public sealed record GlobeMusicInfo(
    GlobeMusicEntityType EntityType,
    string Artist,
    string Name,
    string RatingKey,
    GlobeRatingSummary Rating,
    GlobeTrackStats Stats,
    IReadOnlyList<GlobeTrackFan> Fans,
    IReadOnlyList<GlobeTrackPost> Posts,
    bool CanRate = true,
    string RestrictionCode = "");

public sealed record GlobeMusicRatingResult(
    GlobeMusicEntityType EntityType,
    string Artist,
    string Name,
    string RatingKey,
    GlobeRatingSummary Rating);
